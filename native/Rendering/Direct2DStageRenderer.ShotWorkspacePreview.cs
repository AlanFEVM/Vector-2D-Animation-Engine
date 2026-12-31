using System.Diagnostics;
using System.Numerics;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private const int MaximumRetainedShotWorkspaceFrames = 8;
    private readonly List<(SceneShotSettings Settings, double EnvironmentSeconds, ID2D1Bitmap Bitmap, RenderStats Stats)> _shotWorkspaceFrames = [];
    private (ShotPreviewSourceState Source, ShotWorkspacePreviewMode Mode, PointF TopLeft, PointF BottomRight)? _shotWorkspaceFrameSource;
    private Dictionary<string, (BitmapImageRasterKey Key, BitmapSampling Sampling)>? _shotWorkspaceBitmapSources;

    private void ClearShotWorkspaceFrames()
    {
        foreach (var frame in _shotWorkspaceFrames) frame.Bitmap.Dispose();
        _shotWorkspaceFrames.Clear();
        _shotWorkspaceFrameSource = null;
        _shotWorkspaceBitmapSources = null;
    }

    private bool TryRenderShotWorkspacePreview(StageControl stage, out RenderStats stats)
    {
        stats = default;
        if (_target is not ID2D1DeviceContext context || !stage.TryGetShotWorkspaceFrame(out var corners)) return false;
        ClearBaseFrameCache();
        var started = Stopwatch.GetTimestamp();
        var fitted = stage.ShotPreviewMode == ShotWorkspacePreviewMode.CameraView;
        var settings = stage.ShotWorkspaceRenderSettings;
        var cacheFrameCount = fitted && CanDrawTerrainShotBlends(stage, settings)
            && stage.Scene.HasSymbolFilters && !settings.Parallax.Enabled
            && (stage.HeldBlockScrubFrame is not null || stage.HeldBlockPlaybackFrame is not null)
            ? (int)Math.Min(MaximumRetainedShotWorkspaceFrames,
                64L * 1024 * 1024 / Math.Max(1, 4L * _targetSize.Width * _targetSize.Height))
            : 0;
        if (cacheFrameCount > 0)
        {
            // Keep the source inventory across a held exposure. Time belongs to each
            // finished frame, alongside the sampled camera, not to the bitmap sources.
            var snapshot = stage.CreateShotPreviewSourceState(usesPlanarCamera: true);
            snapshot = snapshot with { Content = snapshot.Content with { EnvironmentSeconds = 0 } };
            var source = (snapshot, stage.ShotPreviewMode, corners[0], corners[2]);
            if (_shotWorkspaceFrameSource != source || _shotWorkspaceBitmapSources is { } sources
                && !ShotBitmapSourcesMatch(stage, sources))
            {
                ClearShotWorkspaceFrames();
                _shotWorkspaceFrameSource = source;
                _shotWorkspaceBitmapSources = GetShotWorkspaceBitmapSources(stage);
            }
            if (_shotWorkspaceBitmapSources is null) cacheFrameCount = 0;
            var index = _shotWorkspaceFrames.FindIndex(frame => frame.Settings == settings
                && frame.EnvironmentSeconds == stage.EnvironmentSeconds);
            if (index >= 0)
            {
                var frame = _shotWorkspaceFrames[index];
                _shotWorkspaceFrames.RemoveAt(index);
                _shotWorkspaceFrames.Add(frame);
                context.BeginDraw();
                context.Transform = Matrix3x2.Identity;
                context.DrawBitmap(frame.Bitmap, 1, BitmapInterpolationMode.NearestNeighbor);
                LastCommandMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                var present = Stopwatch.GetTimestamp();
                context.EndDraw().CheckError();
                _gpuDevice?.Present();
                LastPresentMilliseconds = Stopwatch.GetElapsedTime(present).TotalMilliseconds;
                _consecutiveFailures = 0;
                stage.BeginScenePassOrder();
                stage.RecordEditableScenePass();
                stats = frame.Stats;
                return true;
            }
        }
        else ClearShotWorkspaceFrames();
        using var previousTarget = context.Target;
        using var commands = context.CreateCommandList();
        var transform = Matrix3x2.Identity;
        var drawing = false;
        try
        {
            context.Target = commands;
            context.Transform = Matrix3x2.Identity;
            context.BeginDraw();
            drawing = true;
            SurfaceProjection? surface = null;
            stats = stage.RenderShotWorkspaceScene((projection, layerTransforms, weather) =>
            {
                surface = weather;
                var elements = projection.Elements;
                transform = new Matrix3x2(elements[0], elements[1], elements[2], elements[3], elements[4], elements[5]);
                return DrawShotPreviewScene(stage, layerTransforms, drawGrid: !fitted);
            });
            var result = context.EndDraw();
            drawing = false;
            result.CheckError();
            commands.Close().CheckError();
            context.Target = previousTarget;
            context.Transform = Matrix3x2.Identity;
            context.BeginDraw();
            drawing = true;
            var background = ToD2D(System.Drawing.Color.FromArgb(255, 18, 20, 24));
            context.Clear(in background);
            if (fitted)
                context.PushAxisAlignedClip(Rect(corners[0].X, corners[0].Y,
                    corners[2].X - corners[0].X, corners[2].Y - corners[0].Y), AntialiasMode.Aliased);
            try
            {
                var bounds = fitted ? RectangleF.FromLTRB(corners[0].X, corners[0].Y,
                    corners[2].X, corners[2].Y) : stage.ClientRectangle;
                if (stage.CanvasEnvironment is not null)
                {
                    DrawEnvironment(stage, bounds, settings, surface);
                }
                else if (stage.SolidShotBackgroundArgb is { } solidBackground)
                    context.FillRectangle(Rect(0, 0, stage.Width, stage.Height), BrushFor(solidBackground));
                else if (!fitted || stage.CanvasPresentation is null)
                    context.FillRectangle(Rect(0, 0, stage.Width, stage.Height), BrushFor(stage.BackColor.ToArgb()));
                context.Transform = transform;
                context.DrawImage(commands);
                DrawSurface(stage, bounds, surface);
            }
            finally
            {
                context.Transform = Matrix3x2.Identity;
                if (fitted) context.PopAxisAlignedClip();
            }
            var border = BrushFor(Theme.Accent.ToArgb());
            for (var index = 0; index < corners.Length; index++)
                context.DrawLine(ToVector(corners[index]), ToVector(corners[(index + 1) % corners.Length]),
                    border, Math.Max(1f, stage.DeviceDpi / 96f));
            LastCommandMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var presentStarted = Stopwatch.GetTimestamp();
            result = context.EndDraw();
            drawing = false;
            result.CheckError();
            if (cacheFrameCount > 0)
            {
                while (_shotWorkspaceFrames.Count >= cacheFrameCount)
                {
                    _shotWorkspaceFrames[0].Bitmap.Dispose();
                    _shotWorkspaceFrames.RemoveAt(0);
                }
                var frame = context.CreateBitmap(_targetSize, IntPtr.Zero, 0, new BitmapProperties(context.PixelFormat, 96, 96));
                var copied = frame.CopyFromRenderTarget(context);
                if (copied.Success) _shotWorkspaceFrames.Add((settings, stage.EnvironmentSeconds, frame, stats));
                else frame.Dispose();
            }
            _gpuDevice?.Present();
            LastPresentMilliseconds = Stopwatch.GetElapsedTime(presentStarted).TotalMilliseconds;
            _consecutiveFailures = 0;
            return true;
        }
        finally
        {
            if (drawing) context.EndDraw();
            context.Target = previousTarget;
            context.Transform = Matrix3x2.Identity;
        }
    }

    internal static bool ShotBitmapSourcesMatch(StageControl stage,
        Dictionary<string, (BitmapImageRasterKey Key, BitmapSampling Sampling)> sources)
    {
        foreach (var (asset, source) in sources)
            if (!stage.TryGetBitmapImageKey(asset, out var key)
                || source != (key, stage.BitmapImageSampling(asset))) return false;
        return true;
    }

    internal static Dictionary<string, (BitmapImageRasterKey, BitmapSampling)>? GetShotWorkspaceBitmapSources(StageControl stage)
    {
        var scene = stage.Scene;
        var sources = new Dictionary<string, (BitmapImageRasterKey, BitmapSampling)>(StringComparer.Ordinal);
        foreach (var index in scene.GetActiveObjectIndices(stage.Frame))
        {
            if (scene.ShapeKind[index] == ShapeKind.ImportedSvg) return null;
            if (!scene.TryGetBitmapObjectData(index, out var data) || sources.ContainsKey(data.ImageAssetId)) continue;
            if (!stage.TryGetBitmapImageKey(data.ImageAssetId, out var key)) return null;
            sources.Add(data.ImageAssetId, (key, stage.BitmapImageSampling(data.ImageAssetId)));
        }
        return sources;
    }
}
