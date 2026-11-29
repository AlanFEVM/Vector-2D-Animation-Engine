using Clipper2Lib;

namespace VectorAnimationEngine;

internal static partial class BrushStrokeBuilder
{
    private const int BrushFilterNeighbors = 16;

    // A rounded knot also uses the filtered position of its next neighbour.
    internal static int TrajectoryLookAhead(int smoothing) => smoothing > 0 ? BrushFilterNeighbors + 1 : 1;

    internal sealed class TrajectoryPreview(BrushShape shape)
    {
        private readonly Paths64[] _sealed = shape.Layers.Select(_ => new Paths64()).ToArray();
        private readonly int[] _sealedCounts = new int[shape.Layers.Count];
        internal BrushShape Shape { get; } = shape;

        internal List<Paths64> BuildSweep(PressureBrushPoint[] profile, int stableCount, int layer, PointF[] tip)
        {
            // Retain polygon coverage before fitting editable curves. Replacing the
            // mutable tail avoids baking an obsolete bend into the next preview.
            var sealedCount = _sealedCounts[layer];
            if (stableCount > sealedCount)
            {
                _sealed[layer] = Combine(_sealed[layer], SweepRange(Math.Max(0, sealedCount - 1), stableCount));
                _sealedCounts[layer] = stableCount;
            }
            var tail = SweepRange(Math.Max(0, stableCount - 1), profile.Length);
            var coverage = Combine(_sealed[layer], tail);
            return coverage.Count > 0 ? [coverage] : [];

            Paths64 SweepRange(int first, int end)
            {
                var samples = new ArraySegment<PressureBrushPoint>(profile, first, end - first);
                return new Paths64(BrushStrokeBuilder.BuildSweep(samples, samples, tip, Shape.IsRadiallySymmetric, true)
                    .SelectMany(paths => paths));
            }

            static Paths64 Combine(Paths64 first, Paths64 second)
            {
                if (first.Count == 0) return second;
                if (second.Count == 0) return first;
                return Union(new Paths64(first.Concat(second)), FillRule.NonZero);
            }
        }
    }

    internal static PointF[] FitTrajectorySpan(IReadOnlyList<PointF> samples, int first, int smoothing, float worldPerPixel)
    {
        smoothing = Math.Clamp(smoothing, 0, FreehandStrokeProcessor.MaximumBrushSmoothing);
        worldPerPixel = NormalizeWorldPerPixel(worldPerPixel);
        var end = Math.Min(first + TrajectoryFitSpan, samples.Count);
        if (smoothing == 0)
        {
            var raw = new PointF[Math.Min(end + 1, samples.Count) - first];
            for (var index = 0; index < raw.Length; index++) raw[index] = samples[first + index];
            var error = 1f + worldPerPixel * 0.01f;
            var nodes = FitOpen(raw, error);
            return TrySample(nodes, false, Math.Max(0.25f, error * 0.125f), out var adaptive) ? adaptive : raw;
        }

        var amount = smoothing / 100f;
        var filterRadius = worldPerPixel * 16 * amount;
        var driftLimit = worldPerPixel * (0.5f + 3.5f * amount) * amount;
        var trimLimit = worldPerPixel * 8 * amount;
        var flatness = Math.Max(0.25f, worldPerPixel * 0.06f);
        var filterStart = Math.Max(0, first - 1);
        var filterEnd = Math.Min(end + 1, samples.Count);
        var edgeStart = Math.Max(0, filterStart - BrushFilterNeighbors);
        var edgeEnd = Math.Min(samples.Count - 1, filterEnd - 1 + BrushFilterNeighbors);
        Span<float> edgeLengths = stackalloc float[edgeEnd - edgeStart];
        for (var index = edgeStart; index < edgeEnd; index++)
            edgeLengths[index - edgeStart] = Distance(samples[index], samples[index + 1]);

        Span<PointF> filtered = stackalloc PointF[filterEnd - filterStart];
        for (var index = filterStart; index < filterEnd; index++)
            filtered[index - filterStart] = FilterBrushKnot(samples, index, edgeLengths, edgeStart, filterRadius, driftLimit);

        var rounded = new List<PointF>(end - first);
        for (var index = first; index < end; index++)
        {
            var local = index - filterStart;
            if (index == 0 || index == samples.Count - 1)
                rounded.Add(filtered[local]);
            else
                AppendRoundedKnot(rounded, filtered[local - 1], filtered[local], filtered[local + 1], trimLimit, flatness);
        }
        return FreehandStrokeProcessor.Simplify(rounded, flatness).ToArray();
    }

