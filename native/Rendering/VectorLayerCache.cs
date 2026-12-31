using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Vector2D.RenderCore;

namespace VectorAnimationEngine;

// Owned by one GDI compositor. Never retain scene arrays or device resources.
// A layer number is only a lookup hint. Recomposition can put entirely
// different geometry in the same slot without changing the scene reference.
internal sealed class VectorLayerCache
{
    private readonly SurfaceCache<Bitmap, SymbolFilters> _entries = new(768, 24 * 1024 * 1024);
    private readonly List<int> _description = [];
    private Rectangle _area;
    internal int Hits { get; private set; }

    private SymbolFilters _filters;

    // Build the owner's ordered key or compare it directly against a saved block.
    // Readers never write a duplicate of the scene's points or cubic controls.
    internal ref struct Description
    {
        private readonly List<int>? _output;
        private readonly ReadOnlySpan<int> _saved;
        private int _position;

        internal Description(List<int> output) => _output = output;
        internal Description(ReadOnlySpan<int> saved) => _saved = saved;
        internal readonly bool Comparing => _output is null;
        internal readonly int Count => _output?.Count ?? _position;
        internal readonly bool Complete => !Comparing || _position == _saved.Length;

        internal void Add(int word)
        {
            if (_output is not null) _output.Add(word);
            else if (_position < _saved.Length && _saved[_position] == word) _position++;
            else _position = _saved.Length + 1; // Sticky mismatch, including a longer current key.
        }

        internal bool Append(ReadOnlySpan<int> values, int wordLimit)
        {
            if (values.Length > wordLimit - Count) return false;
            Add(values.Length);
            if (_output is not null) _output.AddRange(values);
            else
            {
                if (_position > _saved.Length - values.Length
                    || !values.SequenceEqual(_saved.Slice(_position, values.Length))) return false;
                _position += values.Length;
            }
            return true;
        }
    }

    internal static bool AppendPaint(List<int> key, VectorScene scene, int index, bool includeEndpoints = true)
    {
        var description = new Description(key);
        return AppendPaint(ref description, scene, index, includeEndpoints);
    }

    internal static bool AppendPaint(ref Description key, VectorScene scene, int index, bool includeEndpoints = true)
    {
        var kind = scene.GetGradientKind(index);
        key.Add((int)kind);
        if (kind == GradientKind.Solid) return true;
        if (kind is not (GradientKind.Radial or GradientKind.Linear) || scene.HasGradientPath(index)
            || !scene.TryGetGradientStopsForRendering(index, out var stops))
            return false;
        if (includeEndpoints)
        {
            var start = scene.GetGradientStart(index);
            var end = scene.GetGradientEnd(index);
            key.Add(BitConverter.SingleToInt32Bits(start.X));
            key.Add(BitConverter.SingleToInt32Bits(start.Y));
            key.Add(BitConverter.SingleToInt32Bits(end.X));
            key.Add(BitConverter.SingleToInt32Bits(end.Y));
        }
        key.Add(stops.Length);
        foreach (var stop in stops)
        {
            key.Add(BitConverter.SingleToInt32Bits(stop.Position));
            key.Add(stop.Argb);
        }
        return true;
    }

    internal static bool AppendClip(List<int> key, Region? clip)
    {
        if (clip is null) { key.Add(-1); return true; }
        // Dense mask paths can exceed 64 KiB. Bound the total description as
        // well as each individual region, including nested groups.
        if (clip.GetRegionData()?.Data is not { Length: > 0 and <= 1_048_576 } data
            || key.Count + data.Length / sizeof(int) + 4 > 1_048_576) return false;
        key.Add(data.Length);
        var words = data.Length / sizeof(int);
        key.AddRange(MemoryMarshal.Cast<byte, int>(data.AsSpan(0, words * sizeof(int))));
        for (var i = words * sizeof(int); i < data.Length; i++) key.Add(data[i]);
        return true;
    }

