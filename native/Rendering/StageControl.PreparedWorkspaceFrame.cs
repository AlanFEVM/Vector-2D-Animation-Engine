using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private bool _gdiBaseFrameBorrowed;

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
