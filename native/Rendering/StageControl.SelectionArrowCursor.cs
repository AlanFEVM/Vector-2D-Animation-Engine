using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    internal enum SelectionArrowCursorFeedback
    {
        None,
        Move,
        Rotate,
        Bend,
        Node,
        Insert,
        ScaleHorizontal,
        ScaleVertical,
        ScaleDiagonalDown,
        ScaleDiagonalUp,
        Crosshair,
        Caret,
        PanHand,
        PanHandGrab,
        TransformRotate,
        TransformSkew,
        TransformPivot
    }

    /// <summary>
    /// 十字线、I 型等无箭头尖的光标把热区放在图标中心。
    /// </summary>
    private static bool UsesCenteredHotspot(SelectionArrowCursorFeedback feedback) =>
        IsScaleArrowFeedback(feedback)
            || feedback is SelectionArrowCursorFeedback.TransformSkew
                or SelectionArrowCursorFeedback.TransformPivot
                or SelectionArrowCursorFeedback.Crosshair or SelectionArrowCursorFeedback.Caret
                or SelectionArrowCursorFeedback.PanHand or SelectionArrowCursorFeedback.PanHandGrab;

    // 平移光标使用同一套手形图标：按住时张开，拖动中握紧。两枚图标共用填充色与描边宽度。
    private const string PanHandPath =
        "M61.8192 515.968l0.576 1.024c9.088 19.2 49.216 100.096 134.4 270.016a546.048 546.048 0 0 0 156.928 203.968A152.768 152.768 0 0 0 435.3232 1024h253.44a198.4 198.4 0 0 0 122.496-42.816 329.152 329.152 0 0 0 88.768-113.408 869.76 869.76 0 0 0 72.832-380.8V309.952A108.8 108.8 0 0 0 865.2752 202.88h-3.328a101.184 101.184 0 0 0-37.824 8.576l-4.096 1.856v-55.68A106.624 106.624 0 0 0 713.5312 51.2a103.744 103.744 0 0 0-50.816 12.8l-2.752 1.472L658.5552 62.656a106.176 106.176 0 0 0-193.728 0l-1.28 2.816L460.7952 64a104.704 104.704 0 0 0-50.752-12.8 106.688 106.688 0 0 0-106.56 106.432v353.984l-58.112-101.248a104.384 104.384 0 0 0-64-50.88 102.4 102.4 0 0 0-78.08 10.688 114.24 114.24 0 0 0-41.472 145.792zM133.7552 424.576a40 40 0 0 1 30.848-4.16 43.2 43.2 0 0 1 26.496 21.184l79.04 137.408c14.912 27.136 32 40.896 50.24 40.896a65.28 65.28 0 0 0 9.984-1.088c22.016-5.632 33.344-27.072 33.344-64v-395.52a45.248 45.248 0 1 1 90.432 0v329.344a30.976 30.976 0 0 0 31.168 28.992 30.336 30.336 0 0 0 30.72-30.656V107.072a45.248 45.248 0 0 1 45.184-45.184 45.824 45.824 0 0 1 45.248 45.184v379.904a30.656 30.656 0 1 0 61.312 0V157.632a45.248 45.248 0 0 1 90.432 0V537.6a30.656 30.656 0 1 0 61.312 0V309.952a45.248 45.248 0 0 1 90.432 0v177.6a814.848 814.848 0 0 1-66.304 353.728 188.992 188.992 0 0 1-156.544 122.496H435.3232a117.568 117.568 0 0 1-52.864-25.216 493.696 493.696 0 0 1-132.288-177.6 32560.768 32560.768 0 0 1-127.296-256l-6.848-13.888-0.704-1.984A52.096 52.096 0 0 1 133.7552 424.576z";

    private const string PanHandGrabPath =
        "M397.354667 949.333333h262.272q77.781333 0 140.373333-56.746666 42.837333-39.082667 74.581333-102.357334 74.752-149.333333 74.752-390.058666v-6.485334q0-44.288-30.890666-76.672-31.402667-32.981333-75.392-32.981333-28.501333 0-50.176 10.538667V237.568q0-44.245333-31.274667-76.373333-31.573333-32.426667-75.690667-32.426667-34.645333 0-57.088 16.298667-9.557333-26.154667-29.056-44.074667-28.672-26.325333-70.4-26.325333-41.642667 0-70.314666 26.325333-18.773333 17.194667-28.288 41.941333-25.898667-22.698667-74.581334-22.698666-50.773333 0-86.314666 36.693333-33.834667 34.986667-33.834667 80.597333v51.157334q-19.541333-1.493333-39.253333 1.408-29.013333 4.864-46.08 14.506666-77.866667 43.52-75.989334 147.2 1.749333 97.749333 81.066667 255.701334 39.168 78.378667 82.56 132.693333 30.976 39.850667 70.997333 70.826667 24.704 18.901333 53.674667 30.293333 15.445333 6.186667 32 7.850667h0.170667l2.133333 0.170666z m345.045333-126.037333q-35.413333 34.005333-69.418667 42.922667-40.362667 10.581333-125.141333 8.704-10.752-0.256-14.549333-0.256l-14.08 0.128q-78.378667 0.938667-116.821334-8.576-22.101333-5.546667-51.925333-28.501334l-1.536-1.194666q-14.250667-10.666667-36.608-40.021334-8.32-10.965333-13.141333-17.066666-36.736-45.866667-64.64-101.802667-73.642667-146.901333-75.050667-222.677333v-1.92q-0.768-43.392 6.314667-55.978667 4.352-7.808 16.512-15.445333 15.189333-9.642667 30.464-8.746667 16.64 1.024 23.296 1.92l0.213333 98.005333q0 37.248 12.8 53.248l0.170667 0.170667 0.128 0.170667q6.954667 7.936 16.938666 11.221333 6.826667 2.602667 17.322667 1.28 16.213333-2.005333 23.466667-14.037333 9.642667-16.042667 8.533333-54.016l-0.085333-2.304v-222.293334q0.042667-19.456 14.08-33.066666 14.08-13.653333 33.749333-13.141334h0.256q22.442667 0 34.56 11.008 11.093333 10.112 11.093333 27.434667v164.138667q0 15.658667 10.794667 26.026666 10.922667 10.410667 28.16 10.410667 17.536 0 28.074667-12.373333 9.258667-10.752 9.258666-26.24V312.789333l-0.042666-10.666666q-0.213333-48.085333 2.048-80.938667l0.128-1.450667q1.066667-17.408 3.882666-27.477333 1.664-5.717333 7.253334-13.824l0.938666-1.365333q13.653333-19.669333 33.493334-19.669334 14.72 0 26.026666 16.938667 11.562667 17.194667 11.562667 37.290667V212.181333q3.072 56.234667 3.072 82.773334l-0.384 105.386666q-0.085333 17.066667 12.032 29.013334t29.013333 11.690666q18.56 0 29.952-13.354666 9.813333-11.52 9.813334-27.264V242.602667q0-18.602667 7.893333-28.330667 7.68-9.514667 23.509333-9.514667 15.616 0 24.405334 11.221334 8.96 11.392 8.96 30.293333V452.266667q0 15.829333 8.149333 27.306666 10.581333 14.72 29.738667 14.72 19.114667 0 29.909333-14.634666 8.490667-11.52 8.490667-27.392V406.485333q0-17.024 13.909333-30.293333 14.208-13.482667 32.981333-13.482667 15.616 0 20.906667 8.362667 5.205333 8.192 5.205333 29.098667v6.314666q0 112.64-13.226666 186.496-13.525333 75.818667-46.208 140.970667-26.325333 52.352-60.245334 83.285333-2.005333 1.834667-6.4 6.058667z";

    private const int PanHandRenderPixels = 256;
    // 手形图标按比例缩到 17 个图标单位并居中，视觉大小与箭头光标一致。
    private const float PanHandInset = 7.5f;

    // 取原始路径的手形外轮廓作为白色底板，白色填充 + 原始黑色线条。
    private static readonly string PanHandSilhouettePath = PanHandPath[..(PanHandPath.IndexOf('z') + 1)];
    private static readonly string PanHandGrabSilhouettePath = PanHandGrabPath[..(PanHandGrabPath.IndexOf('z') + 1)];

    /// <summary>
    /// 双向箭头光标没有箭头尖，热区落在图标中心，与系统缩放光标一致。
    /// </summary>
    private static bool IsScaleArrowFeedback(SelectionArrowCursorFeedback feedback) =>
        feedback is SelectionArrowCursorFeedback.ScaleHorizontal
            or SelectionArrowCursorFeedback.ScaleVertical
            or SelectionArrowCursorFeedback.ScaleDiagonalDown
            or SelectionArrowCursorFeedback.ScaleDiagonalUp;

    private readonly Dictionary<(bool WhiteArrow, SelectionArrowCursorFeedback Feedback, int AngleBucket),
        (Cursor Cursor, FillCursorHandle Handle)> _selectionArrowCursors = [];
    private int _selectionArrowCursorDpi;

    private static bool IsDirectionalCursor(SelectionArrowCursorFeedback feedback) =>
        IsScaleArrowFeedback(feedback)
        || feedback is SelectionArrowCursorFeedback.TransformRotate or SelectionArrowCursorFeedback.TransformSkew;

    private const float CursorAngleStepDegrees = 15f;
    private const int CursorAngleBuckets = 24;

    /// <summary>
    /// 方向光标需要跟随变换框旋转，按固定角度分档缓存，避免任意角度生成过多光标。
    /// </summary>
    private static int CursorAngleBucket(SelectionArrowCursorFeedback feedback, float angleDegrees)
    {
        if (!IsDirectionalCursor(feedback)) return 0;
        var bucket = (int)MathF.Round(angleDegrees / CursorAngleStepDegrees) % CursorAngleBuckets;
        return bucket < 0 ? bucket + CursorAngleBuckets : bucket;
    }

    internal Cursor SelectionArrowCursorFor(
        bool whiteArrow, SelectionArrowCursorFeedback feedback, float angleDegrees = 0f)
    {
        if (_selectionArrowCursorDpi != DeviceDpi)
        {
            DisposeSelectionArrowCursors();
            _selectionArrowCursorDpi = DeviceDpi;
        }
        var bucket = CursorAngleBucket(feedback, angleDegrees);
        var key = (whiteArrow, feedback, bucket);
        if (!_selectionArrowCursors.TryGetValue(key, out var entry))
        {
            entry = CreateSelectionArrowCursor(
                whiteArrow, feedback, DeviceDpi, bucket * CursorAngleStepDegrees);
            _selectionArrowCursors.Add(key, entry);
        }
        return entry.Cursor;
    }

    internal static (Cursor Cursor, FillCursorHandle Handle) CreateSelectionArrowCursor(
        bool whiteArrow, SelectionArrowCursorFeedback feedback, int dpi, float angleDegrees = 0f)
    {
        using var bitmap = CreateSelectionArrowCursorBitmap(whiteArrow, feedback, dpi, angleDegrees);
        var scale = bitmap.Width / 32f;
        var hotspot = UsesCenteredHotspot(feedback)
            ? new Point(bitmap.Width / 2, bitmap.Height / 2)
            : new Point((int)MathF.Round(4f * scale), (int)MathF.Round(2f * scale));
        var cursor = CreateSystemCursor(bitmap, hotspot, out var handle);
        return (cursor, handle);
    }

    internal static Bitmap CreateSelectionArrowCursorBitmap(
        bool whiteArrow, SelectionArrowCursorFeedback feedback, int dpi, float angleDegrees = 0f)
    {
        var size = Math.Clamp((int)MathF.Round(32f * dpi / 96f), 32, 128);
        using var supersampled = RenderSelectionArrowCursorBitmap(whiteArrow, feedback, size * 4, angleDegrees);
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            graphics.DrawImage(supersampled, new Rectangle(0, 0, size, size),
                0, 0, supersampled.Width, supersampled.Height, GraphicsUnit.Pixel, attributes);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static void DrawTransformCursor(
        Graphics graphics, bool whiteArrow, SelectionArrowCursorFeedback feedback, float angleDegrees)
    {
        graphics.TranslateTransform(16f, 16f);
        graphics.RotateTransform(angleDegrees);
        var ink = whiteArrow ? Color.White : Color.Black;
        var halo = whiteArrow ? Color.Black : Color.White;
        using var path = new GraphicsPath();
        if (feedback == SelectionArrowCursorFeedback.TransformPivot)
        {
            path.AddEllipse(-6, -6, 12, 12);
            for (var sign = -1; sign <= 1; sign += 2)
            {
                path.StartFigure();
                path.AddLine(sign * 3, 0, sign * 11, 0);
                path.StartFigure();
                path.AddLine(0, sign * 3, 0, sign * 11);
            }
            using var border = new Pen(halo, 4f);
            using var ticks = new Pen(ink, 1.8f);
            graphics.DrawPath(border, path);
            graphics.DrawPath(ticks, path);
            return;
        }

        // Match the span and stem of the existing resize cursor at every DPI.
        const float tip = ScaleArrowHalfLength;
        const float neck = tip - ScaleArrowHeadLength;
        const float row = 2.7f;
        const float outer = row + ScaleArrowShaftHalfThickness;
        const float inner = row - ScaleArrowShaftHalfThickness;
        for (var sign = -1; sign <= 1; sign += 2)
        {
            path.AddPolygon(new PointF[]
            {
                new(-tip * sign, -outer * sign), new(neck * sign, -outer * sign),
                new(neck * sign, -2 * row * sign), new(tip * sign, -row * sign),
                new(neck * sign, 0), new(neck * sign, -inner * sign), new(-tip * sign, -inner * sign)
            });
        }
        using var outline = new Pen(halo, 1.2f) { LineJoin = LineJoin.Round };
        graphics.FillPath(whiteArrow ? Brushes.White : Brushes.Black, path);
        graphics.DrawPath(outline, path);
    }

    private static void DrawActionPointer(
        Graphics graphics, bool whiteArrow, SelectionArrowCursorFeedback feedback, float angleDegrees)
    {
        // Keep the tip on the ordinary pointer's hotspot. Only the badge turns.
        PointF[] triangle = [new(4, 2), new(4, 13), new(7, 9.5f), new(11.5f, 9)];
        using var edge = new Pen(whiteArrow ? Color.Black : Color.White, 1.2f) { LineJoin = LineJoin.Round };
        graphics.FillPolygon(whiteArrow ? Brushes.White : Brushes.Black, triangle);
        graphics.DrawPolygon(edge, triangle);

        graphics.TranslateTransform(15f, 21f);
        using var mark = new GraphicsPath();
        using var head = new GraphicsPath();
        switch (feedback)
        {
            case SelectionArrowCursorFeedback.Move:
                for (var i = 0; i < 4; i++)
                {
                    var dx = i switch { 0 => 1, 1 => -1, _ => 0 };
                    var dy = i switch { 2 => 1, 3 => -1, _ => 0 };
                    mark.StartFigure();
                    mark.AddLine(0, 0, dx * 6, dy * 6);
                    head.AddPolygon(new PointF[]
                    {
                        new(dx * 8, dy * 8), new(dx * 4 - dy * 2.5f, dy * 4 + dx * 2.5f),
                        new(dx * 4 + dy * 2.5f, dy * 4 - dx * 2.5f)
                    });
                }
                break;
            case SelectionArrowCursorFeedback.TransformRotate:
            case SelectionArrowCursorFeedback.Rotate:
                if (feedback == SelectionArrowCursorFeedback.TransformRotate)
                    graphics.RotateTransform(angleDegrees - 135f);
                mark.AddArc(-6, -6, 12, 12, 150, -285);
                head.AddPolygon(new PointF[] { new(-7, -1), new(-4.5f, -8), new(0, -3) });
                break;
            case SelectionArrowCursorFeedback.Node when whiteArrow:
                mark.AddLine(-6, 6, 5, -5);
                head.AddRectangle(new RectangleF(1, -7, 6, 6));
                break;
            case SelectionArrowCursorFeedback.Bend:
            case SelectionArrowCursorFeedback.Node:
                // The two lower-right marks share endpoints. Only the corner is rounded for bending.
                const float right = 1.5f, bottom = -0.5f, side = 8f;
                var radius = feedback == SelectionArrowCursorFeedback.Bend ? 5.5f : 0f;
                mark.AddLine(right - side, bottom, right - radius, bottom);
                if (radius > 0)
                {
                    var diameter = radius * 2;
                    mark.AddArc(right - diameter, bottom - diameter, diameter, diameter, 90, -90);
                }
                mark.AddLine(right, bottom - radius, right, bottom - side);
                break;
            case SelectionArrowCursorFeedback.Insert:
                mark.AddLine(-5, 0, 5, 0);
                mark.StartFigure();
                mark.AddLine(0, -5, 0, 5);
                break;
        }

        if (mark.PointCount == 0) return;

        // Outline the ink itself so the white rim also covers flat line ends.
        const float rim = 1f;
        var node = feedback == SelectionArrowCursorFeedback.Node;
        var join = node ? LineJoin.Miter : LineJoin.Round;
        using var stroke = new Pen(Color.Black, 1.65f) { LineJoin = join };
        // Preserve 90° corners but clip acute spikes inside the widened elbow.
        using var border = new Pen(Color.White, 2 * rim) { LineJoin = join, MiterLimit = 1.5f };
        mark.Widen(stroke, null, 0.05f);
        graphics.DrawPath(border, mark);
        if (head.PointCount > 0)
        {
            if (whiteArrow && node) border.Width += stroke.Width;
            graphics.DrawPath(border, head);
        }
        graphics.FillPath(Brushes.Black, mark);
        if (head.PointCount == 0) return;
        if (whiteArrow && node)
        {
            graphics.FillPath(Brushes.White, head);
            graphics.DrawPath(stroke, head);
        }
        else graphics.FillPath(Brushes.Black, head);
    }

    private static Bitmap RenderSelectionArrowCursorBitmap(
        bool whiteArrow, SelectionArrowCursorFeedback feedback, int size, float angleDegrees = 0f)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(Color.Transparent);
            graphics.ScaleTransform(size / 32f, size / 32f);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (feedback is SelectionArrowCursorFeedback.TransformSkew or SelectionArrowCursorFeedback.TransformPivot)
            {
                DrawTransformCursor(graphics, whiteArrow, feedback, angleDegrees);
                return bitmap;
            }
            if (IsScaleArrowFeedback(feedback))
            {
                DrawScaleArrowCursor(graphics, whiteArrow, feedback, angleDegrees);
                return bitmap;
            }
            if (feedback is SelectionArrowCursorFeedback.Crosshair or SelectionArrowCursorFeedback.Caret)
            {
                DrawUtilityCursor(graphics, whiteArrow, feedback);
                return bitmap;
            }
            if (feedback is SelectionArrowCursorFeedback.PanHand or SelectionArrowCursorFeedback.PanHandGrab)
            {
                DrawPanHandCursor(graphics, whiteArrow, feedback);
                return bitmap;
            }
            if (feedback != SelectionArrowCursorFeedback.None)
            {
                DrawActionPointer(graphics, whiteArrow, feedback, angleDegrees);
                return bitmap;
            }
            graphics.TranslateTransform(4f, 2f);
            graphics.ScaleTransform(0.75f, 0.75f);
            graphics.TranslateTransform(-4f, -2f);
            var pointer = SvgIcons.SelectionArrowPointer(new RectangleF(0, 0, 24, 24));
            var tip = pointer[0];
            var leftEdge = pointer[1];
            var tilt = MathF.Atan2(leftEdge.X - tip.X, leftEdge.Y - tip.Y) * 180f / MathF.PI;
            using var pointerRotation = new Matrix();
            pointerRotation.RotateAt(tilt - 5f, tip);
            pointerRotation.TransformPoints(pointer);
            using var pointerOutline = new Pen(whiteArrow ? Color.Black : Color.White, 1.4f) { LineJoin = LineJoin.Round };
            graphics.FillPolygon(whiteArrow ? Brushes.White : Brushes.Black, pointer);
            graphics.DrawPolygon(pointerOutline, pointer);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 用引擎自己的描边/填充风格绘制双向箭头，造型对齐系统缩放光标：
    /// 一根细杆加两端实心箭头，杆与箭头同色，外围一圈对比描边保证深浅底色都能看清。
    /// </summary>
    private static void DrawScaleArrowCursor(
        Graphics graphics,
        bool whiteArrow,
        SelectionArrowCursorFeedback feedback,
        float angleDegrees)
    {
        var center = new PointF(16f, 16f);
        var axis = feedback switch
        {
            SelectionArrowCursorFeedback.ScaleHorizontal => new PointF(1f, 0f),
            SelectionArrowCursorFeedback.ScaleVertical => new PointF(0f, 1f),
            SelectionArrowCursorFeedback.ScaleDiagonalDown => new PointF(DiagonalUnit, DiagonalUnit),
            _ => new PointF(DiagonalUnit, -DiagonalUnit)
        };
        // 变换框旋转后，箭头方向要跟着框的局部坐标轴走，否则箭头会指向错误的方向。
        var radians = angleDegrees * MathF.PI / 180f;
        var cos = MathF.Cos(radians);
        var sin = MathF.Sin(radians);
        axis = new PointF(axis.X * cos - axis.Y * sin, axis.X * sin + axis.Y * cos);
        var normal = new PointF(-axis.Y, axis.X);
        var tipStart = Along(center, axis, -ScaleArrowHalfLength);
        var tipEnd = Along(center, axis, ScaleArrowHalfLength);
        var baseStart = Along(center, axis, -ScaleArrowHalfLength + ScaleArrowHeadLength);
        var baseEnd = Along(center, axis, ScaleArrowHalfLength - ScaleArrowHeadLength);
        var outline = new[]
        {
            tipStart,
            Along(baseStart, normal, ScaleArrowHeadHalfWidth),
            Along(baseStart, normal, ScaleArrowShaftHalfThickness),
            Along(baseEnd, normal, ScaleArrowShaftHalfThickness),
            Along(baseEnd, normal, ScaleArrowHeadHalfWidth),
            tipEnd,
            Along(baseEnd, normal, -ScaleArrowHeadHalfWidth),
            Along(baseEnd, normal, -ScaleArrowShaftHalfThickness),
            Along(baseStart, normal, -ScaleArrowShaftHalfThickness),
            Along(baseStart, normal, -ScaleArrowHeadHalfWidth)
        };
        using var outlinePen = new Pen(whiteArrow ? Color.Black : Color.White, 1.2f) { LineJoin = LineJoin.Round };
        graphics.FillPolygon(whiteArrow ? Brushes.White : Brushes.Black, outline);
        graphics.DrawPolygon(outlinePen, outline);
    }

    /// <summary>
    /// 引擎自绘的十字线与文字 I 型光标：细杆加对比描边，与标记类光标保持同一风格，
    /// 让绘制类工具不再回落到系统光标。
    /// </summary>
    private static void DrawUtilityCursor(
        Graphics graphics,
        bool whiteArrow,
        SelectionArrowCursorFeedback feedback)
    {
        var strokeColor = whiteArrow ? Color.White : Color.Black;
        var haloColor = whiteArrow ? Color.Black : Color.White;
        using var halo = new Pen(haloColor, 3.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var stroke = new Pen(strokeColor, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        PointF[][] segments = feedback == SelectionArrowCursorFeedback.Crosshair
            ?
            [
                [new PointF(16f, 5f), new PointF(16f, 12.6f)],
                [new PointF(16f, 19.4f), new PointF(16f, 27f)],
                [new PointF(5f, 16f), new PointF(12.6f, 16f)],
                [new PointF(19.4f, 16f), new PointF(27f, 16f)]
            ]
            :
            [
                [new PointF(16f, 7f), new PointF(16f, 25f)],
                [new PointF(13f, 7f), new PointF(19f, 7f)],
                [new PointF(13f, 25f), new PointF(19f, 25f)]
            ];
        foreach (var segment in segments)
        {
            graphics.DrawLine(halo, segment[0], segment[1]);
        }
        foreach (var segment in segments)
        {
            graphics.DrawLine(stroke, segment[0], segment[1]);
        }
    }

    /// <summary>
    /// 平移手势的手形光标：先铺一层同形状的对比描边作为外发光，再叠上主体填充，
    /// 与箭头、十字线光标保持一致的深浅底色可读性；两枚手形共用同一线宽和配色。
    /// </summary>
    private static void DrawPanHandCursor(
        Graphics graphics,
        bool whiteArrow,
        SelectionArrowCursorFeedback feedback)
    {
        var background = whiteArrow ? Color.Black : Color.White;
        var glyph = whiteArrow ? Color.White : Color.Black;
        var grabbing = feedback == SelectionArrowCursorFeedback.PanHandGrab;
        var path = grabbing ? PanHandGrabPath : PanHandPath;
        var silhouette = grabbing ? PanHandGrabSilhouettePath : PanHandSilhouettePath;
        var bounds = new RectangleF(PanHandInset, PanHandInset, 32f - PanHandInset * 2f, 32f - PanHandInset * 2f);
        using var bitmap = RenderPanHandBitmap(silhouette, path, background, glyph);
        graphics.DrawImage(bitmap, bounds);
    }

    private static Bitmap RenderPanHandBitmap(string silhouettePath, string shapePath, Color background, Color glyph)
    {
        // 白色实心底 + 原始 SVG 路径的黑色线条，保持图标原造型。
        var xml = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1024 1024'>"
            + $"<path fill='#{background.R:X2}{background.G:X2}{background.B:X2}' d='{silhouettePath}'/>"
            + $"<path fill='#{glyph.R:X2}{glyph.G:X2}{glyph.B:X2}' d='{shapePath}'/></svg>";
        var document = Svg.SvgDocument.FromSvg<Svg.SvgDocument>(xml);
        return document.Draw(PanHandRenderPixels, PanHandRenderPixels);
    }

    private const float DiagonalUnit = 0.70710678f;
    private const float ScaleArrowHalfLength = 9.6f;
    private const float ScaleArrowHeadLength = 5.4f;
    private const float ScaleArrowHeadHalfWidth = 4.1f;
    private const float ScaleArrowShaftHalfThickness = 1.1f;

    private static PointF Along(PointF origin, PointF direction, float distance) =>
        new(origin.X + direction.X * distance, origin.Y + direction.Y * distance);

    private void DisposeSelectionArrowCursors()
    {
        foreach (var entry in _selectionArrowCursors.Values)
        {
            if (ReferenceEquals(Cursor, entry.Cursor)) Cursor = Cursors.Default;
            entry.Cursor.Dispose();
            entry.Handle.Dispose();
        }
        _selectionArrowCursors.Clear();
        _selectionArrowCursorDpi = 0;
    }
}
