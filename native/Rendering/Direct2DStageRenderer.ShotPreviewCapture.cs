using System.Buffers;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.DXGI;
using SizeI = Vortice.Mathematics.SizeI;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private ID2D1Bitmap1? _shotPreviewCaptureTarget;
    private ID2D1Bitmap1? _shotPreviewCaptureReadback;
    private Size _shotPreviewCaptureSize;
    private bool _capturingShotPreview;
    private bool _shotPreviewCaptureFailed;
    private ShotPreviewGpuOutput? _shotPreviewOutput;
    private IntPtr _failedShotPreviewWindow;

    // Camera-monitor capture is split into the scene recording (content) and the final
    // composite so a slow preview can be attributed to one side of that split.
    internal double LastShotPreviewSceneRecordMilliseconds { get; private set; }
    internal double LastShotPreviewCompositeMilliseconds { get; private set; }
    internal double LastShotPreviewReadbackMilliseconds { get; private set; }

    internal bool HasShotPreviewOutput(IntPtr window) => _shotPreviewOutput?.Window == window;

    internal void ReleaseShotPreviewOutput()
    {
        var output = _shotPreviewOutput;
        _shotPreviewOutput = null;
        _failedShotPreviewWindow = IntPtr.Zero;
        if (output is null) return;
        output.Dispose();
        _gpuDevice?.ImmediateContext.Flush();
    }

    internal void InitializeAnimationShotTarget(StageControl stage)
    {
        if (_disabled || _shotPreviewCaptureFailed || _target is not null) return;
        try { EnsureTarget(stage); }
        catch (Exception exception)
        {
            AppLog.Warn($"Animation shot target failed; using GDI: {exception.Message}");
            ResetTarget();
            _shotPreviewCaptureFailed = true;
        }
    }

    internal void ReleaseShotPreviewCaptureResources()
    {
        _shotPreviewCaptureReadback?.Dispose();
        _shotPreviewCaptureReadback = null;
        _shotPreviewCaptureTarget?.Dispose();
        _shotPreviewCaptureTarget = null;
        _shotPreviewCaptureSize = Size.Empty;
    }

    internal bool TryPresentPlanarShotPreview(StageControl stage, SceneShotSettings settings, Size size,
        SceneShotSettings? parallaxAnchor, IntPtr window, Size viewport)
    {
        if (_gpuDevice is null || window == IntPtr.Zero || _failedShotPreviewWindow == window
            || viewport.Width <= 0 || viewport.Height <= 0
            || RequiresSoftwareLayerCompositing(stage, settings)) return false;
        try
        {
            if (_shotPreviewOutput is not { } output || output.Window != window || output.Size != viewport)
            {
                ReleaseShotPreviewOutput();
                _shotPreviewOutput = new ShotPreviewGpuOutput(_gpuDevice, window, viewport);
            }
            return TryCaptureShotBitmap(stage, size, settings, parallaxAnchor, out _, _shotPreviewOutput);
        }
        catch (Exception exception)
        {
            ReleaseShotPreviewOutput();
            _failedShotPreviewWindow = window;
            AppLog.Warn($"Camera monitor GPU output unavailable: {exception.Message}");
            return false;
        }
    }

    internal RenderStats LastPlanarShotStats { get; private set; }

    internal bool TryCapturePlanarShotPreview(StageControl stage, SceneShotSettings settings, Size size,
        SceneShotSettings? parallaxAnchor, out Bitmap? bitmap)
    {
        bitmap = null;
        return !RequiresSoftwareLayerCompositing(stage, settings)
            && TryCaptureShotBitmap(stage, size, settings, parallaxAnchor, out bitmap);
    }

    internal bool TryCaptureTerrainReferenceSource(StageControl stage, out Bitmap? bitmap)
    {
        bitmap = null;
        return stage.UsesSpatialFrontProjection && stage.Scene.HasSymbolFilters && CanDrawTerrainReferenceBlends(stage)
            && TryCaptureShotBitmap(stage, stage.ClientSize, settings: null, parallaxAnchor: null, out bitmap);
    }

    private bool TryCaptureShotBitmap(StageControl stage, Size size, SceneShotSettings? settings,
        SceneShotSettings? parallaxAnchor, out Bitmap? bitmap, ShotPreviewGpuOutput? gpuOutput = null)
    {
        bitmap = null;
        if (_disabled || _capturingShotPreview || _shotPreviewCaptureFailed || _target is not ID2D1DeviceContext context
            || RequiresSoftwareDistortion(stage, allowGpuBitmaps: false,
                planarShot: settings is { } shot && stage.UsesPlanarShotCapture(shot))) return false;
        using var previousTarget = context.Target;
        var previousTransform = context.Transform;
        var previousOptics = stage.Reference3DGpuOpticsEnabled;
        var drawing = false;
        var recordStarted = Stopwatch.GetTimestamp();
        try
        {
            var format = new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                Vortice.DCommon.AlphaMode.Premultiplied);
            if (gpuOutput is null && (_shotPreviewCaptureSize != size || _shotPreviewCaptureTarget is null))
            {
                ReleaseShotPreviewCaptureResources();
                _shotPreviewCaptureTarget = context.CreateBitmap(new SizeI(size.Width, size.Height), IntPtr.Zero, 0,
                    new BitmapProperties1(format, 96, 96, BitmapOptions.Target));
                _shotPreviewCaptureSize = size;
            }
            _capturingShotPreview = true;
            stage.Reference3DGpuOpticsEnabled = false;
            using var commands = context.CreateCommandList();
            context.Target = commands;
            context.Transform = Matrix3x2.Identity;
            context.BeginDraw();
            drawing = true;
            var transform = Matrix3x2.Identity;
            SurfaceProjection? surface = null;
            if (settings is { } planarCamera)
            {
                LastPlanarShotStats = stage.RenderShotPreviewScene(planarCamera, size, parallaxAnchor, (projection, layerTransforms, weather) =>
                {
                    surface = weather;
                    var elements = projection.Elements;
                    transform = new Matrix3x2(elements[0], elements[1], elements[2], elements[3], elements[4], elements[5]);
                    return DrawShotPreviewScene(stage, layerTransforms);
                });
            }
            else
            {
                stage.BeginScenePassOrder();
                if (stage.CanvasPresentation is null) DrawGrid(stage);
                DrawTerrainReferenceBlends(stage, transforms: null, shotPreview: false);
            }
            var result = context.EndDraw();
            drawing = false;
            result.CheckError();
            commands.Close().CheckError();
            LastShotPreviewSceneRecordMilliseconds = Stopwatch.GetElapsedTime(recordStarted).TotalMilliseconds;
            var compositeStarted = Stopwatch.GetTimestamp();
            var outputTarget = gpuOutput?.Target ?? _shotPreviewCaptureTarget
                ?? throw new InvalidOperationException("The shot preview output target is unavailable.");
            context.Target = outputTarget;
            context.Transform = Matrix3x2.Identity;
            context.BeginDraw();
            drawing = true;
            var background = settings is not null && stage.SolidShotBackgroundArgb is { } solidBackground
                ? Color.FromArgb(solidBackground) : stage.CanvasPresentation is null ? stage.BackColor : Color.Transparent;
            if (gpuOutput is null)
            {
                var clear = ToD2D(background);
                context.Clear(in clear);
                if (settings is not null) DrawEnvironment(stage, new RectangleF(PointF.Empty, size), settings, surface);
                context.Transform = transform;
                context.DrawImage(commands);
                if (settings is not null) DrawSurface(stage, new RectangleF(PointF.Empty, size), surface);
            }
            else
            {
                var clear = ToD2D(stage.PostPreviewVisible ? Color.Black : Theme.App);
                context.Clear(in clear);
                var x = (gpuOutput.Size.Width - size.Width) / 2;
                var y = (gpuOutput.Size.Height - size.Height) / 2;
                var bounds = Rect(x, y, size.Width, size.Height);
                context.PushAxisAlignedClip(bounds, AntialiasMode.Aliased);
                try
                {
                    if (background.A != 0) context.FillRectangle(bounds, BrushFor(background.ToArgb()));
                    if (settings is not null) DrawEnvironment(stage, new RectangleF(x, y, size.Width, size.Height), settings, surface);
                    context.Transform = transform * Matrix3x2.CreateTranslation(x, y);
                    context.DrawImage(commands);
                    if (settings is not null) DrawSurface(stage, new RectangleF(x, y, size.Width, size.Height), surface);
                }
                finally { context.PopAxisAlignedClip(); }
            }
            result = context.EndDraw();
            drawing = false;
            result.CheckError();
            context.Target = previousTarget;
            LastShotPreviewCompositeMilliseconds = Stopwatch.GetElapsedTime(compositeStarted).TotalMilliseconds;
            var readbackStarted = Stopwatch.GetTimestamp();
            if (gpuOutput is not null)
            {
                gpuOutput.Present();
                LastShotPreviewReadbackMilliseconds = Stopwatch.GetElapsedTime(readbackStarted).TotalMilliseconds;
                return true;
            }
            _shotPreviewCaptureReadback ??= context.CreateBitmap(new SizeI(size.Width, size.Height), IntPtr.Zero, 0,
                new BitmapProperties1(format, 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
            _shotPreviewCaptureReadback.CopyFromBitmap(outputTarget).CheckError();
            var mapped = _shotPreviewCaptureReadback.Map(MapOptions.Read);
            try
            {
                bitmap = new Bitmap(size.Width, size.Height, GdiPixelFormat.Format32bppPArgb);
                var data = bitmap.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.WriteOnly,
                    GdiPixelFormat.Format32bppPArgb);
                try
                {
                    var rowBytes = size.Width * 4;
                    var buffer = ArrayPool<byte>.Shared.Rent(rowBytes);
                    try
                    {
                        for (var row = 0; row < size.Height; row++)
                        {
                            Marshal.Copy(IntPtr.Add(mapped.Bits, checked(row * (int)mapped.Pitch)), buffer, 0, rowBytes);
                            Marshal.Copy(buffer, 0, IntPtr.Add(data.Scan0, row * data.Stride), rowBytes);
                        }
                    }
                    finally { ArrayPool<byte>.Shared.Return(buffer); }
                }
                finally { bitmap.UnlockBits(data); }
            }
            finally { _shotPreviewCaptureReadback.Unmap(); }
            LastShotPreviewReadbackMilliseconds = Stopwatch.GetElapsedTime(readbackStarted).TotalMilliseconds;
            return true;
        }
        catch (Exception exception)
        {
            bitmap?.Dispose();
            bitmap = null;
            if (gpuOutput is not null) throw;
            _shotPreviewCaptureFailed = ReferenceEquals(_target, context) && context.NativePointer != IntPtr.Zero;
            AppLog.Warn($"GPU shot preview capture failed; using GDI: {exception.Message}");
            return false;
        }
        finally
        {
            if (ReferenceEquals(_target, context) && context.NativePointer != IntPtr.Zero)
            {
                try
                {
                    if (drawing) context.EndDraw();
                    context.Target = previousTarget;
                    context.Transform = previousTransform;
                }
                catch (Exception exception)
                {
                    AppLog.Warn($"GPU shot preview could not restore the Stage target: {exception.Message}");
                    ResetTarget();
                }
            }
            _capturingShotPreview = false;
            stage.Reference3DGpuOpticsEnabled = previousOptics;
            ClearTransientGradientBrushes();
            ClearTransientShapeGradientBitmaps();
            ClearTransientPathGradientBrushes();
        }
    }

    private RenderStats DrawShotPreviewScene(StageControl stage,
        IReadOnlyDictionary<string, Matrix4x4>? layerTransforms, bool drawGrid = false)
    {
        var started = Stopwatch.GetTimestamp();
        stage.LastShotPreviewParallaxMilliseconds = 0;
        stage.LastShotPreviewTileMilliseconds = 0;
        stage.LastShotPreviewDrawMilliseconds = 0;
        stage.LastShotPreviewScenePath = "draw";
        stage.BeginScenePassOrder();
        if (drawGrid) DrawGrid(stage);
        if (stage.SolidShotBackgroundArgb is null && stage.CanvasEnvironment is null) DrawCanvasBackground(stage);
        if (stage.Scene.RequiresIsolatedLayerCompositing && CanDrawTerrainReferenceBlends(stage))
            return DrawTerrainReferenceBlends(stage, layerTransforms, shotPreview: true);
        // Shot projection is scoped to this pass. Keep its terrain cache separate from the
        // editor view, which can show a focused slab or use a different projection.
        if (PrepareBlockTiles(stage, shotPreview: true, layered: layerTransforms is not null) is { } tiles
            && TryGetBlockTileView(stage, tiles, out var origin, out var scale)
            && (layerTransforms is null || layerTransforms.Values.All(transform => scale * transform.M11 * tiles.CellSize >= 1)))
        {
            stage.LastShotPreviewScenePath = "tiles";
            if (tiles.ShotTerrainRuns is not null)
            {
                var layered = DrawTerrainReferenceBlends(stage, layerTransforms, shotPreview: true, preparedTiles: tiles);
                stage.LastShotPreviewTileMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                return layered;
            }
            stage.RecordEditableScenePass();
            if (stage.RendersReferenceProjection
                && (tiles.ReferenceOverlayLayers.Length > 0 || tiles.ReferenceBackdropLayers.Length > 0))
            {
                using var overlayParallax = stage.BeginShotParallax(layerTransforms,
                    (tiles.OverlayLayerEnd, tiles.TerrainLayerEnd));
                var backdrop = DrawReferenceArtwork(stage, tiles.ReferenceBackdropLayers);
                var tiled = RenderStats.Combine(backdrop, DrawShotBlockTiles(stage, tiles, origin, scale, layerTransforms));
                stage.LastShotPreviewTileMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                return RenderStats.Combine(tiled, DrawReferenceArtwork(stage, tiles.ReferenceOverlayLayers));
            }
            var terrain = DrawShotBlockTiles(stage, tiles, origin, scale, layerTransforms);
            stage.LastShotPreviewTileMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (tiles.OverlayLayerEnd > 0)
                return RenderStats.Combine(terrain, DrawBlockTileOverlay(stage, tiles.OverlayLayerEnd));
            return terrain;
        }
        using var parallax = stage.BeginShotParallax(layerTransforms);
        stage.LastShotPreviewParallaxMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (stage.RendersReferenceProjection) return DrawReference3DScene(stage);
        var editable = stage.Scene;
        var combined = default(RenderStats);
        try
        {
            if (stage.OnionSkinScene is { } onionSkin)
            {
                stage.Scene = onionSkin;
                stage.RecordOnionSkinScenePass();
                combined = DrawScene(stage, int.MaxValue, forceObjectRenderer: true);
            }
            if (stage.UnderlayScene is { } underlay)
            {
                stage.RecordUnderlayScenePass();
                if (stage.IsUnderlayHostScene(editable))
                {
                    _underlayRenderOrder.Collect(underlay, stage.VisibleWorldBounds(), stage.Frame);
                    _underlayDrawLimit = int.MaxValue;
                    _underlayDrawnObjects = 0;
                    combined = RenderStats.Combine(combined, new RenderStats(
                        _underlayRenderOrder.VisibleCount, _underlayRenderOrder.VisibleCount,
                        _underlayRenderOrder.VisibleAtoms, 0, _underlayRenderOrder.ScannedCount, false));
                }
                else
                {
                    stage.Scene = underlay;
                    combined = RenderStats.Combine(combined, DrawScene(stage, int.MaxValue, forceObjectRenderer: true));
                }
            }
            stage.Scene = editable;
            stage.RecordEditableScenePass();
            var drawn = DrawScene(stage, int.MaxValue, forceObjectRenderer: true);
            stage.LastShotPreviewDrawMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return RenderStats.Combine(combined, drawn);
        }
        finally { stage.Scene = editable; }
    }
}
