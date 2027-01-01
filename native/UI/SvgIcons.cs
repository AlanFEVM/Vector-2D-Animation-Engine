using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal enum SvgIconKind
{
    Menu,
    Select,
    DirectSelect,
    PolygonLasso,
    FreehandLasso,
    Transform,
    Transform3D,
    Distort,
    Pan,
    Rectangle,
    Ellipse,
    Triangle,
    Polygon,
    Star,
    Line,
    Pen,
    SimplePen,
    Pencil,
    Brush,
    PressureBrush,
    MixingBrush,
    Text,
    Fill,
    InkBottle,
    Eyedropper,
    Gradient,
    Swatches,
    Eraser,
    Vault,
    Image,
    Snap,
    Grid,
    GoldenSpiral,
    Objects,
    TightFit,
    Align,
    TextAlignLeft,
    TextAlignCenter,
    TextAlignRight,
    Angle,
    Ratio,
    RestoreSize,
    PolarGrid,
    PropertiesPanel,
    TimelinePanel,
    Light,
    Camera,
    DirectionalLight,
    PointLight,
    AreaLight,
    AmbientLight,
    Folder,
    FolderPlus,
    FilledFolder,
    Open,
    Add,
    Remove,
    ZoomIn,
    ZoomOut,
    ChevronUp,
    ChevronDown,
    ChevronLeft,
    ChevronRight,
    FrontView,
    Close,
    Info,
    Warning,
    Error,
    Question,
    EditImage,
    OnionSkin,
    MotionTrack,
    LayerParenting,
    TimelineTitle,
    Settings,
    AutoKeyframe,
    ImportImage,
    AssetFolder,
    AssetFolderPlus,
    AssetOpen,
    AssetAdd,
    AssetTags,
    AssetSymbol,
    AssetImage,
    AssetSvg,
    SoloLayerVisible,
    SoloUnlockLayerVisible,
    AllLayersVisible,
    LinearAutoKeyframe,
    LinearLayerParenting,
    TimelineFolder,
    Acknowledgements,
    FlipHorizontal,
    FlipVertical,
    InspectorProperties,
    InspectorPhysics,
    InspectorCamera,
    InspectorScene,
    InspectorColor,
    Copy,
    SceneSlate,
    InspectorSettings,
    InspectorObject,
    InspectorTools,
    BlockPaint,
    BlockErase,
    Mcp,
    Shortcuts,
    TimelinePlay,
    TimelinePause,
    TimelineLoop,
    MinecraftScene,
    MinecraftImportFile,
    RatioLocked,
    RatioUnlocked,
    Ruler,
    BlockSection,
    MinecraftEnvironment,
    AudioWave,
    AudioAdd,
    AudioImport,
    AudioMicrophone,
    AudioSplit,
    AudioDelete,
    AudioSpeaker,
    AudioMuted,
    AudioSolo,
    TrimLeft,
    TrimRight,
    SplitClip,
    PasteClip,
    Undo,
    Redo,
    ResetEdit,
    AssetCube,
    FullScreen,
    ExitFullScreen,
    MediaList,
    MediaGrid,
    MediaFilter,
    MediaSort,
#if !EXCLUDE_BENCHMARKS
    FlaDiagnostics,
    CharacterStudio,
#endif
    MinecraftParticles
}

internal static partial class SvgIcons
{
    private static void DrawSettingsSvg(Graphics graphics, RectangleF bounds, Color color, string path)
    {
        var opacity = (color.A / 255f).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var xml = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1024 1024'><path fill='#{color.R:X2}{color.G:X2}{color.B:X2}' fill-opacity='{opacity}' d='{path}'/></svg>";
        var document = Svg.SvgDocument.FromSvg<Svg.SvgDocument>(xml);
        using var bitmap = document.Draw(Math.Max(1, (int)bounds.Width), Math.Max(1, (int)bounds.Height));
        graphics.DrawImage(bitmap, bounds);
    }

