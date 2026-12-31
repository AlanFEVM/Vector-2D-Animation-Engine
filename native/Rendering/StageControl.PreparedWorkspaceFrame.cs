using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private bool _gdiBaseFrameBorrowed;

    internal bool HasDrawingFrame => _direct2DRenderer.HasDrawingFrame(this);
    internal bool HasPreparedDrawing(object key) => _direct2DRenderer.HasPreparedDrawing(key);

    internal Direct2DStageRenderer.PreparedDrawing? PrepareDrawingFrame(Reference3DPlaybackPreparationState state,
        VectorScene host, VectorScene underlay, SceneCompositionResult composition, int frame)
    {
        host.EditFrame = frame;
        ConfigureReference3DPlaybackPreparation(host, SceneCompositionResult.Empty, frame, state);
        PlaybackActive = false;
        Reference3DPlaybackActive = false;
        SetSceneCompositionResult(composition, underlay);
        BindCachedDrawingUnderlay(underlay, composition, new object(), frame);
        return _direct2DRenderer.ReadDrawingFrame(this);
    }

    internal bool UploadDrawingFrame(object key, int frame, VectorScene underlay, Direct2DStageRenderer.PreparedDrawing image)
        => _direct2DRenderer.UploadDrawingFrame(this, key, frame, underlay, image);

    internal (Bitmap Bitmap, RenderStats Stats) PrepareWorkspaceBaseBitmap()
    {
        PlaybackActive = false;
        Reference3DPlaybackActive = false;
        return RenderBaseBitmap();
    }

    internal (Bitmap Bitmap, RenderStats Stats) RenderBaseBitmap()
    {
        var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            var stats = RendersReferenceProjection ? DrawGdiReferenceBase(graphics) : DrawGdiBase2D(graphics);
            return (bitmap, stats);
        }
        catch { bitmap.Dispose(); throw; }
    }

    internal RenderStats DrawPlaybackSceneOnBackground(Bitmap bitmap)
    {
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        ResetLastGdiFrameTelemetry();
        BeginScenePassOrder();
        LastStats = DrawReference3DScene(graphics);
        return LastStats;
    }

    internal void UsePreparedWorkspaceBaseBitmap(Bitmap bitmap, RenderStats stats)
    {
        if (bitmap.Size != ClientSize) throw new ArgumentException("Prepared frame size no longer matches the viewport.", nameof(bitmap));
        ClearGdiBaseFrameCache();
        _gdiBaseFrameBitmap = bitmap;
        _gdiBaseFrameBorrowed = true;
        _gdiBaseFrameSize = bitmap.Size;
        StoreGdiBaseFrame(stats);
        _gdiBaseFrameStats = stats;
    }

    internal void ReleasePreparedWorkspaceBaseBitmap()
    {
        if (_gdiBaseFrameBorrowed) ClearGdiBaseFrameCache();
    }
}
