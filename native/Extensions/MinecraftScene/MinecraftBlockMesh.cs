using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Cell = VectorAnimationEngine.SceneBlockGrid.Cell;

namespace VectorAnimationEngine;

internal readonly record struct MinecraftBlockVertex(Vector3 Position, Vector2 UV, Vector4 Color, Vector4 Tile = default);

// Local space is right handed, with +Z towards the 2D viewer. The chunk origin is
// its bottom, back, left corner, including for a partial chunk at the export edge.
internal readonly record struct MinecraftChunkSpace(Cell Origin, Vector3 Size)
{
    internal static MinecraftChunkSpace For(SceneBlockGrid grid, SceneBlockChunk chunk)
    {
        const int side = SceneBlockChunk.CellCount;
        int left = chunk.X * side, top = chunk.Y * side, near = chunk.Z * side;
        int bottom = Math.Min(top + side, grid.Rows), far = Math.Min(near + side, grid.SectionDepth);
        return new(new(left, bottom - 1, far - 1), new(Math.Min(side, grid.Columns - left), bottom - top, far - near));
    }

    internal Vector3 Position(Cell cell) => new(cell.X - Origin.X, Origin.Y - cell.Y, Origin.Depth - cell.Depth);
    internal Cell At(Vector3 position) => new(Origin.X + (int)MathF.Floor(position.X),
        Origin.Y - (int)MathF.Floor(position.Y), Origin.Depth - (int)MathF.Floor(position.Z));
    internal bool Contains(Vector3 p) => p.X >= 0 && p.Y >= 0 && p.Z >= 0 && p.X < Size.X && p.Y < Size.Y && p.Z < Size.Z;

    internal static Vector3 Orient(Vector3 v, string front) => front switch
    {
        "minZ" => new(-v.X, v.Y, -v.Z),
        "minX" => new(v.Z, v.Y, -v.X),
        "maxX" => new(-v.Z, v.Y, v.X),
        _ => v
    };
}

internal sealed class MinecraftBlockMesh : IDisposable
{
    private readonly record struct Face(Cell Cell, MinecraftBlockVertex A, MinecraftBlockVertex B,
        MinecraftBlockVertex C, MinecraftBlockVertex D, int Texture, bool Transparent);

