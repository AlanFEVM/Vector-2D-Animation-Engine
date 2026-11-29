namespace VectorAnimationEngine;

internal static partial class BrushStrokeBuilder
{
    private static PathBezierNode[] CoalesceShortOutlineSegments(PathBezierNode[] contour, float tolerance)
    {
        const int maximumBridgeSegments = 4;
        var count = contour.Length;
        if (count < 4 || tolerance < 1) return contour;

        var shortLength = tolerance * 4;
        var first = 0;
        var longestAdjacentPair = 0f;
        var hasShortSegment = false;
        var incomingLength = Distance(contour[^1].Anchor, contour[0].Anchor);
        for (var index = 0; index < count; index++)
        {
            var outgoingLength = Distance(contour[index].Anchor, contour[(index + 1) % count].Anchor);
            var shortSide = Math.Min(incomingLength, outgoingLength);
            hasShortSegment |= shortSide <= shortLength;
            // Put the cyclic seam away from clustered anchors.
            if (shortSide > longestAdjacentPair)
            {
                first = index;
                longestAdjacentPair = shortSide;
            }
            incomingLength = outgoingLength;
        }
        if (!hasShortSegment) return contour;

        var result = new List<PathBezierNode>(count) { contour[first] };
        var source = new PathBezierNode[maximumBridgeSegments + 1];
        for (var index = 0; index < count;)
        {
            var remaining = count - index;
            var next = At(index + 1);
            var step = 1;
            var longest = Math.Min(maximumBridgeSegments, remaining);
            for (var span = longest; span >= 2; span--)
            {
                if (result.Count + remaining - span < 3) continue;
                source[0] = result[^1];
                for (var offset = 1; offset <= span; offset++) source[offset] = At(index + offset);
                if (!TryBridgeOutlineRun(new ArraySegment<PathBezierNode>(source, 0, span + 1),
                    shortLength, tolerance, out var bridge)) continue;
                result[^1] = source[0] with { OutgoingControl = bridge.Control1 };
                next = source[span] with { IncomingControl = bridge.Control2 };
                step = span;
                break;
            }
            result.Add(next);
            index += step;
        }

        if (result.Count == count + 1) return contour;
        result[0] = result[0] with { IncomingControl = result[^1].IncomingControl };
        result.RemoveAt(result.Count - 1);
        return result.ToArray();

        PathBezierNode At(int offset) => contour[(first + offset) % count];
    }

    private static bool TryBridgeOutlineRun(ArraySegment<PathBezierNode> source, float shortLength, float tolerance,
        out CubicBoundarySegment bridge)
    {
        bridge = default;
        var span = source.Count - 1;
        var start = source[0];
        var end = source[span];
        // Bound the cluster independently of the two neighbouring curves.
        // A long shallow arc may border the cluster on either side.
        if (Distance(source[1].Anchor, source[span - 1].Anchor) > shortLength) return false;
        var hasShortSegment = false;
        for (var index = 1; index <= span; index++)
        {
            hasShortSegment |= Distance(source[index - 1].Anchor, source[index].Anchor) <= shortLength;
            if (index < span && SegmentDistance(source[index].Anchor, start.Anchor, end.Anchor) > shortLength)
                return false;
        }
        if (!hasShortSegment) return false;

        var chordX = (double)end.Anchor.X - start.Anchor.X;
        var chordY = (double)end.Anchor.Y - start.Anchor.Y;
        var length = Math.Sqrt(chordX * chordX + chordY * chordY);
        if (length < 3) return false;
        var right = TangentPoint(start.Anchor, start.OutgoingControl, source[1].IncomingControl, source[1].Anchor);
        var left = TangentPoint(end.Anchor, end.IncomingControl, source[span - 1].OutgoingControl, source[span - 1].Anchor);
        if (!TryHandle(start.Anchor, right, 1, out var control1)
            || !TryHandle(end.Anchor, left, -1, out var control2)) return false;

        // A monotone control polygon with turns of one sign cannot introduce
        // an inflection or reverse along the chord. Check the stored handles.
        if (Projection(start.Anchor, control1) <= 0
            || Projection(control1, control2) <= 0
            || Projection(control2, end.Anchor) <= 0
            || Cross(start.Anchor, control1, control2) * Cross(control1, control2, end.Anchor) < 0) return false;

        PathBezierNode[] candidate =
        [
            start with { OutgoingControl = control1 },
            end with { IncomingControl = control2 }
        ];
        var flatness = tolerance * 0.125f;
        if (!TrySample(source, false, flatness, out var originalPoints)
            || !TrySample(candidate, false, flatness, out var bridgePoints)
            || !PolylineNear(originalPoints, bridgePoints, tolerance * 0.75f)
            || !PolylineNear(bridgePoints, originalPoints, tolerance * 0.75f)) return false;

        bridge = Segment(candidate[0], candidate[1]);
        return true;

        double Projection(PointF from, PointF to) =>
            (((double)to.X - from.X) * chordX + ((double)to.Y - from.Y) * chordY) / length;

        bool TryHandle(PointF anchor, PointF tangent, int direction, out PointF handle)
        {
            handle = anchor;
            var projection = direction * Projection(anchor, tangent);
            var tangentLength = Distance(anchor, tangent);
            if (projection <= 0.0001 || projection < tangentLength * 0.85f) return false;
            handle = VectorUnits.Quantize(Lerp(anchor, tangent, (float)(length / (3 * projection))));
            var alignment = ((double)tangent.X - anchor.X) * (handle.X - anchor.X)
                + ((double)tangent.Y - anchor.Y) * (handle.Y - anchor.Y);
            return alignment > 0 && alignment >= tangentLength * Distance(anchor, handle) * 0.985f;
        }
    }

