using Clipper2Lib;

namespace VectorAnimationEngine;

internal readonly record struct PressureBrushSample(
    PointF Point,
    float SpeedPixelsPerSecond,
    float HeldSeconds,
    float TabletPressure = float.NaN);

internal readonly record struct PressureBrushPoint(PointF Point, float Diameter);

internal readonly record struct PencilStrokeProcessResult(
    PathBezierNode[] Nodes,
    PointF[] PreviewPoints)
{
    public bool HasGeometry => Nodes.Length >= 2 && PreviewPoints.Length >= 2;
}

internal static class FreehandStrokeProcessor
{
    internal const int MaximumBrushSmoothing = 100;
    internal const float BrushSmoothingScale = 3f;

    private const double BrushCoordinateScale = 1000d;
    private const double BrushArcToleranceUnits = 0.5d;
    private const float VariableWidthCornerAlignment = 0.85f;

    // Per-sample response of the emitted diameter toward the pressure target.
    // Measured 90% step lag was 24 ms attack / 48 ms release at 8 ms sampling; 0.62f
    // shortens it by roughly a third without adding visible stepping.
    // Rollback: set back to 0.42f to restore the previous brush feel exactly.
    private const float PressureDiameterBlend = 0.62f;

    public static PencilStrokeProcessResult ProcessPencil(
        IReadOnlyList<PointF> samples,
        int smoothing,
        float worldPerPixel)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var stroke = new PencilStroke(smoothing, worldPerPixel);
        stroke.Update(RemoveDuplicatePoints(samples));
        return stroke.CreateResult();
    }

    internal sealed class PencilStroke(int smoothing, float worldPerPixel)
    {
        internal const int SpanSegments = 32;
        private const int SmoothingPasses = 2;
        private readonly List<PathBezierNode> _nodes = [];
        private readonly List<PointF> _preview = [];
        private int _first;
        private int _stableNodes;
        private int _stablePoints;
        private int _sampleCount;

        internal IReadOnlyList<PointF> PreviewPoints => _preview;

        // Samples are append-only for one gesture. Each full span waits for the
        // smoothing neighbours of its last anchor before its geometry is frozen.
        internal bool Update(IReadOnlyList<PointF> samples)
        {
            if (samples.Count == _sampleCount) return false;
            _sampleCount = samples.Count;
            _nodes.RemoveRange(_stableNodes, _nodes.Count - _stableNodes);
            _preview.RemoveRange(_stablePoints, _preview.Count - _stablePoints);
            while (_first + SpanSegments + SmoothingPasses < samples.Count)
            {
                AppendSpan(samples, _first, _first + SpanSegments);
                _first += SpanSegments;
                _stableNodes = _nodes.Count;
                _stablePoints = _preview.Count;
            }
            for (var first = _first; first < samples.Count; first += SpanSegments)
                AppendSpan(samples, first, Math.Min(first + SpanSegments, samples.Count - 1));
            return true;
        }

        internal PencilStrokeProcessResult CreateResult() => new(_nodes.ToArray(), _preview.ToArray());

        private void AppendSpan(IReadOnlyList<PointF> samples, int first, int last)
        {
            if (first == last)
            {
                if (_preview.Count == 0) _preview.Add(VectorUnits.Quantize(samples[first]));
                return;
            }
            var from = Math.Max(0, first - SmoothingPasses);
            var to = Math.Min(samples.Count - 1, last + SmoothingPasses);
            var points = new List<PointF>(to - from + 1);
            for (var index = from; index <= to; index++) points.Add(samples[index]);
            var t = Math.Clamp(smoothing, 0, 100) / 100f;
            var smoothStep = t * t * (3f - 2f * t);
            for (var pass = 0; pass < SmoothingPasses; pass++) points = Smooth(points, 0.48f * smoothStep);
            points = points.GetRange(first - from, last - first + 1);

            var pixel = float.IsFinite(worldPerPixel) && worldPerPixel > 0 ? worldPerPixel : VectorUnits.UnitsPerPixel;
            var error = pixel * (0.75f + 5.25f * t * t);
            var simplified = Simplify(points, error * 0.2f);
            if (!VectorScene.TryCreateOpenFreehandBezierNodes(simplified, error * 0.8f, out var nodes))
            {
                if (_preview.Count == 0) _preview.Add(VectorUnits.Quantize(points[0]));
                return;
            }

            // At the shared anchor the next span supplies only the outgoing handle.
            var sampled = VectorScene.SampleOpenFreehandBezierNodes(nodes);
            if (_nodes.Count > 0)
                _nodes[^1] = _nodes[^1] with { OutgoingControl = nodes[0].OutgoingControl };
            _nodes.AddRange(nodes.Skip(_nodes.Count == 0 ? 0 : 1));
            _preview.AddRange(sampled.Skip(_preview.Count == 0 ? 0 : 1));
        }
    }

    public static PointF[] Process(IReadOnlyList<PointF> samples, int smoothing, float simplifyTolerance)
    {
        if (samples.Count == 0) return Array.Empty<PointF>();

        var points = RemoveDuplicatePoints(samples);
        if (points.Count <= 2) return points.ToArray();

        smoothing = Math.Clamp(smoothing, 0, 100);
        var passes = smoothing >= 72 ? 2 : smoothing >= 18 ? 1 : 0;
        var amount = smoothing / 100f * 0.48f;
        for (var pass = 0; pass < passes; pass++) points = Smooth(points, amount);

        var simplified = Simplify(points, Math.Max(0.25f, simplifyTolerance));
        return RemoveDuplicatePoints(simplified).ToArray();
    }

    public static PressureBrushPoint[] ProcessPressure(
        IReadOnlyList<PressureBrushSample> samples,
        float baseDiameter,
        int smoothing,
        float simplifyTolerance)
    {
        if (samples.Count == 0) return Array.Empty<PressureBrushPoint>();

        var cleaned = RemoveDuplicatePressureSamples(samples);
        if (cleaned.Count == 0) return Array.Empty<PressureBrushPoint>();

        var sourcePoints = cleaned.Select(sample => sample.Point).ToArray();
        var processed = Process(sourcePoints, smoothing, simplifyTolerance);
        if (processed.Length == 0) return Array.Empty<PressureBrushPoint>();

        var sourceDistances = CumulativeDistances(sourcePoints);
        var processedDistances = CumulativeDistances(processed);
        var sourceLength = Math.Max(0.0001f, sourceDistances[^1]);
        var processedLength = Math.Max(0.0001f, processedDistances[^1]);
        var minimumDiameter = VectorUnits.MinimumStrokeUnits;
        baseDiameter = Math.Max(minimumDiameter, baseDiameter);

        var result = new PressureBrushPoint[processed.Length];
        var sourceIndex = 0;
        var previousDiameter = 0f;
        for (var i = 0; i < processed.Length; i++)
        {
            var targetDistance = processedDistances[i] / processedLength * sourceLength;
            while (sourceIndex < cleaned.Count - 2 && sourceDistances[sourceIndex + 1] < targetDistance) sourceIndex++;

            var start = cleaned[sourceIndex];
            var endIndex = Math.Min(sourceIndex + 1, cleaned.Count - 1);
            var end = cleaned[endIndex];
            var startDistance = sourceDistances[sourceIndex];
            var endDistance = sourceDistances[endIndex];
            var t = endDistance - startDistance <= 0.0001f
                ? 0f
                : Math.Clamp((targetDistance - startDistance) / (endDistance - startDistance), 0f, 1f);
            var speed = start.SpeedPixelsPerSecond + (end.SpeedPixelsPerSecond - start.SpeedPixelsPerSecond) * t;
            var held = start.HeldSeconds + (end.HeldSeconds - start.HeldSeconds) * t;
            var tabletPressure = InterpolateTabletPressure(start.TabletPressure, end.TabletPressure, t);
            var targetDiameter = PressureDiameter(
                baseDiameter,
                speed,
                held,
                tabletPressure,
                targetDistance,
                minimumDiameter);
            var diameter = i == 0
                ? targetDiameter
                : previousDiameter + (targetDiameter - previousDiameter) * PressureDiameterBlend;
            result[i] = new PressureBrushPoint(processed[i], VectorUnits.Quantize(diameter));
            previousDiameter = diameter;
        }

        return result;
    }

    public static PressureBrushPoint[] CreatePressurePreview(
        IReadOnlyList<PressureBrushSample> samples,
        float baseDiameter,
        int smoothing = 0)
    {
        var cleaned = RemoveDuplicatePressureSamples(samples);
        if (cleaned.Count == 0) return Array.Empty<PressureBrushPoint>();

        var minimumDiameter = VectorUnits.MinimumStrokeUnits;
        baseDiameter = Math.Max(minimumDiameter, baseDiameter);
        var result = new PressureBrushPoint[cleaned.Count];
        var previousDiameter = 0f;
        var travelled = 0f;
        for (var i = 0; i < cleaned.Count; i++)
        {
            var sample = cleaned[i];
            if (i > 0) travelled += MathF.Sqrt(DistanceSquared(cleaned[i - 1].Point, sample.Point));
            var targetDiameter = PressureDiameter(
                baseDiameter,
                sample.SpeedPixelsPerSecond,
                sample.HeldSeconds,
                sample.TabletPressure,
                travelled,
                minimumDiameter);
            var diameter = i == 0
                ? targetDiameter
                : previousDiameter + (targetDiameter - previousDiameter) * PressureDiameterBlend;
            result[i] = new PressureBrushPoint(sample.Point, VectorUnits.Quantize(diameter));
            previousDiameter = diameter;
        }

        return SmoothPressureProfile(result, smoothing);
    }

    internal static void UpdatePressurePreviewProfile(
        IReadOnlyList<PressureBrushSample> samples,
        float baseDiameter,
        List<PressureBrushPoint> profile,
        List<float> travelledDistances,
        PressureBrushOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(travelledDistances);
        if (profile.Count != travelledDistances.Count || profile.Count > samples.Count)
        {
            profile.Clear();
            travelledDistances.Clear();
        }
        if (samples.Count == 0)
        {
            profile.Clear();
            travelledDistances.Clear();
            return;
        }

        if (profile.Count > 0)
        {
            profile.RemoveAt(profile.Count - 1);
            travelledDistances.RemoveAt(travelledDistances.Count - 1);
        }

        var minimumDiameter = VectorUnits.MinimumStrokeUnits;
        baseDiameter = Math.Max(minimumDiameter, baseDiameter);
        for (var index = profile.Count; index < samples.Count; index++)
        {
            var sample = samples[index] with
            {
                Point = VectorUnits.Quantize(samples[index].Point),
                SpeedPixelsPerSecond = Math.Clamp(samples[index].SpeedPixelsPerSecond, 0, 5000),
                HeldSeconds = Math.Max(0, samples[index].HeldSeconds),
                TabletPressure = NormalizeTabletPressure(samples[index].TabletPressure)
            };
            var travelled = index == 0
                ? 0
                : travelledDistances[^1] + MathF.Sqrt(DistanceSquared(
                    VectorUnits.Quantize(samples[index - 1].Point),
                    sample.Point));
            var targetDiameter = options is { } dynamics
                ? dynamics.Diameter(baseDiameter, sample, travelled)
                : PressureDiameter(baseDiameter, sample.SpeedPixelsPerSecond, sample.HeldSeconds,
                    sample.TabletPressure, travelled, minimumDiameter);
            var diameter = profile.Count == 0
                ? targetDiameter
                : profile[^1].Diameter + (targetDiameter - profile[^1].Diameter) * PressureDiameterBlend;
            profile.Add(new PressureBrushPoint(sample.Point, VectorUnits.Quantize(diameter)));
            travelledDistances.Add(travelled);
        }
    }

    public static PointF[][] CreateVariableWidthBrushOutlines(
        IReadOnlyList<PressureBrushPoint> source,
        float radiusScale)
    {
        if (source.Count == 0) return Array.Empty<PointF[]>();

        var profile = ReduceVariableWidthProfile(RemoveDuplicatePressurePoints(source));
        if (profile.Count == 0) return Array.Empty<PointF[]>();

        radiusScale = Math.Max(0.04f, radiusScale);
        if (profile.Count == 1)
        {
            return [CreateRoundContour(profile[0].Point, Radius(profile[0], radiusScale), 24)];
        }

        try
        {
            var left = new List<PointF>(profile.Count);
            var right = new List<PointF>(profile.Count);
            var normals = new PointF[profile.Count];
            for (var i = 0; i < profile.Count; i++)
            {
                // Span two neighbours on each side where available. The adjacent-only chord used
                // to turn residual centreline jitter into a swinging offset normal, which showed
                // up as a trembling edge along long strokes.
                var previousIndex = i >= 2 ? i - 2 : Math.Max(0, i - 1);
                var nextIndex = i + 2 < profile.Count ? i + 2 : Math.Min(profile.Count - 1, i + 1);
                var previous = profile[previousIndex].Point;
                var next = profile[nextIndex].Point;
                var dx = next.X - previous.X;
                var dy = next.Y - previous.Y;
                var length = MathF.Sqrt(dx * dx + dy * dy);
                var radius = Radius(profile[i], radiusScale);
                if (length <= 0.0001f)
                {
                    normals[i] = i > 0 ? normals[i - 1] : new PointF(0, 1);
                }
                else
                {
                    normals[i] = new PointF(-dy / length, dx / length);
                }

                left.Add(VectorUnits.Quantize(new PointF(
                    profile[i].Point.X + normals[i].X * radius,
                    profile[i].Point.Y + normals[i].Y * radius)));
                right.Add(VectorUnits.Quantize(new PointF(
                    profile[i].Point.X - normals[i].X * radius,
                    profile[i].Point.Y - normals[i].Y * radius)));
            }

            var contour = new List<PointF>(profile.Count * 2 + 18);
            contour.AddRange(left);
            AppendRoundCap(contour, profile[^1].Point, normals[^1], Radius(profile[^1], radiusScale), forward: true);
            for (var i = right.Count - 1; i >= 0; i--) contour.Add(right[i]);
            AppendRoundCap(contour, profile[0].Point, normals[0], Radius(profile[0], radiusScale), forward: false);

            var path = new Path64(contour.Count);
            foreach (var point in contour)
            {
                path.Add(new Point64(ToClipperCoordinate(point.X), ToClipperCoordinate(point.Y)));
            }

            path = Clipper.StripDuplicates(path, true);
            if (path.Count < 3) return Array.Empty<PointF[]>();
            var paths = new Paths64 { path };
            AddRoundCornerJoins(paths, profile, radiusScale, Clipper.Area(path) < 0);
            var solution = Clipper.Union(paths, FillRule.NonZero);
            return FromClipperPaths(solution);
        }
        catch (Exception ex) when (ex is ClipperLibException or OverflowException)
        {
            return Array.Empty<PointF[]>();
        }
    }

    public static PointF[][] CreateBrushOutlines(IReadOnlyList<PointF> centerline, float width)
    {
        return CreateBrushSectionOutlines(centerline, width, roundStart: true, roundEnd: true);
    }

    public static PointF[][] CreateBrushSectionOutlines(
        IReadOnlyList<PointF> centerline,
        float width,
        bool roundStart,
        bool roundEnd)
    {
        var points = RemoveDuplicatePoints(centerline);
        if (points.Count == 0) return Array.Empty<PointF[]>();

        try
        {
            var path = new Path64(points.Count);
            foreach (var point in points)
            {
                path.Add(new Point64(ToClipperCoordinate(point.X), ToClipperCoordinate(point.Y)));
            }

            path = Clipper.StripDuplicates(path, false);
            if (path.Count == 0) return Array.Empty<PointF[]>();

            var radius = Math.Max(VectorUnits.MinimumStrokeUnits, width) * 0.5d;
            var solution = new Paths64();
            var offset = new ClipperOffset(
                2d,
                BrushArcToleranceUnits * BrushCoordinateScale,
                preserveCollinear: false,
                reverseSolution: false);
            if (path.Count == 1)
            {
                offset.AddPath(path, JoinType.Round, EndType.Round);
            }
            else
            {
                offset.AddPath(path, JoinType.Round, EndType.Butt);
                if (roundStart)
                {
                    offset.AddPath(new Path64(1) { path[0] }, JoinType.Round, EndType.Round);
                }
                if (roundEnd)
                {
                    offset.AddPath(new Path64(1) { path[^1] }, JoinType.Round, EndType.Round);
                }
            }
            offset.Execute(radius * BrushCoordinateScale, solution);
            return FromClipperPaths(solution);
        }
        catch (Exception ex) when (ex is ClipperLibException or OverflowException)
        {
            return Array.Empty<PointF[]>();
        }
    }

    private static PointF[][] FromClipperPaths(Paths64 paths)
    {
        var contours = new List<(PointF[] Points, double Area)>(paths.Count);
        foreach (var path in paths)
        {
            var area = Math.Abs(Clipper.Area(path));
            if (path.Count < 3 || area < BrushCoordinateScale * BrushCoordinateScale * 0.5d) continue;
            var contour = new List<PointF>(path.Count);
            foreach (var point in path)
            {
                var converted = VectorUnits.Quantize(new PointF(
                    (float)(point.X / BrushCoordinateScale),
                    (float)(point.Y / BrushCoordinateScale)));
                if (contour.Count == 0 || contour[^1] != converted) contour.Add(converted);
            }

            if (contour.Count > 1 && contour[0] == contour[^1]) contour.RemoveAt(contour.Count - 1);
            if (contour.Count >= 3) contours.Add((contour.ToArray(), area));
        }

        return contours
            .OrderByDescending(contour => contour.Area)
            .Select(contour => contour.Points)
            .ToArray();
    }

    private static List<PressureBrushPoint> RemoveDuplicatePressurePoints(IReadOnlyList<PressureBrushPoint> source)
    {
        var result = new List<PressureBrushPoint>(source.Count);
        foreach (var sourcePoint in source)
        {
            var point = sourcePoint with { Point = VectorUnits.Quantize(sourcePoint.Point) };
            if (result.Count > 0 && result[^1].Point == point.Point)
            {
                result[^1] = point;
                continue;
            }

            result.Add(point);
        }

        return result;
    }

    internal static PressureBrushPoint[] SmoothPressureProfile(IReadOnlyList<PressureBrushPoint> source, int smoothing)
    {
        if (source.Count <= 2) return source.ToArray();

        // Widen the local filter while keeping the user-facing range at 0–100%.
        var radius = PressureSmoothingRadius(smoothing);
        if (radius <= 0) return source.ToArray();

        var current = source.ToArray();
        var buffer = new PressureBrushPoint[current.Length];
        for (var pass = 0; pass < 2; pass++)
        {
            buffer[0] = current[0];
            buffer[^1] = current[^1];
            for (var i = 1; i < current.Length - 1; i++)
            {
                // Look two samples out so a single noisy knot cannot cancel smoothing.
                var amount = CornerSmoothingAmount(current, i);
                if (amount <= 0f)
                {
                    buffer[i] = current[i];
                    continue;
                }

                var start = Math.Max(0, i - radius);
                var end = Math.Min(current.Length - 1, i + radius);
                var weightSum = 0f;
                var pointX = 0f;
                var pointY = 0f;
                var diameter = 0f;
                var anchor = current[i];
                for (var neighbour = start; neighbour <= end; neighbour++)
                {
                    var weight = (float)(radius + 1 - Math.Abs(neighbour - i));
                    pointX += current[neighbour].Point.X * weight;
                    pointY += current[neighbour].Point.Y * weight;
                    diameter += current[neighbour].Diameter * weight;
                    weightSum += weight;
                }

                var point = new PointF(
                    anchor.Point.X + (pointX / weightSum - anchor.Point.X) * amount,
                    anchor.Point.Y + (pointY / weightSum - anchor.Point.Y) * amount);
                buffer[i] = new PressureBrushPoint(point, Math.Max(VectorUnits.StrokePointsToUnits(0.3f),
                    anchor.Diameter + (diameter / weightSum - anchor.Diameter) * amount));
            }

            (current, buffer) = (buffer, current);
        }

        return current;
    }

    internal static PressureBrushPoint[] SmoothPressureProfileSpatial(
        IReadOnlyList<PressureBrushPoint> source, int smoothing, float worldPerPixel)
    {
        var radius = PressureSmoothingRadius(smoothing);
        if (source.Count <= 2 || radius == 0) return source.ToArray();

        var spatialRadius = Math.Max(0.0001f, worldPerPixel) * radius * 2f;
        var minimumDiameter = VectorUnits.MinimumStrokeUnits * 0.6f;
        var current = source.ToArray();
        var buffer = new PressureBrushPoint[current.Length];
        var distances = new float[current.Length];
        var neighbourDistances = new float[radius * 2 + 1];
        for (var pass = 0; pass < 2; pass++)
        {
            for (var index = 1; index < current.Length; index++)
                distances[index] = MathF.Sqrt(DistanceSquared(current[index - 1].Point, current[index].Point));
            buffer[0] = current[0];
            buffer[^1] = current[^1];
            for (var index = 1; index < current.Length - 1; index++)
            {
                var start = Math.Max(0, index - radius);
                var end = Math.Min(current.Length - 1, index + radius);
                // Sum outward from the knot so moving the preview window leaves the weights identical.
                neighbourDistances[index - start] = 0;
                var distance = 0f;
                for (var neighbour = index - 1; neighbour >= start; neighbour--)
                    neighbourDistances[neighbour - start] = distance += distances[neighbour + 1];
                distance = 0;
                for (var neighbour = index + 1; neighbour <= end; neighbour++)
                    neighbourDistances[neighbour - start] = distance += distances[neighbour];

                // Smooth width at sharp turns too, where a brief pressure peak can leave a bulge.
                var anchor = current[index];
                var weightSum = 0f;
                var diameterOffset = 0f;
                for (var neighbour = start; neighbour <= end; neighbour++)
                {
                    var weight = (radius + 1 - Math.Abs(neighbour - index))
                        * Math.Max(0, 1 - neighbourDistances[neighbour - start] / spatialRadius);
                    weightSum += weight;
                    diameterOffset += (current[neighbour].Diameter - anchor.Diameter) * weight;
                }

                var point = SmoothPressurePosition(current, index, start, end, distances, neighbourDistances, spatialRadius);
                buffer[index] = new PressureBrushPoint(point,
                    Math.Max(minimumDiameter, anchor.Diameter + diameterOffset / weightSum));
            }
            (current, buffer) = (buffer, current);
        }
        return current;
    }

    private static PointF SmoothPressurePosition(PressureBrushPoint[] profile, int index, int start, int end,
        float[] distances, float[] neighbourDistances, float spatialRadius)
    {
        var anchor = profile[index];
        // Integrate equal lengths of both legs so clustered pen events near the apex
        // do not pin the turn. Use a shorter window for position than for pressure.
        var gap = Math.Max(distances[index], distances[index + 1]);
        var positionRadius = spatialRadius / 5f * Math.Clamp(2 * (1 - gap / spatialRadius), 0, 1);
        var reach = Math.Min(positionRadius, Math.Min(neighbourDistances[0], neighbourDistances[end - start]));
        if (reach <= 0.0001f) return anchor.Point;

        var x = 0f;
        var y = 0f;
        Accumulate(-1, start);
        Accumulate(1, end);
        return new PointF(anchor.Point.X + x, anchor.Point.Y + y);

        void Accumulate(int direction, int bound)
        {
            for (var knot = index; knot != bound; knot += direction)
            {
                var remaining = reach - neighbourDistances[knot - start];
                if (remaining <= 0) break;
                var next = knot + direction;
                var length = distances[Math.Max(knot, next)];
                if (length <= 0) continue;
                var used = Math.Min(length, remaining);
                var from = profile[knot].Point;
                var to = profile[next].Point;
                var midpoint = used / (2 * length);
                var weight = used / (2 * reach);
                x += (from.X - anchor.Point.X + (to.X - from.X) * midpoint) * weight;
                y += (from.Y - anchor.Point.Y + (to.Y - from.Y) * midpoint) * weight;
            }
        }
    }

    internal static int PressureSmoothingRadius(int smoothing) =>
        (int)MathF.Round(Math.Clamp(smoothing, 0, MaximumBrushSmoothing) / 100f * 4f * BrushSmoothingScale);

    private static float CornerSmoothingAmount(IReadOnlyList<PressureBrushPoint> points, int index)
    {
        const int span = 2;
        var before = points[Math.Max(0, index - span)].Point;
        var sample = points[index].Point;
        var after = points[Math.Min(points.Count - 1, index + span)].Point;
        var incomingX = sample.X - before.X;
        var incomingY = sample.Y - before.Y;
        var outgoingX = after.X - sample.X;
        var outgoingY = after.Y - sample.Y;
        var incomingLength = MathF.Sqrt(incomingX * incomingX + incomingY * incomingY);
        var outgoingLength = MathF.Sqrt(outgoingX * outgoingX + outgoingY * outgoingY);
        var alignment = incomingLength <= 0.0001f || outgoingLength <= 0.0001f
            ? 1f
            : (incomingX * outgoingX + incomingY * outgoingY) / (incomingLength * outgoingLength);
        // Straight runs smooth fully; a real corner keeps more of its shape.
        return Math.Clamp((alignment - 0.3f) / 0.55f, 0f, 1f);
    }

    private static List<PressureBrushPoint> ReduceVariableWidthProfile(IReadOnlyList<PressureBrushPoint> source)
    {
        if (source.Count <= 2) return source.ToList();

        var result = new List<PressureBrushPoint>(source.Count) { source[0] };
        for (var index = 1; index < source.Count - 1; index++)
        {
            var previous = result[^1];
            var current = source[index];
            var next = source[index + 1];
            var dx = current.Point.X - previous.Point.X;
            var dy = current.Point.Y - previous.Point.Y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            var spacing = Math.Max(
                VectorUnits.MinimumStrokeUnits,
                Math.Min(previous.Diameter, current.Diameter) * 0.65f);
            var diameterChange = MathF.Abs(current.Diameter - previous.Diameter);
            var nextDx = next.Point.X - current.Point.X;
            var nextDy = next.Point.Y - current.Point.Y;
            var nextLength = MathF.Sqrt(nextDx * nextDx + nextDy * nextDy);
            var directionAlignment = distance <= 0.0001f || nextLength <= 0.0001f
                ? 1f
                : (dx * nextDx + dy * nextDy) / (distance * nextLength);
            var preservePressure = diameterChange > Math.Max(VectorUnits.StrokePointsToUnits(0.2f), current.Diameter * 0.08f);
            var preserveCorner = directionAlignment < VariableWidthCornerAlignment;
            if (distance < spacing && !preservePressure && !preserveCorner) continue;
            result.Add(current);
        }

        result.Add(source[^1]);
        return result;
    }

    private static float Radius(PressureBrushPoint point, float radiusScale)
    {
        return Math.Max(VectorUnits.MinimumStrokeUnits * 0.3f, point.Diameter * 0.5f * radiusScale);
    }

    private static PointF[] CreateRoundContour(PointF center, float radius, int segments)
    {
        var contour = new PointF[segments];
        for (var i = 0; i < segments; i++)
        {
            var angle = -MathF.PI / 2 + MathF.Tau * i / segments;
            contour[i] = VectorUnits.Quantize(new PointF(
                center.X + MathF.Cos(angle) * radius,
                center.Y + MathF.Sin(angle) * radius));
        }

        return contour;
    }

    private static void AppendRoundCap(List<PointF> contour, PointF center, PointF normal, float radius, bool forward)
    {
        const int capSegments = 8;
        var startAngle = MathF.Atan2(normal.Y, normal.X);
        for (var i = 1; i < capSegments; i++)
        {
            var angle = forward
                ? startAngle - MathF.PI * i / capSegments
                : startAngle + MathF.PI - MathF.PI * i / capSegments;
            contour.Add(VectorUnits.Quantize(new PointF(
                center.X + MathF.Cos(angle) * radius,
                center.Y + MathF.Sin(angle) * radius)));
        }
    }

    private static void AddRoundCornerJoins(
        Paths64 paths,
        IReadOnlyList<PressureBrushPoint> profile,
        float radiusScale,
        bool clockwise)
    {
        const int joinSegments = 16;
        for (var i = 1; i < profile.Count - 1; i++)
        {
            var previous = profile[i - 1].Point;
            var current = profile[i].Point;
            var next = profile[i + 1].Point;
            var incomingX = current.X - previous.X;
            var incomingY = current.Y - previous.Y;
            var outgoingX = next.X - current.X;
            var outgoingY = next.Y - current.Y;
            var incomingLength = MathF.Sqrt(incomingX * incomingX + incomingY * incomingY);
            var outgoingLength = MathF.Sqrt(outgoingX * outgoingX + outgoingY * outgoingY);
            if (incomingLength <= 0.0001f || outgoingLength <= 0.0001f) continue;

            var alignment = (incomingX * outgoingX + incomingY * outgoingY) / (incomingLength * outgoingLength);
            if (alignment > VariableWidthCornerAlignment) continue;

            var circle = CreateRoundContour(current, Radius(profile[i], radiusScale), joinSegments);
            var path = new Path64(circle.Length);
            foreach (var point in circle)
            {
                path.Add(new Point64(ToClipperCoordinate(point.X), ToClipperCoordinate(point.Y)));
            }

            if (path.Count < 3) continue;
            if ((Clipper.Area(path) < 0) != clockwise) path.Reverse();
            paths.Add(path);
        }
    }

    private static long ToClipperCoordinate(float value)
    {
        return checked((long)Math.Round(value * BrushCoordinateScale, MidpointRounding.AwayFromZero));
    }

    private static List<PointF> Smooth(IReadOnlyList<PointF> source, float amount)
    {
        var result = new List<PointF>(source.Count) { source[0] };
        for (var i = 1; i < source.Count - 1; i++)
        {
            var neighborX = (source[i - 1].X + source[i + 1].X) * 0.5f;
            var neighborY = (source[i - 1].Y + source[i + 1].Y) * 0.5f;
            result.Add(new PointF(
                source[i].X + (neighborX - source[i].X) * amount,
                source[i].Y + (neighborY - source[i].Y) * amount));
        }

        result.Add(source[^1]);
        return result;
    }

    internal static List<PointF> Simplify(IReadOnlyList<PointF> source, float tolerance)
    {
        if (source.Count <= 2) return source.ToList();

        var keep = new bool[source.Count];
        keep[0] = true;
        keep[^1] = true;
        var stack = new Stack<(int Start, int End)>();
        stack.Push((0, source.Count - 1));
        var toleranceSquared = tolerance * tolerance;

        while (stack.Count > 0)
        {
            var (start, end) = stack.Pop();
            var furthest = -1;
            var furthestDistanceSquared = toleranceSquared;
            for (var i = start + 1; i < end; i++)
            {
                var distanceSquared = DistanceToSegmentSquared(source[i], source[start], source[end]);
                if (distanceSquared <= furthestDistanceSquared) continue;
                furthest = i;
                furthestDistanceSquared = distanceSquared;
            }

            if (furthest < 0) continue;
            keep[furthest] = true;
            stack.Push((start, furthest));
            stack.Push((furthest, end));
        }

        var result = new List<PointF>();
        for (var i = 0; i < source.Count; i++)
        {
            if (keep[i]) result.Add(source[i]);
        }

        return result;
    }

    private static List<PointF> RemoveDuplicatePoints(IReadOnlyList<PointF> source)
    {
        var result = new List<PointF>(source.Count);
        foreach (var sourcePoint in source)
        {
            var point = VectorUnits.Quantize(sourcePoint);
            if (result.Count > 0 && result[^1] == point) continue;
            result.Add(point);
        }

        return result;
    }

    private static List<PressureBrushSample> RemoveDuplicatePressureSamples(IReadOnlyList<PressureBrushSample> source)
    {
        var result = new List<PressureBrushSample>(source.Count);
        foreach (var sourceSample in source)
        {
            var sample = sourceSample with
            {
                Point = VectorUnits.Quantize(sourceSample.Point),
                SpeedPixelsPerSecond = Math.Clamp(sourceSample.SpeedPixelsPerSecond, 0, 5000),
                HeldSeconds = Math.Max(0, sourceSample.HeldSeconds),
                TabletPressure = NormalizeTabletPressure(sourceSample.TabletPressure)
            };
            if (result.Count > 0 && result[^1].Point == sample.Point)
            {
                result[^1] = sample;
                continue;
            }

            result.Add(sample);
        }

        return result;
    }

    private static float[] CumulativeDistances(IReadOnlyList<PointF> points)
    {
        var distances = new float[points.Count];
        for (var i = 1; i < points.Count; i++) distances[i] = distances[i - 1] + MathF.Sqrt(DistanceSquared(points[i - 1], points[i]));
        return distances;
    }

    private static float PressureDiameter(
        float baseDiameter,
        float speedPixelsPerSecond,
        float heldSeconds,
        float tabletPressure,
        float travelledDistance,
        float minimumDiameter)
    {
        if (float.IsFinite(tabletPressure))
        {
            var normalizedPressure = Math.Clamp(tabletPressure, 0f, 1f);
            return Math.Clamp(
                baseDiameter * normalizedPressure,
                minimumDiameter * 0.6f,
                baseDiameter * 1.2f);
        }

        var normalizedSpeed = Math.Clamp(speedPixelsPerSecond / 1800f, 0f, 1f);
        var speedPressure = 0.38f + 0.62f * MathF.Pow(1f - normalizedSpeed, 0.65f);
        var holdPressure = 0.55f + 0.45f * (1f - MathF.Exp(-heldSeconds / 0.15f));
        var targetDiameter = Math.Clamp(
            baseDiameter * speedPressure * holdPressure,
            minimumDiameter * 0.6f,
            baseDiameter * 1.2f);
        var onsetTime = 1f - MathF.Exp(-Math.Max(0, heldSeconds) / 0.18f);
        var onsetTravelRange = Math.Max(minimumDiameter * 2f, baseDiameter * 0.75f);
        var onsetTravel = 1f - MathF.Exp(-Math.Max(0, travelledDistance) / onsetTravelRange);
        var onset = Math.Max(onsetTime, onsetTravel);
        var initialDiameter = minimumDiameter * 0.6f;
        return initialDiameter + (targetDiameter - initialDiameter) * onset;
    }

    private static float NormalizeTabletPressure(float tabletPressure)
    {
        return float.IsFinite(tabletPressure)
            ? Math.Clamp(tabletPressure, 0f, 1f)
            : float.NaN;
    }

    private static float InterpolateTabletPressure(float start, float end, float amount)
    {
        if (float.IsFinite(start) && float.IsFinite(end))
        {
            return start + (end - start) * amount;
        }

        return amount < 0.5f ? start : end;
    }

    private static float DistanceToSegmentSquared(PointF point, PointF start, PointF end)
    {
        var vx = end.X - start.X;
        var vy = end.Y - start.Y;
        var lengthSquared = vx * vx + vy * vy;
        if (lengthSquared <= 0.0001f) return DistanceSquared(point, start);

        var t = ((point.X - start.X) * vx + (point.Y - start.Y) * vy) / lengthSquared;
        t = Math.Clamp(t, 0, 1);
        return DistanceSquared(point, new PointF(start.X + vx * t, start.Y + vy * t));
    }

    private static float DistanceSquared(PointF a, PointF b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }
}
