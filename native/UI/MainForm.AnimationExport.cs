using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private string? _animationEncoderPath;

    private void ShowAnimationExport()
    {
        var scene = IsSceneWorkspaceSelected ? ActiveScene() : null;
        var symbol = scene is null ? ActiveDrawingObject() : null;
        if (scene is null && symbol is null) return;
        StopPlayback();
        var name = scene?.Name ?? symbol!.Name;
        var post = _postWorkspace && scene != null;
        var frameCount = post ? scene!.PostDuration(_playbackSettings.Fps) : scene?.FrameCount ?? symbol!.FrameCount;
        var source = scene?.DrawingScene ?? symbol!.Scene;
        var canvas = scene?.Canvas ?? new SceneCanvasSettings
        {
            Width = (int)VectorUnits.ToPixels(source.StageWidth),
            Height = (int)VectorUnits.ToPixels(source.StageHeight)
        };
        var canvasPresentation = _stage.CanvasPresentation;
        var projectFps = _playbackSettings.Fps;
        var cameras = scene?.Shots.Where(IsSceneShotAllowed).ToArray() ?? [];
        var encoder = File.Exists(_animationEncoderPath) ? _animationEncoderPath : AnimationExport.FindEncoder();
        using var dialog = new AnimationExportDialog(name, frameCount, canvas, projectFps,
            cameras, ExportInitialDirectory(), encoder, RunExportAsync);
        if (post) dialog.SelectCamera(_timeline.PostCamera?.Invoke());
        dialog.ShowDialog(this);
        _animationEncoderPath = dialog.EncoderPath;

        Task<string> RunExportAsync(AnimationExportSettings settings, string destination, bool overwrite,
            Action<int> progress, CancellationToken cancellation)
        {
            var snapshot = _project.CreateRestartSnapshot();
            var sceneId = scene?.Id;
            var symbolId = symbol?.Id;
            var imagePaths = _project.ImageAssets.ToDictionary(asset => asset.Id, ResolveImageAssetPath, StringComparer.Ordinal);
            var experimental3D = _stage.Experimental3DEnabled;
            var experimentalLighting = _stage.ExperimentalSceneLightingEnabled;
            IProgress<int> uiProgress = new Progress<int>(progress);
            return AnimationExport.RunOnStaAsync(() => ExportSnapshot(settings, destination, overwrite,
                snapshot, sceneId, symbolId, canvas, canvasPresentation, imagePaths,
                experimental3D, experimentalLighting, uiProgress, cancellation, post), cancellation);
        }
    }

    private static string ExportSnapshot(AnimationExportSettings settings, string destination, bool overwrite,
        ProjectRestartSnapshot snapshot, string? sceneId, string? symbolId, SceneCanvasSettings canvas,
        SceneCanvasPresentation? canvasPresentation, IReadOnlyDictionary<string, string?> imagePaths,
        bool experimental3D, bool experimentalLighting, IProgress<int> progress, CancellationToken cancellation, bool post)
    {
        var project = VectorProject.RestoreRestartSnapshot(snapshot);
        var scene = sceneId is null ? null : project.Scenes.FirstOrDefault(item => item.Id == sceneId);
        var symbol = symbolId is null ? null : project.DrawingObjects.FirstOrDefault(item => item.Id == symbolId);
        if (scene is null && symbol is null) throw new InvalidOperationException("The animation export source is missing.");
        cancellation.ThrowIfCancellationRequested();

        var compositionSurface = new VectorScene();
        compositionSurface.CreateEmpty();
        var camera = scene?.FindShot(settings.CameraId);
        var projectFps = settings.TimelineFps;
        var viewport = camera is null ? settings.Size
            : new Size(Math.Max(9, settings.Size.Width), Math.Max(9, settings.Size.Height));
        using var stage = new StageControl(compositionSurface)
        {
            Size = viewport,
            Experimental3DEnabled = experimental3D,
            ExperimentalSceneLightingEnabled = experimentalLighting
        };
        var assets = project.ImageAssets.ToDictionary(asset => asset.Id, StringComparer.Ordinal);
        stage.BitmapImageResolver = id =>
        {
            if (!assets.TryGetValue(id, out var asset) || !imagePaths.TryGetValue(id, out var path) || path is null)
                return null;
            try { return BitmapImageRasterizer.Decode(new FileInfo(path), asset.ImportSettings, asset); }
            catch (Exception exception) when (exception is InvalidDataException or OutOfMemoryException or ArgumentException)
            {
                AppLog.Error($"Unable to decode image asset for rendering: {asset.Name}", exception);
                return null;
            }
        };
        stage.BitmapImageSamplingProvider = id => assets.GetValueOrDefault(id)?.ImportSettings.FilterMode == ImageFilterMode.Point
                ? BitmapSampling.Point : BitmapSampling.Linear;
        stage.BitmapImageKeyResolver = id =>
            assets.TryGetValue(id, out var asset) && imagePaths.TryGetValue(id, out var path) && path is not null
                && BitmapImageRasterizer.TryGetSourceKey(new FileInfo(path), asset.ImportSettings, out var key, asset)
                    ? key : null;
        if (camera is not null)
        {
            stage.ConfigureReferenceView(scene, camera.Settings.Kind == SceneShotCameraKind.TwoD
                ? SceneDimension.TwoD : SceneDimension.ThreeD);
        }
        var background = settings.IncludeBackground ? canvas : canvas with { BackgroundKind = SceneBackgroundKind.None };
        var useImage = background.BackgroundKind == SceneBackgroundKind.Image;
        if (useImage && canvasPresentation?.Image is null)
            throw new IOException(UiLocalization.T("The selected background image is no longer available."));
        stage.SetCanvasPresentation(new SceneCanvasPresentation(background,
            useImage ? canvasPresentation!.Image : null, useImage ? canvasPresentation!.ImagePixelSize : SizeF.Empty,
            useImage && canvasPresentation!.PointSampling, projectFps,
            background.BackgroundKind == SceneBackgroundKind.MinecraftEnvironment ? canvasPresentation?.MoonTexture : null,
            scene));
        // A terrain exposure can be held while the director animates its camera. Reuse the artwork
        // only for scenes whose visible drawing can change exclusively at Cel boundaries.
        var reuseHeldArtwork = scene is { BlockGrid: not null, Instances.Count: 0, Lights.Count: 0 }
            && scene.Layers.All(layer => layer.MaskScene is null && string.IsNullOrEmpty(layer.MaskLayerId)
                && scene.DrawingScene.Timeline.FindTrackByTargetId(layer.Id) is not { Tweens.Count: > 0 });
        int? previousExposure = null;
        Bitmap? heldCanvas = null;

        Bitmap Render(int outputIndex)
        {
            var (outputFrame, secondsIntoFrame) = settings.GetTimelineSample(outputIndex);
            var source = post ? scene!.SourceFrame(outputFrame) : outputFrame;
            if (source is not int frame)
            {
                var gap = new Bitmap(settings.Size.Width, settings.Size.Height, PixelFormat.Format32bppPArgb);
                return PrepareExportBitmap(gap, settings);
            }
            var cameraFrame = post ? scene!.SourceFrame(outputFrame, true) : frame;
            var exposure = reuseHeldArtwork ? ResolveBlockPlaybackExposure(scene!, frame) : frame;
            if (previousExposure != exposure)
            {
                heldCanvas?.Dispose();
                heldCanvas = null;
                var composition = scene is not null
                    ? SceneCompositionBuilder.Build(compositionSurface, scene, project.DrawingObjects, frame, projectFps)
                    : SceneCompositionBuilder.BuildDrawingObjectPreview(compositionSurface, symbol, project.DrawingObjects,
                        PointF.Empty, frame, opacity: 1, parentFps: projectFps);
                stage.SetSceneCompositionResult(composition, requestPaint: false);
                if (scene is not null)
                    stage.SetSceneCompositionMaskClips(CreateSceneCompositionMaskClips(scene, frame, compositionSurface, composition));
                previousExposure = exposure;
            }
            stage.Frame = frame;
            stage.EnvironmentSubframeSeconds = secondsIntoFrame;
            if (heldCanvas is not null) return (Bitmap)heldCanvas.Clone();

            Bitmap rendered;
            if (camera is null || cameraFrame == null) rendered = stage.CaptureAnimationCanvas();
            else
            {
                var framing = scene!.TryEvaluateShotPlaybackSettings(camera.Id, cameraFrame.Value, secondsIntoFrame, projectFps,
                    out var evaluated) ? evaluated : camera.Settings;
                var usePlanarTarget = scene.BlockGrid is not null && stage.UsesPlanarShotCapture(framing);
                stage.HeldBlockPlaybackFrame = usePlanarTarget && reuseHeldArtwork ? exposure : null;
                if (usePlanarTarget)
                {
                    stage.InitializeAnimationShotTarget();
                }
                SceneShotSettings? parallaxAnchor = framing.Parallax.Enabled
                    ? scene.ResolveShotParallaxAnchor(camera.Id, cameraFrame.Value) : null;
                if (!stage.TryCaptureShotPreview(framing, settings.Size, out var shot, parallaxAnchor,
                        camera.SamplePlaybackTime(cameraFrame.Value / (double)projectFps + secondsIntoFrame), camera.MicroMotion) || shot is null)
                    throw new IOException(string.Format(UiLocalization.T("Could not render camera frame {0}."), frame));
                rendered = shot;
            }

            var output = PrepareExportBitmap(rendered, settings);
            if (camera is not null || !reuseHeldArtwork || stage.CanvasEnvironment is { IsAnimated: true }) return output;
            heldCanvas = output;
            return (Bitmap)output.Clone();
        }

        try { return AnimationExport.Write(settings, destination, overwrite, Render, progress.Report, cancellation, scene?.Dubbing); }
        finally { heldCanvas?.Dispose(); }
    }

    private static Bitmap PrepareExportBitmap(Bitmap rendered, AnimationExportSettings settings)
    {
        if (settings.SupportsAlpha && rendered.Size == settings.Size) return rendered;
        using (rendered)
        {
            var output = new Bitmap(settings.Size.Width, settings.Size.Height, PixelFormat.Format32bppPArgb);
            try
            {
                using var graphics = Graphics.FromImage(output);
                graphics.Clear(settings.SupportsAlpha ? Color.Transparent : Color.Black);
                graphics.DrawImageUnscaled(rendered,
                    (output.Width - rendered.Width) / 2, (output.Height - rendered.Height) / 2);
                return output;
            }
            catch
            {
                output.Dispose();
                throw;
            }
        }
    }
}