    // Compare ordered values, including the local controls, not a geometry
    // revision or a hash. A scene rebuild can replace arrays on every drag.
    internal static bool AppendObject(List<int> key, VectorScene scene, int index, int wordLimit = 32768,
        bool allowPolygons = false, bool includePose = true)
    {
        var description = new Description(key);
        return AppendObject(ref description, scene, index, wordLimit, allowPolygons, includePose);
    }

    internal static bool AppendObject(ref Description key, VectorScene scene, int index, int wordLimit,
        bool allowPolygons, bool includePose = true)
    {
        var style = scene.GetSvgStrokeStyle(index);
        key.Add((int)scene.ShapeKind[index]);
        key.Add(scene.Argb[index]);
        key.Add(scene.StrokeArgb[index]);
        key.Add(BitConverter.SingleToInt32Bits(scene.Stroke[index]));
        if (includePose)
        {
            key.Add(BitConverter.SingleToInt32Bits(scene.X[index]));
            key.Add(BitConverter.SingleToInt32Bits(scene.Y[index]));
            key.Add(BitConverter.SingleToInt32Bits(scene.Angle[index]));
        }
        key.Add(BitConverter.SingleToInt32Bits(scene.Width[index]));
        key.Add(BitConverter.SingleToInt32Bits(scene.Height[index]));
        key.Add(style.HasValue ? (int)style.Value.Cap : -1);
        if (style is { } stroke)
        {
            key.Add((int)stroke.Join);
            key.Add(BitConverter.SingleToInt32Bits(stroke.MiterLimit));
        }
        if (scene.ShapeKind[index] == ShapeKind.Path)
        {
            if (!scene.TryGetPathBezierLocalContours(index, out var contours))
            {
                // GDI also draws paths stored as polygon rings. Use a distinct
                // tag so identical float words cannot alias cubic controls.
                if (!allowPolygons || !scene.TryGetPathLocalContours(index, out var rings)) return false;
                key.Add(-rings.Length);
                foreach (var ring in rings)
                    if (!key.Append(MemoryMarshal.Cast<PointF, int>(ring.AsSpan()), wordLimit)) return false;
                return true;
            }
            key.Add(contours.Length);
            foreach (var contour in contours)
                if (!key.Append(MemoryMarshal.Cast<PathBezierNode, int>(contour.AsSpan()), wordLimit)) return false;
            return true;
        }
        if (scene.ShapeKind[index] != ShapeKind.Freeform || !scene.TryGetFreehandLocalPoints(index, out var points))
            return false;
        if (points.Length > 1 && style.HasValue)
        {
            PathBezierNode[] nodes;
            if (key.Comparing ? scene.TryGetStoredFreehandNodes(index, out nodes)
                : scene.TryGetFreehandBezierLocalNodes(index, out nodes))
            {
                key.Add(1);
                return key.Append(MemoryMarshal.Cast<PathBezierNode, int>(nodes.AsSpan()), wordLimit);
            }
            if (key.Comparing) return false;
        }
        key.Add(0);
        return key.Append(MemoryMarshal.Cast<PointF, int>(points.AsSpan()), wordLimit);
    }

    internal bool Describe(int layer, Rectangle area, SymbolFilters filters, Func<int, List<int>, bool> describe)
    {
        if ((long)area.Width * area.Height > 256 * 1024) return false;
        _area = area;
        _filters = filters;
        _description.Clear();
        return describe(layer, _description);
    }

    // Borrowed until the next store or clear. Always cache the isolated source,
    // so a backdrop-dependent mode can be evaluated against the current frame.
    internal Bitmap? Find(int layer)
    {
        var pixels = _entries.Find(layer, _area, _filters, CollectionsMarshal.AsSpan(_description));
        if (pixels is not null) Hits++;
        return pixels;
    }

    internal void Store(int layer, Bitmap source, Rectangle rect)
    {
        _entries.Store(layer, _area, _filters, CollectionsMarshal.AsSpan(_description),
            rect.Width * rect.Height * 4, () => source.Clone(rect, PixelFormat.Format32bppPArgb));
    }

    internal void Clear() => _entries.Clear();
}
