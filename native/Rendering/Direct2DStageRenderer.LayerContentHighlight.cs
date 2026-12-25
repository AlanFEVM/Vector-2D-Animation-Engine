using System.Numerics;
using Vector2D.RenderCore;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using GdiColor = System.Drawing.Color;
using GdiPointF = System.Drawing.PointF;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private const int MinCachedLayerContentHighlightObjects = 24;
    private static readonly Lazy<Task<(byte[] Vertex, byte[] Pixel)>> OutlineShaders =
        new(() => Task.Run(() => GpuOutlineStream.Compile(StageGpuOpticalShader.CompileComputeShader)));
    private GpuOutlineStream? _outlineStream;
    private PointF[][]? _uploadedContours;
    private bool _outlineUnavailable;
    internal long OutlineUploads { get; private set; }
    internal long OutlineDraws { get; private set; }

    internal bool HasResidentOutlines(PointF[][] contours) => ReferenceEquals(contours, _uploadedContours);

    private void ReleaseOutlineStream()
    {
        _outlineStream?.Dispose();
        _outlineStream = null;
        _uploadedContours = null;
        _outlineUnavailable = false;
    }

    private bool TryDrawDenseUnderlay(StageControl stage)
    {
        var contours = stage.LayerHighlightUnderlayContours;
        if (contours.Length < 512 || DisableRenderCoreForRegression || _outlineUnavailable
            || _gpuDevice is null || _target != _gpuDevice.Context || !_target.Transform.IsIdentity
            || stage.RenderingCanvasOutput || stage.RenderingPlanarShot || _capturingShotPreview
            || stage.Width * (long)stage.Height > 5000000 || stage.LayerHighlightChunkBounds.Any()) return false;

        ID2D1Bitmap image;
        try
        {
            if (!HasResidentOutlines(contours))
            {
                _outlineStream ??= new(_gpuDevice.Device, _gpuDevice.ImmediateContext, _gpuDevice.Context,
                    OutlineShaders.Value.GetAwaiter().GetResult());
                if (!_outlineStream.TryUpload(contours)) return false;
                _uploadedContours = contours;
                OutlineUploads++;
            }
            image = _outlineStream!.Draw(CoreCamera(stage), stage.Width, stage.Height,
                stage.LayerContentHighlightColor.ToArgb());
        }
        catch (Exception ex)
        {
            ReleaseOutlineStream();
            _outlineUnavailable = true;
            AppLog.Warn("Using Direct2D for layer outlines: " + ex.Message);
            return false;
        }
        // Local objects retain their original occlusion clips and draw order.
        if (stage.LayerContentHighlightObjects.Count != 0)
            DrawLayerContentHighlightCore(stage, localOnly: true);
        var rect = Rect(0, 0, stage.Width, stage.Height);
        _target.DrawBitmap(image, rect, 1, BitmapInterpolationMode.NearestNeighbor, rect);
        OutlineDraws++;
        return true;
    }

    private ID2D1CommandList? _layerContentHighlightCommands;
    private LayerContentHighlightCommandKey _layerContentHighlightCommandKey;
    private PointF _layerContentHighlightCommandCamera;
    private float _layerContentHighlightCommandZoom;
    private bool _clipBitmapHighlight;
    private bool _maskedLayerHighlight;
    private RectangleF _bitmapHighlightViewport;
    internal long LayerContentHighlightCommandBuilds { get; private set; }
    internal long LayerContentHighlightCommandReuses { get; private set; }

    private readonly record struct LayerContentHighlightCommandKey(
        StageControl Stage,
        VectorScene Scene,
        long StateRevision,
        int ColorArgb,
        long GeometryRevision,
        long SummaryRevision,
        long ActiveContentRevision,
        int Frame,
        long VisibilityHash,
        long OcclusionState,
        bool InstanceSelectionVisible,
        float Rotation,
        System.Drawing.Size Size,
        StageViewState? BitmapView);

    private void DrawLayerContentHighlight(StageControl stage)
    {
        if (!stage.LayerContentHighlightVisible || stage.RendersReferenceProjection)
        { ClearLayerContentHighlightCommands(); return; }
        if (!TryDrawDenseUnderlay(stage) && !TryDrawCoreHighlight(stage) && !TryDrawCachedLayerContentHighlight(stage))
            DrawLayerContentHighlightCore(stage);
    }

    private bool TryDrawCachedLayerContentHighlight(StageControl stage)
    {
        var objects = stage.LayerContentHighlightObjects;
        if (objects.Count + stage.LayerHighlightUnderlayContours.Length < MinCachedLayerContentHighlightObjects
            || _target is not ID2D1DeviceContext context)
        {
            ClearLayerContentHighlightCommands();
            return false;
        }

        var key = new LayerContentHighlightCommandKey(
            stage,
            stage.Scene,
            stage.LayerContentHighlightRevision,
            stage.LayerContentHighlightColor.ToArgb(),
            stage.Scene.GeometryRevision,
            stage.Scene.SummaryRevision,
            stage.Scene.ActiveContentRevision,
            stage.Frame,
            ComputeLayerContentHighlightVisibilityHash(stage),
            stage.HighlightOcclusionState,
            stage.DrawingObjectSelectionVisible,
            stage.PlanarCanvasRotation,
            stage.Size,
            objects.Any(index => (uint)index < stage.Scene.ObjectCount && stage.Scene.ShapeKind[index] == ShapeKind.Bitmap)
                ? stage.CaptureViewState() : null);
        if (_layerContentHighlightCommands is null || key != _layerContentHighlightCommandKey)
        {
            ClearLayerContentHighlightCommands();
            using var previousTarget = context.Target;
            var previousTransform = context.Transform;
            context.EndDraw().CheckError();
            var commands = context.CreateCommandList();
            try
            {
                context.Target = commands;
                context.BeginDraw();
                try { DrawLayerContentHighlightCore(stage); }
                finally { context.EndDraw().CheckError(); }
                commands.Close().CheckError();
                _layerContentHighlightCommands = commands;
                _layerContentHighlightCommandKey = key;
                _layerContentHighlightCommandCamera = new PointF(stage.CameraX, stage.CameraY);
                _layerContentHighlightCommandZoom = stage.Zoom;
                LayerContentHighlightCommandBuilds++;
            }
            catch
            {
                commands.Dispose();
                throw;
            }
            finally
            {
                context.Target = previousTarget;
                context.Transform = previousTransform;
                context.BeginDraw();
            }
        }
        else
        {
            LayerContentHighlightCommandReuses++;
        }

        var scale = stage.Zoom / _layerContentHighlightCommandZoom;
        var offset = stage.WorldOffsetToScreen(new PointF(_layerContentHighlightCommandCamera.X - stage.CameraX,
            _layerContentHighlightCommandCamera.Y - stage.CameraY));
        var translateX = stage.Width * 0.5f * (1f - scale)
            + offset.X;
        var translateY = stage.Height * 0.5f * (1f - scale)
            + offset.Y;
        var transform = context.Transform;
        try
        {
            context.Transform = transform
                * Matrix3x2.CreateScale(scale)
                * Matrix3x2.CreateTranslation(translateX, translateY);
            context.DrawImage(_layerContentHighlightCommands);
        }
        finally
        {
            context.Transform = transform;
        }
        return true;
    }

    private void DrawLayerContentHighlightCore(StageControl stage, bool localOnly = false)
    {
        var color = stage.LayerContentHighlightColor;
        var glow = BrushFor(GdiColor.FromArgb(48, color).ToArgb());
        var line = BrushFor(GdiColor.FromArgb(220, color).ToArgb());
        foreach (var objectIndex in stage.LayerContentHighlightObjects)
        {
            if ((uint)objectIndex >= stage.Scene.ObjectCount
                || !stage.IsLayerContentHighlightObject(objectIndex)
                || !stage.Scene.IsObjectActive(objectIndex, stage.Frame)
                || !stage.Scene.ShouldRenderLayerContent(stage.Scene.ObjectLayer[objectIndex]))
            {
                continue;
            }

            DrawLayerContentHighlightObject(stage, objectIndex, glow, line);
        }
        if (localOnly) return;
        foreach (var contour in stage.LayerHighlightUnderlayContours)
            DrawLayerContentHighlightPolyline(ToVectors(stage, contour), contour.Length > 2, glow, line);
        foreach (var bounds in stage.LayerHighlightChunkBounds)
            DrawLayerContentHighlightPolyline(ToVectors(stage.LayerHighlightChunkScreenCorners(bounds)), true, glow, line);
    }

    private void DrawLayerContentHighlightObject(
        StageControl stage,
        int objectIndex,
        ID2D1SolidColorBrush glow,
        ID2D1SolidColorBrush line)
    {
        var shape = stage.Scene.ShapeKind[objectIndex];
        if (shape == ShapeKind.Bitmap && stage.Scene.Angle[objectIndex] == 0
            && stage.PlanarCanvasRotation == 0
            && stage.Scene.TryGetBitmapObjectData(objectIndex, out var bitmap) && !bitmap.IsBrokenApart
            && !stage.TryGetObjectDistortionsForRendering(stage.Scene, objectIndex, out _))
        {
            var bounds = stage.Scene.GetObjectWorldBounds(objectIndex);
            var viewport = stage.VisibleWorldBounds();
            var padding = stage.ScreenLengthToWorld(8);
            viewport.Inflate(padding, padding);
            // Only the perimeter is highlighted. A large bitmap can cover the
            // viewport without its outline producing any visible pixels.
            if (!bounds.IntersectsWith(viewport) || bounds.Contains(viewport)) return;
        }
        var occlusion = stage.GetHighlightOcclusionContours(objectIndex);
        if (occlusion.Length > 0)
        {
            if (!stage.HasVisibleLayerHighlightOutline(objectIndex, shape, occlusion)) return;
            using var mask = SelectionMoveMask(stage, occlusion, outside: true);
            var previousMask = _maskedLayerHighlight;
            try
            {
                _maskedLayerHighlight = true;
                DrawSelectionMoveOpacity(1, mask, () => DrawLayerContentHighlightObjectCore(stage, objectIndex, glow, line));
            }
            finally { _maskedLayerHighlight = previousMask; }
            return;
        }
        DrawLayerContentHighlightObjectCore(stage, objectIndex, glow, line);
    }

    private void DrawLayerContentHighlightObjectCore(StageControl stage, int objectIndex,
        ID2D1SolidColorBrush glow, ID2D1SolidColorBrush line)
    {
        var shape = stage.Scene.ShapeKind[objectIndex];
        if (shape == ShapeKind.Line)
        {
            if (!stage.Scene.TryGetLineCubic(
                    objectIndex,
                    out var start,
                    out var control1,
                    out var control2,
                    out var end))
            {
                return;
            }

            using var path = _factory!.CreatePathGeometry();
            using (var sink = path.Open())
            {
                sink.BeginFigure(WorldToVector(stage, start), FigureBegin.Hollow);
                sink.AddBezier(new BezierSegment(
                    WorldToVector(stage, control1),
                    WorldToVector(stage, control2),
                    WorldToVector(stage, end)));
                sink.EndFigure(FigureEnd.Open);
                sink.Close();
            }
            DrawLayerContentHighlightGeometry(path, glow, line);
            return;
        }

        if (shape == ShapeKind.MixingStroke)
        {
            foreach (var contour in stage.GetMixingStrokeScreenContours(stage.Scene, objectIndex))
            {
                DrawLayerContentHighlightPolyline(ToVectors(contour), closed: false, glow, line);
            }
            return;
        }

        if (shape == ShapeKind.Path
            && !stage.Scene.HasFill(objectIndex)
            && stage.Scene.TryGetPathWorldContours(objectIndex, out var pathContours))
        {
            foreach (var contour in pathContours)
            {
                if (contour.Length == 0) continue;
                DrawLayerContentHighlightPolyline(ToVectors(stage, contour), closed: false, glow, line);
            }
            return;
        }

        var closed = !IsFreehandShape(shape);
        var previousClip = _clipBitmapHighlight;
        _clipBitmapHighlight = shape == ShapeKind.Bitmap && !_maskedLayerHighlight
            && Environment.GetEnvironmentVariable("VECTOR_DISABLE_BITMAP_HIGHLIGHT_CACHE") != "1";
        _bitmapHighlightViewport = new RectangleF(-8, -8, stage.Width + 16, stage.Height + 16);
        try
        {
            foreach (var contour in stage.GetLayerContentHighlightWorldContours(objectIndex))
            {
                if (contour.Length == 0) continue;
                DrawLayerContentHighlightPolyline(ToVectors(stage, contour), closed, glow, line);
            }
        }
        finally { _clipBitmapHighlight = previousClip; }
    }

    private void DrawLayerContentHighlightPolyline(
        Vector2[] points,
        bool closed,
        ID2D1SolidColorBrush glow,
        ID2D1SolidColorBrush line)
    {
        if (points.Length == 0) return;
        if (_clipBitmapHighlight && closed && points.Length >= 3
            && DrawClippedBitmapHighlight(points, glow, line)) return;
        if (points.Length == 1)
        {
            _target!.FillEllipse(new Ellipse(points[0], 2.4f, 2.4f), line);
            return;
        }

        using var path = _factory!.CreatePathGeometry();
        using (var sink = path.Open())
        {
            sink.BeginFigure(points[0], FigureBegin.Hollow);
            for (var index = 1; index < points.Length; index++) sink.AddLine(points[index]);
            sink.EndFigure(closed && points.Length >= 3 ? FigureEnd.Closed : FigureEnd.Open);
            sink.Close();
        }
        DrawLayerContentHighlightGeometry(path, glow, line);
    }

    private void DrawLayerContentHighlightGeometry(
        ID2D1PathGeometry geometry,
        ID2D1SolidColorBrush glow,
        ID2D1SolidColorBrush line)
    {
        var strokeStyle = LineStrokeStyle(CapStyle.Round, CapStyle.Round, miterJoin: false);
        _target!.DrawGeometry(geometry, glow, 5f, strokeStyle);
        _target.DrawGeometry(geometry, line, 1.4f, strokeStyle);
    }

    private static Vector2[] ToVectors(GdiPointF[] points)
    {
        var result = new Vector2[points.Length];
        for (var index = 0; index < points.Length; index++) result[index] = ToVector(points[index]);
        return result;
    }

    private static Vector2[] ToVectors(StageControl stage, GdiPointF[] points)
    {
        var result = new Vector2[points.Length];
        for (var index = 0; index < points.Length; index++) result[index] = WorldToVector(stage, points[index]);
        return result;
    }

    private static long ComputeLayerContentHighlightVisibilityHash(StageControl stage)
    {
        var hash = 14695981039346656037UL;
        foreach (var objectIndex in stage.LayerContentHighlightObjects)
        {
            hash = (hash ^ (uint)objectIndex) * 1099511628211UL;
            var active = (uint)objectIndex < stage.Scene.ObjectCount
                && stage.IsLayerContentHighlightObject(objectIndex)
                && stage.Scene.IsObjectActive(objectIndex, stage.Frame)
                && stage.Scene.ShouldRenderLayerContent(stage.Scene.ObjectLayer[objectIndex]);
            hash = (hash ^ (active ? 1UL : 0UL)) * 1099511628211UL;
        }
        return (long)hash;
    }

    private void ClearLayerContentHighlightCommands()
    {
        ClearCoreHighlight();
        _layerContentHighlightCommands?.Dispose();
        _layerContentHighlightCommands = null;
        _layerContentHighlightCommandKey = default;
        _layerContentHighlightCommandZoom = 0;
    }

    internal void InvalidateLayerContentHighlightCommands(PointF[][]? underlay = null)
    {
        ClearLayerContentHighlightCommands();
        if (_uploadedContours is null || ReferenceEquals(underlay, _uploadedContours)) return;
        _uploadedContours = null;
        _outlineStream?.ClearSegments();
    }
}
