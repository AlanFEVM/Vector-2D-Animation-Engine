using System.Numerics;
using Cell = VectorAnimationEngine.SceneBlockGrid.Cell;

namespace VectorAnimationEngine;

// The studio displays an isolated chunk. Leave one cell of air around it for
// exterior light and for the four samples shared by adjacent face corners.
internal sealed class MinecraftBlockLighting
{
    private readonly SceneBlockLightVolume _volume;
    private readonly Cell _offset;

    internal MinecraftBlockLighting(SceneBlockGrid grid, MinecraftChunkSpace space, IReadOnlySet<Cell> solid)
    {
        var width = (int)space.Size.X;
        var height = (int)space.Size.Y;
        var depth = (int)space.Size.Z;
        _offset = new(1 - space.Origin.X, height - space.Origin.Y, depth - space.Origin.Depth);
        _volume = new(width + 2, height + 2, depth + 2);
        for (var y = 0; y < height; y++)
        for (var z = 0; z < depth; z++)
        for (var x = 0; x < width; x++)
        {
            var cell = space.At(new(x, y, z));
            if (grid.IsDepthHidden(cell)) continue;
            var index = grid.Get(cell);
            var material = index < 0 ? null : grid.Palette[index];
            _volume.Set(Local(cell), solid.Contains(cell), material?.LightFilter ?? 0,
                material?.LightEmission ?? 0, grid.GetLight(cell));
        }
        _volume.Build();
    }

    private Cell Local(Cell cell) => new(cell.X + _offset.X, cell.Y + _offset.Y, cell.Depth + _offset.Depth);

    internal bool IsSolid(Cell cell) => _volume.Opaque(Local(cell));

    // The texture and render target are sRGB. Vertex multipliers are applied in linear space.
    internal static float DirectionalShade(Vector3 normal)
    {
        var squared = normal * normal;
        var shade = .6f * squared.X + .8f * squared.Z + (normal.Y > 0 ? 1 : .5f) * squared.Y;
        return MathF.Pow(shade, 2.2f);
    }

    internal Vector3 Light(Cell cell, Vector3 normal, int emission, Vector3? corner = null)
    {
        // A solid cube is lit from the air on its face. Plants, glass and
        // partial models admit light into their own cell instead.
        var center = cell;
        if (IsSolid(cell))
        {
            var axis = Vector3.Abs(normal);
            if (axis.Y >= axis.X && axis.Y >= axis.Z) center = cell with { Y = cell.Y - Math.Sign(normal.Y) };
            else if (axis.X >= axis.Z) center = cell with { X = cell.X + Math.Sign(normal.X) };
            else center = cell with { Depth = cell.Depth - Math.Sign(normal.Z) };
        }
        var local = Local(center);
        var sky = _volume.Sky(local);
        var block = _volume.Block(local);
        var samples = 1;
        var occlusion = 0;
        if (corner is { } vertex && center != cell)
        {
            var dx = vertex.X < .5f ? -1 : 1;
            var dy = vertex.Y < .5f ? 1 : -1;
            var dz = vertex.Z < .5f ? 1 : -1;
            var diagonal = new Cell(center.X == cell.X ? center.X + dx : center.X,
                center.Y == cell.Y ? center.Y + dy : center.Y,
                center.Depth == cell.Depth ? center.Depth + dz : center.Depth);
            if (center.X == cell.X) Sample(center with { X = diagonal.X });
            if (center.Y == cell.Y) Sample(center with { Y = diagonal.Y });
            if (center.Depth == cell.Depth) Sample(center with { Depth = diagonal.Depth });
            // Two closed sides also block light from the diagonal.
            if (occlusion == 2) occlusion = 3;
            else Sample(diagonal);
        }

        var daylight = Intensity((float)sky / samples);
        var lamp = Intensity(Math.Max(emission, (float)block / samples));
        var light = Vector3.Max(new Vector3(daylight), new Vector3(1, .78f, .55f) * lamp);
        var visibility = 1 - .18f * occlusion;
        return (new Vector3(.055f) + .945f * light) * (visibility * visibility);

        void Sample(Cell other)
        {
            var point = Local(other);
            if (_volume.Opaque(point))
            {
                occlusion++;
                return;
            }
            sky += _volume.Sky(point);
            block += _volume.Block(point);
            samples++;
        }
    }

    private static float Intensity(float level)
    {
        var fraction = level / SceneBlockLightVolume.MaximumLevel;
        return fraction / (4 - 3 * fraction);
    }
}
