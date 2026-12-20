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
        var canvasWidth = VectorUnits.ToPixels(CanvasWorldWidth);
        var canvasHeight = VectorUnits.ToPixels(CanvasWorldHeight);
        Zoom = Math.Min(Width / canvasWidth, Height / canvasHeight);
        // DrawGdiBase2D uses the planar camera, even when the composed scene has
        // a reference view. Clip and draw the background in those same coordinates.
        var canvasBounds = new RectangleF((Width - canvasWidth * Zoom) * .5f,
            (Height - canvasHeight * Zoom) * .5f, canvasWidth * Zoom, canvasHeight * Zoom);
        var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        _renderingCanvasOutput = true;
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.SetClip(canvasBounds);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            BeginScenePassOrder();
            DrawCanvasBackgroundGdi(graphics, canvasBounds);
            DrawGdiBase2D(graphics, backgroundAlreadyDrawn: true);
            DrawSurfaceGdi(graphics, canvasBounds);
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
