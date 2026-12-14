namespace VectorAnimationEngine;

// High is retained for saved scenes whose bitmap shading used the original profile.
internal enum SceneBlockLightQuality { Low, Medium, High, HighDetailed }

// Only the top admits sky; the cut faces do not create an extra air passage.
internal sealed class SceneBlockLightVolume
{
    internal const int MaximumLevel = 15;
    internal const int MaximumCells = 8 * 1024 * 1024;
    internal const int Reach = MaximumLevel - 1;
    internal const int HighFaceSampleReach = 2;
    internal const int DetailedOcclusionReach = 2;
    internal const int FoliageOcclusionReach = 2;
    private readonly int _width, _height, _depth, _slice;
    private readonly SceneBlockLightQuality _quality;
    private readonly bool _nightVision;
    private readonly int[]? _horizon;
    private readonly byte[] _materials, _sky, _block;
    private System.Collections.BitArray? _foliage;
    private byte[]? _skyVisibility;
    private readonly List<int>[] _levels = Enumerable.Range(0, 16).Select(_ => new List<int>()).ToArray();

    private readonly record struct Box(int Left, int Top, int Near, int Right, int Bottom, int Far);
    internal readonly record struct Face(uint Shadows, uint Warmth);

    internal SceneBlockLightVolume(int width, int height, int depth,
        SceneBlockLightQuality quality = SceneBlockLightQuality.Low, bool nightVision = false, int[]? horizon = null)
    {
        if (!CanFit(width, height, depth)) throw new InvalidDataException("Invalid block light volume.");
        if (horizon is not null && (horizon.Length != width || horizon.Any(row => row < -1 || row > height)))
            throw new InvalidDataException("Invalid block light horizon.");
        (_width, _height, _depth, _slice) = (width, height, depth, width * height);
        _quality = quality;
        _nightVision = nightVision;
        _horizon = horizon is null ? null : (int[])horizon.Clone();
        _materials = new byte[_slice * depth];
        _sky = new byte[_materials.Length];
        _block = new byte[_materials.Length];
    }

    internal static bool CanFit(int width, int height, int depth) => width > 0 && height > 0 && depth > 0
        && (long)width * height <= MaximumCells / depth;

    private int Index(SceneBlockGrid.Cell cell) => (cell.Depth * _height + cell.Y) * _width + cell.X;
    private bool Contains(SceneBlockGrid.Cell cell) => (uint)cell.X < _width && (uint)cell.Y < _height && (uint)cell.Depth < _depth;
    internal bool Opaque(SceneBlockGrid.Cell cell) => Contains(cell) && Opaque(_materials[Index(cell)]);
    private static bool Opaque(byte material) => (material & 128) != 0;
    private static int Filter(byte material) => material >> 4 & 7;
    private static int Emission(byte material) => material & 15;

    internal void Set(SceneBlockGrid.Cell cell, bool opaque, int filter, int emission, int point, bool foliage = false)
    {
        var index = Index(cell);
        _materials[index] = (byte)((opaque ? 128 : filter << 4) | Math.Max(emission, opaque ? 0 : point));
        if (foliage && !opaque) _foliage ??= new System.Collections.BitArray(_materials.Length);
        if (_foliage is not null) _foliage[index] = foliage && !opaque;
    }

    internal int Sky(SceneBlockGrid.Cell cell) => Contains(cell) ? _sky[Index(cell)] : cell.Y < 0 ? MaximumLevel : 0;
    internal int Block(SceneBlockGrid.Cell cell) => Contains(cell) ? _block[Index(cell)] : 0;

    internal void Build(CancellationToken token = default)
    {
        _skyVisibility = null;
        var box = new Box(0, 0, 0, _width - 1, _height - 1, _depth - 1);
        Solve(box, sunlight: true, token);
        Solve(box, sunlight: false, token);
    }

