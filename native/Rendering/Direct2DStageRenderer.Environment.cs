using System.Drawing.Imaging;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using SizeI = Vortice.Mathematics.SizeI;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    // One device-local background, independent of the scene's bitmap assets and block tiles.
    private readonly record struct SkyFrame(SceneEnvironmentSettings Settings, decimal Fps, double Seconds, PointF Camera,
        RectangleF Bounds, Matrix3x2 Rotation, Rectangle Visible, BitmapImageRaster? MoonTexture, SurfaceProjection? Surface,
        SurfaceEffect? Effect, bool ForegroundWeather);
    private SkyFrame? _skyFrame;
    private Bitmap? _skySurface;
    private ID2D1Bitmap? _skyBitmap;
    private SkyFrame? _fixedSkyFrame;
    private Bitmap? _fixedSky;

    internal void ClearEnvironmentSurface()
    {
        _skyFrame = null;
        _fixedSkyFrame = null;
        _fixedSky?.Dispose();
        _fixedSky = null;
        _skySurface?.Dispose();
        _skySurface = null;
        _skyBitmap?.Dispose();
        _skyBitmap = null;
    }

    private void DrawEnvironment(StageControl stage, RectangleF bounds, SceneShotSettings? shot = null,
        SurfaceProjection? surface = null)
    {
        if (_target is null || stage.CanvasEnvironment is not { } environment) return;
        var rotation = shot is null ? stage.CanvasScreenRotationTransform : Matrix3x2.Identity;
        var area = shot is null ? stage.CanvasScreenBounds() : bounds;
        if (!_capturingShotPreview) area.Intersect(stage.ClientRectangle);
        if (area.Width <= 0 || area.Height <= 0) return;
        var visible = Rectangle.FromLTRB((int)Math.Floor(area.Left), (int)Math.Floor(area.Top),
            (int)Math.Ceiling(area.Right), (int)Math.Ceiling(area.Bottom));
        if (shot is null) surface = stage.EnvironmentSurface(null);
        var overlay = surface is not null && SceneEnvironmentPainter.SurfaceEffect is { UsesTextures: true };
        var staticSky = overlay
            && environment.Weather != EnvironmentWeather.Thunder && !environment.AutoCycle && environment.TimeKeys.IsEmpty
            && (!environment.Clouds || environment.CloudOpacity == 0 || environment.CloudSpeed == 0);
        var frame = new SkyFrame(environment, stage.CanvasPresentation!.Fps, staticSky ? 0 : stage.EnvironmentSeconds,
            stage.EnvironmentCameraOffset(shot), bounds, rotation, visible, stage.CanvasPresentation.MoonTexture,
            overlay ? null : surface, SceneEnvironmentPainter.SurfaceEffect, overlay);
        if (_skyFrame != frame)
        {
            if (_skySurface?.Size != visible.Size)
            {
                ClearEnvironmentSurface();
                _skySurface = new Bitmap(visible.Width, visible.Height, PixelFormat.Format32bppPArgb);
            }
            _skyFrame = null;
            // For a fixed time of day, the sky and celestial bodies do not depend on
            // camera parallax. Keep the original full-size GDI pixels underneath
            // moving clouds. Textured rain/snow is still drawn after the artwork.
            if (_capturingShotPreview && shot is not null && bounds == new RectangleF(PointF.Empty, visible.Size)
                && environment is { Dimension: EnvironmentDimension.Overworld, AutoCycle: false,
                    Clouds: true, CloudOpacity: > 0, Weather: not EnvironmentWeather.Thunder }
                && environment.TimeKeys.IsEmpty && (overlay || environment.Weather == EnvironmentWeather.Clear))
            {
                var fixedFrame = frame with { Camera = PointF.Empty, Seconds = 0, Surface = null };
                if (_fixedSkyFrame != fixedFrame)
                {
                    _fixedSkyFrame = null;
                    _fixedSky ??= new Bitmap(visible.Width, visible.Height, PixelFormat.Format32bppPArgb);
                    using var sky = Graphics.FromImage(_fixedSky);
                    sky.Clear(Color.Transparent);
                    SceneEnvironmentPainter.Draw(sky, bounds, environment with { Clouds = false },
                        environment.Minutes, 0, PointF.Empty, frame.MoonTexture, surface);
                    _fixedSkyFrame = fixedFrame;
                }
                using var graphics = Graphics.FromImage(_skySurface);
                graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                graphics.DrawImageUnscaled(_fixedSky!, 0, 0);
                SceneEnvironmentPainter.Draw(graphics, bounds, environment, environment.Minutes,
                    stage.EnvironmentSeconds, frame.Camera, cloudsOnly: true);
            }
            else using (var graphics = Graphics.FromImage(_skySurface))
            {
                graphics.Clear(Color.Transparent);
                graphics.TranslateTransform(-visible.X, -visible.Y);
                if (shot is null) stage.DrawCanvasBackgroundGdi(graphics);
                else stage.DrawCanvasBackgroundGdi(graphics, bounds, shot, surface);
            }
            var data = _skySurface.LockBits(new Rectangle(Point.Empty, visible.Size), ImageLockMode.ReadOnly,
                PixelFormat.Format32bppPArgb);
            try
            {
                var pitch = checked((uint)data.Stride);
                if (_skyBitmap is null)
                    _skyBitmap = _target.CreateBitmap(new SizeI(visible.Width, visible.Height), data.Scan0, pitch,
                        new BitmapProperties(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                            Vortice.DCommon.AlphaMode.Premultiplied), 96, 96));
                else _skyBitmap.CopyFromMemory(data.Scan0, pitch).CheckError();
            }
            finally { _skySurface.UnlockBits(data); }
            _skyFrame = frame;
        }
        _target.DrawBitmap(_skyBitmap!, CanvasRect(visible), 1, BitmapInterpolationMode.NearestNeighbor,
            Rect(0, 0, visible.Width, visible.Height));
    }

    // Composite after the reusable terrain, before guides. Upload only the source textures.
    private void DrawSurface(StageControl stage, RectangleF? boundsOverride = null, SurfaceProjection? surface = null)
    {
        if (_target is null || SceneEnvironmentPainter.SurfaceEffect is not { UsesTextures: true } effect) return;
        if (boundsOverride is null) surface = stage.EnvironmentSurface(null);
        if (surface is null) return;
        var bounds = boundsOverride ?? stage.CanvasUnrotatedScreenBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var previous = _target.Transform;
        var antialias = _target.AntialiasMode;
        var brushes = new Dictionary<BitmapImageRaster, ID2D1BitmapBrush>();
        try
        {
            var scale = bounds.Width / surface.Width;
            var rotation = boundsOverride is null ? stage.CanvasScreenRotationTransform : Matrix3x2.Identity;
            _target.Transform = Matrix3x2.CreateScale(scale, bounds.Height / surface.Height)
                * Matrix3x2.CreateTranslation(bounds.X, bounds.Y) * rotation;
            _target.AntialiasMode = AntialiasMode.Aliased;
            effect.VisitTiles(stage.SurfaceFrame(surface), surface.Heights, surface, scale, (tile, raster, destination) =>
            {
                if (!brushes.TryGetValue(raster, out var brush))
                {
                    brushes[raster] = brush = _target.CreateBitmapBrush(BitmapObjectBitmap(raster));
                    brush.ExtendModeX = ExtendMode.Wrap;
                    brush.ExtendModeY = ExtendMode.Wrap;
                    brush.InterpolationMode = BitmapInterpolationMode.NearestNeighbor;
                }
                brush.Transform = Matrix3x2.CreateScale(tile.RepeatWidth / raster.PixelWidth, tile.RepeatHeight / raster.PixelHeight)
                    * Matrix3x2.CreateTranslation(tile.X - tile.U * tile.RepeatWidth, tile.Y - tile.V * tile.RepeatHeight);
                _target.FillRectangle(CanvasRect(destination), brush);
            });
        }
        finally
        {
            _target.Transform = previous;
            _target.AntialiasMode = antialias;
            foreach (var brush in brushes.Values) brush.Dispose();
        }
    }
}
