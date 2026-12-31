using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using D2DPixelFormat = Vortice.DCommon.PixelFormat;
using D2DAlphaMode = Vortice.DCommon.AlphaMode;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private Bitmap? _softwareFrameSurface;
    private ID2D1Bitmap? _softwareFrameBitmap;
    private ID2D1DCRenderTarget? _rasterZoomTarget;
    private ID2D1Bitmap? _rasterZoomBitmap;
    private SizeI _rasterZoomTargetSize;
    private long _rasterZoomRevision = -1;
    private bool _rasterZoomUnavailable;
    private ID2D1Bitmap? _hardwareRasterZoomBitmap;
    private long _hardwareRasterZoomRevision = -1;

    internal bool TryPresentRasterZoomPreview(StageControl stage, Bitmap source, long revision,
        float x, float y, float scale, out double elapsed)
    {
        elapsed = 0;
        if (_disabled || _gpuDevice is null || _target is null || _targetHwnd != stage.Handle) return false;
        var drawing = false;
        try
        {
            var start = Stopwatch.GetTimestamp();
            if (_hardwareRasterZoomBitmap is null || _hardwareRasterZoomRevision != revision)
            {
                _hardwareRasterZoomBitmap?.Dispose();
                _hardwareRasterZoomBitmap = null;
                var pixels = source.LockBits(new Rectangle(Point.Empty, source.Size), ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppPArgb);
                try
                {
                    _hardwareRasterZoomBitmap = _target.CreateBitmap(new SizeI(source.Width, source.Height),
                        pixels.Scan0, checked((uint)pixels.Stride),
                        new BitmapProperties(new D2DPixelFormat(Format.B8G8R8A8_UNorm, D2DAlphaMode.Premultiplied), 96, 96));
                }
                finally { source.UnlockBits(pixels); }
                _hardwareRasterZoomRevision = revision;
            }

            _target.BeginDraw();
            drawing = true;
            _target.Transform = Matrix3x2.Identity;
            _target.AntialiasMode = AntialiasMode.PerPrimitive;
            DrawNavigationPixels(_target, _hardwareRasterZoomBitmap, x, y, source.Width, source.Height, scale, snap: false);
            elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            DrawCanvasFrame(stage);
            DrawCollisionTerrainOverlay(stage, stage.Scene);
            DrawPlanarEditorOverlays(stage);
            LastCommandMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var presentStarted = Stopwatch.GetTimestamp();
            var result = _target.EndDraw();
            drawing = false;
            result.CheckError();
            _gpuDevice.Present();
            LastPresentMilliseconds = Stopwatch.GetElapsedTime(presentStarted).TotalMilliseconds;
            _consecutiveFailures = 0;
            return true;
        }
        catch (Exception exception)
        {
            if (drawing)
            {
                try { _target?.EndDraw(); } catch { }
            }
            AppLog.Warn($"Hardware raster zoom preview skipped: {exception.Message}");
            ResetTarget();
            return false;
        }
    }

    // Gesture zoom preview: scale the cached GDI base frame with the Direct2D software
    // rasterizer instead of the GDI+ bilinear copy. The exact frame after the gesture
    // still goes through the unchanged GDI path; any D2D failure disables only this
    // preview and leaves the previous GDI copy in place.
    internal bool TryDrawRasterZoomPreview(
        Graphics graphics,
        Bitmap source,
        long sourceRevision,
        float offsetX,
        float offsetY,
        float scale,
        System.Drawing.Size viewport,
        out double copyMilliseconds)
    {
        copyMilliseconds = 0;
        if (_disabled || _rasterZoomUnavailable || scale <= 0f
            || viewport.Width <= 0 || viewport.Height <= 0) return false;
        var drawing = false;
        try
        {
            EnsureRasterZoomTarget(viewport);
            EnsureRasterZoomBitmap(source, sourceRevision);
            if (_rasterZoomTarget is null || _rasterZoomBitmap is null) return false;

            var started = Stopwatch.GetTimestamp();
            var hdc = graphics.GetHdc();
            try
            {
                _rasterZoomTarget.BindDC(hdc, new Vortice.RawRect(0, 0, viewport.Width, viewport.Height));
                _rasterZoomTarget.BeginDraw();
                drawing = true;
                _rasterZoomTarget.Transform = Matrix3x2.Identity;
                _rasterZoomTarget.AntialiasMode = AntialiasMode.Aliased;
                // Vortice.Mathematics.Rect takes (x, y, width, height), not left/top/right/bottom.
                _rasterZoomTarget.DrawBitmap(
                    _rasterZoomBitmap,
                    new Rect(offsetX, offsetY, source.Width * scale, source.Height * scale),
                    1f,
                    BitmapInterpolationMode.Linear,
                    new Rect(0, 0, source.Width, source.Height));
                var result = _rasterZoomTarget.EndDraw();
                drawing = false;
                if (result.Failure) throw new InvalidOperationException("Raster zoom preview draw failed.");
            }
            finally
            {
                graphics.ReleaseHdc(hdc);
            }
            copyMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return true;
        }
        catch (Exception exception)
        {
            if (drawing)
            {
                try { _rasterZoomTarget?.EndDraw(); } catch { }
            }
            AppLog.Warn($"Raster zoom preview skipped; using GDI: {exception.Message}");
            ClearRasterZoomPreview();
            _rasterZoomUnavailable = true;
            copyMilliseconds = 0;
            return false;
        }
    }

    private void EnsureRasterZoomTarget(System.Drawing.Size viewport)
    {
        _factory ??= D2D1.D2D1CreateFactory<ID2D1Factory1>(FactoryType.SingleThreaded, DebugLevel.None);
        var size = new SizeI(Math.Max(1, viewport.Width), Math.Max(1, viewport.Height));
        if (_rasterZoomTarget is not null && _rasterZoomTargetSize == size) return;
        ClearRasterZoomPreview();
        _rasterZoomTarget = _factory.CreateDCRenderTarget(new RenderTargetProperties(
            RenderTargetType.Software,
            new D2DPixelFormat(Format.B8G8R8A8_UNorm, D2DAlphaMode.Ignore),
            96,
            96,
            RenderTargetUsage.None,
            FeatureLevel.Default));
        _rasterZoomTargetSize = size;
    }

    private void EnsureRasterZoomBitmap(Bitmap source, long sourceRevision)
    {
        if (_rasterZoomBitmap is not null && _rasterZoomRevision == sourceRevision) return;
        _rasterZoomBitmap?.Dispose();
        _rasterZoomBitmap = null;
        _rasterZoomRevision = -1;
        var bounds = new Rectangle(0, 0, source.Width, source.Height);
        var data = source.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            _rasterZoomBitmap = _rasterZoomTarget!.CreateBitmap(
                new SizeI(source.Width, source.Height),
                data.Scan0,
                checked((uint)data.Stride),
                new BitmapProperties(
                    new D2DPixelFormat(Format.B8G8R8A8_UNorm, D2DAlphaMode.Premultiplied), 96, 96));
        }
        finally
        {
            source.UnlockBits(data);
        }
        _rasterZoomRevision = sourceRevision;
    }

    private void ClearRasterZoomPreview()
    {
        _hardwareRasterZoomBitmap?.Dispose();
        _hardwareRasterZoomBitmap = null;
        _hardwareRasterZoomRevision = -1;
        _rasterZoomTarget?.Dispose();
        _rasterZoomTarget = null;
        _rasterZoomBitmap?.Dispose();
        _rasterZoomBitmap = null;
        _rasterZoomTargetSize = default;
        _rasterZoomRevision = -1;
    }

    internal long SoftwareUploadHits { get; private set; }

    // Lives only for one upload. Reuse the ordinary drawing LRU, including
    // its memory budget, device lifetime and presentation invalidation.
    internal sealed class SoftwareOutput(Direct2DStageRenderer renderer)
    {
        private object? _key;
        internal ID2D1Bitmap? Cached { get; private set; }

        internal bool TryReuse(StageControl stage, object key)
        {
            if (NeedsDrawingOverlays(stage) || stage.DragPreviewScene is not null
                || stage.BackColor.A != 255 || renderer._capturingShotPreview) return false;
            renderer.UpdateDrawingView(stage);
            _key = key;
            var frames = renderer._drawingFrames;
            for (int i = frames.Count - 1; i >= 0; i--)
            {
                var frame = frames[i];
                if (frame.Key != key || frame.Camera != renderer._drawingView.Camera) continue;
                if (i != frames.Count - 1)
                {
                    frames.RemoveAt(i);
                    frames.Add(frame);
                }
                Cached = frame.Image;
                return true;
            }
            return false;
        }

        internal void Cancel() => _key = null;

        internal void Complete(StageControl stage)
        {
            if (Cached is not null) renderer.SoftwareUploadHits++;
            else if (_key is not null && renderer._softwareFrameBitmap is { } bitmap)
            {
                renderer.MakeDrawingFrameRoom(stage.ClientSize);
                renderer._drawingFrames.Add(new(_key, renderer._drawingView.Camera, default, default,
                    bitmap, default, default));
                renderer._softwareFrameBitmap = null;
            }
        }
    }

    // Flip-model HWNDs retain their last presented frame over subsequent GDI
    // window painting, even after releasing the swap chain. Keep software
    // composition at full resolution and upload only its final presentation.
    internal bool TryPresentSoftwareFrame(StageControl stage, Action<Graphics>? drawFrame = null, bool preparedFrame = false)
    {
        if (!preparedFrame && !stage.ShotWorkspacePreviewActive && !RequiresSoftwareLayerCompositing(stage)
            && !RequiresSoftwareDistortion(stage, allowGpuBitmaps: false)) return false;
        return TryUploadSoftwareFrame(stage, drawFrame is null ? null : graphics =>
        {
            drawFrame(graphics);
            return true;
        });
    }

    internal bool TryUploadSoftwareFrame(StageControl stage, Func<Graphics, bool>? tryDrawFrame)
    {
        if (_disabled || stage.Width <= 0 || stage.Height <= 0) return false;
        var drawing = false;
        try
        {
            EnsureTarget(stage);
            if (_target is null) return false;
            if (_softwareFrameSurface?.Size != stage.ClientSize)
            {
                ClearSoftwareFramePresentation();
                _softwareFrameSurface = new Bitmap(stage.Width, stage.Height,
                    System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            }
            var commandStarted = Stopwatch.GetTimestamp();
            // A rejected or stale playback frame must fall through to normal
            // rendering without uploading the previous surface contents.
            var output = tryDrawFrame is null && _gpuDevice is not null && _target == _gpuDevice.Context
                ? new SoftwareOutput(this) : null;
            using (var graphics = Graphics.FromImage(_softwareFrameSurface))
            {
                if (tryDrawFrame is null) stage.DrawSoftwareScene(graphics, output);
                else if (!tryDrawFrame(graphics)) return false;
            }
            var image = output?.Cached;
            if (image is null)
            {
                var data = _softwareFrameSurface.LockBits(stage.ClientRectangle, ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                try
                {
                    var pitch = checked((uint)data.Stride);
                    if (_softwareFrameBitmap is null)
                        _softwareFrameBitmap = _target.CreateBitmap(new SizeI(stage.Width, stage.Height),
                            data.Scan0, pitch, new BitmapProperties(
                                new D2DPixelFormat(Format.B8G8R8A8_UNorm, D2DAlphaMode.Premultiplied), 96, 96));
                    else if (_softwareFrameBitmap.CopyFromMemory(data.Scan0, pitch).Failure)
                        throw new InvalidOperationException("Software frame upload failed.");
                    image = _softwareFrameBitmap;
                }
                finally { _softwareFrameSurface.UnlockBits(data); }
            }
            _target.BeginDraw();
            drawing = true;
            _target.Transform = Matrix3x2.Identity;
            _target.DrawBitmap(image, 1f, BitmapInterpolationMode.NearestNeighbor);
            LastCommandMilliseconds = Stopwatch.GetElapsedTime(commandStarted).TotalMilliseconds;
            var presentStarted = Stopwatch.GetTimestamp();
            var result = _target.EndDraw();
            drawing = false;
            if (result.Failure) throw new InvalidOperationException("Software frame presentation failed.");
            _gpuDevice?.Present();
            output?.Complete(stage);
            LastPresentMilliseconds = Stopwatch.GetElapsedTime(presentStarted).TotalMilliseconds;
            _consecutiveFailures = 0;
            return true;
        }
        catch (Exception exception)
        {
            if (drawing)
            {
                try { _target?.EndDraw(); } catch { }
            }
            AppLog.Warn($"Software frame presentation skipped; using GDI: {exception.Message}");
            RecordFailure();
            ResetTarget();
            return false;
        }
    }

    private void ClearSoftwareFramePresentation()
    {
        _softwareFrameBitmap?.Dispose();
        _softwareFrameBitmap = null;
        _softwareFrameSurface?.Dispose();
        _softwareFrameSurface = null;
    }
}
