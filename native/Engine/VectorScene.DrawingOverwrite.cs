namespace VectorAnimationEngine;

internal sealed partial class VectorScene
{
    internal DrawingElementHit HitPointEraser(PointF point, int frame, float tolerance, bool lines, bool fills)
    {
        if (!lines && !fills) return DrawingElementHit.None;
        var hit = lines
            ? HitTestElement(point, frame, tolerance, index => ObjectLayer[index] == ActiveLayer)
            : HitTestFillElement(point, frame, tolerance, ActiveLayer);
        if (!hit.IsValid) return DrawingElementHit.None;
        var index = hit.Key.ObjectIndex;
        if (ObjectLayer[index] != ActiveLayer || IsWholeObjectShape(ShapeKind[index])
            || IsCollisionTerrainLayer(ActiveLayer) || _objectDistortions.ContainsKey(index))
            return DrawingElementHit.None;
        return (hit.Key.Kind == DrawingElementKind.Fill ? fills : lines) ? hit : DrawingElementHit.None;
    }

    internal bool EraseDrawingPart(DrawingElementKey key, int frame)
    {
        return key.IsValid && (uint)key.ObjectIndex < ObjectCount && ObjectLayer[key.ObjectIndex] == ActiveLayer
            && EraseDrawingParts([key], frame);
    }

    // The point eraser is scoped to the active layer. Delete may be acting
    // on an explicit selection spanning several editable drawing layers.
    internal bool EraseDrawingParts(IReadOnlyList<DrawingElementKey> keys, int frame)
    {
        if (keys.Any(key => !key.IsValid || !IsObjectSelectable(key.ObjectIndex, frame)
            || IsWholeObjectShape(ShapeKind[key.ObjectIndex]) || IsCollisionTerrainLayer(ObjectLayer[key.ObjectIndex])
            || _objectDistortions.ContainsKey(key.ObjectIndex))) return false;
        var parts = MaterializeSelectedParts(keys, frame, strokeIntersectionsOnly: false, edit: PartEdit.Erase);
        return parts.Success && parts.Changed;
    }

    // Only retraced centerlines replace old ink. Intersections and crossings of
    // the painted widths alone are still ordinary, editable junctions.
    internal int OverwriteCoincidentStrokes(int incoming, int frame)
    {
        if (!IsObjectSelectable(incoming, frame) || !HasStroke(incoming)
            || IsCollisionTerrainLayer(ObjectLayer[incoming]) || _objectDistortions.ContainsKey(incoming))
            return incoming;
        var paths = IsTopologyStrokeShape(ShapeKind[incoming])
            ? new[] { StrokeSamples(incoming).Select(sample => sample.Point).ToArray() }
            : BuildBoundaryStrokeParts(incoming, []).Select(part => part.Points).ToArray();
        var coverage = new StrokeCoverage(paths);
        var covered = new List<DrawingElementKey>();
        foreach (var source in QueryObjects(GetObjectWorldBounds(incoming), frame, limit: ObjectCount))
        {
            if (source == incoming || ObjectLayer[source] != ObjectLayer[incoming]
                || ObjectKeyframeFrame[source] != ObjectKeyframeFrame[incoming]
                || !IsObjectSelectable(source, frame) || !HasStroke(source)
                || _objectDistortions.ContainsKey(source) || CompareObjectStack(source, incoming) >= 0
                || !coverage.Overlaps(GetObjectWorldBounds(source))) continue;

            var candidates = CollectTopologyCandidates(source, frame);
            if (IsTopologyStrokeShape(ShapeKind[source]))
            {
                var samples = StrokeSamples(source);
                var splits = CachedStrokeSplits(source, frame, candidates);
                for (var i = 0; i + 1 < splits.Count; i++)
                {
                    var from = splits[i].T;
                    var to = splits[i + 1].T;
                    var interval = StrokeSampleInterval(samples, from, to);
                    if (coverage.Contains(interval))
                        covered.Add(new DrawingElementKey(source, DrawingElementKind.Stroke, i));
                }
            }
            else if (IsFillShape(ShapeKind[source]))
            {
                foreach (var part in CachedBoundaryStrokeParts(source, frame, candidates))
                    if (coverage.Contains(part.Points))
                        covered.Add(new DrawingElementKey(source, DrawingElementKind.BoundaryStroke, part.PartIndex));
            }
        }

        if (covered.Count == 0) return incoming;
        var materialized = MaterializeSelectedParts(covered, frame, strokeIntersectionsOnly: false, edit: PartEdit.Erase);
        return materialized.Success ? materialized.OldToNewObjectIndex[incoming] : incoming;
    }