    private static PathBezierNode[] RoundSweepJoins(PathBezierNode[] contour, float trimLimit)
    {
        if (contour.Length < 3) return contour;
        var count = contour.Length;
        (float Incoming, float Outgoing)[]? trims = null;
        for (var index = 0; index < count; index++)
        {
            var previous = contour[(index + count - 1) % count];
            var corner = contour[index];
            var next = contour[(index + 1) % count];
            var incoming = TangentPoint(corner.Anchor, corner.IncomingControl, previous.OutgoingControl, previous.Anchor);
            var outgoing = TangentPoint(corner.Anchor, corner.OutgoingControl, next.IncomingControl, next.Anchor);
            if (DirectionCosine(incoming, corner.Anchor, outgoing) >= 0.9659f) continue;

            var limit = Math.Min(trimLimit, Math.Min(Distance(previous.Anchor, corner.Anchor),
                Distance(corner.Anchor, next.Anchor)) * 0.35f);
            if (limit < 2) continue;
            // Search from the corner along both original curves. Keep at least
            // one third of every segment, even if both its ends are rounded.
            var before = TrimParameter(new CubicBoundarySegment(corner.Anchor, corner.IncomingControl,
                previous.OutgoingControl, previous.Anchor), limit);
            var after = TrimParameter(Segment(corner, next), limit);
            if (before <= 0 || after <= 0) continue;
            var entrance = Slice(Segment(previous, corner), 0, 1 - before);
            var exit = Slice(Segment(corner, next), after, 1);
            if (Distance(entrance.End, exit.Start) < 2
                || Distance(entrance.End, corner.Anchor) < 1.5f || Distance(exit.Start, corner.Anchor) < 1.5f) continue;
            trims ??= new (float, float)[count];
            trims[index] = (before, after);
        }
        if (trims is null) return contour;

        var result = new List<PathBezierNode>(count);
        var entranceSegment = RetainedSegment(count - 1);
        for (var index = 0; index < count; index++)
        {
            var exitSegment = RetainedSegment(index);
            if (trims[index].Incoming > 0)
            {
                // Keep the true endpoint tangents of the two trimmed curves.
                // The original curves are preserved on both sides of this join.
                var start = entranceSegment.End;
                var end = exitSegment.Start;
                var corner = contour[index].Anchor;
                var arm = Math.Min(Distance(start, end) * 0.4f, Math.Min(Distance(start, corner), Distance(end, corner)) * 0.6f);
                var control1 = AlongTangent(start, entranceSegment.Control2, -arm);
                var control2 = AlongTangent(end, exitSegment.Control1, -arm);
                result.Add(QuantizedNode(start, entranceSegment.Control2, control1));
                result.Add(QuantizedNode(end, control2, exitSegment.Control1));
            }
            else
            {
                result.Add(QuantizedNode(contour[index].Anchor, entranceSegment.Control2, exitSegment.Control1));
            }
            entranceSegment = exitSegment;
        }
        return result.ToArray();

        CubicBoundarySegment RetainedSegment(int index)
        {
            var next = (index + 1) % count;
            var segment = Segment(contour[index], contour[next]);
            return trims[index].Outgoing == 0 && trims[next].Incoming == 0
                ? segment : Slice(segment, trims[index].Outgoing, 1 - trims[next].Incoming);
        }
    }

    private static PointF TangentPoint(PointF anchor, PointF near, PointF far, PointF neighbor)
    {
        if (near != anchor) return near;
        return far != anchor ? far : neighbor;
    }

    private static float TrimParameter(CubicBoundarySegment curve, float limit)
    {
        var low = 0f;
        var high = 1f / 3;
        for (var iteration = 0; iteration < 15; iteration++)
        {
            var t = (low + high) * 0.5f;
            var part = Slice(curve, 0, t);
            var bound = Distance(part.Start, part.Control1)
                + Distance(part.Control1, part.Control2) + Distance(part.Control2, part.End);
            if (bound <= limit) low = t;
            else high = t;
        }
        return low;
    }

    private static CubicBoundarySegment Segment(PathBezierNode start, PathBezierNode end) =>
        new(start.Anchor, start.OutgoingControl, end.IncomingControl, end.Anchor);

    private static CubicBoundarySegment Slice(CubicBoundarySegment segment, float start, float end) =>
        VectorScene.CubicSubcurve(segment.Start, segment.Control1, segment.Control2, segment.End, start, end);

    private static PointF AlongTangent(PointF from, PointF handle, float length)
    {
        var distance = Distance(from, handle);
        return distance <= 0.0001f ? from : Lerp(from, handle, length / distance);
    }

    private static PathBezierNode QuantizedNode(PointF anchor, PointF incoming, PointF outgoing) =>
        new(VectorUnits.Quantize(anchor), VectorUnits.Quantize(incoming), VectorUnits.Quantize(outgoing));
}
