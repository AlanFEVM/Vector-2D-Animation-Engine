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
        RectangleF Bounds, Matrix3x2 Rotation, Rectangle Visible, BitmapImageRaster? MoonTexture);
    private SkyFrame? _skyFrame;
    private Bitmap? _skySurface;
    private ID2D1Bitmap? _skyBitmap;

    internal void ClearEnvironmentSurface()
    {
        _skyFrame = null;
        _skySurface?.Dispose();
        _skySurface = null;
        _skyBitmap?.Dispose();
        _skyBitmap = null;
    }

    private void DrawEnvironment(StageControl stage, RectangleF bounds, SceneShotSettings? shot = null)
    {
        if (_target is null || stage.CanvasEnvironment is not { } environment) return;
        var rotation = shot is null ? stage.CanvasScreenRotationTransform : Matrix3x2.Identity;
        var area = shot is null ? stage.CanvasScreenBounds() : bounds;
        if (!_capturingShotPreview) area.Intersect(stage.ClientRectangle);
        if (area.Width <= 0 || area.Height <= 0) return;
        var visible = Rectangle.FromLTRB((int)Math.Floor(area.Left), (int)Math.Floor(area.Top),
            (int)Math.Ceiling(area.Right), (int)Math.Ceiling(area.Bottom));
        var frame = new SkyFrame(environment, stage.CanvasPresentation!.Fps, stage.EnvironmentSeconds,
            stage.EnvironmentCameraOffset(shot), bounds, rotation, visible, stage.CanvasPresentation.MoonTexture);
        if (_skyFrame != frame)
        {
            if (_skySurface?.Size != visible.Size)
            {
                ClearEnvironmentSurface();
                _skySurface = new Bitmap(visible.Width, visible.Height, PixelFormat.Format32bppPArgb);
            }
            _skyFrame = null;
            using (var graphics = Graphics.FromImage(_skySurface))
            {
                graphics.Clear(Color.Transparent);
                graphics.TranslateTransform(-visible.X, -visible.Y);
                if (shot is null) stage.DrawCanvasBackgroundGdi(graphics);
                else stage.DrawCanvasBackgroundGdi(graphics, bounds, shot);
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
}