    internal void Relight(SceneBlockGrid.Cell cell, bool opaque, int filter, int emission, int point, bool foliage = false)
    {
        var index = Index(cell);
        var old = _materials[index];
        Set(cell, opaque, filter, emission, point, foliage);
        var next = _materials[index];
        if (old == next) return;
        // Direct sky can change all the way down the column. All other paths
        // lose at least one level per step; values outside these boxes are invariant.
        var left = Math.Max(0, cell.X - Reach);
        var right = Math.Min(_width - 1, cell.X + Reach);
        var near = Math.Max(0, cell.Depth - Reach);
        var far = Math.Min(_depth - 1, cell.Depth + Reach);
        if ((old & 240) != (next & 240))
        {
            _skyVisibility = null;
            Solve(new(left, 0, near, right, _height - 1, far), sunlight: true);
        }
        Solve(new(left, Math.Max(0, cell.Y - Reach), near, right, Math.Min(_height - 1, cell.Y + Reach), far), sunlight: false);
    }

    private void Solve(Box box, bool sunlight, CancellationToken token = default)
    {
        var light = sunlight ? _sky : _block;
        foreach (var level in _levels) level.Clear();
        for (var z = box.Near; z <= box.Far; z++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = box.Left; x <= box.Right; x++)
            {
                var direct = MaximumLevel;
                for (var y = box.Top; y <= box.Bottom; y++)
                {
                    var index = (z * _height + y) * _width + x;
                    var material = _materials[index];
                    var opaque = Opaque(material);
                    var loss = Math.Max(1, Filter(material));
                    if (sunlight && (opaque || direct != MaximumLevel || Filter(material) != 0))
                        direct = opaque ? 0 : Math.Max(0, direct - loss);
                    var level = sunlight ? direct : Emission(material);
                    if (!opaque)
                    {
                        // Fixed outside values are valid even during a light-removal edit.
                        if (x == box.Left && x > 0) level = Math.Max(level, light[index - 1] - loss);
                        if (x == box.Right && x + 1 < _width) level = Math.Max(level, light[index + 1] - loss);
                        if (y == box.Top && y > 0) level = Math.Max(level, light[index - _width] - loss);
                        if (y == box.Bottom && y + 1 < _height) level = Math.Max(level, light[index + _width] - loss);
                        if (z == box.Near && z > 0) level = Math.Max(level, light[index - _slice] - loss);
                        if (z == box.Far && z + 1 < _depth) level = Math.Max(level, light[index + _slice] - loss);
                    }
                    light[index] = (byte)level;
                    if (level > 1) _levels[level].Add(index);
                }
            }
        }

        for (var level = MaximumLevel; level > 1; level--)
        {
            token.ThrowIfCancellationRequested();
            foreach (var index in _levels[level])
            {
                if (light[index] != level) continue;
                var x = index % _width;
                var y = index / _width % _height;
                var z = index / _slice;
                if (x > box.Left) Spread(index - 1, level);
                if (x < box.Right) Spread(index + 1, level);
                if (y > box.Top) Spread(index - _width, level);
                if (y < box.Bottom) Spread(index + _width, level);
                if (z > box.Near) Spread(index - _slice, level);
                if (z < box.Far) Spread(index + _slice, level);
            }
            _levels[level].Clear();
            if (_levels[level].Capacity > 262_144) _levels[level].Capacity = 0;
        }

