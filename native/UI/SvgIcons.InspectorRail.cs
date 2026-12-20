using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal static partial class SvgIcons
{
    private static void DrawInspectorRailIcon(Graphics g, SvgIconKind kind, RectangleF r, Pen pen, Brush fill, Brush solidFill)
    {
        PointF PointAt(float x, float y) => P(r, x, y);
        RectangleF Box(float x, float y, float width, float height) => Rect(r, x, y, width, height);

        switch (kind)
        {
            case SvgIconKind.InspectorSettings:
                foreach (var (x, y) in new[] { (15, 5), (8, 12), (15, 19) })
                {
                    g.DrawLine(pen, PointAt(2, y), PointAt(x - 2.5f, y));
                    g.DrawLine(pen, PointAt(x + 2.5f, y), PointAt(22, y));
                    var knob = Box(x - 2.5f, y - 2.5f, 5, 5);
                    g.FillEllipse(fill, knob);
                    g.DrawEllipse(pen, knob);
                }
                break;
            case SvgIconKind.InspectorObject:
            {
                PointF[] tag = [PointAt(3, 3), PointAt(12, 3), PointAt(22, 13), PointAt(13, 22), PointAt(3, 12)];
                g.FillPolygon(fill, tag);
                g.DrawPolygon(pen, tag);
                g.DrawEllipse(pen, Box(6.5f, 6.5f, 3, 3));
                break;
            }
            case SvgIconKind.InspectorTools:
            {
                using var wrench = new GraphicsPath();
                wrench.AddLines([PointAt(3, 6), PointAt(7, 10), PointAt(10, 7), PointAt(6, 3)]);
                wrench.AddBezier(PointAt(6, 3), PointAt(11, 1), PointAt(16, 5), PointAt(14, 11));
                wrench.AddLine(PointAt(14, 11), PointAt(21, 18));
                wrench.AddBezier(PointAt(21, 18), PointAt(23, 20), PointAt(20, 23), PointAt(18, 21));
                wrench.AddLine(PointAt(18, 21), PointAt(11, 14));
                wrench.AddBezier(PointAt(11, 14), PointAt(5, 16), PointAt(1, 11), PointAt(3, 6));
                wrench.CloseFigure();
                g.FillPath(fill, wrench);
                g.DrawPath(pen, wrench);
                break;
            }
            case SvgIconKind.InspectorProperties:
                g.FillRectangle(fill, Box(4, 2, 5, 20));
                DrawRectangle(g, pen, Box(4, 2, 16, 20));
                foreach (var y in new[] { 7, 12, 17 })
                {
                    g.FillEllipse(solidFill, Box(6.5f, y - 1, 2, 2));
                    g.DrawLine(pen, PointAt(11, y), PointAt(16.5f, y));
                }
                break;
            case SvgIconKind.InspectorPhysics:
            {
                var center = PointAt(12, 12);
                using var orbit = new GraphicsPath();
                orbit.AddEllipse(Box(0.5f, 7.5f, 23, 9));
                using var rotation = new Matrix();
                rotation.RotateAt(45, center);
                orbit.Transform(rotation);
                g.FillPath(fill, orbit);
                g.DrawPath(pen, orbit);
                rotation.Reset();
                rotation.RotateAt(90, center);
                orbit.Transform(rotation);
                g.DrawPath(pen, orbit);
                g.FillEllipse(solidFill, Box(10, 10, 4, 4));
                break;
            }
            case SvgIconKind.InspectorCamera:
            {
                var body = Box(2, 10, 13, 11);
                g.FillRectangle(fill, body);
                DrawRectangle(g, pen, body);
                g.DrawPolygon(pen, [PointAt(15, 14), PointAt(22, 11), PointAt(22, 20), PointAt(15, 17)]);
                g.DrawEllipse(pen, Box(3, 3, 7, 7));
                g.DrawEllipse(pen, Box(11, 5, 5, 5));
                break;
            }
            case SvgIconKind.InspectorScene:
                g.FillEllipse(fill, Box(7.5f, 2, 9, 20));
                g.DrawEllipse(pen, Box(2, 2, 20, 20));
                g.DrawEllipse(pen, Box(7.5f, 2, 9, 20));
                g.DrawLine(pen, PointAt(2, 12), PointAt(22, 12));
                break;
            case SvgIconKind.InspectorColor:
            {
                using var palette = new GraphicsPath();
                palette.AddBezier(PointAt(12, 22), PointAt(6, 22), PointAt(2, 18), PointAt(2, 12));
                palette.AddBezier(PointAt(2, 12), PointAt(2, 6), PointAt(7, 2), PointAt(12, 2));
                palette.AddBezier(PointAt(12, 2), PointAt(24, 2), PointAt(25, 15), PointAt(17, 15));
                palette.AddBezier(PointAt(17, 15), PointAt(9, 15), PointAt(17, 22), PointAt(12, 22));
                palette.CloseFigure();
                g.FillPath(fill, palette);
                g.DrawPath(pen, palette);
                foreach (var (x, y) in new[] { (7, 12), (11, 7), (17, 9) })
                    g.FillEllipse(solidFill, Box(x - 1.5f, y - 1.5f, 3, 3));
                break;
            }
        }
    }
}
