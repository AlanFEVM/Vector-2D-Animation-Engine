using System.Globalization;
using System.Numerics;
using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    private delegate InstanceFrameState SampleMotion(InstanceFrameState start, InstanceFrameState end,
        int sample, float progress, GuideMotion? guide);

    private static bool CanMatchClassicEndpoints(XElement[] elements, XElement nextFrame, int end)
    {
        var next = Children(Child(nextFrame, "elements")).Take(2).ToArray();
        return elements.Length == 1 && elements[0].Name.LocalName == "DOMSymbolInstance"
            && Integer(nextFrame, "index", 0, 0, MaximumFrameCount - 1) == end
            && next.Length == 1 && next[0].Name.LocalName == "DOMSymbolInstance"
            && Required(next[0], "libraryItemName") == Required(elements[0], "libraryItemName");
    }

    private static Vector2 MotionPivot(XElement element)
    {
        var point = Child(Child(element, "transformationPoint"), "Point");
        return point is null ? Vector2.Zero : new(Number(point, "x", 0), Number(point, "y", 0));
    }

    private static Vector2 PivotOffset(InstanceFrameState state, Vector2 pivot)
        => Vector2.TransformNormal(pivot * VectorUnits.UnitsPerPixel, DrawingObjectInstanceDefinition.CreateLinearTransform(state));

    private static SampleMotion ReadClassicMotion(XElement frame, XElement start, XElement end, int duration,
        string location, List<FlashImportDiagnostic> diagnostics)
    {
        var curves = new Dictionary<string, Func<float, float>>(StringComparer.Ordinal);
        foreach (var curve in Children(Child(frame, "tweens")))
        {
            var key = Text(curve, "target", "all");
            if (key is not ("all" or "position" or "scale" or "rotation" or "color" or "filters") || curves.ContainsKey(key))
                throw Failure(location, "Invalid or repeated Flash ease target: " + key);
            var single = new XElement(curve);
            single.SetAttributeValue("target", "all");
            var probe = new XElement("frame", new XElement("tweens", single));
            if (ReadCustomEase(probe, location) is { } points)
                curves.Add(key, t => EvaluateCustomEase(points, t, location));
            else
            {
                var method = ReadEaseMethod(probe, location);
                if (method != "none") curves.Add(key, t => EvaluateEaseMethod(method, t));
            }
        }
        var turns = Integer(frame, "motionTweenRotateTimes", 0, 0, 1000);
        var direction = Text(frame, "motionTweenRotate", "auto") switch
        {
            "clockwise" => 1,
            "counter-clockwise" or "counterclockwise" => -1,
            "none" or "auto" => 0,
            var value => throw Failure(location, "Unknown rotation direction: " + value)
        };
        var scale = Boolean(frame, "motionTweenScale", true);
        var pivot = MotionPivot(start);
        var targetPivot = MotionPivot(end);
        var from = ReadFilters(start, location);
        var to = ReadFilters(end, location);
        var compatible = TrySampleFlashStack(from.FlashFilters, to.FlashFilters, 0, out _)
            && (from.AdditionalBlurs?.Count ?? 0) == (to.AdditionalBlurs?.Count ?? 0)
            && CompatibleBlur(from.Blur, to.Blur);
        if (compatible && from.AdditionalBlurs is { } blurs)
            for (var index = 0; index < blurs.Count; index++)
                compatible &= CompatibleBlur(blurs[index], to.AdditionalBlurs![index]);
        if (!compatible)
            diagnostics.Add(new("filter-keyframes-retained", location, AnimationMessage(
                "The changing filter stack holds its starting parameters until the next key. Color transforms still animate.",
                "滤镜链结构变化，参数保持至下一关键帧，颜色变换仍按帧插值。")));
        if (direction != 0 || turns != 0 || curves.Count > 1 || !scale || Boolean(frame, "motionTweenOrientToPath", false))
            diagnostics.Add(new("classic-motion-approximated", location, AnimationMessage(
                "Classic motion uses sampled transforms around the authored pivot. Check rotation, easing and guide orientation.",
                "经典补间围绕原变换中心逐帧采样，请复核旋转、缓动和引导线朝向。")));

        return (a, b, sample, progress, guide) =>
        {
            var t = (float)sample / duration;
            var all = curves.TryGetValue("all", out var shared) ? shared(t) : progress;
            float Ease(string name) => curves.TryGetValue(name, out var curve) ? curve(t) : all;
            var position = Ease("position");
            var rotation = Ease("rotation");
            var size = scale ? Ease("scale") : 0;
            var delta = (b.RotationZ - a.RotationZ) % 360;
            if (direction == 0) delta = MathF.IEEERemainder(delta, 360);
            else if (direction * delta < 0) delta += direction * 360;
            delta += (direction == 0 ? 1 : direction) * 360 * turns;
            var state = DrawingObjectInstanceDefinition.InterpolateState(a, b, size) with
            {
                RotationZ = a.RotationZ + rotation * delta,
                Filters = (compatible ? InterpolateImportedFilters(a.Filters, b.Filters, Ease("filters"), location) : a.Filters)
                    with { ColorTransform = a.Filters.ColorTransform.Interpolate(b.Filters.ColorTransform, Ease("color")) }
            };
            if (guide != null) return guide.Apply(state, position, a.RotationZ, rotation);
            var p = Vector2.Lerp(new Vector2(a.X, a.Y) + PivotOffset(a, pivot),
                new Vector2(b.X, b.Y) + PivotOffset(b, targetPivot), position)
                - PivotOffset(state, Vector2.Lerp(pivot, targetPivot, position));
            return state with { X = p.X, Y = p.Y };
        };

        static bool CompatibleBlur(SymbolBlurFilter a, SymbolBlurFilter b) =>
            a == b || a == default && b.Enabled || b == default && a.Enabled
            || a.Enabled == b.Enabled && a.FlashCompatible == b.FlashCompatible;
    }

    private readonly record struct MotionKey(Vector2 Anchor, Vector2 Previous, Vector2 Next);

    // AnimationCore uses time offsets relative to each key for control X, and
    // absolute property values for Y. Invert the time cubic before sampling Y.
    private static float SampleCurve(MotionKey[] keys, float time)
    {
        if (time <= keys[0].Anchor.X) return keys[0].Anchor.Y;
        if (time >= keys[^1].Anchor.X) return keys[^1].Anchor.Y;
        int lo = 0, hi = keys.Length - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (keys[mid].Anchor.X <= time) lo = mid;
            else hi = mid;
        }
        var a = keys[lo]; var b = keys[hi];
        if (time == a.Anchor.X) return a.Anchor.Y;
        var left = 0f; var right = 1f;
        for (var i = 0; i < 24; i++)
        {
            var middle = (left + right) / 2;
            if (Cubic(a.Anchor.X, a.Next.X, b.Previous.X, b.Anchor.X, middle) < time) left = middle;
            else right = middle;
        }
        return Cubic(a.Anchor.Y, a.Next.Y, b.Previous.Y, b.Anchor.Y, (left + right) / 2);

        static float Cubic(float a, float b, float c, float d, float t)
        {
            var u = 1 - t;
            return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
        }
    }

    private static SampleMotion ReadMotionObject(XElement frame, XElement element, int duration,
        string location, List<FlashImportDiagnostic> diagnostics)
    {
        var core = Child(Child(frame, "motionObjectXML"), "AnimationCore")
            ?? throw Failure(location, "Missing motion AnimationCore.");
        var ticks = Number(core, "duration", duration * 1000, 1, 100_000_000);
        var properties = new Dictionary<string, (MotionKey[] Keys, bool Mapped)>(StringComparer.Ordinal);
        var unsupported = new HashSet<string>(StringComparer.Ordinal);
        var keyCount = 0;
        var strength = 0f;
        var maps = Children(core, "TimeMap").Take(2).ToArray();
        if (maps.Length == 1 && Text(maps[0], "type", "") == "Quadratic")
            strength = Number(maps[0], "strength", 0, -100, 100) / 100;
        else if (maps.Length > 0) unsupported.Add("TimeMap");
        if (Child(Child(core, "metadata"), "Settings") is { } settings && Boolean(settings, "orientToPath", false))
            unsupported.Add("orientToPath");
        foreach (var property in core.Descendants().Where(p => p.Name.LocalName == "Property"))
        {
            if (!Boolean(property, "enabled", true)) continue;
            var id = Required(property, "id");
            if (id is not ("Motion_X" or "Motion_Y" or "Rotation_Z" or "Scale_X" or "Scale_Y"
                or "Skew_X" or "Skew_Y" or "Brightness_Amount" or "Alpha_Amount"))
            {
                if (unsupported.Count < 16) unsupported.Add(id);
                continue;
            }
            var keys = new List<MotionKey>();
            foreach (var key in Children(property, "Keyframe"))
            {
                if (++keyCount > MaximumStateKeys) throw Failure(location, "Motion object key budget exceeded.");
                var time = Number(key, "timevalue", 0, 0, ticks);
                Vector2 ReadPoint(string attribute)
                {
                    var pair = Required(key, attribute).Split(',');
                    if (pair.Length != 2
                        || !float.TryParse(pair[0], NumberStyles.Float, Invariant, out var x)
                        || !float.TryParse(pair[1], NumberStyles.Float, Invariant, out var y)
                        || !float.IsFinite(x) || !float.IsFinite(y) || Math.Abs(x) > ticks || Math.Abs(y) > 100_000)
                        throw Failure(location, "Invalid motion key point: " + attribute);
                    return new Vector2(time + x, y);
                }
                var point = ReadPoint("anchor");
                var previous = key.Attribute("previous") != null ? ReadPoint("previous") : point;
                var next = key.Attribute("next") != null ? ReadPoint("next") : point;
                if (point.X < 0 || point.X > ticks || keys.Count > 0 && point.X <= keys[^1].Anchor.X)
                    throw Failure(location, "Unordered motion key times.");
                if (keys.Count > 0 && (keys[^1].Next.X < keys[^1].Anchor.X || keys[^1].Next.X > point.X
                    || previous.X < keys[^1].Anchor.X || previous.X > point.X))
                    throw Failure(location, "Motion key time handles leave the sampled interval.");
                keys.Add(new(point, previous, next));
            }
            if (keys.Count == 0 || !properties.TryAdd(id, (keys.ToArray(), !Boolean(property, "ignoreTimeMap", false))))
                throw Failure(location, "Missing or duplicate motion property: " + id);
        }
        if (properties.Count == 0) throw Failure(location, "The motion object has no supported keyframes.");
        if (unsupported.Count > 0)
            diagnostics.Add(new("motion-channels-omitted", location, AnimationMessage(
                "These motion properties are not sampled: ", "未采样以下运动属性：") + string.Join(", ", unsupported)));
        diagnostics.Add(new("motion-object-baked", location, AnimationMessage(
            "Motion curves are sampled into editable frame states. Check the pivot, easing and transforms.",
            "对象运动曲线已采样为可编辑的逐帧状态，请复核变换中心、缓动和位姿。")));
        var pivot = MotionPivot(element);
        return (basis, _, sample, _, _) =>
        {
            var time = ticks * sample / duration;
            var last = ticks * (duration - 1) / duration;
            var mapped = last == 0 ? 0 : time + strength * time * (1 - time / last);
            float Value(string id, float fallback = 0) => properties.TryGetValue(id, out var channel)
                ? SampleCurve(channel.Keys, channel.Mapped ? mapped : time) : fallback;
            float Delta(string id) => properties.TryGetValue(id, out var channel)
                ? Value(id) - channel.Keys[0].Anchor.Y : 0;
            float Scale(string id, float initial)
            {
                if (!properties.TryGetValue(id, out var channel)) return initial;
                var first = channel.Keys[0].Anchor.Y;
                return MathF.Abs(first) < 0.0001f ? Value(id) / 100 : initial * Value(id) / first;
            }
            var state = basis with
            {
                RotationZ = basis.RotationZ + Delta("Rotation_Z"),
                ScaleX = Scale("Scale_X", basis.ScaleX), ScaleY = Scale("Scale_Y", basis.ScaleY),
                SkewX = basis.SkewX + Delta("Skew_X"), SkewY = basis.SkewY + Delta("Skew_Y")
            };
            if (Math.Abs(state.ScaleX) > 1000 || Math.Abs(state.ScaleY) > 1000
                || Math.Abs(state.SkewX) >= 90 || Math.Abs(state.SkewY) >= 90)
                throw Failure(location, "Motion transform exceeds supported scale/skew limits.");
            var color = basis.Filters.ColorTransform;
            if (properties.ContainsKey("Brightness_Amount"))
                color = SymbolFlashColorTransform.FromBrightness(Value("Brightness_Amount") / 100);
            if (properties.ContainsKey("Alpha_Amount"))
                color = (color.Enabled ? color : SymbolFlashColorTransform.Identity)
                    with { AlphaMultiplier = Value("Alpha_Amount") / 100 };
            if (!color.IsValid) throw Failure(location, "Invalid motion color transform.");
            var offset = PivotOffset(basis, pivot) - PivotOffset(state, pivot);
            return state with { X = basis.X + VectorUnits.FromPixels(Delta("Motion_X")) + offset.X,
                Y = basis.Y + VectorUnits.FromPixels(Delta("Motion_Y")) + offset.Y,
                Filters = basis.Filters with { ColorTransform = color } };
        };
    }
}
