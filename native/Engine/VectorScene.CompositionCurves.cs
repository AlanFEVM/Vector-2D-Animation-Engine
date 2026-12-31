namespace VectorAnimationEngine;

internal sealed partial class VectorScene
{
    // Attached only while rebuilding the editor's derived scene. A destination
    // index is a lookup hint, never an identity or a substitute for comparison.
    internal CompositionCurveCache? CompositionCurves { get; set; }

    // Quantization and adaptive sampling depend only on this object's world
    // coordinates. The ordered append still decides cache hits and ownership.
    internal sealed record PreparedCurve(PathBezierNode[][] LocalNodes, PointF[][] LocalSamples, RectangleF Bounds);

    // Both preparation routines allocated fresh arrays. Localize those arrays
    // on their worker before transferring ownership to the ordered append.
    // The source controls stay in world space for the exact cache comparison.
    private static PreparedCurve LocalizeCurve(PathBezierNode[][] nodes, PointF[][] samples, RectangleF bounds)
    {
        var center = CurveCenter(bounds);
        for (int i = 0; i < nodes.Length; i++)
        {
            foreach (ref var node in nodes[i].AsSpan())
                node = new(Local(node.Anchor), Local(node.IncomingControl), Local(node.OutgoingControl));
            foreach (ref var point in samples[i].AsSpan()) point = Local(point);
        }
        return new(nodes, samples, bounds);

        PointF Local(PointF point) => VectorUnits.Quantize(new PointF(point.X - center.X, point.Y - center.Y));
    }

    private static PointF CurveCenter(RectangleF bounds) => VectorUnits.Quantize(new PointF(
        bounds.Left + bounds.Width * 0.5f, bounds.Top + bounds.Height * 0.5f));

    internal static PreparedCurve? PrepareComposedPath(PathBezierNode[][] contours) =>
        TryPreparePathBezierContours(contours, out var nodes, out var samples, out var bounds)
            ? LocalizeCurve(nodes, samples, bounds) : null;

    internal static PreparedCurve? PrepareComposedStroke(PathBezierNode[] line) =>
        TryPrepareFreehandBezierNodes(line, out var nodes, out var samples, out var bounds)
            ? LocalizeCurve([nodes], [samples], bounds) : null;

    internal sealed class CompositionCurveCache
    {
        private const long Capacity = 16 * 1024 * 1024;
        private readonly Dictionary<int, Entry> _entries = [];
        private long _bytes;
        internal int Hits { get; private set; }

        private sealed record Entry(PathBezierNode[][] World, PathBezierNode[][] Local, PointF[][] Samples,
            PointF Center, SizeF Size, float Stroke, bool Open, long Bytes);

        // During parallel preparation this is a hint only. Earlier objects
        // can collapse, so TryAppend must check the actual index and geometry.
        internal bool HasCandidate(int index, PathBezierNode[][]? contours, PathBezierNode[]? line, float stroke) =>
            _entries.TryGetValue(index, out var item) && Matches(item, contours, line, stroke);

        private static bool Matches(Entry item, PathBezierNode[][]? contours, PathBezierNode[]? line, float stroke)
        {
            if (item.Open != (line != null) || item.Stroke != stroke || item.World.Length != (contours?.Length ?? 1))
                return false;
            for (var i = 0; i < item.World.Length; i++)
                if (!item.World[i].AsSpan().SequenceEqual(line ?? contours![i])) return false;
            return true;
        }

        internal bool TryAppend(VectorScene scene, int layer, PathBezierNode[][]? contours, PathBezierNode[]? line,
            float stroke, Color fill, Color outline, uint atoms, out int index)
        {
            index = -1;
            if (!_entries.TryGetValue(scene.ObjectCount, out var item) || !Matches(item, contours, line, stroke))
                return false;

            // Keep the normal append path for layer, exposure, paint, order and
            // atom accounting. Editing the result must never mutate this cache.
            index = scene.AppendObject(layer, item.Center, item.Size, 0,
                item.Open ? Math.Max(VectorUnits.MinimumStrokeUnits, stroke) : stroke,
                item.Open ? Color.FromArgb(0, outline) : fill, outline, item.Open ? Math.Max(3u, atoms) : atoms,
                item.Open ? VectorAnimationEngine.ShapeKind.Freeform : VectorAnimationEngine.ShapeKind.Path);
            if (item.Open)
            {
                // StorePreparedFreehandBezierNodes retains fractional stroke extents.
                scene.Width[index] = item.Size.Width;
                scene.Height[index] = item.Size.Height;
                scene._legacyFreehandBezierNodeCache.Remove(index);
                scene._freehandBezierLocalNodes[index] = item.Local[0].ToArray();
                scene._freehandLocalPoints[index] = item.Samples[0].ToArray();
            }
            else
            {
                scene._pathBezierLocalContours[index] = CloneBezierContours(item.Local);
                scene._pathLocalContours[index] = CloneContours(item.Samples);
            }
            Hits++;
            return true;
        }

        internal void Remember(VectorScene scene, int index, PathBezierNode[][]? contours, PathBezierNode[]? line, float stroke)
        {
            if (_entries.Remove(index, out var old)) _bytes -= old.Bytes;
            var open = line is not null;
            var local = open ? [scene._freehandBezierLocalNodes[index]] : scene._pathBezierLocalContours[index];
            var samples = open ? [scene._freehandLocalPoints[index]] : scene._pathLocalContours[index];
            long bytes = 256 + 128L * local.Length;
            for (var i = 0; i < local.Length; i++)
                bytes += 48L * local[i].Length + 8L * samples[i].Length;
            if (bytes > Capacity - _bytes) return;
            _entries[index] = new(open ? [line!.ToArray()] : CloneBezierContours(contours!),
                CloneBezierContours(local), CloneContours(samples), new(scene.X[index], scene.Y[index]),
                new(scene.Width[index], scene.Height[index]), stroke, open, bytes);
            _bytes += bytes;
        }
    }
}
