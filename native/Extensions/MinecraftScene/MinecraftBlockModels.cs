using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;

namespace VectorAnimationEngine;

// Local block coordinates and UVs both use unit intervals. +X east, +Y up, +Z south.
internal readonly record struct MinecraftModelQuad(Vector3 A, Vector3 B, Vector3 C, Vector3 D,
    Vector2 UvA, Vector2 UvB, Vector2 UvC, Vector2 UvD, string Texture, bool Tinted, Vector3 CullFace,
    bool Shade, bool AmbientOcclusion);

internal sealed class MinecraftBlockModels : IDisposable
{
    private readonly record struct Model(string Name, int X, int Y, bool LockUv);
    private readonly record struct Choice(Model Model, int Weight);
    private const int MaxFaces = 1024;
    private readonly string _root;
    private readonly ZipArchive? _archive;
    private readonly Dictionary<(string Id, string Properties), Choice[][]> _states = [];
    private readonly Dictionary<Model, MinecraftModelQuad[]> _models = [];
    private readonly Dictionary<string, JsonElement> _documents = [];
    private int _documentBytes;
    private int _cachedFaces;
    private int _cachedChoices;

    internal MinecraftBlockModels(string path)
    {
        _root = Path.GetFullPath(path);
        if (Directory.Exists(_root))
        {
            if (!Directory.Exists(Path.Combine(_root, "assets"))) throw new InvalidDataException();
            return;
        }

        if (new FileInfo(_root).Length > 512L * 1024 * 1024) throw new InvalidDataException();
        _archive = ZipFile.OpenRead(_root);
        try
        {
            if (!_archive.Entries.Any(entry => entry.FullName.StartsWith("assets/", StringComparison.Ordinal)
                && entry.FullName.Contains("/blockstates/", StringComparison.Ordinal))) throw new InvalidDataException();
        }
        catch
        {
            _archive.Dispose();
            throw;
        }
    }

    public void Dispose() => _archive?.Dispose();

    internal MinecraftModelQuad[] Resolve(string id, string properties, int seed)
    {
        if (!_states.TryGetValue((id, properties), out var parts))
        {
            try { parts = ReadState(id, properties); }
            catch (Exception error) when (InvalidResource(error)) { parts = []; }
            if (_states.Count >= 4096 || _cachedChoices >= 32768)
            {
                _states.Clear();
                _cachedChoices = 0;
            }
            _states.Add((id, properties), parts);
            _cachedChoices += parts.Sum(part => part.Length);
        }
        if (parts.Length == 0) return [];
        if (parts.Length == 1) return Faces(Choose(parts[0], seed));
        var result = new List<MinecraftModelQuad>();
        foreach (var choices in parts)
        {
            var faces = Faces(Choose(choices, seed));
            if (faces.Length == 0 || result.Count + faces.Length > MaxFaces) return [];
            result.AddRange(faces);
        }
        return result.ToArray();
    }

    private MinecraftModelQuad[] Faces(Model model)
    {
        if (_models.TryGetValue(model, out var faces)) return faces;
        try { faces = ReadModel(model); }
        catch (Exception error) when (InvalidResource(error)) { faces = []; }
        if (_cachedFaces >= 65536 || _models.Count >= 4096)
        {
            _models.Clear();
            _cachedFaces = 0;
        }
        _cachedFaces += faces.Length;
        return _models[model] = faces;
    }

    private static Model Choose(Choice[] choices, int seed)
    {
        if (choices.Length == 1) return choices[0].Model;
        var index = (int)((uint)seed % choices.Sum(choice => choice.Weight));
        foreach (var choice in choices)
        {
            if (index < choice.Weight) return choice.Model;
            index -= choice.Weight;
        }
        throw new InvalidDataException();
    }