    internal readonly record struct Hit(Cell Cell, Vector3 Normal, Vector3 Position);
    private readonly record struct FaceRange(int Start, int End, Vector3 Min, Vector3 Max);
    private readonly List<FaceRange> _ranges = [];
    private readonly List<Face> _faces = [];
    private readonly Dictionary<string, int> _slots = new(StringComparer.Ordinal);
    private readonly Dictionary<(string? Asset, int? Tint), int> _projectSlots = [];
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);
    private readonly List<Bitmap> _textures = [];
    private int _tileSize = 1;
    private bool _simplified;
    private readonly Func<string, BitmapImageRaster?> _raster;
    private readonly MinecraftBlockModels? _models;
    private readonly SceneBlockGrid _grid;
    private readonly MinecraftChunkSpace _space;
    private static readonly Vector3 Half = new(.5f);
    internal int FallbackCount { get; private set; }

    internal MinecraftBlockMesh(SceneBlockGrid grid, MinecraftChunkSpace space, Func<string, BitmapImageRaster?> raster,
        MinecraftBlockModels? models)
    {
        _grid = grid;
        _space = space;
        _raster = raster;
        _models = models;
    }

    internal void Build()
    {
        var blocks = new List<(Cell Cell, BlockGridMaterial Material, string Name, MinecraftModelQuad[] Faces)>();
        var names = new Dictionary<int, string>();
        var solidCubes = new HashSet<Cell>();
        var lowTops = new Dictionary<Cell, float>();
        var totalFaces = 0;
        for (var y = 0; y < _space.Size.Y; y++)
        for (var z = 0; z < _space.Size.Z; z++)
        for (var x = 0; x < _space.Size.X; x++)
        {
            var corner = new Vector3(x, y, z);
            var cell = _space.At(corner);
            var index = _grid.Get(cell);
            if (index < 0 || _grid.IsDepthHidden(cell)) continue;
            var material = _grid.Palette[index];
            var id = material.BlockId ?? material.Name;
            var seed = unchecked(cell.X * 73471 ^ cell.Y * 31337 ^ cell.Depth * 193);
            var faces = _models?.Resolve(id, material.BlockProperties ?? "", seed) ?? [];
            totalFaces += faces.Length;
            if (totalFaces > 262144) throw new InvalidDataException("Chunk model exceeds the preview mesh limit.");
            if (!names.TryGetValue(index, out var name))
            {
                name = MinecraftLightMaterials.VanillaBlockName(id);
                names.Add(index, name);
            }
            blocks.Add((cell, material, name, faces));
            if (material.Occludes && !Crossed(name) && !BlockGridMaterial.IsFlatGroundCover(id)
                && !BlockGridMaterial.IsFoliage(id) && !name.Contains("glass", StringComparison.Ordinal)
                && name is not ("water" or "water_still" or "ice" or "lily_pad" or "slime_block" or "honey_block")
                && (faces.Length == 0 || IsFullCube(faces))) solidCubes.Add(cell);
            else if (faces.Length > 0 && !Crossed(name) && !BlockGridMaterial.IsFlatGroundCover(id))
            {
                // A bottom slab or a snow layer supports plants below the next grid boundary.
                var top = 0f;
                foreach (var face in faces)
                    top = Math.Max(top, Math.Max(Math.Max(face.A.Y, face.B.Y), Math.Max(face.C.Y, face.D.Y)));
                if (top is > 0 and < .999f) lowTops[cell] = top;
            }
        }
        var lighting = new MinecraftBlockLighting(_grid, _space, solidCubes);
        var first = 0;
        foreach (var block in blocks)
        {
            _simplified = block.Faces.Length == 0;
            var corner = _space.Position(block.Cell);
            var id = block.Material.BlockId ?? block.Material.Name;
            if ((BlockGridMaterial.IsFlatGroundCover(id) || Grass(block.Name))
                && lowTops.TryGetValue(block.Cell with { Y = block.Cell.Y + 1 }, out var top)) corner.Y += top - 1;
            AddBlock(block.Cell, corner, block.Material, block.Name, block.Faces, lighting);
            if (_simplified) FallbackCount++;
            if (_faces.Count - first >= 32) FinishRange();
        }
        if (_faces.Count > first) FinishRange();

        // Faces are already grouped by cell in scan order. Bound the actual model
        // vertices since rotated elements and lowered plants can extend past a cell.
        void FinishRange()
        {
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            foreach (ref readonly var face in CollectionsMarshal.AsSpan(_faces)[first..])
            {
                min = Vector3.Min(min, Vector3.Min(Vector3.Min(face.A.Position, face.B.Position), Vector3.Min(face.C.Position, face.D.Position)));
                max = Vector3.Max(max, Vector3.Max(Vector3.Max(face.A.Position, face.B.Position), Vector3.Max(face.C.Position, face.D.Position)));
            }
            var padding = new Vector3(.0001f);
            _ranges.Add(new(first, _faces.Count, min - padding, max + padding));
            first = _faces.Count;
        }
    }

    // A 2D occluder can be a stair or a slab. Cull only against complete unit cubes.
    private static bool IsFullCube(MinecraftModelQuad[] faces)
    {
        if (faces.Length < 6) return false;
        foreach (var normal in CubeNormals)
        {
            var center = Half + normal * .5f;
            var found = false;
            foreach (var face in faces)
            {
                if (Vector3.DistanceSquared((face.A + face.C) * .5f, center) > 1e-8f
                    || Math.Abs(Vector3.DistanceSquared(face.A, face.B) - 1) > 1e-5f
                    || Math.Abs(Vector3.DistanceSquared(face.A, face.D) - 1) > 1e-5f
                    || Vector3.Dot(Vector3.Cross(face.B - face.A, face.D - face.A), normal) < .99999f) continue;
                found = true;
                break;
            }
            if (!found) return false;
        }
        return true;
    }

    private static bool Grass(string name) => name is "short_grass" or "grass" or "tall_grass" or "tall_grass_top"
        or "tall_grass_bottom" or "short_dry_grass" or "tall_dry_grass" or "seagrass" or "tall_seagrass"
        or "tall_seagrass_top" or "tall_seagrass_bottom";

    private static bool Crossed(string name) => Grass(name) || name is "fern" or "large_fern" or "large_fern_top"
        or "large_fern_bottom" or "dead_bush" or "sugar_cane" or "poppy" or "dandelion" or "allium" or "cornflower"
        or "oxeye_daisy" || name.EndsWith("_sapling", StringComparison.Ordinal) || name.EndsWith("_tulip", StringComparison.Ordinal);

    private void AddBlock(Cell cell, Vector3 corner, BlockGridMaterial material, string name, MinecraftModelQuad[] quads,
        MinecraftBlockLighting lighting)
    {
        var id = material.BlockId ?? material.Name;
        var properties = material.BlockProperties ?? "";
        var transparent = name is "water" or "water_still" or "ice" or "tinted_glass" or "slime_block" or "honey_block"
            || name.EndsWith("stained_glass", StringComparison.Ordinal) || name.EndsWith("stained_glass_pane", StringComparison.Ordinal);
        var tint = material.BiomeTintArgb is { } argb ? LinearTint(Color.FromArgb(argb)) : Vector3.One;
        var grass = Grass(name);
        var flat = BlockGridMaterial.IsFlatGroundCover(id);
        var fallback = quads.Length == 0;
        var smooth = lighting.IsSolid(cell) && material.LightEmission == 0;

        Vector3 Orient(Vector3 point) => MinecraftChunkSpace.Orient(point - Half, _grid.SectionFront) + Half;
        bool Covered(Vector3 normal)
        {
            var adjacent = corner + normal;
            if (!_space.Contains(adjacent)) return false;
            var other = _space.At(adjacent);
            if (lighting.IsSolid(other)) return true;
            if (!(transparent || name == "glass") || name.EndsWith("_pane", StringComparison.Ordinal)) return false;
            var index = _grid.Get(other);
            return index >= 0 && !_grid.IsDepthHidden(other) && _grid.Palette[index] == material;
        }

        void Add(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int texture, Vector3 color,
            Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD, bool shade = true, bool ambientOcclusion = true)
        {
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.LengthSquared() < 1e-12f) return;
            normal = Vector3.Normalize(normal);
            if (shade && material.LightEmission == 0 && !grass && !flat)
                color *= MinecraftBlockLighting.DirectionalShade(normal);

            if (!smooth || !ambientOcclusion)
            {
                var light = lighting.Light(cell, normal, material.LightEmission);
                var rgba = new Vector4(color * light, 1);
                _faces.Add(new(cell, new(corner + a, uvA, rgba), new(corner + b, uvB, rgba),
                    new(corner + c, uvC, rgba), new(corner + d, uvD, rgba), texture, transparent));
                return;
            }

            MinecraftBlockVertex Vertex(Vector3 point, Vector2 uv) =>
                new(corner + point, uv, new(color * lighting.Light(cell, normal, 0, point), 1));

            var va = Vertex(a, uvA);
            var vb = Vertex(b, uvB);
            var vc = Vertex(c, uvC);
            var vd = Vertex(d, uvD);
            // Split along the darker diagonal so a shaded corner does not get cut off.
            if (Vector4.Dot(va.Color + vc.Color - vb.Color - vd.Color, Vector4.One) > 0)
                _faces.Add(new(cell, vb, vc, vd, va, texture, transparent));
            else
                _faces.Add(new(cell, va, vb, vc, vd, texture, transparent));
        }

        if (!fallback && !grass)
        {
            var start = _faces.Count;
            foreach (var q in quads)
            {
                if (flat)
                {
                    if (Math.Abs(Vector3.Cross(q.B - q.A, q.D - q.A).Y) < 1e-6f) continue;
                    Vector3 Ground(Vector3 point) => Orient(point) with { Y = .004f };
                    Add(Ground(q.A), Ground(q.B), Ground(q.C), Ground(q.D), Texture(material, q.Texture),
                        q.Tinted ? tint : Vector3.One, q.UvA, q.UvB, q.UvC, q.UvD);
                    continue;
                }
                if (q.CullFace != Vector3.Zero && Covered(MinecraftChunkSpace.Orient(q.CullFace, _grid.SectionFront))) continue;
                Add(Orient(q.A), Orient(q.B), Orient(q.C), Orient(q.D), Texture(material, q.Texture),
                    q.Tinted ? tint : Vector3.One, q.UvA, q.UvB, q.UvC, q.UvD, q.Shade, q.AmbientOcclusion);
            }
            if (!flat || _faces.Count > start) return;
            _simplified = true;
        }

        void Plane(Vector3 a, Vector3 right, Vector3 down, string? texture = null, bool tinted = true) =>
            Add(a, a + down, a + down + right, a + right, Texture(material, texture), tinted ? tint : Vector3.One,
                Vector2.Zero, Vector2.UnitY, Vector2.One, Vector2.UnitX);

        if (flat || name == "lily_pad")
        {
            Plane(new(0, .004f, 0), Vector3.UnitX, Vector3.UnitZ);
            return;
        }
        if (Crossed(name))
        {
            var texture = fallback ? null : quads[0].Texture;
            Plane(new(0, 1, 0), new(1, 0, 1), -Vector3.UnitY, texture);
            Plane(new(0, 1, 1), new(1, 0, -1), -Vector3.UnitY, texture);
            return;
        }

        // Texture-only projects have no Java model library. Retain the project face as a fallback.
        var column = BlockGridMaterial.IsTreeTrunk(id);
        var axis = column && properties.Length > 0
            ? properties.Split(',').FirstOrDefault(p => p.StartsWith("axis=", StringComparison.Ordinal)) : null;
        var end = MinecraftChunkSpace.Orient(axis switch { "axis=x" => Vector3.UnitX, "axis=z" => Vector3.UnitZ, _ => Vector3.UnitY }, _grid.SectionFront);
        foreach (var normal in CubeNormals)
        {
            if (Covered(normal)) continue;
            var up = normal.Y == 0 ? Vector3.UnitY : -normal.Y * Vector3.UnitZ;
            var right = Vector3.Cross(up, normal);
            string? texture = null;
            if (column && Math.Abs(Vector3.Dot(normal, end)) > .5f) texture = "minecraft:block/" + name + "_top";
            if (name == "grass_block" && normal.Y != 0) texture = normal.Y > 0 ? "minecraft:block/grass_block_top" : "minecraft:block/dirt";
            Plane(Half + (normal + up - right) * .5f, right, -up, texture, name != "grass_block" || normal.Y > 0);
        }
    }

    private static readonly Vector3[] CubeNormals = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];

    private static Vector3 LinearTint(Color color) => new(MathF.Pow(color.R / 255f, 2.2f), MathF.Pow(color.G / 255f, 2.2f),
        MathF.Pow(color.B / 255f, 2.2f));

    private int Texture(BlockGridMaterial material, string? texture)
    {
        if (texture is not null && _missing.Contains(texture))
        {
            _simplified = true;
            texture = null;
        }
        var asset = (material.AssetId, material.BiomeTintGrassSide ? material.BiomeTintArgb : null);
        if (texture is null ? _projectSlots.TryGetValue(asset, out var slot) : _slots.TryGetValue(texture, out slot)) return slot;
        Bitmap? bitmap = null;
        if (texture is not null)
        {
            bitmap = _models?.LoadTexture(texture);
            if (bitmap is null && texture.StartsWith("minecraft:block/", StringComparison.Ordinal))
            {
                var catalog = MinecraftCatalogTexture.All.FirstOrDefault(t => t.Name == "minecraft:" + texture[16..]);
                if (catalog is not null)
                {
                    try
                    {
                        MinecraftSectionImport.ReadBlockTexture(catalog.FilePath, source =>
                        {
                            using var image = new Bitmap(source);
                            bitmap = image.Clone(MinecraftCatalogTexture.FirstFrame(image), PixelFormat.Format32bppArgb);
                        });
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                    {
                        bitmap?.Dispose();
                        bitmap = null;
                    }
                }
            }
            if (bitmap is null)
            {
                _missing.Add(texture);
                _simplified = true;
                return Texture(material, null);
            }
        }
        else if (material.AssetId is { } assetId && _raster(assetId) is { } raster)
        {
            if (material.BiomeTintGrassSide)
                raster = BitmapImageRasterizer.ApplyObjectAppearance(raster,
                    raster.Key with { BiomeTintArgb = material.BiomeTintArgb, BiomeTintGrassSide = true });
            using var lease = raster.AcquireBitmap();
            bitmap = new Bitmap(lease.Bitmap);
        }
        if (bitmap is null)
        {
            bitmap = new Bitmap(2, 2);
            bitmap.SetPixel(0, 0, Color.Magenta);
            bitmap.SetPixel(1, 1, Color.Magenta);
            bitmap.SetPixel(0, 1, Color.Black);
            bitmap.SetPixel(1, 0, Color.Black);
        }
        _tileSize = Math.Max(_tileSize, Math.Max(bitmap.Width, bitmap.Height));
        if (_tileSize * Math.Ceiling(Math.Sqrt(_textures.Count + 1)) > 8192)
        {
            bitmap.Dispose();
            throw new InvalidDataException("Chunk textures exceed the GPU atlas size.");
        }
        if (texture is null) _projectSlots.Add(asset, _textures.Count);
        else _slots.Add(texture, _textures.Count);
        _textures.Add(bitmap);
        return _textures.Count - 1;
    }

    // GPU filtering averages linear RGB. Premultiply before generating mips so
    // transparent pixels do not add dark or colored fringes to cutout textures.
    private static readonly byte[] Premultiplied = CreatePremultipliedTable();

    private static byte[] CreatePremultipliedTable()
    {
        var values = new byte[256 * 256];
        for (var channel = 0; channel < 256; channel++)
        {
            var srgb = channel / 255f;
            var linear = srgb <= .04045f ? srgb / 12.92f : MathF.Pow((srgb + .055f) / 1.055f, 2.4f);
            for (var alpha = 1; alpha < 255; alpha++)
            {
                var value = linear * (alpha / 255f);
                var encoded = value <= .0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1 / 2.4f) - .055f;
                values[alpha * 256 + channel] = (byte)MathF.Round(encoded * 255);
            }
        }
        return values;
    }

    internal void Upload(MinecraftBlockGpu gpu)
    {
        var side = (int)Math.Ceiling(Math.Sqrt(Math.Max(1, _textures.Count)));
        var tileSize = _tileSize;
        var width = side * tileSize;
        var pixels = new byte[width * width * 4];
        var tiles = new Vector4[_textures.Count];
        for (var i = 0; i < _textures.Count; i++)
        {
            var bitmap = _textures[i];
            var x = i % side * tileSize;
            var y = i / side * tileSize;
            var tile = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                tiles[i] = new(x, y, tile.Width, tile.Height);
                for (var row = 0; row < tile.Height; row++)
                {
                    var start = ((y + row) * width + x) * 4;
                    Marshal.Copy(tile.Scan0 + row * tile.Stride, pixels, start, tile.Width * 4);
                    for (var p = start; p < start + tile.Width * 4; p += 4)
                    {
                        var alpha = pixels[p + 3];
                        if (alpha == 255) continue;
                        var offset = alpha * 256;
                        pixels[p] = Premultiplied[offset + pixels[p]];
                        pixels[p + 1] = Premultiplied[offset + pixels[p + 1]];
                        pixels[p + 2] = Premultiplied[offset + pixels[p + 2]];
                    }
                }
            }
            finally { bitmap.UnlockBits(tile); }
        }
        var vertices = new MinecraftBlockVertex[_faces.Count * 6];
        var solid = 0;
        var translucent = vertices.Length;
        foreach (ref readonly var face in CollectionsMarshal.AsSpan(_faces))
        {
            var bounds = tiles[face.Texture];
            MinecraftBlockVertex Map(MinecraftBlockVertex v) => v with { Tile = bounds };
            if (face.Transparent) translucent -= 6;
            var start = face.Transparent ? translucent : solid;
            if (!face.Transparent) solid += 6;
            vertices[start] = vertices[start + 3] = Map(face.A);
            vertices[start + 1] = Map(face.B);
            vertices[start + 2] = vertices[start + 4] = Map(face.C);
            vertices[start + 5] = Map(face.D);
        }
        gpu.SetMesh(vertices, solid, pixels, width, tileSize);
    }

    internal Hit? Pick(Vector3 origin, Vector3 direction)
    {
        var distance = float.PositiveInfinity;
        Hit? result = null;
        var faces = CollectionsMarshal.AsSpan(_faces);
        // A ray parallel to a box face can start exactly on it. Keep 0 * inverse finite.
        var inverse = Vector3.Clamp(Vector3.One / direction, new(float.MinValue), new(float.MaxValue));
        foreach (var range in _ranges)
        {
            var t0 = (range.Min - origin) * inverse;
            var t1 = (range.Max - origin) * inverse;
            var near = Vector3.Min(t0, t1);
            var far = Vector3.Max(t0, t1);
            var enter = Math.Max(0, Math.Max(near.X, Math.Max(near.Y, near.Z)));
            var exit = Math.Min(distance, Math.Min(far.X, Math.Min(far.Y, far.Z)));
            if (enter > exit) continue;
            foreach (ref readonly var face in faces[range.Start..range.End]) Test(in face);
        }
        return result;

        void Test(in Face face)
        {
            var ab = face.B.Position - face.A.Position;
            var ad = face.D.Position - face.A.Position;
            var normal = Vector3.Cross(ab, ad);
            var dot = Vector3.Dot(normal, direction);
            if (Math.Abs(dot) < 1e-7f) return;
            var t = Vector3.Dot(face.A.Position - origin, normal) / dot;
            if (t < 0 || t >= distance) return;
            var delta = origin + t * direction - face.A.Position;
            var u = Vector3.Dot(delta, ab) / ab.LengthSquared();
            var v = Vector3.Dot(delta, ad) / ad.LengthSquared();
            if (u < 0 || v < 0 || u > 1 || v > 1) return;
            var uv = face.A.UV + u * (face.B.UV - face.A.UV) + v * (face.D.UV - face.A.UV);
            var tile = _textures[face.Texture];
            var pixel = tile.GetPixel(Math.Clamp((int)(uv.X * tile.Width), 0, tile.Width - 1),
                Math.Clamp((int)(uv.Y * tile.Height), 0, tile.Height - 1));
            if (pixel.A < (face.Transparent ? 1 : 128)) return;
            if (dot > 0) normal = -normal;
            var n = Vector3.Abs(normal);
            var axis = n.Y >= n.X && n.Y >= n.Z ? Vector3.UnitY : n.X >= n.Z ? Vector3.UnitX : Vector3.UnitZ;
            result = new(face.Cell, axis * MathF.Sign(Vector3.Dot(axis, normal)), origin + t * direction);
            distance = t;
        }
    }

    public void Dispose()
    {
        foreach (var texture in _textures) texture.Dispose();
        _textures.Clear();
        _faces.Clear();
        _ranges.Clear();
        _projectSlots.Clear();
        _slots.Clear();
    }
}