    private static PointF[] StrokeSampleInterval(CurveSample[] samples, float from, float to)
    {
        var points = new List<PointF>();
        for (var i = 1; i < samples.Length; i++)
        {
            var a = samples[i - 1];
            var b = samples[i];
            if (b.T <= from || a.T >= to || b.T <= a.T) continue;
            if (points.Count == 0) points.Add(Lerp(a.Point, b.Point, (from - a.T) / (b.T - a.T)));
            points.Add(b.T <= to ? b.Point : Lerp(a.Point, b.Point, (to - a.T) / (b.T - a.T)));
        }
        return points.ToArray();
    }

    // One local index per commit. Reject objects inside a large shape but away
    // from its outline before computing their intersections.
    private sealed class StrokeCoverage
    {
        private const float Epsilon = DrawingTopologyRules.UnitIntersectionTolerance;
        private readonly PointF[][] _segments;
        private readonly PolylineMatchIndex _index;
        private readonly List<int> _matches = [];
        private readonly List<(float From, float To)> _ranges = [];

        public StrokeCoverage(PointF[][] paths)
        {
            var segments = new List<PointF[]>();
            foreach (var path in paths)
                for (var i = 1; i < path.Length; i++)
                    if (path[i - 1] != path[i]) segments.Add([path[i - 1], path[i]]);
            _segments = segments.ToArray();
            _index = new PolylineMatchIndex(_segments, Epsilon);
        }

        public bool Overlaps(RectangleF bounds)
        {
            _index.FindOverlaps(bounds.Location, new PointF(bounds.Right, bounds.Bottom), _matches);
            return _matches.Count > 0;
        }

        public bool Contains(PointF[] interval)
        {
            if (interval.Length < 2 || PolylineLength(interval) < DrawingTopologyRules.MinStrokeSegmentUnits) return false;
            // Require uninterrupted coverage of each span. Merely touching
            // both endpoints of a chord does not cover the chord.
            var matched = false;
            for (var i = 1; i < interval.Length; i++)
            {
                var start = interval[i - 1];
                var end = interval[i];
                var length = Distance(start, end);
                if (length <= Epsilon) continue;
                var direction = new PointF((end.X - start.X) / length, (end.Y - start.Y) / length);
                _index.FindOverlaps(start, end, _matches);
                _ranges.Clear();
                foreach (var index in _matches)
                {
                    var segment = _segments[index];
                    var a = new PointF(segment[0].X - start.X, segment[0].Y - start.Y);
                    var b = new PointF(segment[1].X - start.X, segment[1].Y - start.Y);
                    if (Math.Abs(a.X * direction.Y - a.Y * direction.X) > Epsilon
                        || Math.Abs(b.X * direction.Y - b.Y * direction.X) > Epsilon) continue;
                    var first = Dot(a, direction);
                    var last = Dot(b, direction);
                    _ranges.Add((Math.Min(first, last), Math.Max(first, last)));
                }
                _ranges.Sort();
                var covered = 0f;
                foreach (var range in _ranges)
                {
                    if (range.From > covered + Epsilon) break;
                    covered = Math.Max(covered, range.To);
                    if (covered >= length - Epsilon) break;
                }
                if (covered < length - Epsilon) return false;
                matched = true;
            }
            return matched;
        }
    }
}