    private Choice[][] ReadState(string id, string properties)
    {
        var state = Json(id, "blockstates");
        var values = properties.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2)).Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        if (state.TryGetProperty("variants", out var variants))
        {
            // Old palettes may lack direction or half. Prefer exact matches, then a compatible default.
            var fallback = default(JsonElement);
            foreach (var variant in variants.EnumerateObject())
            {
                var matches = true;
                var complete = true;
                foreach (var pair in variant.Name.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = pair.Split('=', 2);
                    if (parts.Length != 2) throw new InvalidDataException();
                    if (!values.TryGetValue(parts[0], out var value)) complete = false;
                    else if (value != parts[1]) matches = false;
                }
                if (!matches) continue;
                if (complete) return [Choices(variant.Value)];
                if (fallback.ValueKind == JsonValueKind.Undefined) fallback = variant.Value;
            }
            return fallback.ValueKind == JsonValueKind.Undefined ? [] : [Choices(fallback)];
        }

        var partsList = new List<Choice[]>();
        foreach (var part in state.GetProperty("multipart").EnumerateArray())
        {
            if (part.TryGetProperty("when", out var condition) && !Matches(condition)) continue;
            if (partsList.Count == 128) throw new InvalidDataException();
            partsList.Add(Choices(part.GetProperty("apply")));
        }
        return partsList.ToArray();

        bool Matches(JsonElement test)
        {
            foreach (var field in test.EnumerateObject())
            {
                if (field.NameEquals("OR"))
                {
                    if (!field.Value.EnumerateArray().Any(Matches)) return false;
                }
                else if (field.NameEquals("AND"))
                {
                    if (!field.Value.EnumerateArray().All(Matches)) return false;
                }
                else
                {
                    if (!values.TryGetValue(field.Name, out var value)) return false;
                    var alternatives = field.Value.GetString() ?? throw new InvalidDataException();
                    var negate = alternatives.StartsWith('!');
                    if (alternatives.TrimStart('!').Split('|').Contains(value) == negate) return false;
                }
            }
            return true;
        }
    }

    private static Choice[] Choices(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object) return [Read(element)];
        if (element.GetArrayLength() is < 1 or > 128) throw new InvalidDataException();
        return element.EnumerateArray().Select(Read).ToArray();

        static Choice Read(JsonElement entry)
        {
            var weight = entry.TryGetProperty("weight", out var w) ? w.GetInt32() : 1;
            if (weight is < 1 or > 1_000_000) throw new InvalidDataException();
            var model = entry.GetProperty("model").GetString() ?? throw new InvalidDataException();
            if (model.Length > 256) throw new InvalidDataException();
            return new(new(model, Degrees(entry, "x"), Degrees(entry, "y"),
                entry.TryGetProperty("uvlock", out var uvlock) && uvlock.GetBoolean()), weight);
        }
    }

    private static int Degrees(JsonElement element, string field)
    {
        var degrees = element.TryGetProperty(field, out var value) ? value.GetInt32() : 0;
        if (degrees % 90 != 0) throw new InvalidDataException();
        return (degrees % 360 + 360) % 360;
    }

    private MinecraftModelQuad[] ReadModel(Model model)
    {
        var textures = new Dictionary<string, string>(StringComparer.Ordinal);
        var elements = default(JsonElement);
        bool? ambientOcclusion = null;
        var name = model.Name;
        for (var depth = 0; ; depth++)
        {
            if (depth == 24) throw new InvalidDataException();
            var definition = Json(name, "models");
            if (ambientOcclusion is null && definition.TryGetProperty("ambientocclusion", out var ao))
                ambientOcclusion = ao.GetBoolean();
            if (definition.TryGetProperty("textures", out var aliases))
                foreach (var texture in aliases.EnumerateObject())
                    textures.TryAdd(texture.Name, texture.Value.GetString() ?? throw new InvalidDataException());
            if (elements.ValueKind == JsonValueKind.Undefined) definition.TryGetProperty("elements", out elements);
            if (!definition.TryGetProperty("parent", out var parent)) break;
            name = parent.GetString() ?? throw new InvalidDataException();
        }

        var rotation = Matrix4x4.CreateRotationX(-model.X * MathF.PI / 180)
            * Matrix4x4.CreateRotationY(-model.Y * MathF.PI / 180);
        var faces = new List<MinecraftModelQuad>();
        foreach (var element in elements.EnumerateArray())
        {
            var from = Point(element.GetProperty("from"));
            var to = Point(element.GetProperty("to"));
            var transform = ElementTransform(element);
            var shade = !element.TryGetProperty("shade", out var shading) || shading.GetBoolean();
            foreach (var field in element.GetProperty("faces").EnumerateObject())
            {
                if (faces.Count >= MaxFaces) throw new InvalidDataException();
                var face = field.Value;
                var texture = face.GetProperty("texture").GetString() ?? throw new InvalidDataException();
                for (var depth = 0; texture.StartsWith('#'); depth++)
                {
                    if (depth == 24) throw new InvalidDataException();
                    texture = textures[texture[1..]];
                }
                if (!texture.Contains(':')) texture = "minecraft:" + texture;
                ResourcePath(texture, "textures");
                faces.Add(BuildFace(from, to, Direction(field.Name), face, texture, transform, rotation, model.LockUv,
                    shade, ambientOcclusion ?? true));
            }
        }
        return faces.ToArray();
    }

    private static Vector3 Point(JsonElement value)
    {
        if (value.GetArrayLength() != 3) throw new InvalidDataException();
        return new(Unit(value[0]), Unit(value[1]), Unit(value[2]));
    }

    private static float Unit(JsonElement value)
    {
        var number = value.GetSingle();
        if (!float.IsFinite(number) || Math.Abs(number) > 64) throw new InvalidDataException();
        return number / 16f;
    }

    private static Matrix4x4 ElementTransform(JsonElement element)
    {
        if (!element.TryGetProperty("rotation", out var rotation)) return Matrix4x4.Identity;
        var origin = Point(rotation.GetProperty("origin"));
        var axis = rotation.GetProperty("axis").GetString() switch
        {
            "x" => Vector3.UnitX,
            "y" => Vector3.UnitY,
            "z" => Vector3.UnitZ,
            _ => throw new InvalidDataException()
        };
        var radians = rotation.GetProperty("angle").GetSingle() * MathF.PI / 180f;
        if (!float.IsFinite(radians)) throw new InvalidDataException();
        var transform = Matrix4x4.CreateFromAxisAngle(axis, radians);
        if (rotation.TryGetProperty("rescale", out var rescale) && rescale.GetBoolean())
        {
            var scale = MathF.Cos(radians);
            if (scale < 0.1f) throw new InvalidDataException();
            transform *= Matrix4x4.CreateScale(axis + (Vector3.One - axis) / scale);
        }
        return Matrix4x4.CreateTranslation(-origin) * transform * Matrix4x4.CreateTranslation(origin);
    }

    private static Vector3 Direction(string? face) => face switch
    {
        "east" => Vector3.UnitX,
        "west" => -Vector3.UnitX,
        "up" => Vector3.UnitY,
        "down" => -Vector3.UnitY,
        "south" => Vector3.UnitZ,
        "north" => -Vector3.UnitZ,
        _ => throw new InvalidDataException()
    };

    // The two tangent vectors point right and down when viewing this face from outside.
    private static (Vector3 U, Vector3 V) Axes(Vector3 normal)
    {
        if (normal.Y != 0) return (Vector3.UnitX, Vector3.UnitZ * normal.Y);
        return (Vector3.Cross(Vector3.UnitY, normal), -Vector3.UnitY);
    }

    private static MinecraftModelQuad BuildFace(Vector3 from, Vector3 to, Vector3 normal, JsonElement face,
        string texture, Matrix4x4 element, Matrix4x4 rotation, bool uvLock, bool shade, bool ambientOcclusion)
    {
        var (u, v) = Axes(normal);
        var radius = (to - from) / 2;
        var center = from + radius + normal * radius;
        var right = radius * u;
        var down = radius * v;
        var a = center - right - down;
        var b = center - right + down;
        var c = center + right + down;
        var d = center + right - down;
        var origin = new Vector3(.5f);
        var topLeft = Project(a - origin, u, v);
        var bottomRight = Project(c - origin, u, v);
        if (face.TryGetProperty("uv", out var uv))
        {
            if (uv.GetArrayLength() != 4) throw new InvalidDataException();
            topLeft = new(Unit(uv[0]), Unit(uv[1]));
            bottomRight = new(Unit(uv[2]), Unit(uv[3]));
        }
        var turn = Degrees(face, "rotation") / 90;
        var (finalU, finalV) = Axes(RotateAxis(normal));
        var cullFace = face.TryGetProperty("cullface", out var cull) ? RotateAxis(Direction(cull.GetString())) : Vector3.Zero;
        var tinted = face.TryGetProperty("tintindex", out var tint) && tint.GetInt32() >= 0;
        return new(Transform(a), Transform(b), Transform(c), Transform(d),
            Uv(0), Uv(1), Uv(2), Uv(3), texture, tinted, cullFace, shade, ambientOcclusion);

        Vector3 Transform(Vector3 point) => Vector3.Transform(Vector3.Transform(point, element) - origin, rotation) + origin;
        Vector3 RotateAxis(Vector3 axis)
        {
            var dir = Vector3.TransformNormal(axis, rotation);
            return new(MathF.Round(dir.X), MathF.Round(dir.Y), MathF.Round(dir.Z));
        }
        Vector2 Uv(int corner)
        {
            var index = (corner + turn) % 4;
            var result = new Vector2(index < 2 ? topLeft.X : bottomRight.X, index is 0 or 3 ? topLeft.Y : bottomRight.Y);
            if (!uvLock) return result;
            var offset = u * (result.X - .5f) + v * (result.Y - .5f);
            return Project(Vector3.TransformNormal(offset, rotation), finalU, finalV);
        }
        static Vector2 Project(Vector3 point, Vector3 right, Vector3 down) =>
            new(Vector3.Dot(point, right) + .5f, Vector3.Dot(point, down) + .5f);
    }

    internal Bitmap? LoadTexture(string texture)
    {
        try
        {
            var bytes = Read(ResourcePath(texture, "textures"), 4 * 1024 * 1024);
            if (bytes.Length < 24 || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                || !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return null;
            var width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
            var height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
            if (width is < 1 or > 2048 || height is < 1 or > 2048) return null;
            using var stream = new MemoryStream(bytes, writable: false);
            using var bitmap = new Bitmap(stream);
            if (bitmap.Width != width || bitmap.Height != height) return null;
            return bitmap.Clone(MinecraftCatalogTexture.FirstFrame(bitmap), PixelFormat.Format32bppArgb);
        }
        catch (Exception error) when (InvalidResource(error) || error is OutOfMemoryException
            or System.Runtime.InteropServices.ExternalException) { return null; }
    }

    private static bool InvalidResource(Exception error) => error is JsonException or InvalidDataException
        or InvalidOperationException or FormatException or KeyNotFoundException or ArgumentException
        or IOException or UnauthorizedAccessException or NotSupportedException or OverflowException;

    private JsonElement Json(string id, string kind)
    {
        var path = ResourcePath(id, kind);
        if (_documents.TryGetValue(path, out var element)) return element;
        var bytes = Read(path, 512 * 1024);
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
        if (_documentBytes >= 8 * 1024 * 1024)
        {
            _documents.Clear();
            _documentBytes = 0;
        }
        _documentBytes += bytes.Length;
        return _documents[path] = json.RootElement.Clone();
    }

    private static string ResourcePath(string id, string kind)
    {
        var colon = id.IndexOf(':');
        var domain = colon < 0 ? "minecraft" : id[..colon];
        var name = id[(colon + 1)..];
        if (id.Length > 256 || !Valid(domain) || !name.Split('/').All(Valid)
            || kind != "blockstates" && !name.StartsWith("block/", StringComparison.Ordinal))
            throw new InvalidDataException();
        var extension = kind == "textures" ? ".png" : ".json";
        return $"assets/{domain}/{kind}/{name}{extension}";

        static bool Valid(string segment) => segment.Length > 0 && !segment.EndsWith('.')
            && segment.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '.' or '-');
    }

    private byte[] Read(string relative, int limit)
    {
        if (_archive is not null)
        {
            var entry = _archive.GetEntry(relative) ?? throw new InvalidDataException();
            if (entry.Length < 1 || entry.Length > limit) throw new InvalidDataException();
            using var stream = entry.Open();
            var bytes = new byte[entry.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException();
            return bytes;
        }
        var path = _root;
        foreach (var segment in relative.Split('/'))
        {
            path = Path.Combine(path, segment);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
        }
        using var input = File.OpenRead(path);
        if (input.Length < 1 || input.Length > limit) throw new InvalidDataException();
        var content = new byte[input.Length];
        input.ReadExactly(content);
        return content;
    }
}
