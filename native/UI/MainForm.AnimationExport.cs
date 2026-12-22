using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private string? _animationEncoderPath;
    private RenderPreviewWindow? _previewWindow;
    private Task _previewTask = Task.CompletedTask;
    private bool _closingAfterPreview;

    private async Task CloseAfterPreviewAsync()
    {
        if (_closingAfterPreview) return;
        _closingAfterPreview = true;
        Enabled = false;
        _previewWindow?.Close();
        await _previewTask;
        if (IsDisposed || Disposing) return;
        Enabled = true;
        Close();
        _closingAfterPreview = false;
    }

    private void ShowAnimationExport() => ShowAnimationDialog(false, false);

    private void ShowRenderPreview(bool useRange = false, bool playOnOpen = false)
    {
        if (HasActiveCanvasPointerInteraction() || IsTextEditActive() || _materialEditSession is not null) return;
        if (_previewWindow is { IsDisposed: false } player)
        {
            if (player.WindowState == FormWindowState.Minimized) player.WindowState = FormWindowState.Normal;
            player.Activate();
            return;
        }
        if (_previewTask.IsCompleted) ShowAnimationDialog(true, useRange, playOnOpen);
    }

    private void ShowAnimationDialog(bool preview, bool useRange, bool playOnOpen = false)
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
        var encoder = preview || File.Exists(_animationEncoderPath) ? _animationEncoderPath : AnimationExport.FindEncoder();
        using var dialog = new AnimationExportDialog(name, frameCount, canvas, projectFps,
            cameras, preview ? string.Empty : ExportInitialDirectory(), encoder, RunExportAsync, preview);
        if (preview && useRange) dialog.SelectRange(GetActivePlaybackRange());
        if (preview && !post) dialog.SelectCamera(cameras.Length == 1 ? cameras[0] : scene?.FindShot(_activeShotId));
        if (post) dialog.SelectCamera(_timeline.PostCamera?.Invoke());
        var accepted = playOnOpen || dialog.ShowDialog(this) == DialogResult.OK;
        _animationEncoderPath = dialog.EncoderPath;
        if (preview && accepted)
            _previewTask = RunPreviewAsync(dialog.ReadSettings(), dialog.PreRender, CaptureSource, scene?.Dubbing);

        // Capture document state and resolve asset paths on the editor thread only.
        AnimationSource CaptureSource() => new(_project.CreateRestartSnapshot(), scene?.Id, symbol?.Id,
            canvas, canvasPresentation, _project.ImageAssets.ToDictionary(asset => asset.Id, ResolveImageAssetPath,
                StringComparer.Ordinal), _stage.Experimental3DEnabled, _stage.ExperimentalSceneLightingEnabled, post);

        Task<string> RunExportAsync(AnimationExportSettings settings, string destination, bool overwrite,
            Action<int> progress, CancellationToken cancellation)
        {
            return ExportFramesAsync(settings, CaptureSource(), destination, overwrite, progress, cancellation);
        }
    }

    private async Task RunPreviewAsync(AnimationExportSettings settings, bool preRender,
        Func<AnimationSource> captureSource, DubbingTimeline? dubbing)
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        string? directory = null;
        try
        {
            using var player = new RenderPreviewWindow(settings, preRender);
            _previewWindow = player;
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            player.FormClosed += (_, _) =>
            {
                cancellation.Cancel();
                closed.TrySetResult();
            };
            player.Show();
            player.Update();
            // Capture before yielding to the editor so later edits cannot change this preview.
            var source = captureSource();
            await using var live = preRender ? null : new V2DPlayerSession(session => AnimationExport.RunOnStaAsync(
                () => WithAnimationFrames(settings, source, token, session.Serve), token, interactive: true));
            if (preRender)
            {
                var destination = Path.Combine(Path.GetTempPath(), $"v2d-preview-{Guid.NewGuid():N}");
                directory = await ExportFramesAsync(settings, source, destination, false, player.ReportProgress, token);
            }
            var mix = await Task.Run(() => RenderPreviewWindow.Mix(dubbing, settings, token), token);
            token.ThrowIfCancellationRequested();
            player.BeginPlayback(mix, live is null ? null : live.ReadAsync, directory);
            await closed.Task;
            await player.FinishAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            AppLog.Error("V2D Player failed.", ex);
            if (!_closingAfterPreview && !IsDisposed && !Disposing)
                ModernMessageDialog.Show(this, $"{UiLocalization.T("Preview unavailable")}\n\n{ex.Message}",
                    "V2D Player", icon: MessageBoxIcon.Error);
        }
        finally
        {
            _previewWindow = null;
            if (directory is not null)
            {
                try { Directory.Delete(directory, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Warn(ex.Message); }
            }
        }
    }

    private sealed record AnimationSource(ProjectRestartSnapshot Snapshot, string? SceneId, string? SymbolId,
        SceneCanvasSettings Canvas, SceneCanvasPresentation? Presentation, IReadOnlyDictionary<string, string?> ImagePaths,
        bool Experimental3D, bool ExperimentalLighting, bool Post);

    private static Task<string> ExportFramesAsync(AnimationExportSettings settings, AnimationSource source,
        string destination, bool overwrite, Action<int> progress, CancellationToken cancellation)
    {
        IProgress<int> uiProgress = new Progress<int>(progress);
        return AnimationExport.RunOnStaAsync(() => WithAnimationFrames(settings, source, cancellation,
            (render, dubbing) => AnimationExport.Write(settings, destination, overwrite, render,
                uiProgress.Report, cancellation, dubbing)), cancellation);
    }

    private static T WithAnimationFrames<T>(AnimationExportSettings settings, AnimationSource input,
        CancellationToken cancellation, Func<Func<int, Bitmap>, DubbingTimeline?, T> consume)
    {
        var (snapshot, sceneId, symbolId, canvas, canvasPresentation, imagePaths, experimental3D, experimentalLighting, post) = input;
        cancellation.ThrowIfCancellationRequested();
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
        var reuseHeldArtwork = scene is { BlockGrid: not null, Lights.Count: 0 }
            && (scene.Instances.Count == 0 || settings.IsPreview && camera?.Settings.Kind == SceneShotCameraKind.TwoD
                && scene.Instances.All(instance => instance.StateKeyframes.Count == 0
                    && (instance.PlaybackMode == DrawingObjectPlaybackMode.HoldFrame
                        || project.DrawingObjects.Any(item => item.Id == instance.DrawingObjectId && item.FrameCount == 1))))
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
                var usePlanarTarget = (settings.IsPreview || scene.BlockGrid is not null) && stage.UsesPlanarShotCapture(framing);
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

        try { return consume(Render, scene?.Dubbing); }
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