    public static Bitmap CreateBitmap(
        SvgIconKind kind,
        Size size,
        Color color,
        float dpi = 96f)
    {
        if (size.Width <= 0 || size.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(size));

        var normalizedDpi = float.IsFinite(dpi) && dpi > 0f
            ? Math.Clamp(dpi, 48f, 960f)
            : 96f;
        var bitmap = new Bitmap(
            size.Width,
            size.Height,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            bitmap.SetResolution(normalizedDpi, normalizedDpi);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(Color.Transparent);
            Draw(graphics, kind, new Rectangle(Point.Empty, size), color);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    public static void Draw(Graphics g, SvgIconKind kind, Rectangle bounds, Color color)
    {
        var oldMode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var primaryTool = IsPrimaryToolIcon(kind);
        var scale = Math.Clamp(Math.Min(bounds.Width, bounds.Height) / (float)Theme.IconButtonSize, 0.72f, 3f);
        var inset = (primaryTool ? 4f : 5f) * scale;
        var r = new RectangleF(bounds.X + inset, bounds.Y + inset, bounds.Width - inset * 2, bounds.Height - inset * 2);
        using var pen = new Pen(color, (primaryTool ? 1.85f : 1.8f) * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var thinPen = new Pen(Color.FromArgb(primaryTool ? 205 : 170, color), (primaryTool ? 1.35f : 1.1f) * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color.FromArgb(primaryTool ? 44 : 42, color));
        using var solidFill = new SolidBrush(color);
        var referenceSize = Math.Min(bounds.Width, bounds.Height) * 24f / Theme.ControlHeightCompact;
        var referenceBounds = new RectangleF(
            bounds.X + (bounds.Width - referenceSize) / 2f,
            bounds.Y + (bounds.Height - referenceSize) / 2f,
            referenceSize, referenceSize);
        if (kind is SvgIconKind.MotionTrack or SvgIconKind.OnionSkin)
            referenceBounds.Offset(-0.5f, -0.5f);

        switch (kind)
        {
            case SvgIconKind.FullScreen:
            case SvgIconKind.ExitFullScreen:
                foreach (var x in new[] { 3, 21 })
                foreach (var y in new[] { 3, 21 })
                {
                    var innerX = x == 3 ? 9 : 15;
                    var innerY = y == 3 ? 9 : 15;
                    var corner = kind == SvgIconKind.FullScreen ? P(r, x, y) : P(r, innerX, innerY);
                    g.DrawLines(pen, [P(r, innerX, y), corner, P(r, x, innerY)]);
                }
                break;
            case SvgIconKind.MediaList:
                foreach (var y in new[] { 4, 12, 20 })
                {
                    g.FillEllipse(solidFill, Rect(r, 1, y - 1.5f, 3, 3));
                    g.DrawLine(pen, P(r, 8, y), P(r, 22, y));
                }
                break;
            case SvgIconKind.MediaGrid:
                foreach (var x in new[] { 2, 14 })
                foreach (var y in new[] { 2, 14 })
                    g.DrawRectangle(pen, Rect(r, x, y, 8, 8));
                break;
            case SvgIconKind.MediaFilter:
                g.DrawPolygon(pen, [P(r, 1, 3), P(r, 23, 3), P(r, 14, 13), P(r, 14, 19), P(r, 10, 22), P(r, 10, 13)]);
                break;
            case SvgIconKind.MediaSort:
                g.DrawLine(pen, P(r, 18, 3), P(r, 18, 21));
                g.DrawLines(pen, [P(r, 14, 17), P(r, 18, 21), P(r, 22, 17)]);
                for (var i = 0; i < 3; i++) g.DrawLine(pen, P(r, 2, 5 + i * 6), P(r, 13 - i * 3, 5 + i * 6));
                break;
            case SvgIconKind.SceneSlate:
            {
                var body = Rect(referenceBounds, 4, 9, 16, 12);
                g.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
                g.DrawPolygon(pen, [P(referenceBounds, 3, 5), P(referenceBounds, 19, 2),
                    P(referenceBounds, 20, 6), P(referenceBounds, 4, 9)]);
                g.DrawLine(thinPen, P(referenceBounds, 7, 4.25f), P(referenceBounds, 10, 7.75f));
                g.DrawLine(thinPen, P(referenceBounds, 13, 3.15f), P(referenceBounds, 16, 6.65f));
                break;
            }
            case SvgIconKind.MinecraftImportFile:
            {
                PointF FilePoint(float x, float y) => P(r, x, y);
                g.FillPolygon(fill, [FilePoint(5, 2), FilePoint(14, 2), FilePoint(20, 8), FilePoint(20, 22), FilePoint(5, 22)]);
                g.DrawLines(pen, [FilePoint(5, 8), FilePoint(5, 2), FilePoint(14, 2), FilePoint(20, 8),
                    FilePoint(20, 22), FilePoint(5, 22), FilePoint(5, 18)]);
                g.DrawLines(pen, [FilePoint(14, 2), FilePoint(14, 8), FilePoint(20, 8)]);
                g.DrawLine(pen, FilePoint(2, 13), FilePoint(14, 13));
                g.DrawLines(pen, [FilePoint(10, 9), FilePoint(14, 13), FilePoint(10, 17)]);
                break;
            }
            case SvgIconKind.MinecraftEnvironment:
            {
                using var moon = new GraphicsPath();
                moon.AddBezier(P(r, 10, 6), P(r, 11, 4), P(r, 13, 2), P(r, 16, 2));
                moon.AddBezier(P(r, 16, 2), P(r, 15, 6), P(r, 18, 10), P(r, 22, 10));
                moon.AddBezier(P(r, 22, 10), P(r, 22, 12), P(r, 21, 13), P(r, 20, 14));
                g.DrawPath(pen, moon);
                using var cloud = new GraphicsPath();
                cloud.AddBezier(P(r, 6, 21), P(r, 1, 21), P(r, 0, 14), P(r, 5, 13));
                cloud.AddBezier(P(r, 5, 13), P(r, 6, 7), P(r, 14, 7), P(r, 15, 13));
                cloud.AddBezier(P(r, 15, 13), P(r, 20, 14), P(r, 20, 21), P(r, 15, 21));
                cloud.CloseFigure();
                g.FillPath(fill, cloud);
                g.DrawPath(pen, cloud);
                break;
            }
            case SvgIconKind.MinecraftParticles:
                g.FillRectangle(fill, Rect(r, 3, 14, 7, 7));
                g.DrawRectangle(pen, Rect(r, 11, 6, 5, 5));
                g.FillRectangle(fill, Rect(r, 18, 2, 3, 3));
                g.FillRectangle(fill, Rect(r, 16, 15, 4, 4));
                g.FillRectangle(fill, Rect(r, 4, 6, 3, 3));
                break;
#if !EXCLUDE_BENCHMARKS
            case SvgIconKind.CharacterStudio:
                g.FillEllipse(fill, Rect(r, 6, 2, 12, 12));
                g.DrawEllipse(pen, Rect(r, 6, 2, 12, 12));
                g.DrawLine(thinPen, P(r, 13, 3), P(r, 13, 13));
                g.DrawLine(thinPen, P(r, 7, 8), P(r, 17, 8));
                g.DrawBezier(pen, P(r, 3, 21), P(r, 3, 14), P(r, 21, 14), P(r, 21, 21));
                break;
#endif
            case SvgIconKind.MinecraftScene:
            {
                const float cellHeight = 10f / 3;
                var cellWidth = cellHeight * MathF.Sqrt(3f) / 2f;
                PointF GridPoint(float column, float y) => P(r, 12f + column * cellWidth, y);

                var leftTop = GridPoint(-3, 7);
                var rightTop = GridPoint(3, 7);
                var frontTop = GridPoint(0, 12);
                var frontBottom = GridPoint(0, 22);
                g.FillPolygon(fill, [leftTop, GridPoint(0, 2), rightTop, frontTop]);
                g.DrawPolygon(pen, [GridPoint(0, 2), rightTop, GridPoint(3, 17),
                    frontBottom, GridPoint(-3, 17), leftTop]);
                g.DrawLines(pen, [leftTop, frontTop, rightTop]);
                g.DrawLine(pen, frontTop, frontBottom);

                const float seam = 17f;
                const float halfCell = cellHeight / 2f;
                g.DrawLines(pen, [GridPoint(-3, 12), GridPoint(0, seam), GridPoint(1, seam - halfCell)]);
                g.DrawLine(pen, GridPoint(2, seam - cellHeight), GridPoint(3, 12));
                g.DrawPolygon(pen, [GridPoint(1, seam), GridPoint(2, seam - halfCell),
                    GridPoint(2, seam - halfCell - cellHeight), GridPoint(1, seam - cellHeight)]);
                break;
            }
            case SvgIconKind.BlockPaint:
            case SvgIconKind.BlockErase:
            {
                PointF Block(float x, float y) => P(referenceBounds, x, y);
                g.FillPolygon(fill, [Block(2, 6), Block(10, 2), Block(18, 6), Block(10, 10)]);
                g.DrawLines(pen, [Block(18, 11.5f), Block(18, 6), Block(10, 2), Block(2, 6),
                    Block(2, 14), Block(10, 18), Block(13, 16.5f)]);
                g.DrawLines(pen, [Block(2, 6), Block(10, 10), Block(18, 6)]);
                g.DrawLine(pen, Block(10, 10), Block(10, 18));
                g.DrawLine(pen, Block(14.5f, 18.5f), Block(22.5f, 18.5f));
                if (kind == SvgIconKind.BlockPaint) g.DrawLine(pen, Block(18.5f, 14.5f), Block(18.5f, 22.5f));
                break;
            }
            case SvgIconKind.BlockSection:
            {
                PointF Cut(float x, float y) => P(referenceBounds, x, y);
                g.DrawPolygon(pen, [Cut(3, 7), Cut(9, 3), Cut(21, 3), Cut(21, 16), Cut(15, 21), Cut(3, 21)]);
                g.DrawLines(pen, [Cut(3, 7), Cut(15, 7), Cut(21, 3)]);
                g.DrawLine(pen, Cut(15, 7), Cut(15, 21));
                g.FillRectangle(fill, Rect(referenceBounds, 3, 7, 12, 14));
                g.DrawLine(thinPen, Cut(3, 13), Cut(9, 7));
                g.DrawLine(thinPen, Cut(3, 19), Cut(15, 7));
                g.DrawLine(thinPen, Cut(7, 21), Cut(15, 13));
                break;
            }
            case SvgIconKind.Copy:
                g.DrawRectangle(pen, r.X + r.Width * 0.26f, r.Y + r.Height * 0.26f,
                    r.Width * 0.64f, r.Height * 0.64f);
                g.DrawLines(pen,
                [
                    new PointF(r.X + r.Width * 0.10f, r.Y + r.Height * 0.70f),
                    new PointF(r.X + r.Width * 0.10f, r.Y + r.Height * 0.10f),
                    new PointF(r.X + r.Width * 0.70f, r.Y + r.Height * 0.10f)
                ]);
                break;
            case SvgIconKind.InspectorProperties:
            case SvgIconKind.InspectorSettings:
            case SvgIconKind.InspectorObject:
            case SvgIconKind.InspectorTools:
            case SvgIconKind.InspectorPhysics:
            case SvgIconKind.InspectorCamera:
            case SvgIconKind.InspectorScene:
            case SvgIconKind.InspectorColor:
                DrawInspectorRailIcon(g, kind, r, pen, fill, solidFill);
                break;
            case SvgIconKind.Shortcuts:
            {
                const string frame = "M794.978462 118.153846H233.629538C151.355077 118.153846 78.769231 192 78.769231 275.692308v467.692307C78.769231 832 151.355077 905.846154 233.629538 905.846154h556.504616c87.118769 0 154.860308-73.846154 154.860308-157.538462V275.692308c4.844308-83.692308-67.741538-157.538462-150.016-157.538462z"
                    + "M866.461538 741.139692C866.461538 788.873846 828.888615 827.076923 781.942154 827.076923H242.057846C195.111385 827.076923 157.538462 788.873846 157.538462 741.139692V282.860308C157.538462 235.126154 195.111385 196.923077 242.057846 196.923077h539.884308C828.888615 196.923077 866.461538 235.126154 866.461538 282.860308v458.279384z";
                const string keys = "M367.104 359.227077h-34.461538c-19.692308 0-39.384615 14.336-39.384616 38.203077s19.692308 33.398154 39.384616 33.398154h34.461538c19.692308 0 39.384615-14.296615 39.384615-38.203077 0-23.827692-19.692308-33.398154-39.384615-33.398154z"
                    + "m0 233.944615h-34.461538c-19.692308 0-39.384615 14.296615-39.384616 38.203077 0 23.827692 14.769231 38.163692 39.384616 38.163693h34.461538c19.692308 0 39.384615-14.336 39.384615-38.203077s-19.692308-38.203077-39.384615-38.203077z"
                    + "m196.923077-162.343384c19.692308 0 39.384615-14.296615 39.384615-38.203077 0-23.827692-14.769231-38.163692-39.384615-38.163693h-34.461539c-19.692308 0-39.384615 14.336-39.384615 38.203077s19.692308 38.203077 39.384615 38.203077h34.461539z"
                    + "m162.461538-71.601231c-19.692308 0-39.384615 14.336-39.384615 38.203077v195.741538h-128c-19.692308 0-39.384615 14.296615-39.384615 38.203077 0 23.827692 14.769231 38.163692 39.384615 38.163693h167.384615c19.692308 0 39.384615-14.336 39.384616-38.203077v-233.944616c0-19.062154-19.692308-38.163692-39.384616-38.163692z";
                DrawSettingsSvg(g, r, color, frame + keys);
                break;
            }
            case SvgIconKind.Mcp:
            {
                const string path = "M576 85.333333c0 18.944-8.234667 35.968-21.333333 47.701334V213.333333h213.333333a128 128 0 0 1 128 128v426.666667a128 128 0 0 1-128 128H256a128 128 0 0 1-128-128V341.333333a128 128 0 0 1 128-128h213.333333V133.034667A64 64 0 1 1 576 85.333333z"
                    + "M256 298.666667a42.666667 42.666667 0 0 0-42.666667 42.666666v426.666667a42.666667 42.666667 0 0 0 42.666667 42.666667h512a42.666667 42.666667 0 0 0 42.666667-42.666667V341.333333a42.666667 42.666667 0 0 0-42.666667-42.666666H256z"
                    + " m-170.666667 128H0v256h85.333333v-256z m853.333334 0h85.333333v256h-85.333333v-256z"
                    + "M384 618.666667a64 64 0 1 0 0-128 64 64 0 0 0 0 128z m256 0a64 64 0 1 0 0-128 64 64 0 0 0 0 128z";
                DrawSettingsSvg(g, r, color, path);
                break;
            }
            case SvgIconKind.AutoKeyframe:
            {
                using var autoPen = new Pen(color, referenceSize / 14f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(autoPen, new[] { P(referenceBounds, 14, 10), P(referenceBounds, 17, 2), P(referenceBounds, 20, 10) });
                g.DrawLine(autoPen, P(referenceBounds, 15, 7), P(referenceBounds, 19, 7));
                var keyBounds = Rect(referenceBounds, 3, 12, 18, 9);
                g.FillRectangle(solidFill, keyBounds);
                using var keyDot = new SolidBrush(Theme.Top);
                g.FillEllipse(keyDot, Rect(referenceBounds, 10, 14.5f, 4, 4));
                break;
            }
            case SvgIconKind.LayerParenting:
            {
                using var outline = new GraphicsPath(FillMode.Alternate);
                void RoundedBox(float left, float top, float width, float height, float radius)
                {
                    var box = Rect(referenceBounds, left * 24f / 1024f, top * 24f / 1024f,
                        width * 24f / 1024f, height * 24f / 1024f);
                    var diameter = radius * 2f * referenceSize / 1024f;
                    outline.StartFigure();
                    outline.AddArc(box.Left, box.Top, diameter, diameter, 180, 90);
                    outline.AddArc(box.Right - diameter, box.Top, diameter, diameter, 270, 90);
                    outline.AddArc(box.Right - diameter, box.Bottom - diameter, diameter, diameter, 0, 90);
                    outline.AddArc(box.Left, box.Bottom - diameter, diameter, diameter, 90, 90);
                    outline.CloseFigure();
                }
                RoundedBox(96, 128, 832, 320, 96);
                RoundedBox(160, 192, 704, 192, 32);
                RoundedBox(352, 576, 576, 320, 96);
                RoundedBox(416, 640, 448, 192, 32);
                g.FillPath(solidFill, outline);
                using var connectorPen = new Pen(color, referenceSize * 64f / 1024f)
                { LineJoin = LineJoin.Round };
                using var connector = new GraphicsPath();
                connector.AddLine(P(referenceBounds, 4.5f, 10), P(referenceBounds, 4.5f, 15.75f));
                connector.AddBezier(P(referenceBounds, 4.5f, 15.75f), P(referenceBounds, 4.5f, 17),
                    P(referenceBounds, 4.75f, 17.25f), P(referenceBounds, 6, 17.25f));
                connector.AddLine(P(referenceBounds, 6, 17.25f), P(referenceBounds, 8.25f, 17.25f));
                g.DrawPath(connectorPen, connector);
                break;
            }
            case SvgIconKind.TimelineTitle:
            {
                // Preserve the supplied SVG's 1024-unit geometry in the shared icon bounds.
                const float svgToIcon = 24f / 1024f;
                void FillRoundedBar(float x, float y, float width, float height, float radius)
                {
                    var bar = Rect(referenceBounds, x * svgToIcon, y * svgToIcon,
                        width * svgToIcon, height * svgToIcon);
                    var diameter = radius * 2f * referenceSize / 1024f;
                    using var path = new GraphicsPath();
                    path.AddArc(bar.Left, bar.Top, diameter, diameter, 180, 90);
                    path.AddArc(bar.Right - diameter, bar.Top, diameter, diameter, 270, 90);
                    path.AddArc(bar.Right - diameter, bar.Bottom - diameter, diameter, diameter, 0, 90);
                    path.AddArc(bar.Left, bar.Bottom - diameter, diameter, diameter, 90, 90);
                    path.CloseFigure();
                    g.FillPath(solidFill, path);
                }

                FillRoundedBar(172.76f, 63.83f, 85.33f, 179.29f, 35.86f);
                FillRoundedBar(172.76f, 458.24f, 85.33f, 179.29f, 35.86f);
                FillRoundedBar(172.76f, 780.94f, 85.33f, 179.29f, 35.86f);
                foreach (var centerY in new[] { 350.68f, 709.23f })
                {
                    using var ring = new GraphicsPath(FillMode.Alternate);
                    ring.AddEllipse(Rect(referenceBounds, (208.62f - 143.42f) * svgToIcon,
                        (centerY - 143.42f) * svgToIcon, 286.84f * svgToIcon, 286.84f * svgToIcon));
                    ring.AddEllipse(Rect(referenceBounds, (208.62f - 64f) * svgToIcon,
                        (centerY - 64f) * svgToIcon, 128f * svgToIcon, 128f * svgToIcon));
                    g.FillPath(solidFill, ring);
                }
                FillRoundedBar(387.89f, 278.96f, 573.70f, 85.33f, 35.86f);
                FillRoundedBar(387.90f, 386.54f, 286.83f, 85.33f, 33.80f);
                FillRoundedBar(387.89f, 637.51f, 573.70f, 85.33f, 35.86f);
                FillRoundedBar(387.90f, 745.10f, 286.83f, 85.33f, 33.80f);
                break;
            }
            case SvgIconKind.MotionTrack:
            {
                using var trackPen = new Pen(color, referenceSize / 12f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                using var trackPath = new GraphicsPath();
                trackPath.AddLine(P(referenceBounds, 8.1f, 5.8f), P(referenceBounds, 16.4f, 5.8f));
                trackPath.AddBezier(P(referenceBounds, 16.4f, 5.8f), P(referenceBounds, 20.53f, 5.8f),
                    P(referenceBounds, 20.53f, 12), P(referenceBounds, 16.4f, 12));
                trackPath.AddLine(P(referenceBounds, 16.4f, 12), P(referenceBounds, 7.6f, 12));
                trackPath.AddBezier(P(referenceBounds, 7.6f, 12), P(referenceBounds, 3.47f, 12),
                    P(referenceBounds, 3.47f, 18.2f), P(referenceBounds, 7.6f, 18.2f));
                trackPath.AddLine(P(referenceBounds, 7.6f, 18.2f), P(referenceBounds, 15.9f, 18.2f));
                g.DrawPath(trackPen, trackPath);
                g.DrawEllipse(trackPen, Rect(referenceBounds, 4.5f, 4, 3.6f, 3.6f));
                g.DrawEllipse(trackPen, Rect(referenceBounds, 15.9f, 16.4f, 3.6f, 3.6f));
                break;
            }
            case SvgIconKind.OnionSkin:
            {
                var iconSize = referenceSize;
                var iconBounds = referenceBounds;
                using var rearPen = new Pen(Color.FromArgb((int)(color.A * 0.72f), color), iconSize / 12f)
                { LineJoin = LineJoin.Miter };
                using var frontPen = new Pen(color, iconSize / 12f) { LineJoin = LineJoin.Miter };
                using var rearPath = new GraphicsPath();
                rearPath.AddLines(new[]
                {
                    P(iconBounds, 12, 6), P(iconBounds, 14, 4),
                    P(iconBounds, 22, 12), P(iconBounds, 14, 20),
                    P(iconBounds, 12, 18)
                });
                using var frontPath = new GraphicsPath();
                frontPath.AddPolygon(new[]
                {
                    P(iconBounds, 10, 4), P(iconBounds, 18, 12),
                    P(iconBounds, 10, 20), P(iconBounds, 2, 12)
                });
                g.DrawPath(rearPen, rearPath);
                g.DrawPath(frontPen, frontPath);
                break;
            }
            case SvgIconKind.EditImage:
            {
                var xml = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1024 1024'><path fill='#{color.R:X2}{color.G:X2}{color.B:X2}' d='M526.41 117.029v58.514a7.314 7.314 0 0 1-7.315 7.314H219.429a36.571 36.571 0 0 0-35.987 29.989l-0.585 6.583V804.57a36.571 36.571 0 0 0 29.989 35.987l6.583 0.585H804.57a36.571 36.571 0 0 0 35.987-29.989l0.585-6.583v-317.44a7.314 7.314 0 0 1 7.314-7.314h58.514a7.314 7.314 0 0 1 7.315 7.314v317.44a109.714 109.714 0 0 1-99.182 109.203l-10.533 0.512H219.43a109.714 109.714 0 0 1-109.203-99.182l-0.512-10.533V219.43a109.714 109.714 0 0 1 99.182-109.203l10.533-0.512h299.666a7.314 7.314 0 0 1 7.314 7.315z m307.345 31.817l41.4 41.399a7.314 7.314 0 0 1 0 10.313L419.985 655.726a7.314 7.314 0 0 1-10.313 0l-41.399-41.4a7.314 7.314 0 0 1 0-10.312l455.168-455.168a7.314 7.314 0 0 1 10.313 0z'/></svg>";
                var document = Svg.SvgDocument.FromSvg<Svg.SvgDocument>(xml);
                using var bitmap = document.Draw(Math.Max(1, (int)r.Width), Math.Max(1, (int)r.Height));
                g.DrawImage(bitmap, r);
                break;
            }
            case SvgIconKind.FlipHorizontal:
            case SvgIconKind.FlipVertical:
            {
                var data = kind == SvgIconKind.FlipHorizontal
                    ? "M928 896H546.304V128zM97.92 896h381.44V128L97.92 896z m334.08-49.92H170.24l261.76-518.4v518.4z"
                    : "M896.896 927.04V545.344h-768zM128.896 478.4l768 0.064v-381.44l-768 381.376z m199.68-47.424l518.4-261.696v261.76l-518.4-0.064z";
                var xml = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1024 1024'><path fill='#{color.R:X2}{color.G:X2}{color.B:X2}' d='{data}'/></svg>";
                var document = Svg.SvgDocument.FromSvg<Svg.SvgDocument>(xml);
                using var bitmap = document.Draw(Math.Max(1, (int)r.Width), Math.Max(1, (int)r.Height));
                g.DrawImage(bitmap, r);
                break;
            }
            case SvgIconKind.Settings:
            {
                // Eight teeth and a clear center ring remain readable in compact toolbar slots.
                var teeth = new PointF[32];
                for (var tooth = 0; tooth < 8; tooth++)
                {
                    for (var corner = 0; corner < 4; corner++)
                    {
                        var angle = (-90f + tooth * 45f + (corner switch
                        {
                            0 => -22.5f,
                            1 => -12f,
                            2 => 12f,
                            _ => 22.5f
                        })) * MathF.PI / 180f;
                        var radius = corner is 1 or 2 ? 10f : 7.5f;
                        teeth[tooth * 4 + corner] = P(r,
                            12f + MathF.Cos(angle) * radius,
                            12f + MathF.Sin(angle) * radius);
                    }
                }
                DrawPolygon(g, pen, teeth);
                g.DrawEllipse(pen, Rect(r, 8, 8, 8, 8));
                break;
            }
            case SvgIconKind.Menu:
                g.DrawLine(pen, P(r, 4, 6), P(r, 20, 6));
                g.DrawLine(pen, P(r, 4, 12), P(r, 20, 12));
                g.DrawLine(pen, P(r, 4, 18), P(r, 20, 18));
                break;
            case SvgIconKind.Select:
            {
                var pointer = SelectionArrowPointer(r);
                g.FillPolygon(fill, pointer);
                DrawPolygon(g, pen, pointer);
                break;
            }
            case SvgIconKind.DirectSelect:
            {
                var pointer = SelectionArrowPointer(r);
                DrawPolygon(g, pen, pointer);
                break;
            }
            case SvgIconKind.PolygonLasso:
            case SvgIconKind.FreehandLasso:
            {
                // Both variants share the supplied rope end and pointer; straight edges
                // distinguish the polygon tool from the original curved lasso.
                const string ropeAndPointer = "M162.12032 601.856c67.648 0 122.496 51.008 122.496 113.92 0 37.12-19.072 70.016-48.576 90.88 5.376 34.816 4.544 79.232-18.816 120.832-19.072 34.048-60.992 78.208-152.32 95.488a58.24 58.24 0 0 1-10.88 1.024c-25.152 0-47.68-16.448-52.928-40.256-5.952-27.136 12.928-53.76 42.176-59.264 39.872-7.552 66.176-22.144 78.144-43.52 9.6-17.088 10.432-37.568 8.192-55.36-51.84-13.248-89.984-57.408-89.984-109.824 0-62.912 54.848-113.92 122.496-113.92zM820.80832 512L1344.00832 689.92l-188.8 90.752-41.472 193.088L820.80832 512z";
                const string curvedLoop = "M297.80032 825.472c14.72-34.368 56.576-51.2 93.568-37.568 73.984 27.328 157.888 41.792 242.688 41.792 84.864 0 168.768-14.464 242.752-41.792 36.992-13.632 78.912 3.2 93.568 37.568 14.72 34.368-3.392 73.344-40.32 87.04-90.816 33.472-193.088 51.2-296 51.2-102.784 0-205.12-17.728-295.872-51.2-36.992-13.696-55.04-52.672-40.384-87.04zM608.00832 0c159.104 0 309.376 46.72 423.168 131.392C1150.34432 220.096 1216.00832 339.712 1216.00832 468.096c0 16.64-1.152 33.344-3.392 49.792-4.608 33.664-34.24 58.112-68.416 58.112a71.68 71.68 0 0 1-9.152-0.64c-37.76-4.8-64.384-38.4-59.392-75.008 1.408-10.624 2.176-21.504 2.176-32.256 0-85.952-46.464-167.872-130.88-230.72-89.792-66.816-210.176-103.68-338.944-103.68-128.768 0-249.152 36.864-338.944 103.68-84.416 62.848-130.88 144.768-130.88 230.72 0 7.168 0.32 14.336 0.96 21.504 3.328 36.8-24.768 69.184-62.784 72.384-38.016 3.2-71.552-24-74.88-60.8A368.768 368.768 0 0 1 0.00832 468.16C0.00832 339.712 65.67232 220.16 184.84032 131.392 298.63232 46.656 448.90432 0 608.00832 0z";
                var loop = kind == SvgIconKind.FreehandLasso
                    ? $"<path d='{curvedLoop}'/>"
                    : "<path fill='none' stroke='currentColor' stroke-width='134' stroke-linecap='round' stroke-linejoin='round' d='M70 495V260L608 70 1146 260V495M350 835L608 900 870 835'/>";
                var tint = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
                var opacity = (color.A / 255f).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var xml = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1344 1024' color='{tint}' fill='{tint}' opacity='{opacity}'><path d='{ropeAndPointer}'/>{loop}</svg>";
                var document = Svg.SvgDocument.FromSvg<Svg.SvgDocument>(xml);
                var width = Math.Max(1, (int)Math.Min(r.Width, r.Height * 1344f / 1024f));
                var height = Math.Max(1, (int)Math.Round(width * 1024f / 1344f));
                using var bitmap = document.Draw(width, height);
                g.DrawImage(bitmap, new RectangleF(r.X + (r.Width - width) / 2f,
                    r.Y + (r.Height - height) / 2f, width, height));
                break;
            }
            case SvgIconKind.Transform:
                DrawRectangle(g, thinPen, Rect(r, 5, 5, 14, 14));
                FillHandle(g, solidFill, r, 5, 5);
                FillHandle(g, solidFill, r, 19, 5);
                FillHandle(g, solidFill, r, 5, 19);
                FillHandle(g, solidFill, r, 19, 19);
                g.DrawLine(pen, P(r, 9, 15), P(r, 15, 9));
                DrawChevron(g, pen, P(r, 15, 9), 0);
                DrawChevron(g, pen, P(r, 9, 15), 2);
                break;
            case SvgIconKind.Transform3D:
            {
                var origin = P(r, 11, 13);
                g.FillRectangle(fill, Rect(r, 7, 9, 8, 8));
                DrawRectangle(g, thinPen, Rect(r, 7, 9, 8, 8));
                g.DrawLine(pen, origin, P(r, 21, 13));
                DrawChevron(g, pen, P(r, 21, 13), 1);
                g.DrawLine(pen, origin, P(r, 11, 3));
                DrawChevron(g, pen, P(r, 11, 3), 0);
                g.DrawLine(pen, origin, P(r, 4, 21));
                g.DrawLine(pen, P(r, 4, 21), P(r, 5, 16));
                g.DrawLine(pen, P(r, 4, 21), P(r, 9, 20));
                FillHandle(g, solidFill, r, 11, 13);
                break;
            }
            case SvgIconKind.Distort:
            {
                var quad = new[]
                {
                    P(r, 5, 7), P(r, 19, 4), P(r, 21, 18), P(r, 4, 21)
                };
                g.FillPolygon(fill, quad);
                DrawPolygon(g, pen, quad);
                g.DrawLine(thinPen, P(r, 9, 6), P(r, 10, 20));
                g.DrawLine(thinPen, P(r, 16, 5), P(r, 17, 19));
                FillHandle(g, solidFill, r, 5, 7);
                FillHandle(g, solidFill, r, 19, 4);
                FillHandle(g, solidFill, r, 21, 18);
                FillHandle(g, solidFill, r, 4, 21);
                break;
            }
            case SvgIconKind.Pan:
            {
                using var hand = new GraphicsPath();
                hand.StartFigure();
                hand.AddBezier(P(r, 8, 13), P(r, 6, 10), P(r, 4, 11), P(r, 5, 14));
                hand.AddLine(P(r, 7, 19), P(r, 10, 22));
                hand.AddBezier(P(r, 10, 22), P(r, 15, 23), P(r, 20, 20), P(r, 20, 15));
                hand.AddLine(P(r, 20, 9), P(r, 20, 8));
                hand.AddBezier(P(r, 20, 8), P(r, 20, 6), P(r, 17, 6), P(r, 17, 8));
                hand.AddLine(P(r, 17, 11), P(r, 17, 5));
                hand.AddBezier(P(r, 17, 5), P(r, 17, 3), P(r, 14, 3), P(r, 14, 5));
                hand.AddLine(P(r, 14, 11), P(r, 14, 4));
                hand.AddBezier(P(r, 14, 4), P(r, 14, 2), P(r, 11, 2), P(r, 11, 4));
                hand.AddLine(P(r, 11, 12), P(r, 11, 6));
                hand.AddBezier(P(r, 11, 6), P(r, 11, 4), P(r, 8, 4), P(r, 8, 6));
                hand.CloseFigure();
                g.FillPath(fill, hand);
                g.DrawPath(pen, hand);
                g.DrawLine(thinPen, P(r, 11, 12), P(r, 11, 16));
                break;
            }
            case SvgIconKind.Rectangle:
                g.FillRectangle(fill, Rect(r, 5, 5, 14, 14));
                DrawRectangle(g, pen, Rect(r, 5, 5, 14, 14));
                break;
            case SvgIconKind.Ellipse:
                g.FillEllipse(fill, Rect(r, 4, 5, 16, 14));
                g.DrawEllipse(pen, Rect(r, 4, 5, 16, 14));
                break;
            case SvgIconKind.Triangle:
            {
                var triangle = new[] { P(r, 12, 4), P(r, 21, 20), P(r, 3, 20) };
                g.FillPolygon(fill, triangle);
                DrawPolygon(g, pen, triangle);
                break;
            }
            case SvgIconKind.Polygon:
            {
                var polygon = new[] { P(r, 12, 3), P(r, 21, 8), P(r, 21, 17), P(r, 12, 22), P(r, 3, 17), P(r, 3, 8) };
                g.FillPolygon(fill, polygon);
                DrawPolygon(g, pen, polygon);
                break;
            }
            case SvgIconKind.Star:
            {
                var star = Star(r);
                g.FillPolygon(fill, star);
                DrawPolygon(g, pen, star);
                break;
            }
            case SvgIconKind.Line:
                g.DrawLine(pen, P(r, 5, 19), P(r, 19, 5));
                FillHandle(g, solidFill, r, 5, 19);
                FillHandle(g, solidFill, r, 19, 5);
                break;
            case SvgIconKind.Pen:
            {
                var nib = new[]
                {
                    P(r, 12, 2), P(r, 21, 13), P(r, 17, 18), P(r, 7, 18), P(r, 3, 13)
                };
                g.FillPolygon(fill, nib);
                DrawPolygon(g, pen, nib);
                g.DrawLine(pen, P(r, 12, 2), P(r, 12, 10));
                g.DrawEllipse(pen, Rect(r, 9.75f, 10, 4.5f, 4.5f));
                g.DrawLine(pen, P(r, 7, 21.5f), P(r, 17, 21.5f));
                break;
            }
            case SvgIconKind.SimplePen:
                g.DrawLine(thinPen, P(r, 4, 19), P(r, 8, 5));
                g.DrawLine(thinPen, P(r, 16, 19), P(r, 21, 6));
                g.DrawBezier(pen, P(r, 4, 19), P(r, 8, 5), P(r, 16, 19), P(r, 21, 6));
                FillHandle(g, solidFill, r, 4, 19);
                FillHandle(g, solidFill, r, 21, 6);
                break;
            case SvgIconKind.Pencil:
            {
                var body = new[] { P(r, 5, 17), P(r, 16, 6), P(r, 21, 11), P(r, 10, 22) };
                g.FillPolygon(fill, body);
                DrawPolygon(g, pen, body);
                var tip = new[] { P(r, 5, 17), P(r, 2, 23), P(r, 10, 22) };
                g.FillPolygon(solidFill, tip);
                DrawPolygon(g, thinPen, tip);
                g.DrawLine(thinPen, P(r, 16, 6), P(r, 21, 11));
                break;
            }
            case SvgIconKind.Brush:
                DrawBrushGlyph(g, pen, thinPen, fill, r, pressure: false);
                break;
            case SvgIconKind.PressureBrush:
                DrawBrushGlyph(g, pen, thinPen, fill, r, pressure: true);
                break;
            case SvgIconKind.MixingBrush:
                DrawBrushGlyph(g, pen, thinPen, fill, r, pressure: false);
                g.FillEllipse(solidFill, Rect(r, 2, 3, 4, 4));
                g.FillEllipse(fill, Rect(r, 7, 6, 4, 4));
                g.DrawEllipse(thinPen, Rect(r, 7, 6, 4, 4));
                g.DrawArc(pen, Rect(r, 2, 2, 10, 9), 205, 115);
                break;
            case SvgIconKind.Text:
                g.DrawLines(pen, [P(r, 4, 8), P(r, 4, 4), P(r, 20, 4), P(r, 20, 8)]);
                g.DrawLine(pen, P(r, 12, 4), P(r, 12, 20));
                g.DrawLine(pen, P(r, 8, 20), P(r, 16, 20));
                break;
            case SvgIconKind.Fill:
            {
                var bucket = new[]
                {
                    P(r, 11.5f, 4), P(r, 21, 13.5f),
                    P(r, 13.5f, 21), P(r, 4, 11.5f)
                };
                g.FillPolygon(fill, bucket);
                DrawPolygon(g, pen, bucket);
                g.DrawLine(pen, P(r, 11.5f, 9.5f), P(r, 17.5f, 3.5f));
                using var drop = new GraphicsPath();
                drop.AddBezier(P(r, 3, 16), P(r, 1.5f, 18.5f), P(r, 0.5f, 22), P(r, 3, 22));
                drop.AddBezier(P(r, 3, 22), P(r, 5.5f, 22), P(r, 4.5f, 18.5f), P(r, 3, 16));
                drop.CloseFigure();
                g.FillPath(fill, drop);
                g.DrawPath(pen, drop);
                break;
            }
            case SvgIconKind.InkBottle:
            {
                var bottle = new[] { P(r, 8, 3), P(r, 16, 3), P(r, 17, 8), P(r, 20, 11), P(r, 18, 22), P(r, 6, 22), P(r, 4, 11), P(r, 7, 8) };
                g.FillPolygon(fill, bottle);
                DrawPolygon(g, pen, bottle);
                g.DrawLine(pen, P(r, 7, 8), P(r, 17, 8));
                g.DrawLine(thinPen, P(r, 7, 15), P(r, 18, 15));
                g.FillRectangle(solidFill, Rect(r, 9, 17, 6, 2));
                break;
            }
            case SvgIconKind.Eyedropper:
            {
                var tube = new[]
                {
                    P(r, 12, 8), P(r, 3.5f, 16.5f), P(r, 3.5f, 18.5f),
                    P(r, 2, 22), P(r, 5.5f, 20.5f), P(r, 7.5f, 20.5f), P(r, 16, 12)
                };
                g.DrawLines(pen, tube);
                using var bulb = new GraphicsPath();
                bulb.AddLine(P(r, 11.5f, 7.5f), P(r, 16, 3));
                bulb.AddBezier(P(r, 16, 3), P(r, 19.3f, -0.3f), P(r, 24.3f, 4.7f), P(r, 21, 8));
                bulb.AddLine(P(r, 21, 8), P(r, 16.5f, 12.5f));
                g.FillPath(fill, bulb);
                g.DrawPath(pen, bulb);
                g.DrawLine(pen, P(r, 10, 6), P(r, 18, 14));
                break;
            }
            case SvgIconKind.Gradient:
                using (var gradient = new LinearGradientBrush(Rect(r, 3, 6, 18, 12), Color.FromArgb(238, color), Color.FromArgb(55, color), LinearGradientMode.Horizontal))
                {
                    g.FillRectangle(gradient, Rect(r, 3, 6, 18, 12));
                }
                DrawRectangle(g, pen, Rect(r, 3, 6, 18, 12));
                g.DrawLine(thinPen, P(r, 4, 20), P(r, 20, 4));
                g.FillEllipse(solidFill, Rect(r, 2.5f, 18.5f, 3, 3));
                g.DrawEllipse(pen, Rect(r, 18.5f, 2.5f, 3, 3));
                break;
            case SvgIconKind.Swatches:
            {
                var swatchSize = Math.Max(3f, r.Width * 0.28f);
                var gap = Math.Max(1.5f, r.Width * 0.10f);
                var swatchLeft = r.X + (r.Width - swatchSize * 2 - gap) * 0.5f;
                var swatchTop = r.Y + (r.Height - swatchSize * 2 - gap) * 0.5f;
                using (var first = new SolidBrush(Color.FromArgb(220, color))) g.FillRectangle(first, swatchLeft, swatchTop, swatchSize, swatchSize);
                using (var second = new SolidBrush(Color.FromArgb(150, color))) g.FillRectangle(second, swatchLeft + swatchSize + gap, swatchTop, swatchSize, swatchSize);
                using (var third = new SolidBrush(Color.FromArgb(85, color))) g.FillRectangle(third, swatchLeft, swatchTop + swatchSize + gap, swatchSize, swatchSize);
                using (var gradient = new LinearGradientBrush(
                    new RectangleF(swatchLeft + swatchSize + gap, swatchTop + swatchSize + gap, swatchSize, swatchSize),
                    Color.FromArgb(235, color),
                    Color.FromArgb(45, color),
                    LinearGradientMode.Horizontal))
                {
                    g.FillRectangle(gradient, swatchLeft + swatchSize + gap, swatchTop + swatchSize + gap, swatchSize, swatchSize);
                }
                g.DrawRectangle(thinPen, swatchLeft, swatchTop, swatchSize, swatchSize);
                g.DrawRectangle(thinPen, swatchLeft + swatchSize + gap, swatchTop, swatchSize, swatchSize);
                g.DrawRectangle(thinPen, swatchLeft, swatchTop + swatchSize + gap, swatchSize, swatchSize);
                g.DrawRectangle(thinPen, swatchLeft + swatchSize + gap, swatchTop + swatchSize + gap, swatchSize, swatchSize);
                break;
            }
            case SvgIconKind.Eraser:
            {
                var eraser = new[]
                {
                    P(r, 2, 14), P(r, 13, 3), P(r, 22, 12),
                    P(r, 14, 20), P(r, 8, 20)
                };
                g.FillPolygon(fill, eraser);
                DrawPolygon(g, pen, eraser);
                g.DrawLine(pen, P(r, 9.7f, 6.3f), P(r, 18.7f, 15.3f));
                g.DrawLine(thinPen, P(r, 14, 20), P(r, 22, 20));
                break;
            }
            case SvgIconKind.Vault:
            {
                var tray = new[] { P(r, 3, 9), P(r, 21, 9), P(r, 20, 21), P(r, 4, 21) };
                g.FillPolygon(fill, tray);
                DrawPolygon(g, pen, tray);
                g.DrawLine(pen, P(r, 5, 6), P(r, 19, 6));
                g.DrawLine(pen, P(r, 7, 3), P(r, 17, 3));
                g.DrawLine(pen, P(r, 10, 13), P(r, 14, 13));
                break;
            }
            case SvgIconKind.Folder:
                DrawPolygon(g, pen, [P(r, 3, 7), P(r, 9, 7), P(r, 11, 10), P(r, 21, 10), P(r, 21, 20), P(r, 3, 20)]);
                break;
            case SvgIconKind.FolderPlus:
                DrawPolygon(g, pen, [P(r, 3, 7), P(r, 9, 7), P(r, 11, 10), P(r, 21, 10), P(r, 21, 20), P(r, 3, 20)]);
                g.DrawLine(thinPen, P(r, 15, 12), P(r, 15, 18));
                g.DrawLine(thinPen, P(r, 12, 15), P(r, 18, 15));
                break;
            case SvgIconKind.FilledFolder:
            {
                // Two filled paths reproduce the user's folder mark in the shared 24-unit icon space.
                var folderCenterX = referenceBounds.X + referenceBounds.Width * 0.5f;
                var folderCenterY = referenceBounds.Y + referenceBounds.Height * 0.5f;
                var folderTransform = g.Save();
                g.TranslateTransform(folderCenterX, folderCenterY);
                g.ScaleTransform(0.72f, 0.72f);
                g.TranslateTransform(-folderCenterX, -folderCenterY);
                using var back = new GraphicsPath();
                back.StartFigure();
                back.AddBezier(P(referenceBounds, 13.448f, 5.916f), P(referenceBounds, 13.057f, 4.981f), P(referenceBounds, 12.510f, 3.978f), P(referenceBounds, 11.877f, 3.690f));
                back.AddBezier(P(referenceBounds, 11.877f, 3.690f), P(referenceBounds, 10.604f, 3.111f), P(referenceBounds, 2.729f, 3.864f), P(referenceBounds, 1.746f, 4.788f));
                back.AddBezier(P(referenceBounds, 1.746f, 4.788f), P(referenceBounds, 0.926f, 5.562f), P(referenceBounds, 2.360f, 14.041f), P(referenceBounds, 2.857f, 17.350f));
                back.AddBezier(P(referenceBounds, 2.857f, 17.350f), P(referenceBounds, 3.028f, 14.041f), P(referenceBounds, 3.859f, 8.096f), P(referenceBounds, 4.869f, 7.162f));
                back.AddBezier(P(referenceBounds, 4.869f, 7.162f), P(referenceBounds, 5.563f, 6.532f), P(referenceBounds, 9.538f, 6.148f), P(referenceBounds, 13.448f, 5.916f));
                back.CloseFigure();
                g.FillPath(solidFill, back);

                using var front = new GraphicsPath();
                front.StartFigure();
                front.AddBezier(P(referenceBounds, 22.357f, 7.047f), P(referenceBounds, 21.720f, 6.063f), P(referenceBounds, 6.959f, 6.583f), P(referenceBounds, 5.568f, 7.858f));
                front.AddBezier(P(referenceBounds, 5.568f, 7.858f), P(referenceBounds, 4.178f, 9.133f), P(referenceBounds, 3.137f, 19.842f), P(referenceBounds, 3.658f, 20.247f));
                front.AddBezier(P(referenceBounds, 3.658f, 20.247f), P(referenceBounds, 4.178f, 20.652f), P(referenceBounds, 20.279f, 20.652f), P(referenceBounds, 20.793f, 19.842f));
                front.AddBezier(P(referenceBounds, 20.793f, 19.842f), P(referenceBounds, 21.316f, 19.031f), P(referenceBounds, 22.995f, 8.032f), P(referenceBounds, 22.357f, 7.047f));
                front.CloseFigure();
                g.FillPath(solidFill, front);
                g.Restore(folderTransform);
                break;
            }
            case SvgIconKind.Open:
                DrawRectangle(g, thinPen, Rect(r, 3, 5, 13, 14));
                g.DrawLine(pen, P(r, 9, 12), P(r, 21, 12));
                g.DrawLine(pen, P(r, 16, 7), P(r, 21, 12));
                g.DrawLine(pen, P(r, 21, 12), P(r, 16, 17));
                break;
            case SvgIconKind.Add:
                g.DrawLine(pen, P(r, 12, 4), P(r, 12, 20));
                g.DrawLine(pen, P(r, 4, 12), P(r, 20, 12));
                break;
            case SvgIconKind.Remove:
                g.DrawLine(pen, P(r, 4, 12), P(r, 20, 12));
                break;
            case SvgIconKind.ZoomIn:
            case SvgIconKind.ZoomOut:
                g.DrawEllipse(pen, Rect(r, 3, 3, 13, 13));
                g.DrawLine(pen, P(r, 15, 15), P(r, 21, 21));
                g.DrawLine(thinPen, P(r, 6, 9.5f), P(r, 13, 9.5f));
                if (kind == SvgIconKind.ZoomIn) g.DrawLine(thinPen, P(r, 9.5f, 6), P(r, 9.5f, 13));
                break;
            case SvgIconKind.ChevronUp:
                g.DrawLines(pen, [P(r, 5, 15), P(r, 12, 8), P(r, 19, 15)]);
                break;
            case SvgIconKind.ChevronDown:
                g.DrawLines(pen, [P(r, 5, 9), P(r, 12, 16), P(r, 19, 9)]);
                break;
            case SvgIconKind.ChevronLeft:
                g.DrawLines(pen, [P(r, 15, 5), P(r, 8, 12), P(r, 15, 19)]);
                break;
            case SvgIconKind.ChevronRight:
                g.DrawLines(pen, [P(r, 9, 5), P(r, 16, 12), P(r, 9, 19)]);
                break;
            case SvgIconKind.FrontView:
                g.FillRectangle(fill, Rect(r, 4, 4, 16, 16));
                DrawRectangle(g, pen, Rect(r, 4, 4, 16, 16));
                g.DrawLine(thinPen, P(r, 12, 6), P(r, 12, 18));
                g.DrawLine(thinPen, P(r, 6, 12), P(r, 18, 12));
                g.FillEllipse(solidFill, Rect(r, 10, 10, 4, 4));
                break;
            case SvgIconKind.Camera:
                // Shot camera: body, viewfinder bump, lens and flash.
                DrawRectangle(g, pen, Rect(r, 3, 8, 18, 11));
                g.DrawLine(pen, P(r, 8, 8), P(r, 10, 4));
                g.DrawLine(pen, P(r, 10, 4), P(r, 15, 4));
                g.DrawLine(pen, P(r, 15, 4), P(r, 17, 8));
                g.DrawEllipse(pen, Rect(r, 8, 11, 8, 8));
                g.FillEllipse(solidFill, Rect(r, 16, 10, 2, 2));
                break;
            case SvgIconKind.Close:
                g.DrawLine(pen, P(r, 5, 5), P(r, 19, 19));
                g.DrawLine(pen, P(r, 19, 5), P(r, 5, 19));
                break;
            case SvgIconKind.Info:
            {
                g.DrawEllipse(pen, Rect(r, 3, 3, 18, 18));
                using var dot = new SolidBrush(color);
                g.FillEllipse(dot, Rect(r, 11, 6, 2, 2));
                g.DrawLine(pen, P(r, 12, 11), P(r, 12, 18));
                break;
            }
            case SvgIconKind.Warning:
            {
                DrawPolygon(g, pen, [P(r, 12, 2), P(r, 22, 21), P(r, 2, 21)]);
                g.DrawLine(pen, P(r, 12, 8), P(r, 12, 14));
                using var dot = new SolidBrush(color);
                g.FillEllipse(dot, Rect(r, 11, 17, 2, 2));
                break;
            }
            case SvgIconKind.Error:
                g.DrawEllipse(pen, Rect(r, 3, 3, 18, 18));
                g.DrawLine(pen, P(r, 8, 8), P(r, 16, 16));
                g.DrawLine(pen, P(r, 16, 8), P(r, 8, 16));
                break;
            case SvgIconKind.Question:
            {
                g.DrawEllipse(pen, Rect(r, 3, 3, 18, 18));
                g.DrawArc(pen, Rect(r, 8, 6, 8, 8), 195, 255);
                g.DrawLine(pen, P(r, 12, 13), P(r, 12, 16));
                using var dot = new SolidBrush(color);
                g.FillEllipse(dot, Rect(r, 11, 18, 2, 2));
                break;
            }
            case SvgIconKind.Snap:
                g.DrawLine(pen, P(r, 6, 6), P(r, 18, 18));
                g.DrawLine(thinPen, P(r, 6, 18), P(r, 18, 6));
                g.DrawEllipse(pen, Rect(r, 9, 9, 6, 6));
                break;
            case SvgIconKind.Ruler:
            {
                var state = g.Save();
                g.TranslateTransform(r.Left + r.Width / 2, r.Top + r.Height / 2);
                g.RotateTransform(-45);
                var ruler = new RectangleF(-r.Width / 2, -r.Height / 2, r.Width, r.Height);
                DrawRectangle(g, pen, Rect(ruler, 0, 6, 24, 12));
                for (var x = 4; x < 24; x += 4)
                    g.DrawLine(thinPen, P(ruler, x, 6), P(ruler, x, x % 8 == 0 ? 12 : 10));
                g.Restore(state);
                break;
            }
            case SvgIconKind.Grid:
                for (var i = 6; i <= 18; i += 6)
                {
                    g.DrawLine(thinPen, P(r, i, 3), P(r, i, 21));
                    g.DrawLine(thinPen, P(r, 3, i), P(r, 21, i));
                }
                DrawRectangle(g, pen, Rect(r, 3, 3, 18, 18));
                break;
            case SvgIconKind.GoldenSpiral:
            {
                DrawRectangle(g, thinPen, Rect(r, 3, 5, 18, 14));
                var points = new PointF[36];
                var center = P(r, 10, 13);
                const float beta = 0.3063489f;
                for (var index = 0; index < points.Length; index++)
                {
                    var amount = index / (float)(points.Length - 1);
                    var theta = -MathF.Tau * 1.75f + MathF.Tau * 1.75f * amount;
                    var radius = 8.5f * MathF.Exp(beta * theta);
                    points[index] = new PointF(
                        center.X + MathF.Cos(theta) * radius * r.Width / 24f,
                        center.Y + MathF.Sin(theta) * radius * r.Height / 24f);
                }
                g.DrawLines(pen, points);
                break;
            }
            case SvgIconKind.PolarGrid:
                g.DrawEllipse(thinPen, Rect(r, 3, 3, 18, 18));
                g.DrawEllipse(thinPen, Rect(r, 6, 6, 12, 12));
                g.DrawEllipse(pen, Rect(r, 9, 9, 6, 6));
                g.DrawLine(thinPen, P(r, 12, 2), P(r, 12, 22));
                g.DrawLine(thinPen, P(r, 2, 12), P(r, 22, 12));
                g.DrawLine(thinPen, P(r, 5, 5), P(r, 19, 19));
                g.DrawLine(thinPen, P(r, 19, 5), P(r, 5, 19));
                break;
#if !EXCLUDE_BENCHMARKS
            case SvgIconKind.FlaDiagnostics:
                g.DrawLines(pen, new[] { P(r, 3, 6), P(r, 3, 2), P(r, 15, 2), P(r, 21, 8), P(r, 15, 8), P(r, 15, 2) });
                g.DrawLines(pen, new[] { P(r, 3, 20), P(r, 3, 22), P(r, 21, 22), P(r, 21, 20) });
                g.DrawLines(pen, new[] { P(r, 6, 10), P(r, 2, 10), P(r, 2, 17) });
                g.DrawLine(pen, P(r, 2, 13), P(r, 5, 13));
                g.DrawLines(pen, new[] { P(r, 9, 10), P(r, 9, 17), P(r, 13, 17) });
                g.DrawLines(pen, new[] { P(r, 15, 17), P(r, 18, 10), P(r, 21, 17) });
                g.DrawLine(pen, P(r, 16, 15), P(r, 20, 15));
                break;
#endif
            case SvgIconKind.PropertiesPanel:
                DrawRectangle(g, pen, Rect(r, 3, 4, 18, 16));
                g.FillRectangle(fill, Rect(r, 14, 5, 6, 14));
                g.DrawLine(thinPen, P(r, 14, 4), P(r, 14, 20));
                g.DrawLine(thinPen, P(r, 6, 8), P(r, 11, 8));
                g.DrawLine(thinPen, P(r, 6, 12), P(r, 11, 12));
                g.DrawLine(thinPen, P(r, 6, 16), P(r, 10, 16));
                break;
            case SvgIconKind.TimelinePanel:
                DrawRectangle(g, pen, Rect(r, 3, 4, 18, 16));
                g.FillRectangle(fill, Rect(r, 4, 13, 16, 6));
                g.DrawLine(thinPen, P(r, 3, 13), P(r, 21, 13));
                g.DrawLine(thinPen, P(r, 8, 14), P(r, 8, 19));
                g.DrawLine(thinPen, P(r, 13, 14), P(r, 13, 19));
                g.DrawLine(thinPen, P(r, 17, 14), P(r, 17, 19));
                g.DrawLine(pen, P(r, 10, 6), P(r, 10, 12));
                g.FillEllipse(fill, Rect(r, 8, 5, 4, 4));
                break;
            case SvgIconKind.Light:
                g.FillEllipse(fill, Rect(r, 6, 3, 12, 12));
                g.DrawEllipse(pen, Rect(r, 6, 3, 12, 12));
                g.DrawLine(thinPen, P(r, 9, 14), P(r, 9, 17));
                g.DrawLine(thinPen, P(r, 15, 14), P(r, 15, 17));
                g.DrawLine(pen, P(r, 9, 17), P(r, 15, 17));
                g.DrawLine(pen, P(r, 10, 20), P(r, 14, 20));
                DrawLightRays(g, thinPen, r, 12, 9, 9, 0, 8);
                break;
            case SvgIconKind.DirectionalLight:
                g.FillEllipse(fill, Rect(r, 3, 3, 8, 8));
                g.DrawEllipse(pen, Rect(r, 3, 3, 8, 8));
                g.DrawLine(pen, P(r, 10, 10), P(r, 20, 20));
                DrawChevron(g, pen, P(r, 20, 20), 1);
                g.DrawLine(thinPen, P(r, 13, 7), P(r, 21, 15));
                g.DrawLine(thinPen, P(r, 7, 13), P(r, 15, 21));
                break;
            case SvgIconKind.PointLight:
                g.FillEllipse(fill, Rect(r, 7, 7, 10, 10));
                g.DrawEllipse(pen, Rect(r, 7, 7, 10, 10));
                g.FillEllipse(solidFill, Rect(r, 10, 10, 4, 4));
                DrawLightRays(g, pen, r, 12, 12, 9, 0, 8);
                break;
            case SvgIconKind.AreaLight:
            {
                var panel = new[]
                {
                    P(r, 5, 6), P(r, 19, 4), P(r, 19, 15), P(r, 5, 17)
                };
                g.FillPolygon(fill, panel);
                DrawPolygon(g, pen, panel);
                g.DrawLine(thinPen, P(r, 8, 9), P(r, 16, 8));
                g.DrawLine(thinPen, P(r, 8, 13), P(r, 16, 12));
                g.DrawLine(pen, P(r, 8, 18), P(r, 8, 22));
                g.DrawLine(pen, P(r, 12, 17), P(r, 12, 21));
                g.DrawLine(pen, P(r, 16, 16), P(r, 16, 20));
                break;
            }
            case SvgIconKind.AmbientLight:
                g.FillEllipse(fill, Rect(r, 8, 8, 8, 8));
                g.DrawEllipse(pen, Rect(r, 8, 8, 8, 8));
                g.DrawArc(thinPen, Rect(r, 4, 4, 16, 16), 205, 250);
                g.DrawArc(pen, Rect(r, 2, 2, 20, 20), 25, 250);
                DrawChevron(g, thinPen, P(r, 19, 7), 1);
                DrawChevron(g, pen, P(r, 5, 18), 3);
                break;
            case SvgIconKind.TrimLeft:
            case SvgIconKind.TrimRight:
            case SvgIconKind.SplitClip:
            case SvgIconKind.PasteClip:
            case SvgIconKind.Undo:
            case SvgIconKind.Redo:
            case SvgIconKind.ResetEdit:
            case SvgIconKind.AudioWave:
            case SvgIconKind.AudioAdd:
            case SvgIconKind.AudioImport:
            case SvgIconKind.AudioMicrophone:
            case SvgIconKind.AudioSplit:
            case SvgIconKind.AudioDelete:
            case SvgIconKind.AudioSpeaker:
            case SvgIconKind.AudioMuted:
            case SvgIconKind.AudioSolo:
            {
                using var line = new Pen(color, referenceSize / 12.5f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                PointF V(float x, float y) => P(referenceBounds, x, y);
                RectangleF Box(float x, float y, float w, float h) => Rect(referenceBounds, x, y, w, h);
                switch (kind)
                {
                    case SvgIconKind.TrimLeft:
                    case SvgIconKind.TrimRight:
                    {
                        var left = kind == SvgIconKind.TrimLeft;
                        PointF Side(float x, float y) => V(left ? x : 24 - x, y);
                        g.DrawLine(line, Side(12, 2), Side(12, 22));
                        g.DrawLines(line, [Side(15, 6), Side(22, 6), Side(22, 18), Side(15, 18)]);
                        g.DrawLine(line, Side(2, 12), Side(9, 12));
                        g.DrawLines(line, [Side(6, 8), Side(2, 12), Side(6, 16)]);
                        break;
                    }
                    case SvgIconKind.SplitClip:
                        g.DrawLine(line, V(12, 2), V(12, 22));
                        g.DrawLines(line, [V(8, 6), V(2, 6), V(2, 18), V(8, 18)]);
                        g.DrawLines(line, [V(16, 6), V(22, 6), V(22, 18), V(16, 18)]);
                        break;
                    case SvgIconKind.PasteClip:
                        g.DrawLines(line, [V(7, 5), V(4, 5), V(4, 21), V(20, 21), V(20, 5), V(17, 5)]);
                        DrawRectangle(g, line, Box(8, 2, 8, 5));
                        g.DrawLine(line, V(9, 12), V(15, 12));
                        g.DrawLine(line, V(9, 16), V(13, 16));
                        break;
                    case SvgIconKind.Undo:
                    case SvgIconKind.Redo:
                    {
                        PointF Turn(float x, float y) => V(kind == SvgIconKind.Undo ? x : 24 - x, y);
                        g.DrawLines(line, [Turn(8, 4), Turn(3, 9), Turn(8, 14)]);
                        g.DrawBezier(line, Turn(3, 9), Turn(14, 9), Turn(21, 7), Turn(21, 19));
                        break;
                    }
                    case SvgIconKind.ResetEdit:
                        g.DrawArc(line, Box(3, 3, 18, 18), 210, 290);
                        g.DrawLines(line, [V(3, 3), V(3, 9), V(9, 9)]);
                        break;
                    case SvgIconKind.AudioWave:
                        g.DrawLine(line, V(2, 10), V(2, 14));
                        g.DrawLine(line, V(7, 6), V(7, 18));
                        g.DrawLine(line, V(12, 2), V(12, 22));
                        g.DrawLine(line, V(17, 8), V(17, 16));
                        g.DrawLine(line, V(22, 5), V(22, 19));
                        break;
                    case SvgIconKind.AudioAdd:
                    case SvgIconKind.AudioImport:
                        g.FillEllipse(solidFill, Box(1, 14, 8, 7));
                        g.DrawLines(line, [V(8, 17), V(8, 5), V(15, 3)]);
                        if (kind == SvgIconKind.AudioAdd)
                        {
                            g.DrawLine(line, V(13, 14), V(23, 14));
                            g.DrawLine(line, V(18, 9), V(18, 19));
                        }
                        else
                        {
                            g.DrawLine(line, V(18, 7), V(18, 17));
                            g.DrawLines(line, [V(14, 13), V(18, 17), V(22, 13)]);
                            g.DrawLine(line, V(13, 21), V(23, 21));
                        }
                        break;
                    case SvgIconKind.AudioMicrophone:
                        g.DrawArc(line, Box(8, 2, 8, 8), 180, 180);
                        g.DrawArc(line, Box(8, 6, 8, 8), 0, 180);
                        g.DrawLine(line, V(8, 6), V(8, 10));
                        g.DrawLine(line, V(16, 6), V(16, 10));
                        g.DrawArc(line, Box(4, 2, 16, 16), 0, 180);
                        g.DrawLine(line, V(12, 18), V(12, 22));
                        g.DrawLine(line, V(8, 22), V(16, 22));
                        break;
                    case SvgIconKind.AudioSplit:
                        g.DrawEllipse(line, Box(2, 3, 7, 7));
                        g.DrawEllipse(line, Box(2, 14, 7, 7));
                        g.DrawLine(line, V(8, 9), V(21, 20));
                        g.DrawLine(line, V(8, 15), V(21, 4));
                        break;
                    case SvgIconKind.AudioDelete:
                        g.DrawLines(line, [V(5, 6), V(7, 21), V(17, 21), V(19, 6)]);
                        g.DrawLine(line, V(3, 6), V(21, 6));
                        g.DrawLine(line, V(9, 2), V(15, 2));
                        g.DrawLine(line, V(10, 10), V(10, 17));
                        g.DrawLine(line, V(14, 10), V(14, 17));
                        break;
                    case SvgIconKind.AudioSolo:
                        g.DrawArc(line, Box(3, 3, 18, 18), 180, 180);
                        DrawRectangle(g, line, Box(3, 12, 5, 8));
                        DrawRectangle(g, line, Box(16, 12, 5, 8));
                        break;
                    default:
                        g.DrawPolygon(line, [V(2, 9), V(6, 9), V(12, 4), V(12, 20), V(6, 15), V(2, 15)]);
                        if (kind == SvgIconKind.AudioMuted)
                        {
                            g.DrawLine(line, V(16, 9), V(22, 15));
                            g.DrawLine(line, V(16, 15), V(22, 9));
                        }
                        else
                        {
                            g.DrawArc(line, Box(8, 7, 10, 10), -45, 90);
                            g.DrawArc(line, Box(4, 3, 18, 18), -45, 90);
                        }
                        break;
                }
                break;
            }
            case SvgIconKind.TimelinePlay:
            case SvgIconKind.TimelinePause:
            case SvgIconKind.TimelineLoop:
            {
                using var outline = new Pen(color, referenceSize / 12f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                PointF V(float x, float y) => P(referenceBounds, x, y);
                if (kind == SvgIconKind.TimelinePlay)
                {
                    g.DrawPolygon(outline, [V(4, 3), V(20, 12), V(4, 21)]);
                    break;
                }
                if (kind == SvgIconKind.TimelinePause)
                {
                    g.DrawLine(outline, V(8, 3), V(8, 21));
                    g.DrawLine(outline, V(16, 3), V(16, 21));
                    break;
                }

                using var upper = new GraphicsPath();
                upper.AddLine(V(6, 6), V(14, 6));
                upper.AddBezier(V(14, 6), V(19, 6), V(22, 9), V(21, 14));
                g.DrawPath(outline, upper);
                g.FillPolygon(solidFill, [V(4, 6), V(9, 3), V(9, 9)]);

                using var lower = new GraphicsPath();
                lower.AddBezier(V(3, 10), V(2, 15), V(5, 18), V(10, 18));
                lower.AddLine(V(10, 18), V(18, 18));
                g.DrawPath(outline, lower);
                g.FillPolygon(solidFill, [V(20, 18), V(15, 15), V(15, 21)]);
                break;
            }
            case SvgIconKind.TimelineFolder:
            {
                var xml = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1024 1024' fill='#{color.R:X2}{color.G:X2}{color.B:X2}' fill-opacity='{(color.A / 255f).ToString(System.Globalization.CultureInfo.InvariantCulture)}'><path stroke='#{color.R:X2}{color.G:X2}{color.B:X2}' stroke-width='18' stroke-linejoin='round' d='M111.104 388.096h25.088V165.888c0-18.432 15.36-33.792 33.792-33.792h250.368c9.728 0 19.456 4.608 25.6 12.288l116.224 126.464h292.352c18.432 0 33.28 14.848 33.792 33.28v83.456h25.6c18.432 0 33.28 14.848 33.28 33.28 0 2.048 0 3.584-0.512 5.632l-53.248 431.616c-1.536 10.24-7.168 18.944-15.36 24.576a32.8704 32.8704 0 0 1-23.552 9.728H169.984c-8.704 0-16.896-3.072-23.04-9.216-8.704-6.144-14.336-15.36-15.872-26.112L77.824 425.472c-2.56-17.92 10.24-34.816 28.672-36.864h1.024l3.584-0.512z m92.16 0h617.984v-49.664h-273.92V337.92c-9.216 0-17.92-4.096-24.064-10.752L405.504 199.68H203.264v188.416zM875.52 455.168H148.992l45.056 365.568h635.904l45.568-365.568z'/></svg>";
                var document = Svg.SvgDocument.FromSvg<Svg.SvgDocument>(xml);
                using var bitmap = document.Draw(Math.Max(1, (int)referenceSize), Math.Max(1, (int)referenceSize));
                g.DrawImage(bitmap, referenceBounds);
                break;
            }
            case SvgIconKind.SoloLayerVisible:
            case SvgIconKind.SoloUnlockLayerVisible:
            case SvgIconKind.AllLayersVisible:
            case SvgIconKind.LinearAutoKeyframe:
            case SvgIconKind.LinearLayerParenting:
            {
                using var outline = new Pen(color, referenceSize / 12f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                PointF V(float x, float y) => P(referenceBounds, x, y);
                if (kind is SvgIconKind.SoloLayerVisible or SvgIconKind.SoloUnlockLayerVisible or SvgIconKind.AllLayersVisible)
                {
                    PointF[] layer = kind == SvgIconKind.AllLayersVisible
                        ? [V(2, 7), V(10, 3), V(18, 7), V(10, 11)]
                        : [V(4, 12), V(12, 8), V(20, 12), V(12, 16)];
                    g.DrawPolygon(outline, layer);
                    if (kind == SvgIconKind.AllLayersVisible)
                    {
                        g.DrawLines(outline, [V(2, 10.5f), V(10, 14.5f), V(18, 10.5f)]);
                        g.DrawLines(outline, [V(2, 14), V(10, 18), V(12, 17)]);
                    }
                    if (kind == SvgIconKind.SoloUnlockLayerVisible)
                    {
                        // Open padlock badge: the left shackle leg plugs into the body while the
                        // right leg stops short of it, so the shackle reads as lifted/unlocked.
                        g.DrawRectangle(outline, Rect(referenceBounds, 15f, 18.8f, 6.8f, 4.6f));
                        g.DrawArc(outline, Rect(referenceBounds, 16.2f, 14.6f, 4.4f, 4.4f), 180f, 180f);
                        g.DrawLine(outline, V(16.2f, 16.8f), V(16.2f, 19.4f));
                        g.DrawLine(outline, V(20.6f, 16.8f), V(20.6f, 17.7f));
                    }
                    else
                    {
                        using var eye = new GraphicsPath();
                        eye.AddBezier(V(13, 20), V(15.5f, 16.5f), V(20.5f, 16.5f), V(23, 20));
                        eye.AddBezier(V(23, 20), V(20.5f, 23.5f), V(15.5f, 23.5f), V(13, 20));
                        g.DrawPath(outline, eye);
                        g.DrawEllipse(outline, Rect(referenceBounds, 16.75f, 18.75f, 2.5f, 2.5f));
                    }
                }
                else if (kind == SvgIconKind.LinearAutoKeyframe)
                {
                    g.DrawLines(outline, [V(12, 10), V(15.5f, 2), V(19, 10)]);
                    g.DrawLine(outline, V(13.5f, 7), V(17.5f, 7));
                    g.DrawRectangle(outline, Rect(referenceBounds, 3, 13, 18, 8));
                    g.DrawEllipse(outline, Rect(referenceBounds, 10.5f, 15.5f, 3, 3));
                }
                else
                {
                    g.DrawRectangle(outline, Rect(referenceBounds, 3, 3, 18, 6));
                    g.DrawRectangle(outline, Rect(referenceBounds, 9, 15, 12, 6));
                    g.DrawLines(outline, [V(5, 9), V(5, 18), V(9, 18)]);
                }
                break;
            }
            case SvgIconKind.AssetFolder:
            case SvgIconKind.AssetFolderPlus:
            case SvgIconKind.AssetOpen:
            case SvgIconKind.AssetAdd:
            case SvgIconKind.AssetTags:
            case SvgIconKind.AssetSymbol:
            case SvgIconKind.AssetCube:
            case SvgIconKind.AssetImage:
            case SvgIconKind.AssetSvg:
            {
                // Match the supplied import mark: 24-unit canvas, rounded 1.65-unit strokes.
                using var assetPen = new Pen(color, kind == SvgIconKind.AssetAdd ? referenceSize / 12f : referenceSize * 1.65f / 24f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                PointF A(float x, float y) => P(referenceBounds, x, y);
                void Line(float x1, float y1, float x2, float y2) =>
                    g.DrawLine(assetPen, A(x1, y1), A(x2, y2));
                void RoundedFrame(float x, float y, float w, float h)
                {
                    using var path = new GraphicsPath();
                    var box = Rect(referenceBounds, x, y, w, h);
                    var diameter = referenceSize * 4f / 24f;
                    path.AddArc(box.Left, box.Top, diameter, diameter, 180, 90);
                    path.AddArc(box.Right - diameter, box.Top, diameter, diameter, 270, 90);
                    path.AddArc(box.Right - diameter, box.Bottom - diameter, diameter, diameter, 0, 90);
                    path.AddArc(box.Left, box.Bottom - diameter, diameter, diameter, 90, 90);
                    path.CloseFigure();
                    g.DrawPath(assetPen, path);
                }
                switch (kind)
                {
                    case SvgIconKind.AssetFolder:
                    case SvgIconKind.AssetFolderPlus:
                    {
                        using var path = new GraphicsPath();
                        path.AddLine(A(3, 19), A(3, 6));
                        path.AddBezier(A(3, 6), A(3, 4), A(4, 3), A(6, 3));
                        path.AddLine(A(6, 3), A(9, 3));
                        path.AddLine(A(9, 3), A(12, 6));
                        path.AddLine(A(12, 6), A(19, 6));
                        path.AddBezier(A(19, 6), A(21, 6), A(21, 7), A(21, 9));
                        path.AddLine(A(21, 9), A(21, 19));
                        path.AddBezier(A(21, 19), A(21, 21), A(20, 21), A(18, 21));
                        path.AddLine(A(18, 21), A(6, 21));
                        path.AddBezier(A(6, 21), A(4, 21), A(3, 21), A(3, 19));
                        path.CloseFigure();
                        g.FillPath(fill, path);
                        g.DrawPath(assetPen, path);
                        if (kind == SvgIconKind.AssetFolderPlus)
                        { Line(12, 10, 12, 17); Line(8.5f, 13.5f, 15.5f, 13.5f); }
                        break;
                    }
                    case SvgIconKind.AssetOpen:
                    {
                        using var frame = new GraphicsPath();
                        frame.AddLine(A(12, 3), A(6, 3));
                        frame.AddBezier(A(6, 3), A(4, 3), A(3, 4), A(3, 6));
                        frame.AddLine(A(3, 6), A(3, 18));
                        frame.AddBezier(A(3, 18), A(3, 20), A(4, 21), A(6, 21));
                        frame.AddLine(A(6, 21), A(12, 21));
                        g.DrawPath(assetPen, frame);
                        Line(10, 12, 21, 12);
                        g.DrawLines(assetPen, [A(17, 8), A(21, 12), A(17, 16)]);
                        break;
                    }
                    case SvgIconKind.AssetAdd:
                        Line(12, 3, 12, 21); Line(3, 12, 21, 12);
                        break;
                    case SvgIconKind.AssetTags:
                        g.DrawPolygon(assetPen, [A(3, 3), A(12, 3), A(21, 12), A(12, 21), A(3, 12)]);
                        g.FillEllipse(solidFill, Rect(referenceBounds, 6, 6, 2.5f, 2.5f));
                        break;
                    case SvgIconKind.AssetSymbol:
                    {
                        var layer = new[] { A(2, 8), A(12, 3), A(22, 8), A(12, 13) };
                        g.FillPolygon(fill, layer);
                        g.DrawPolygon(assetPen, layer);
                        g.DrawLines(assetPen, [A(2, 12), A(12, 17), A(22, 12)]);
                        g.DrawLines(assetPen, [A(2, 16), A(12, 21), A(22, 16)]);
                        break;
                    }
                    case SvgIconKind.AssetCube:
                        g.FillPolygon(fill, new[] { A(12, 12), A(21, 7), A(21, 17), A(12, 22) });
                        g.DrawPolygon(assetPen, [A(12, 2), A(21, 7), A(21, 17), A(12, 22), A(3, 17), A(3, 7)]);
                        g.DrawLines(assetPen, [A(3, 7), A(12, 12), A(21, 7)]);
                        Line(12, 12, 12, 22);
                        break;
                    case SvgIconKind.AssetImage:
                        RoundedFrame(2, 4, 20, 16);
                        g.FillEllipse(solidFill, Rect(referenceBounds, 5, 7, 3.5f, 3.5f));
                        g.FillPolygon(fill, new[] { A(3, 18), A(9, 12), A(12, 15), A(17, 10), A(22, 15), A(21, 20), A(4, 20) });
                        g.DrawLines(assetPen, [A(3, 18), A(9, 12), A(12, 15), A(17, 10), A(22, 15)]);
                        break;
                    case SvgIconKind.AssetSvg:
                        Line(4, 5, 20, 5);
                        g.DrawBezier(assetPen, A(3, 18), A(3, 1), A(21, 1), A(21, 18));
                        foreach (var x in new[] { 3, 21 })
                        {
                            g.FillEllipse(solidFill, Rect(referenceBounds, x - 1.6f, 3.4f, 3.2f, 3.2f));
                            g.FillRectangle(solidFill, Rect(referenceBounds, x - 2, 16, 4, 4));
                        }
                        g.FillRectangle(solidFill, Rect(referenceBounds, 10, 3, 4, 4));
                        break;
                }
                break;
            }
            case SvgIconKind.Acknowledgements:
            {
                var xml = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1024 1024' fill='#{color.R:X2}{color.G:X2}{color.B:X2}'><path d='M512 180.195556Q443.178667 128 355.555556 128q-111.800889 0-190.919112 78.336Q85.333333 284.842667 85.333333 395.975111q0 301.368889 406.215111 523.235556 2.346667 1.28 4.835556 2.275555 2.474667 0.967111 5.063111 1.635556 2.588444 0.654222 5.233778 0.995555 2.645333 0.327111 5.319111 0.327111t5.319111-0.327111q2.645333-0.341333 5.233778-0.995555 2.588444-0.668444 5.077333-1.635556 2.474667-0.995556 4.835556-2.275555Q938.666667 697.358222 938.666667 395.989333q0-111.132444-79.303111-189.639111Q780.245333 128 668.444444 128q-87.623111 0-156.444444 52.195556z m-287.331556 86.784Q278.855111 213.333333 355.555556 213.333333q72.248889 0 126.435555 53.646223 1.464889 1.464889 3.086222 2.773333 1.621333 1.322667 3.356445 2.460444 1.735111 1.152 3.569778 2.133334 1.848889 0.981333 3.768888 1.763555 1.92 0.796444 3.911112 1.393778 1.991111 0.611556 4.039111 1.009778 2.048 0.398222 4.124444 0.611555 2.076444 0.199111 4.152889 0.199111t4.152889-0.199111q2.076444-0.213333 4.124444-0.611555 2.033778-0.398222 4.039111-0.995556 1.991111-0.611556 3.911112-1.408 1.934222-0.782222 3.768888-1.763555 1.848889-0.981333 3.569778-2.133334 1.735111-1.137778 3.356445-2.460444 1.621333-1.308444 3.100444-2.773333Q596.195556 213.333333 668.444444 213.333333q76.714667 0 130.887112 53.646223Q853.333333 320.455111 853.333333 395.975111q0 243.555556-341.333333 436.977778-341.333333-193.422222-341.333333-436.977778 0-75.52 54.001777-128.995555z m493.824 147.797333q-4.593778 40.803556-40.362666 84.380444l65.962666 54.129778q51.768889-63.089778 59.192889-128.952889 7.623111-67.598222-31.488-133.262222l-73.315555 43.648q24.405333 40.988444 20.010666 80.071111z'/></svg>";
                var document = Svg.SvgDocument.FromSvg<Svg.SvgDocument>(xml);
                using var bitmap = document.Draw(Math.Max(1, (int)referenceSize), Math.Max(1, (int)referenceSize));
                g.DrawImage(bitmap, referenceBounds);
                break;
            }
            case SvgIconKind.ImportImage:
            {
                // Keep the supplied image/upload geometry; theme color comes from the button.
                var xml = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1024 1024' fill='#{color.R:X2}{color.G:X2}{color.B:X2}' fill-opacity='{(color.A / 255f).ToString(System.Globalization.CultureInfo.InvariantCulture)}'><path d='M721.984 599.68a73.664 73.664 0 0 1 92.032 0l136 108.8a35.2 35.2 0 0 1-44.032 55.04l-102.784-82.368V928a35.2 35.2 0 1 1-70.4 0v-246.848L630.016 763.52a35.2 35.2 0 0 1-44.032-55.04l136-108.8zM386.56 295.808a81.664 81.664 0 1 1 0 163.392 81.664 81.664 0 0 1 0-163.392z'/><path d='M730.88 112a181.12 181.12 0 0 1 181.184 181.184L912 512l-0.192 1.536a33.92 33.92 0 0 1-0.448 4.032c-0.128 0.896-0.256 1.856-0.512 2.752a35.136 35.136 0 0 1-2.56 7.04c-0.256 0.512-0.32 1.024-0.64 1.536-0.192 0.384-0.512 0.704-0.768 1.088a33.664 33.664 0 0 1-6.4 7.808 34.112 34.112 0 0 1-8.96 6.016l-3.008 1.216c-1.024 0.32-2.048 0.704-3.136 0.96a34.816 34.816 0 0 1-7.296 1.088l-1.28 0.128-1.344-0.128a34.752 34.752 0 0 1-13.952-3.52c-0.512-0.256-1.088-0.384-1.536-0.64-150.08-81.792-309.888-29.376-439.488 52.096-64 40.192-118.272 86.144-156.608 122.176a1036.672 1036.672 0 0 0-55.936 56.768l-2.816 3.2-0.64 0.768-0.192 0.192-5.12 4.928c-0.896 0.64-1.856 1.152-2.752 1.728 18.944 33.92 55.104 56.768 96.704 56.768h218.944a35.2 35.2 0 0 1 0 70.4h-218.88a181.12 181.12 0 0 1-181.184-181.12V293.12a181.12 181.12 0 0 1 181.12-181.12h437.76z m-437.76 70.4c-61.12 0-110.72 49.6-110.72 110.72v405.44a1147.264 1147.264 0 0 1 200.576-163.2c123.648-77.696 291.136-141.696 458.56-78.208l0.128-164.032a110.72 110.72 0 0 0-110.72-110.72H293.12z'/></svg>";
                var document = Svg.SvgDocument.FromSvg<Svg.SvgDocument>(xml);
                using var bitmap = document.Draw(Math.Max(1, (int)referenceSize), Math.Max(1, (int)referenceSize));
                g.DrawImage(bitmap, referenceBounds);
                break;
            }
            case SvgIconKind.Image:
                DrawRectangle(g, pen, Rect(r, 3, 5, 18, 14));
                g.DrawEllipse(thinPen, Rect(r, 6, 8, 3, 3));
                g.DrawLines(pen, new[]
                {
                    P(r, 4, 18),
                    P(r, 9, 12),
                    P(r, 13, 16),
                    P(r, 16, 13),
                    P(r, 20, 18)
                });
                break;
            case SvgIconKind.Objects:
                DrawRectangle(g, thinPen, Rect(r, 5, 5, 8, 8));
                g.DrawEllipse(pen, Rect(r, 11, 11, 8, 8));
                break;
            case SvgIconKind.TightFit:
                DrawRectangle(g, thinPen, Rect(r, 5, 5, 14, 14));
                g.DrawLine(pen, P(r, 2, 12), P(r, 8, 12));
                g.DrawLine(pen, P(r, 16, 12), P(r, 22, 12));
                g.DrawLine(pen, P(r, 12, 2), P(r, 12, 8));
                g.DrawLine(pen, P(r, 12, 16), P(r, 12, 22));
                break;
            case SvgIconKind.Align:
                g.DrawLine(pen, P(r, 4, 4), P(r, 4, 20));
                g.DrawLine(thinPen, P(r, 8, 7), P(r, 20, 7));
                g.DrawLine(thinPen, P(r, 8, 12), P(r, 16, 12));
                g.DrawLine(thinPen, P(r, 8, 17), P(r, 21, 17));
                break;
            case SvgIconKind.TextAlignLeft:
                DrawTextAlignmentGlyph(g, pen, r, TextHorizontalAlignment.Left);
                break;
            case SvgIconKind.TextAlignCenter:
                DrawTextAlignmentGlyph(g, pen, r, TextHorizontalAlignment.Center);
                break;
            case SvgIconKind.TextAlignRight:
                DrawTextAlignmentGlyph(g, pen, r, TextHorizontalAlignment.Right);
                break;
            case SvgIconKind.Angle:
                g.DrawLine(pen, P(r, 5, 19), P(r, 19, 19));
                g.DrawLine(pen, P(r, 5, 19), P(r, 17, 7));
                g.DrawArc(thinPen, Rect(r, 7, 11, 10, 10), 225, 45);
                break;
            case SvgIconKind.Ratio:
                DrawRectangle(g, pen, Rect(r, 4, 7, 16, 10));
                g.DrawLine(thinPen, P(r, 8, 7), P(r, 8, 17));
                g.DrawLine(thinPen, P(r, 16, 7), P(r, 16, 17));
                break;
            case SvgIconKind.RatioLocked:
            case SvgIconKind.RatioUnlocked:
            {
                var shackleTop = kind == SvgIconKind.RatioLocked ? 1 : -2;
                DrawRectangle(g, pen, Rect(r, 3, 10, 18, 13));
                g.DrawArc(pen, Rect(r, 6, shackleTop, 12, 12), 180, 180);
                g.DrawLine(pen, P(r, 6, shackleTop + 6), P(r, 6, 10));
                g.DrawLine(pen, P(r, 18, shackleTop + 6), P(r, 18, kind == SvgIconKind.RatioLocked ? 10 : 5));
                break;
            }
            case SvgIconKind.RestoreSize:
                DrawRectangle(g, thinPen, Rect(r, 5, 5, 14, 14));
                g.DrawLine(pen, P(r, 3, 12), P(r, 9, 12));
                g.DrawLine(pen, P(r, 15, 12), P(r, 21, 12));
                DrawChevron(g, pen, P(r, 9, 12), 1);
                DrawChevron(g, pen, P(r, 15, 12), 3);
                break;
        }

        g.SmoothingMode = oldMode;
    }

    private static bool IsPrimaryToolIcon(SvgIconKind kind)
    {
        return kind is SvgIconKind.Select
            or SvgIconKind.InspectorSettings or SvgIconKind.InspectorObject
            or SvgIconKind.InspectorTools or SvgIconKind.InspectorProperties
            or SvgIconKind.InspectorPhysics or SvgIconKind.InspectorCamera
            or SvgIconKind.InspectorScene or SvgIconKind.InspectorColor
            or SvgIconKind.MinecraftScene or SvgIconKind.MinecraftImportFile or SvgIconKind.MinecraftEnvironment
#if !EXCLUDE_BENCHMARKS
            or SvgIconKind.CharacterStudio
#endif
            or SvgIconKind.MinecraftParticles
            or SvgIconKind.DirectSelect
            or SvgIconKind.PolygonLasso
            or SvgIconKind.FreehandLasso
            or SvgIconKind.Transform
            or SvgIconKind.Transform3D
            or SvgIconKind.Distort
            or SvgIconKind.Pan
            or SvgIconKind.Rectangle
            or SvgIconKind.Ellipse
            or SvgIconKind.Triangle
            or SvgIconKind.Polygon
            or SvgIconKind.Star
            or SvgIconKind.Line
            or SvgIconKind.Pen
            or SvgIconKind.SimplePen
            or SvgIconKind.Pencil
            or SvgIconKind.Brush
            or SvgIconKind.PressureBrush
            or SvgIconKind.MixingBrush
            or SvgIconKind.Text
            or SvgIconKind.Fill
            or SvgIconKind.InkBottle
            or SvgIconKind.Eyedropper
            or SvgIconKind.Gradient
            or SvgIconKind.Vault
            or SvgIconKind.Eraser;
    }

    private static void FillHandle(Graphics g, Brush brush, RectangleF r, float x, float y)
    {
        g.FillRectangle(brush, Rect(r, x - 1.5f, y - 1.5f, 3, 3));
    }

    private static void DrawBrushGlyph(
        Graphics g,
        Pen pen,
        Pen thinPen,
        Brush fill,
        RectangleF r,
        bool pressure)
    {
        var handle = new[] { P(r, 13, 3), P(r, 21, 7), P(r, 12, 16), P(r, 8, 13) };
        g.FillPolygon(fill, handle);
        g.DrawPolygon(pen, handle);
        g.DrawLine(thinPen, P(r, 12, 13), P(r, 17, 8));

        using var bristles = new GraphicsPath();
        if (pressure)
        {
            bristles.AddBezier(P(r, 11, 14), P(r, 9, 17), P(r, 11, 20), P(r, 3, 22));
            bristles.AddBezier(P(r, 3, 22), P(r, 7, 18), P(r, 3, 15), P(r, 11, 14));
            g.DrawLine(pen, P(r, 4, 3), P(r, 4, 10));
            DrawChevron(g, pen, P(r, 4, 11), 2);
        }
        else
        {
            bristles.AddBezier(P(r, 10, 14), P(r, 8, 16), P(r, 9, 20), P(r, 4, 22));
            bristles.AddBezier(P(r, 4, 22), P(r, 6, 18), P(r, 3, 16), P(r, 10, 14));
        }
        bristles.CloseFigure();
        g.FillPath(fill, bristles);
        g.DrawPath(pen, bristles);
    }

    private static void DrawTextAlignmentGlyph(
        Graphics g,
        Pen pen,
        RectangleF r,
        TextHorizontalAlignment alignment)
    {
        ReadOnlySpan<float> widths = [16, 11, 16, 8];
        for (var index = 0; index < widths.Length; index++)
        {
            var width = widths[index];
            var x = alignment switch
            {
                TextHorizontalAlignment.Center => 12 - width * 0.5f,
                TextHorizontalAlignment.Right => 20 - width,
                _ => 4
            };
            var y = 5 + index * 5;
            g.DrawLine(pen, P(r, x, y), P(r, x + width, y));
        }
    }

    private static void DrawLightRays(
        Graphics graphics,
        Pen pen,
        RectangleF bounds,
        float centerX,
        float centerY,
        float radius,
        float startAngleDegrees,
        int count)
    {
        for (var index = 0; index < count; index++)
        {
            var angle = (startAngleDegrees + index * 360f / count) * MathF.PI / 180f;
            var innerRadius = radius - 3f;
            graphics.DrawLine(
                pen,
                P(bounds, centerX + MathF.Cos(angle) * innerRadius, centerY + MathF.Sin(angle) * innerRadius),
                P(bounds, centerX + MathF.Cos(angle) * radius, centerY + MathF.Sin(angle) * radius));
        }
    }

    internal static PointF[] SelectionArrowPointer(RectangleF bounds)
        => [P(bounds, 4, 2), P(bounds, 13, 21), P(bounds, 15, 13), P(bounds, 22, 12)];

    private static PointF P(RectangleF r, float x, float y) => new(r.Left + r.Width * x / 24f, r.Top + r.Height * y / 24f);

    private static RectangleF Rect(RectangleF r, float x, float y, float w, float h) => new(r.Left + r.Width * x / 24f, r.Top + r.Height * y / 24f, r.Width * w / 24f, r.Height * h / 24f);

    private static void DrawPolygon(Graphics g, Pen pen, PointF[] points) => g.DrawPolygon(pen, points);

    private static void DrawRectangle(Graphics g, Pen pen, RectangleF rect) => g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);

    private static PointF[] Star(RectangleF r)
    {
        var points = new PointF[10];
        var center = P(r, 12, 12);
        for (var i = 0; i < points.Length; i++)
        {
            var radius = i % 2 == 0 ? r.Width * 0.42f : r.Width * 0.18f;
            var angle = -MathF.PI / 2 + i * MathF.Tau / points.Length;
            points[i] = new PointF(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
        }

        return points;
    }

    private static void DrawChevron(Graphics g, Pen pen, PointF point, int direction)
    {
        var s = 3.5f;
        var points = direction switch
        {
            0 => new[] { new PointF(point.X - s, point.Y + s), point, new PointF(point.X + s, point.Y + s) },
            1 => new[] { new PointF(point.X - s, point.Y - s), point, new PointF(point.X - s, point.Y + s) },
            2 => new[] { new PointF(point.X - s, point.Y - s), point, new PointF(point.X + s, point.Y - s) },
            _ => new[] { new PointF(point.X + s, point.Y - s), point, new PointF(point.X + s, point.Y + s) }
        };
        g.DrawLines(pen, points);
    }
}
