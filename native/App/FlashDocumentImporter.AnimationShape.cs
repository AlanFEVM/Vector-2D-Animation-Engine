using System.Drawing;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    // Authoring primitives have a single paint per channel. Express their
    // outline as the same twip edge stream used for ordinary Flash shapes.
    private static void ExpandAnimationPrimitive(XElement item, string location, List<FlashImportDiagnostic> diagnostics)
    {
        var ns = item.Name.Namespace;
        var kind = item.Name.LocalName;
        var x = Number(item, "x", 0);
        var y = Number(item, "y", 0);
        var w = Number(item, "objectWidth", 0, 0);
        var h = Number(item, "objectHeight", 0, 0);
        if (w <= 0 || h <= 0) throw Failure(location, "Invalid primitive bounds.");
        var fill = Child(item, "fill");
        var stroke = Child(item, "stroke");
        var path = new StringBuilder();
        void Point(char command, double px, double py)
        {
            path.Append(command).Append((20 * px).ToString("0.########", Invariant))
                .Append(' ').Append((20 * py).ToString("0.########", Invariant));
        }
        void Arc(double cx, double cy, double rx, double ry, double start, double sweep, char move)
        {
            // Intersect endpoint tangents for each quadratic control. Use
            // exact cardinal endpoints to join closed rings and adjacent lines.
            static double Clean(double value) => Math.Abs(value) < 1e-12 ? 0 : value;
            void At(char command, double angle, double scale = 1) => Point(command,
                cx + rx * Clean(Math.Cos(angle)) * scale, cy + ry * Clean(Math.Sin(angle)) * scale);
            var pieces = (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 16));
            At(move, start);
            var step = sweep / pieces;
            for (var i = 0; i < pieces; i++)
            {
                At('[', start + (i + .5) * step, 1 / Math.Cos(step / 2));
                At(' ', start + (i + 1) * step);
            }
        }
        if (kind == "DOMOvalObject")
        {
            var a = Number(item, "startAngle", 0, -360, 360);
            var b = Number(item, "endAngle", 360, -360, 360);
            var start = a * (Math.PI / 180);
            var span = ((double)b - a + 720) % 360;
            var complete = span == 0;
            var sweep = complete ? Math.Tau : span * Math.PI / 180;
            var closed = complete || Boolean(item, "closePath", true);
            var radius = Number(item, "innerRadius", 0, 0, 100) / 100d;
            var rx = w / 2d; var ry = h / 2d;
            var cx = x + rx; var cy = y + ry;
            Arc(cx, cy, rx, ry, start, sweep, '!');
            if (radius > 0)
                Arc(cx, cy, rx * radius, ry * radius, start + sweep, -sweep, !complete && closed ? '|' : '!');
            else if (!complete && closed) Point('|', cx, cy);
            if (!complete && closed) Point('|', cx + rx * Math.Cos(start), cy + ry * Math.Sin(start));
            if (!closed && fill is not null) throw Failure(location, "An open oval with fill needs visual conversion.");
        }
        else
        {
            var right = (double)x + w; var bottom = (double)y + h;
            var tl = Number(item, "topLeftRadius", 0);
            var fallback = Boolean(item, "lockFlag", true) ? tl : 0;
            var tr = Number(item, "topRightRadius", fallback);
            var br = Number(item, "bottomRightRadius", fallback);
            var bl = Number(item, "bottomLeftRadius", fallback);
            var max = Math.Min(w, h) / 2;
            tl = Math.Clamp(tl, -max, max); tr = Math.Clamp(tr, -max, max);
            br = Math.Clamp(br, -max, max); bl = Math.Clamp(bl, -max, max);
            Point('!', x + (double)Math.Abs(tl), y);
            void Corner(double px, double py, float radius, int quadrant)
            {
                if (radius == 0) { Point('|', px, py); return; }
                var angle = quadrant * (Math.PI / 2);
                if (radius > 0)
                    Arc(px + (quadrant is 1 or 2 ? -radius : radius), py + (quadrant < 2 ? radius : -radius),
                        radius, radius, angle - Math.PI, Math.PI / 2, '|');
                else
                    Arc(px, py, -radius, -radius, angle + Math.PI / 2, -Math.PI / 2, '|');
            }
            Corner(right, y, tr, 1);
            Corner(right, bottom, br, 2);
            Corner(x, bottom, bl, 3);
            Corner(x, y, tl, 0);
        }
        var edge = new XElement(ns + "Edge", new XAttribute("edges", path.ToString()));
        void Wrap(XElement? paint, string list, string style, string channel)
        {
            if (paint is null) return;
            var values = paint.Elements().Take(2).ToArray();
            if (values.Length != 1) throw Failure(location, "Invalid Flash primitive paint.");
            paint.ReplaceWith(new XElement(ns + list, new XElement(ns + style, new XAttribute("index", 1), values[0])));
            edge.SetAttributeValue(channel, 1);
        }
        Wrap(fill, "fills", "FillStyle", "fillStyle1");
        Wrap(stroke, "strokes", "StrokeStyle", "strokeStyle");
        item.Name = ns + "DOMShape";
        item.Add(new XElement(ns + "edges", edge));
        diagnostics.Add(new("primitive-converted", location, AnimationMessage(
            $"{kind} uses vector paths. Curved portions use quadratic approximations.",
            $"{kind} 已转为矢量路径，曲线部分使用二次贝塞尔曲线近似。")));
    }

    private sealed partial class ImportBuilder
    {
        // Match the actual rendered edge streams by style and contour, including
        // their direction. Authoring hints alone cannot establish this pairing.
        private bool TryBakeShapeAnimation(DrawingObjectDefinition target, int layer, string trackId,
            XElement[] frames, int index, int start, int end, int duration, string location)
        {
            if (index + 1 == frames.Length || Integer(frames[index + 1], "index", 0, 0, MaximumFrameCount - 1) != end)
                return false;
            var a = Children(Child(frames[index], "elements")).Take(2).ToArray();
            var b = Children(Child(frames[index + 1], "elements")).Take(2).ToArray();
            if (a.Length != 1 || b.Length != 1 || a[0].Name.LocalName != "DOMShape" || b[0].Name != a[0].Name) return false;
            var nodes = a[0].Descendants().ToArray();
            var next = b[0].Descendants().ToArray();
            if (nodes.Length != next.Length) return false;
            var streams = new Dictionary<int, (List<EdgeRun> A, List<EdgeRun> B)>();
            int sourceCount = 0, targetCount = 0;
            for (var i = 0; i < nodes.Length; i++)
            {
                var first = nodes[i]; var last = next[i];
                if (first.Name != last.Name) return false;
                foreach (var key in new[] { "index", "fillStyle0", "fillStyle1", "strokeStyle", "bitmapPath" })
                    if ((string?)first.Attribute(key) != (string?)last.Attribute(key)) return false;
                if (first.Name.LocalName != "Edge") continue;
                if (first.Attribute("edges") is null && last.Attribute("edges") is null) continue;
                if (first.Attribute("edges") is null || last.Attribute("edges") is null) return false;
                var from = ParseEdge(first.Attribute("edges")!.Value, location, ref sourceCount);
                var to = ParseEdge(last.Attribute("edges")!.Value, location, ref targetCount);
                if (from.Count != to.Count) return false;
                for (var j = 0; j < from.Count; j++)
                    if (from[j].Segments.Count != to[j].Segments.Count
                        || (from[j].Start == from[j].End) != (to[j].Start == to[j].End)) return false;
                streams.Add(i, (from, to));
            }
            if (streams.Count == 0) return false;
            if ((long)sourceCount * (end - start) > MaximumShapeSegments)
                throw Failure(location, "Sampled shape geometry exceeds the bounded parsing budget.");
            var acceleration = Number(frames[index], "acceleration", Number(frames[index], "tweenEasing", 0, -100, 100), -100, 100) / 100;
            for (var sample = start; sample < end; sample++)
            {
                var progress = (sample - start) / (float)(end - start);
                progress += acceleration * progress * (1 - progress);
                var shape = sample == start ? a[0] : CopySampledShape(a[0]);
                if (sample > start)
                {
                    var output = shape.Descendants().ToArray();
                    for (var i = 0; i < output.Length; i++)
                    {
                        var node = output[i];
                        void Mix(string key, float fallback)
                        {
                            if (nodes[i].Attribute(key) == null && next[i].Attribute(key) == null) return;
                            var x = Number(nodes[i], key, fallback);
                            var y = Number(next[i], key, fallback);
                            node.SetAttributeValue(key, Format(float.Lerp(x, y, progress)));
                        }
                        switch (node.Name.LocalName)
                        {
                            case "Edge" when streams.TryGetValue(i, out var pair):
                                node.SetAttributeValue("edges", InterpolateEdges(pair.A, pair.B, progress, location));
                                break;
                            case "Matrix":
                                Mix("a", 1); Mix("b", 0); Mix("c", 0); Mix("d", 1); Mix("tx", 0); Mix("ty", 0);
                                break;
                            case "SolidStroke":
                                Mix("weight", 1);
                                break;
                            case "SolidColor" or "GradientEntry":
                                Mix("alpha", 1);
                                Mix("ratio", 0);
                                var rgb1 = int.Parse(ColorHex(nodes[i], location)[1..], NumberStyles.HexNumber, Invariant);
                                var rgb2 = int.Parse(ColorHex(next[i], location)[1..], NumberStyles.HexNumber, Invariant);
                                int Channel(int shift) => (int)MathF.Round(float.Lerp(rgb1 >> shift & 255, rgb2 >> shift & 255, progress));
                                node.SetAttributeValue("color", $"#{Channel(16):X2}{Channel(8):X2}{Channel(0):X2}");
                                break;
                        }
                    }
                }
                target.Scene.EditFrame = sample;
                target.Scene.Timeline.InsertBlankKeyframe(trackId, sample);
                AddElement(target, layer, shape, Matrix3x2.Identity, sample, sample + 1, location, null, 0);
            }
            if (end < duration) target.Scene.Timeline.InsertBlankKeyframe(trackId, end);
            diagnostics.Add(new("shape-motion-baked", location, AnimationMessage(
                "Matched contours and paints were sampled as editable keys. Flash shape hints and custom easing may differ.",
                "同构轮廓和填色已采样为逐帧关键帧，Flash 形状提示和自定义缓动可能有差异。")));
            return true;
        }

        private static string InterpolateEdges(List<EdgeRun> from, List<EdgeRun> to, float progress, string location)
        {
            var result = new StringBuilder();
            void Point(PointF p, PointF q)
            {
                result.Append((20 * float.Lerp(p.X, q.X, progress)).ToString("0.########", Invariant))
                    .Append(' ').Append((20 * float.Lerp(p.Y, q.Y, progress)).ToString("0.########", Invariant)).Append(' ');
            }
            static PointF Control(EdgeSegment s) => s.Control ?? new PointF((s.Start.X + s.End.X) / 2, (s.Start.Y + s.End.Y) / 2);
            for (var i = 0; i < from.Count; i++)
            {
                result.Append('!');
                Point(from[i].Start, to[i].Start);
                for (var j = 0; j < from[i].Segments.Count; j++)
                {
                    var a = from[i].Segments[j]; var b = to[i].Segments[j];
                    if (a.Control != null || b.Control != null)
                    {
                        result.Append('[');
                        Point(Control(a), Control(b));
                    }
                    else result.Append('|');
                    Point(a.End, b.End);
                    if (result.Length > 4 * 1024 * 1024) throw Failure(location, "Edge stream exceeds size limit.");
                }
            }
            return result.ToString();
        }
    }
}
