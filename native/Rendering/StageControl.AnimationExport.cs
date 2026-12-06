using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    internal void InitializeAnimationShotTarget() => _direct2DRenderer.InitializeAnimationShotTarget(this);

    // Called only on the off-screen export Stage. Render directly into an alpha surface.
    internal Bitmap CaptureAnimationCanvas()
    {
        CameraX = CameraY = 0;
        Zoom = Math.Min(Width / VectorUnits.ToPixels(CanvasWorldWidth), Height / VectorUnits.ToPixels(CanvasWorldHeight));
        var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        _renderingCanvasOutput = true;
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.SetClip(CanvasUnrotatedScreenBounds());
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            BeginScenePassOrder();
            DrawCanvasBackgroundGdi(graphics);
            DrawGdiBase2D(graphics, backgroundAlreadyDrawn: true);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        finally
        {
            _renderingCanvasOutput = false;
            if (!CacheBitmapLookups) ClearBitmapLookups();
        }
    }
}
