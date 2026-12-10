using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private const int MinimumIntegerPanObjects = 256;
    private const int MaxIntegerPanBitmapExtent = 4096;
    private const long MaxIntegerPanBitmapBytes = 64L * 1024 * 1024;
    private const float IntegerPanPaddingPixels = 6;
    private const double IntegerPanAlignmentTolerance = 0.0001;

    private readonly Dictionary<int, IntegerPannedLayer?> _integerPannedLayers = [];
    private (StageControl Stage, VectorScene Scene, long Geometry, long Content, long Summary, long Presentation,
        long SelectionGeometry, int Frame, System.Drawing.Size Size) _integerPanContent;
    private long _integerPanBitmapBytes;
    private long _integerPanFrame = -1;
    private float _integerPanZoom;
    private bool _integerPanScaleStable;
    internal long IntegerPanLayerBuilds { get; private set; }
    internal long IntegerPanLayerReuses { get; private set; }

    private sealed class IntegerPannedLayer(RectangleF bounds, int[] objects)
    {
        public RectangleF Bounds { get; } = bounds;
        public int[] Objects { get; } = objects;
        public ID2D1Bitmap1? Bitmap { get; set; }
        public Rectangle RasterBounds { get; set; }
        public float CameraX { get; set; }
        public float CameraY { get; set; }
        public float Zoom { get; set; }
    }

    private bool TryDrawIntegerPannedLayer(StageControl stage, VectorScene scene, int layer, IReadOnlyList<int> visible)
    {
        if (visible.Count < MinimumIntegerPanObjects || _gpuDevice is null || _target is not ID2D1DeviceContext context
            || context.Transform != Matrix3x2.Identity
            || _capturingShotPreview || _recordingPlanarColorGroup || stage.RendersReferenceProjection
            || stage.UsesReferenceProjection || stage.PlanarCanvasRotation != 0 || stage.RenderingPlanarShot
            || stage.RenderingCanvasOutput || stage.SymbolEditingReference is not null || stage.PlaybackActive
            || stage.UnderlayScene is not null || stage.OnionSkinScene is not null || stage.DragPreviewScene is not null
            || stage.SelectionDragPreviewActive || stage.HasDistortPreview || stage.BlockChunkDragActive
            || stage.RequiresObjectRendererForDragPreview(scene)
            || stage.CompositionMasksFor(scene) is not null || scene.HasCompositeLayerEffects || scene.RequiresIsolatedLayerCompositing
            || scene.GetLayerKind(layer) == DrawingLayerKind.Mask) return false;

        var content = (stage, scene, scene.GeometryRevision, scene.ActiveContentRevision, scene.SummaryRevision,
            scene.LayerPresentationRevision, stage.SelectionGeometryRevision, stage.Frame, stage.ClientSize);
        if (_integerPanContent != content)
        {
            ClearIntegerPannedLayers();
            _integerPanContent = content;
        }

        if (_integerPanFrame != stage.RenderedFrameCount || _integerPanZoom != stage.Zoom)
        {
            _integerPanScaleStable = _integerPanZoom == stage.Zoom;
            _integerPanFrame = stage.RenderedFrameCount;
            _integerPanZoom = stage.Zoom;
        }
        if (!_integerPanScaleStable) return false;

        if (!_integerPannedLayers.TryGetValue(layer, out var cached))
        {
            cached = MeasureIntegerPannedLayer(stage, scene, layer);
            _integerPannedLayers.Add(layer, cached);
        }

        if (cached is null) return false;
        if (cached.Bitmap is { } bitmap && cached.Zoom == stage.Zoom)
        {
            // The bitmap also retains the normal renderer's screen-space
            // fill size and four-pixel primitive stroke threshold at this zoom.
            var scale = (double)stage.Zoom / VectorUnits.UnitsPerPixel;
            var dx = ((double)cached.CameraX - stage.CameraX) * scale;
            var dy = ((double)cached.CameraY - stage.CameraY) * scale;
            var x = Math.Round(dx);
            var y = Math.Round(dy);
            if (!double.IsFinite(x) || !double.IsFinite(y)
                || Math.Abs(dx - x) > IntegerPanAlignmentTolerance || Math.Abs(dy - y) > IntegerPanAlignmentTolerance) return false;
            DrawBitmapAtOffset(bitmap, cached.RasterBounds, (float)x, (float)y);
            IntegerPanLayerReuses++;
            return true;
        }

        if (!TryGetIntegerPanRasterBounds(stage, cached.Bounds, out var rasterBounds)) return false;
        var bytes = (long)rasterBounds.Width * rasterBounds.Height * 4;
        if (cached.Bitmap is not null && cached.RasterBounds.Size != rasterBounds.Size)
        {
            _integerPanBitmapBytes -= (long)cached.RasterBounds.Width * cached.RasterBounds.Height * 4;
            cached.Bitmap.Dispose();
            cached.Bitmap = null;
        }
        if (cached.Bitmap is null)
        {
            if (_integerPanBitmapBytes + bytes > MaxIntegerPanBitmapBytes) return false;
            cached.Bitmap = context.CreateBitmap(new SizeI(rasterBounds.Width, rasterBounds.Height), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                    Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));
            _integerPanBitmapBytes += bytes;
        }

        RecordIntegerPanLayer(stage, scene, context, cached.Bitmap, rasterBounds, cached.Objects);
        cached.RasterBounds = rasterBounds;
        cached.CameraX = stage.CameraX;
        cached.CameraY = stage.CameraY;
        cached.Zoom = stage.Zoom;
        DrawBitmapAtOffset(cached.Bitmap, rasterBounds, 0, 0);
        IntegerPanLayerBuilds++;
        return true;

        void DrawBitmapAtOffset(ID2D1Bitmap1 source, Rectangle bounds, float x, float y)
        {
            var transform = context.Transform;
            try
            {
                context.Transform = Matrix3x2.Identity;
                var destination = Rect(bounds.Left + x, bounds.Top + y, bounds.Width, bounds.Height);
                var pixels = Rect(0, 0, bounds.Width, bounds.Height);
                context.DrawBitmap(source, destination, 1, BitmapInterpolationMode.NearestNeighbor, pixels);
            }
            finally { context.Transform = transform; }
        }
    }

    private void RecordIntegerPanLayer(StageControl stage, VectorScene scene, ID2D1DeviceContext context,
        ID2D1Bitmap1 bitmap, Rectangle bounds, int[] objects)
    {
        using var previousTarget = context.Target;
        var transform = context.Transform;
        context.EndDraw().CheckError();
        try
        {
            // Record the ordinary object passes in Stage coordinates. The
            // command list also keeps artwork just beyond the current viewport.
            using var commands = context.CreateCommandList();
            context.Target = commands;
            context.Transform = Matrix3x2.Identity;
            context.BeginDraw();
            try
            {
                SceneRenderOrder.DrawObjectPasses(scene, objects, 0, null,
                    index => DrawObject(stage, index, SceneRenderPass.Fill), index => DrawObject(stage, index, SceneRenderPass.Stroke));
            }
            finally { context.EndDraw().CheckError(); }
            commands.Close().CheckError();

            // Translate by whole pixels before rasterizing at the current zoom.
            context.Target = bitmap;
            context.Transform = Matrix3x2.CreateTranslation(-bounds.Left, -bounds.Top);
            context.BeginDraw();
            try
            {
                context.Clear(new Color4(0, 0, 0, 0));
                context.DrawImage(commands);
            }
            finally { context.EndDraw().CheckError(); }
        }
        finally
        {
            context.Target = previousTarget;
            context.Transform = transform;
            context.BeginDraw();
        }
    }

    private static IntegerPannedLayer? MeasureIntegerPannedLayer(StageControl stage, VectorScene scene, int layer)
    {
        for (var owner = layer; owner >= 0; owner = scene.GetLayerParentIndex(owner))
            if (scene.LayerOpacity[owner] != 1) return null;

        var objects = new List<int>();
        var completeBounds = RectangleF.Empty;
        foreach (var index in scene.GetActiveObjectIndices(stage.Frame))
        {
            if (scene.ObjectLayer[index] != layer || scene.ObjectHidden[index]) continue;
            var shape = scene.ShapeKind[index];
            var strokeWidth = scene.Stroke[index];
            if (shape is not (ShapeKind.Path or ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.Triangle
                    or ShapeKind.Polygon or ShapeKind.Star or ShapeKind.Line)
                || scene.HasGradient(index)
                || stage.IsObjectHiddenForRendering(scene, index) || scene.TryGetObjectDistortionsView(index, out _)
                || scene.GetSvgStrokeStyle(index) is not null
                || SceneRenderOrder.HasFill(shape) && ((uint)scene.Argb[index] >> 24) != byte.MaxValue
                || strokeWidth > 0 && ((uint)scene.StrokeArgb[index] >> 24) != byte.MaxValue) return null;
            if (shape == ShapeKind.Line && (scene.GetLineEndpointStyle(index, startEndpoint: true) != LineEndpointStyle.Round
                || scene.GetLineEndpointStyle(index, startEndpoint: false) != LineEndpointStyle.Round)) return null;

            var bounds = scene.GetObjectWorldBounds(index);
            // Include the worst extension of a default miter join. A separate
            // pixel margin covers the reinforcement stroke and antialiasing.
            bounds.Inflate(5 * strokeWidth, 5 * strokeWidth);
            if (!float.IsFinite(bounds.Left) || !float.IsFinite(bounds.Top) || !float.IsFinite(bounds.Right)
                || !float.IsFinite(bounds.Bottom) || bounds.IsEmpty) return null;
            completeBounds = objects.Count == 0 ? bounds : RectangleF.Union(completeBounds, bounds);
            objects.Add(index);
        }
        if (objects.Count < MinimumIntegerPanObjects) return null;
        objects.Sort((a, b) => SceneRenderOrderBuffer.CompareObjects(scene, a, b));
        return new IntegerPannedLayer(completeBounds, objects.ToArray());
    }

    private static bool TryGetIntegerPanRasterBounds(StageControl stage, RectangleF bounds, out Rectangle raster)
    {
        raster = default;
        var topLeft = stage.WorldToScreen(bounds.Left, bounds.Top);
        var bottomRight = stage.WorldToScreen(bounds.Right, bounds.Bottom);
        var left = Math.Floor(topLeft.X - IntegerPanPaddingPixels);
        var top = Math.Floor(topLeft.Y - IntegerPanPaddingPixels);
        var right = Math.Ceiling(bottomRight.X + IntegerPanPaddingPixels);
        var bottom = Math.Ceiling(bottomRight.Y + IntegerPanPaddingPixels);
        if (!(left >= -int.MaxValue && top >= -int.MaxValue && right <= int.MaxValue && bottom <= int.MaxValue)
            || !(right - left is > 0 and <= MaxIntegerPanBitmapExtent && bottom - top is > 0 and <= MaxIntegerPanBitmapExtent)) return false;
        raster = Rectangle.FromLTRB((int)left, (int)top, (int)right, (int)bottom);
        return true;
    }

    private void ClearIntegerPannedLayers()
    {
        foreach (var layer in _integerPannedLayers.Values) layer?.Bitmap?.Dispose();
        _integerPannedLayers.Clear();
        _integerPanContent = default;
        _integerPanBitmapBytes = 0;
        _integerPanFrame = -1;
        _integerPanZoom = 0;
        _integerPanScaleStable = false;
    }
}
