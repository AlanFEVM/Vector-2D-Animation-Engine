using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    internal void InitializeAnimationShotTarget() => _direct2DRenderer.InitializeAnimationShotTarget(this);

    // For an off-screen stage bound to one composed placement. The PNG already
    // includes its filter tails, so never let the interactive budget shrink them.
    internal Bitmap CaptureTransparentArtwork(PointF center, Size size, float pixelsPerSourcePixel)
    {
        var padding = HeadroomFilterPadding(LayerFilterBounds.GetPadding(Scene, pixelsPerSourcePixel));
        if (LayerFilterBounds.ApplyCompositeBudget(size, padding).FilterScaleFactor != 1)
            throw new InvalidDataException(UiLocalization.T("Filtered artwork exceeds the full-resolution compositing limit."));
        Size = size;
        CameraX = center.X;
        CameraY = center.Y;
        Zoom = pixelsPerSourcePixel;
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        _renderingCanvasOutput = true;
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            BeginScenePassOrder();
            DrawObjects(graphics, int.MaxValue);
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
            ClearBitmapLookups();
        }
    }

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
            if (NeedsGlowBackdrop) LayerCompositor().DrawWithBackdrop(graphics, DrawArtwork);
            else DrawArtwork(graphics);
            DrawSurfaceGdi(graphics, canvasBounds);
            return bitmap;

            RenderStats DrawArtwork(Graphics target)
            {
                DrawCanvasBackgroundGdi(target, canvasBounds);
                return DrawGdiBase2D(target, backgroundAlreadyDrawn: true);
            }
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
