using System.Numerics;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed partial class VectorScene
{
    // Attached only while rebuilding the editor's derived scene. A destination
    // index is a lookup hint, never an identity or a substitute for comparison.
    internal CompositionCurveCache? CompositionCurves { get; set; }

    private RectangleF[]? _compositionBounds;
    private long _compositionBoundsRevision = -1;
    internal RectangleF[]? CompositionBounds => _compositionBoundsRevision == GeometryRevision
        && _compositionBounds?.Length == ObjectCount ? _compositionBounds : null;

    // Only the ordered append can associate a curve with the current slot.
    // Publish the boxes calculated for spatial indexing to the renderer after
    // the entire derived scene is complete, never to another editing revision.
    internal void BeginCompositionBounds(int count)
    {
        _compositionBoundsRevision = -1;
        CompositionCurves?.PendingBounds.Clear();
        _compositionBounds = CompositionCurves is not null && count is >= 64 and <= 65000
            ? new RectangleF[count] : null;
    }

    internal void FinishCompositionBounds()
    {
        if (_compositionBounds?.Length == ObjectCount && !HasObjectDistortions)
        {
            CompositionCurves!.PublishBounds(_compositionBounds);
            _compositionBoundsRevision = GeometryRevision;
        }
        else _compositionBounds = null;
    }

    // The builder has re-evaluated this root from its source curves. Keep the
    // global layer and stack indices, and rebuild the index and summaries with
    // the same bounds calculation as a complete composition.
    internal void ReplaceComposedRange(int first, VectorScene replacement, RectangleF[]? originalBounds)
    {
        _compositionBoundsRevision = -1;
        _compositionBounds = originalBounds is not null ? (RectangleF[])originalBounds.Clone()
            : ObjectCount is >= 64 and <= 65000 ? new RectangleF[ObjectCount] : null;
        for (int i = 0; i < replacement.ObjectCount; i++)
        {
            var index = first + i;
            var layer = ObjectLayer[index];
            var order = ObjectOrder[index];
            var subOrder = ObjectSubOrder[index];
            CopyObjectDataFrom(replacement, i, index);
            ObjectLayer[index] = layer;
            ObjectOrder[index] = order;
            ObjectSubOrder[index] = subOrder;
            if (_compositionBounds is not null) _compositionBounds[index] = default;
        }
        CompleteDeferredBuild();
        _compositionBoundsRevision = GeometryRevision;
    }

    // Quantization and adaptive sampling depend only on this object's world
    // coordinates. The ordered append still decides cache hits and ownership.
    internal sealed record PreparedCurve(PathBezierNode[][] LocalNodes, PointF[][] LocalSamples, RectangleF Bounds)
    {
        internal CompositionCurveCache.Source? Input { get; set; }
    }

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
            ? LocalizeCurve(nodes, samples, bounds) : PrepareUnroundedCompositionPath(contours);

    internal static PreparedCurve? PrepareComposedStroke(PathBezierNode[] line) =>
        TryPrepareFreehandBezierNodes(line, out var nodes, out var samples, out var bounds)
            ? LocalizeCurve([nodes], [samples], bounds) : null;

    internal sealed class CompositionCurveCache
    {
        private const long Capacity = 16 * 1024 * 1024;
        private readonly Dictionary<int, Entry> _entries = [];
        private long _bytes;
        internal int Hits { get; private set; }
        internal List<int> PendingBounds { get; } = [];

        internal void PublishBounds(RectangleF[] bounds)
        {
            // The parallel extent pass has now processed all cold curves.
            foreach (int index in PendingBounds) _entries[index].Bounds = bounds[index];
            PendingBounds.Clear();
        }

        // Parallel compositions compare the authored controls before projection.
        // Serial callers that supply world-space curves use a null pose instead.
        internal readonly record struct Pose(float X, float Y, float Angle, Matrix3x2 Transform);
        internal readonly record struct Source(Pose Pose, PathBezierNode[][] Controls);

        internal static Source? ReadSource(VectorScene scene, int index, Matrix3x2 transform)
        {
            var pose = new Pose(scene.X[index], scene.Y[index], scene.Angle[index], transform);
            if (scene.TryGetPathBezierLocalContours(index, out var contours)) return new(pose, contours);
            if (scene.ShapeKind[index] == VectorAnimationEngine.ShapeKind.Freeform
                && scene.TryGetStoredFreehandNodes(index, out var line)
                && scene.TryGetFreehandLocalPoints(index, out _)) return new(pose, [line]);
            return null;
        }

        private sealed record Entry(Pose? Pose, PathBezierNode[][] Controls, PathBezierNode[][] Local, PointF[][] Samples,
            PointF Center, SizeF Size, float Stroke, bool Open, long Bytes)
        {
            internal RectangleF Bounds;
        }

        internal sealed record Copy(PathBezierNode[][] Local, PointF[][] Samples, PointF Center,
            SizeF Size, float Stroke, bool Open, RectangleF Bounds);

        // The cache is read-only for the entire parallel pass. Capture independent
        // arrays for this work item while its controls are hot. Earlier objects
        // may collapse, so the serial append still assigns the actual index.
        internal Copy? PrepareLocalCopy(int index, VectorScene scene, int sourceIndex, Matrix3x2 transform, float stroke)
        {
            if (ReadSource(scene, sourceIndex, transform) is not { } source) return null;
            return scene.ShapeKind[sourceIndex] == VectorAnimationEngine.ShapeKind.Freeform
                ? PrepareCopy(index, null, source.Controls[0], stroke, source.Pose)
                : PrepareCopy(index, source.Controls, null, stroke, source.Pose);
        }

        private Copy? PrepareCopy(int index, PathBezierNode[][]? contours, PathBezierNode[]? line, float stroke, Pose? pose = null)
        {
            if (!_entries.TryGetValue(index, out var item) || item.Pose != pose || !Matches(item, contours, line, stroke))
                return null;
            return new(CloneBezierContours(item.Local), CloneContours(item.Samples), item.Center, item.Size,
                item.Stroke, item.Open, item.Bounds);
        }

        private static bool Matches(Entry item, PathBezierNode[][]? contours, PathBezierNode[]? line, float stroke)
        {
            if (item.Open != (line != null) || item.Stroke != stroke || item.Controls.Length != (contours?.Length ?? 1))
                return false;
            for (var i = 0; i < item.Controls.Length; i++)
                if (!MemoryMarshal.AsBytes(item.Controls[i].AsSpan()).SequenceEqual(
                    MemoryMarshal.AsBytes((line ?? contours![i]).AsSpan()))) return false;
            return true;
        }

        internal bool TryAppend(VectorScene scene, int layer, PathBezierNode[][]? contours, PathBezierNode[]? line,
            float stroke, Color fill, Color outline, uint atoms, out int index)
        {
            index = -1;
            if (PrepareCopy(scene.ObjectCount, contours, line, stroke) is not { } item) return false;
            index = AppendCopy(scene, layer, item, fill, outline, atoms);
            return true;
        }

        internal int AppendCopy(VectorScene scene, int layer, Copy item, Color fill, Color outline, uint atoms)
        {
            var stroke = item.Stroke;
            // Keep the normal append path for layer, exposure, paint, order and
            // atom accounting. Editing the result must never mutate this cache.
            var index = scene.AppendObject(layer, item.Center, item.Size, 0,
                item.Open ? Math.Max(VectorUnits.MinimumStrokeUnits, stroke) : stroke,
                item.Open ? Color.FromArgb(0, outline) : fill, outline, item.Open ? Math.Max(3u, atoms) : atoms,
                item.Open ? VectorAnimationEngine.ShapeKind.Freeform : VectorAnimationEngine.ShapeKind.Path);
            if (item.Open)
            {
                // StorePreparedFreehandBezierNodes retains fractional stroke extents.
                scene.Width[index] = item.Size.Width;
                scene.Height[index] = item.Size.Height;
                scene._legacyFreehandBezierNodeCache.Remove(index);
                scene._freehandBezierLocalNodes[index] = item.Local[0];
                scene._freehandLocalPoints[index] = item.Samples[0];
            }
            else
            {
                scene._pathBezierLocalContours[index] = item.Local;
                scene._pathLocalContours[index] = item.Samples;
            }
            if (scene._compositionBounds is { } boxes && index < boxes.Length) boxes[index] = item.Bounds;
            Hits++;
            return index;
        }

        internal void Remember(VectorScene scene, int index, PathBezierNode[][]? contours, PathBezierNode[]? line,
            float stroke, Source? input)
        {
            if (_entries.Remove(index, out var old)) _bytes -= old.Bytes;
            var open = line is not null;
            var local = open ? [scene._freehandBezierLocalNodes[index]] : scene._pathBezierLocalContours[index];
            var samples = open ? [scene._freehandLocalPoints[index]] : scene._pathLocalContours[index];
            var controls = input?.Controls ?? (open ? [line!] : contours!);
            long bytes = 304 + 128L * local.Length;
            foreach (var contour in controls) bytes += 24L * contour.Length;
            for (var i = 0; i < local.Length; i++)
                bytes += 24L * local[i].Length + 8L * samples[i].Length;
            if (bytes > Capacity - _bytes) return;
            _entries[index] = new(input?.Pose, CloneBezierContours(controls),
                CloneBezierContours(local), CloneContours(samples), new(scene.X[index], scene.Y[index]),
                new(scene.Width[index], scene.Height[index]), stroke, open, bytes);
            if (scene._compositionBounds is { } boxes && index < boxes.Length)
                PendingBounds.Add(index);
            _bytes += bytes;
        }
    }
}