    private static PointF FilterBrushKnot(IReadOnlyList<PointF> samples, int index,
        ReadOnlySpan<float> edgeLengths, int edgeStart, float limit, float driftLimit)
    {
        var left = samples[index];
        if (index == 0 || index == samples.Count - 1) return left;

        // Integrate equal lengths of the input polyline on both sides. Each edge
        // contributes by length, so clustered events do not pull the fit toward them.
        var radius = Math.Min(BrushFilterReach(samples, index, -1, edgeLengths, edgeStart, limit),
            BrushFilterReach(samples, index, 1, edgeLengths, edgeStart, limit));
        if (radius <= 0.0001f) return left;
        var before = IntegrateBrushEdges(samples, index, -1, edgeLengths, edgeStart, radius);
        var after = IntegrateBrushEdges(samples, index, 1, edgeLengths, edgeStart, radius);
        var offset = new PointF((before.X + after.X) * 0.5f, (before.Y + after.Y) * 0.5f);
        var length = Distance(PointF.Empty, offset);
        var scale = length > driftLimit ? driftLimit / length : 1f;
        return new PointF(left.X + offset.X * scale, left.Y + offset.Y * scale);
    }

    private static float BrushFilterReach(IReadOnlyList<PointF> samples, int index, int direction,
        ReadOnlySpan<float> edgeLengths, int edgeStart, float limit)
    {
        var travelled = 0f;
        var cursor = index;
        var origin = samples[index];
        for (var step = 0; step < BrushFilterNeighbors; step++)
        {
            var next = cursor + direction;
            if ((uint)next >= (uint)samples.Count) break;
            var length = edgeLengths[Math.Min(cursor, next) - edgeStart];
            var used = Math.Min(length, limit - travelled);
            var endpoint = length > used ? Lerp(samples[cursor], samples[next], used / length) : samples[next];
            // Stop before a path doubles back toward the knot. This keeps tight
            // loops from being averaged across their own return path.
            var dx = endpoint.X - origin.X;
            var dy = endpoint.Y - origin.Y;
            var halfTravel = (travelled + used) * 0.5f;
            if (dx * dx + dy * dy < halfTravel * halfTravel) break;
            travelled += used;
            if (travelled >= limit) break;
            cursor = next;
        }
        return travelled;
    }

    private static PointF IntegrateBrushEdges(IReadOnlyList<PointF> samples, int index, int direction,
        ReadOnlySpan<float> edgeLengths, int edgeStart, float radius)
    {
        var origin = samples[index];
        var cursor = index;
        var remaining = radius;
        var x = 0f;
        var y = 0f;
        for (var step = 0; step < BrushFilterNeighbors && remaining > 0; step++)
        {
            var next = cursor + direction;
            if ((uint)next >= (uint)samples.Count) break;
            var length = edgeLengths[Math.Min(cursor, next) - edgeStart];
            if (length > 0)
            {
                var used = Math.Min(length, remaining);
                var midpoint = Lerp(samples[cursor], samples[next], used / length * 0.5f);
                var weight = used / radius;
                x += (midpoint.X - origin.X) * weight;
                y += (midpoint.Y - origin.Y) * weight;
                remaining -= used;
            }
            cursor = next;
        }
        return new PointF(x, y);
    }

    private static void AppendRoundedKnot(List<PointF> output, PointF previous, PointF anchor, PointF next,
        float trimLimit, float flatness)
    {
        var incoming = Distance(previous, anchor);
        var outgoing = Distance(anchor, next);
        var trim = Math.Min(trimLimit, Math.Min(incoming, outgoing) / 3f);
        if (trim <= flatness || DirectionCosine(previous, anchor, next) >= 0.9999f)
        {
            output.Add(anchor);
            return;
        }

        // The quadratic joins both straight runs tangentially, including at
        // sparse event corners and at the boundary between cached spans.
        var start = Lerp(anchor, previous, trim / incoming);
        var end = Lerp(anchor, next, trim / outgoing);
        var deviation = SegmentDistance(anchor, start, end);
        if (deviation <= flatness)
        {
            output.Add(anchor);
            return;
        }
        var steps = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(deviation / (2 * flatness))), 2, 16);
        output.Add(start);
        for (var step = 1; step < steps; step++)
        {
            var t = step / (float)steps;
            output.Add(Lerp(Lerp(start, anchor, t), Lerp(anchor, end, t), t));
        }
        output.Add(end);
    }
}