        void Spread(int index, int from)
        {
            var candidate = from - Math.Max(1, Filter(_materials[index]));
            if (light[index] >= candidate || Opaque(_materials[index])) return;
            light[index] = (byte)candidate;
            if (candidate > 1) _levels[candidate].Add(index);
        }
    }

    internal Face Shade(SceneBlockGrid.Cell cell, bool? crossSection = null)
    {
        uint shadows = 0, warmth = 0;
        var opaque = Opaque(cell);
        var foliage = IsFoliage(cell);
        var buried = opaque && cell.Depth > 0 && CoveredInFront(cell);
        var cutFace = opaque && (buried || (crossSection ?? cell.Depth == 0));
        var detailed = _quality == SceneBlockLightQuality.HighDetailed;
        var plane = opaque && (cell.Depth > 0 || !cutFace) ? cell.Depth - 1 : cell.Depth;
        var p = new SceneBlockGrid.Cell(cell.X, cell.Y, plane);
        var cutHorizon = CutHorizon(cell.X, plane);
        var ownEmission = Emission(_materials[Index(cell)]);
        var centerSky = FaceSky(p);
        // An artificial cut exposes solid material, not a surface facing the lit cave air.
        var centerBlock = cutFace ? ownEmission : Math.Max(Block(p), ownEmission);
        if (cutFace)
        {
            var above = p with { Y = p.Y - 1 };
            var left = p with { X = p.X - 1 };
            var right = p with { X = p.X + 1 };
            centerSky = Math.Max(CutSky(above, cutHorizon), Math.Max(CutSky(left, cutHorizon), CutSky(right, cutHorizon)));
        }

        for (var corner = 0; corner < 4; corner++)
        {
            var dx = (corner & 1) == 0 ? -1 : 1;
            var dy = corner < 2 ? -1 : 1;
            var side = p with { X = p.X + dx };
            var vertical = p with { Y = p.Y + dy };
            var diagonal = new SceneBlockGrid.Cell(side.X, vertical.Y, plane);
            var coveredSide = Opaque(side);
            var coveredVertical = Opaque(vertical);
            var coveredDiagonal = Opaque(diagonal);
            var sky = (float)centerSky;
            var block = (float)centerBlock;
            var weight = 1;
            Sample(side, coveredSide);
            Sample(vertical, coveredVertical);
            if (!coveredSide || !coveredVertical) Sample(diagonal, coveredDiagonal);
            sky /= weight;
            block = Math.Max(ownEmission, block / weight);
            if (cutFace && (_quality == SceneBlockLightQuality.High || detailed))
                sky = SampleCutVertex(cell.X + (corner & 1), cell.Y + (corner >> 1), plane);
            var level = Math.Max(sky, block);
            var light = LightFor(level, cutFace);
            var ao = !opaque || cutFace ? 0 : coveredSide && coveredVertical ? .25f
                : (coveredSide ? .09f : 0) + (coveredVertical ? .09f : 0) + (coveredDiagonal ? .06f : 0);
            if (detailed && opaque && !cutFace)
                ao = DetailedOcclusion(p, dx, dy, coveredSide, coveredVertical, coveredDiagonal);
            if (!cutFace && (opaque || foliage) && _foliage is not null)
                ao += (1 - ao) * FoliageOcclusion(cell, dx, dy, foliage);
            var dark = (int)MathF.Round(255 * (1 - light * (1 - ao)));
            var warm = (int)MathF.Round(52 * block / MaximumLevel * Math.Max(0, 1 - sky / MaximumLevel));
            shadows |= (uint)dark << (corner * 8);
            warmth |= (uint)warm << (corner * 8);

            void Sample(SceneBlockGrid.Cell sample, bool covered)
            {
                if (covered || (uint)sample.X >= _width || sample.Y >= _height) return;
                sky += cutFace ? CutSky(sample, cutHorizon) : FaceSky(sample);
                if (!cutFace) block += Block(sample);
                weight++;
            }
        }
        return new(shadows, warmth);
    }

    private float FaceSky(SceneBlockGrid.Cell cell)
    {
        if (cell.Depth < 0) return MaximumLevel;
        var sky = Sky(cell);
        if (sky == 0 || !Contains(cell)) return sky;
        _skyVisibility ??= BuildSkyVisibility();
        return sky * _skyVisibility[Index(cell)] / 255f;
    }

    private byte[] BuildSkyVisibility()
    {
        var visibility = new byte[_materials.Length];
        var footprint = _width * _depth;
        var density = new float[footprint];
        var enclosure = new float[footprint];
        var indirectCells = new List<int>?[MaximumLevel];
        for (var row = 0; row < _height; row++)
        {
            Array.Clear(density);
            for (var depth = 0; depth < _depth; depth++)
            {
                var column = 0;
                while (column < _width)
                {
                    if (Opaque(new SceneBlockGrid.Cell(column, row, depth))) { column++; continue; }
                    var start = column;
                    while (column < _width && !Opaque(new SceneBlockGrid.Cell(column, row, depth))) column++;
                    if (start == 0 || column == _width) continue;
                    var inverseWidth = 1f / (column - start);
                    for (var sample = start; sample < column; sample++)
                        density[depth * _width + sample] = inverseWidth;
                }
            }
            for (var column = 0; column < _width; column++)
            {
                var depth = 0;
                while (depth < _depth)
                {
                    if (Opaque(new SceneBlockGrid.Cell(column, row, depth))) { depth++; continue; }
                    var start = depth;
                    while (depth < _depth && !Opaque(new SceneBlockGrid.Cell(column, row, depth))) depth++;
                    if (start == 0 || depth == _depth) continue;
                    var inverseWidth = 1f / (depth - start);
                    for (var sample = start; sample < depth; sample++)
                    {
                        var offset = sample * _width + column;
                        density[offset] = Math.Max(density[offset], inverseWidth);
                    }
                }
            }
            for (var depth = 0; depth < _depth; depth++)
                for (var column = 0; column < _width; column++)
                {
                    var cell = new SceneBlockGrid.Cell(column, row, depth);
                    var offset = depth * _width + column;
                    enclosure[offset] = Opaque(cell) ? 0 : enclosure[offset] + density[offset];
                    var ratio = 2f * enclosure[offset];
                    var index = Index(cell);
                    visibility[index] = (byte)MathF.Round(255f / MathF.Sqrt(1f + ratio * ratio));
                    var sky = _sky[index];
                    if (sky > 0 && sky < MaximumLevel)
                        (indirectCells[sky] ??= []).Add(index);
                }
        }

        // 间接天光沿亮度递减的进光路径继承遮蔽，避免洞道转弯时因换列突然变亮。
        for (var level = MaximumLevel - 1; level > 0; level--)
        {
            if (indirectCells[level] is not { } cells) continue;
            foreach (var index in cells)
            {
                var x = index % _width;
                var y = index / _width % _height;
                var z = index / _slice;
                var sourceLevel = level + Math.Max(1, Filter(_materials[index]));
                byte sourceVisibility = y == 0 && sourceLevel == MaximumLevel ? byte.MaxValue : (byte)0;
                if (x > 0) SampleSource(index - 1);
                if (x + 1 < _width) SampleSource(index + 1);
                if (y > 0) SampleSource(index - _width);
                if (y + 1 < _height) SampleSource(index + _width);
                if (z > 0) SampleSource(index - _slice);
                if (z + 1 < _depth) SampleSource(index + _slice);
                visibility[index] = Math.Min(visibility[index], sourceVisibility);

                void SampleSource(int source)
                {
                    if (_sky[source] == sourceLevel)
                        sourceVisibility = Math.Max(sourceVisibility, visibility[source]);
                }
            }
        }
        return visibility;
    }

    private int CutHorizon(int column, int plane) => plane == 0 && _horizon is not null
        && (uint)column < _width && _horizon[column] >= 0 ? _horizon[column] : _height;

    private int CutSky(SceneBlockGrid.Cell cell, int horizon) => cell.Y < horizon ? Sky(cell) : 0;

    // True only when the cell directly in front of this one is solid. Any air gap between
    // this cell and the glass face means it is not treated as a covered glass face.
    private bool CoveredInFront(SceneBlockGrid.Cell cell)
        => Opaque(cell with { Depth = cell.Depth - 1 });

    private float LightFor(float level, bool cutFace)
    {
        var floor = _quality switch
        {
            SceneBlockLightQuality.Medium => cutFace ? .32f : .24f,
            SceneBlockLightQuality.High => cutFace ? .55f : .29f,
            SceneBlockLightQuality.HighDetailed => cutFace ? .55f : .34f,
            _ => .14f
        };
        var response = level / (60f - 3f * level);
        if (_quality is SceneBlockLightQuality.High or SceneBlockLightQuality.HighDetailed)
            response = .55f * response + .45f * level / MaximumLevel;
        if (_nightVision) floor = Math.Max(floor, cutFace ? .55f : .42f);
        return !_nightVision && _quality == SceneBlockLightQuality.Low
            ? .14f + .86f * level / (60f - 3f * level)
            : floor + (1f - floor) * response;
    }

    private float DetailedOcclusion(SceneBlockGrid.Cell front, int dx, int dy, bool side, bool vertical, bool diagonal)
    {
        // Strong contact shadows at the shared edges, with a softer contribution
        // from nearby ledges closer to the camera. Multiple hits on the same
        // sight line count once, so a thick wall cannot accumulate black bands.
        var contact = side && vertical ? .34f
            : (side ? .15f : 0) + (vertical ? .17f : 0) + (diagonal ? .10f : 0);
        var blockedRays = 0;
        for (var ray = 0; ray < 3; ray++)
        {
            var ox = ray == 1 ? 0 : dx;
            var oy = ray == 0 ? 0 : dy;
            var sample = new SceneBlockGrid.Cell(front.X + ox * DetailedOcclusionReach,
                front.Y + oy * DetailedOcclusionReach, front.Depth - 1);
            if (Opaque(sample) || Opaque(sample with { Depth = front.Depth - 2 }))
                blockedRays++;
        }
        return contact + (1f - contact) * blockedRays * .06f;
    }

    private bool IsFoliage(SceneBlockGrid.Cell cell) => _foliage is not null && Contains(cell) && _foliage[Index(cell)];

    // Leaves retain their binary texture alpha and transmissive block light. For display shading,
    // sample partial occlusion at each face corner so overlapping canopy surfaces read as volumes.
    private float FoliageOcclusion(SceneBlockGrid.Cell cell, int dx, int dy, bool foliage)
    {
        const float leafCoverage = .65f;
        var shade = .16f * FrontCoverage(0, 0)
            + .16f * FrontCoverage(dx, 0) + .16f * FrontCoverage(0, dy)
            + .10f * FrontCoverage(dx, dy);
        if (foliage)
        {
            // The nearby canopy contributes ambient shade even when no leaf projects directly
            // over the face. Vertical samples also distinguish exposed tops from undersides.
            shade += .08f * LocalCoverage(dx, 0) + .08f * LocalCoverage(0, dy)
                + .04f * LocalCoverage(dx, dy);
            shade += .08f * LocalCoverage(0, -1) + .05f * LocalCoverage(0, -FoliageOcclusionReach);
        }
        return Math.Min(.55f, shade);

        float FrontCoverage(int x, int y)
        {
            var near = new SceneBlockGrid.Cell(cell.X + x, cell.Y + y, cell.Depth - 1);
            var coverage = Coverage(near);
            var farther = near with { Depth = near.Depth - 1 };
            return Math.Max(coverage, .7f * Coverage(farther));
        }

        float LocalCoverage(int x, int y) => Coverage(new(cell.X + x, cell.Y + y, cell.Depth));
        float Coverage(SceneBlockGrid.Cell sample) => IsFoliage(sample) ? leafCoverage : foliage && Opaque(sample) ? 1f : 0f;
    }

    // Adjacent cut tiles share the same sky sample at each vertex. This is display
    // fill for exposed cross-sections, never a light source in the playable volume.
    private float SampleCutVertex(int vertexX, int vertexY, int plane)
    {
        var horizon = Math.Min(CutHorizon(vertexX - 1, plane), CutHorizon(vertexX, plane));
        var sum = 0;
        var weight = 0;
        for (var dy = -HighFaceSampleReach; dy < HighFaceSampleReach; dy++)
            for (var dx = -HighFaceSampleReach; dx < HighFaceSampleReach; dx++)
            {
                var x = vertexX + dx;
                var y = vertexY + dy;
                if ((uint)x >= _width || y >= _height) continue;
                var w = (dx is -1 or 0 ? 2 : 1) * (dy is -1 or 0 ? 2 : 1);
                sum += w * CutSky(new(x, y, plane), horizon);
                weight += w;
            }
        return (float)sum / weight;
    }
}
