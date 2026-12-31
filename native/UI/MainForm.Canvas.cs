namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private sealed record CanvasSettingsUndo(
        VectorProject Project, SceneDefinition Scene, SceneCanvasSettings? Before, SceneCanvasSettings? After);

    private readonly Stack<CanvasSettingsUndo> _canvasSettingsUndo = new();
    private readonly Stack<CanvasSettingsUndo> _canvasSettingsRedo = new();
    private bool _changingCanvasSettings;
    private bool _canvasPromptScheduled;
    private SceneCanvasSettings? _presentedCanvasSettings;
    private ImageAssetDefinition? _presentedCanvasImage;
    private string _presentedCanvasImageKey = "";
    private string _canvasBackgroundError = "";

    private void InitializeCanvasWorkspace()
    {
        _documentInfoPanel.CanvasSettingsRequested += (_, _) => ShowCanvasSettings();
    }

    /// <summary>
    /// Switches into Scene &amp; Animation with a canvas that was never configured: ask up front
    /// instead of leaving an empty stage. Canceling keeps the scene usable and dismisses the
    /// one-time prompt, matching the previous "start creating" path.
    /// </summary>
    private void ScheduleCanvasSetupPrompt()
    {
        if (_canvasPromptScheduled || !IsHandleCreated) return;
        _canvasPromptScheduled = true;
        BeginInvoke(() =>
        {
            _canvasPromptScheduled = false;
            PromptCanvasSetupIfNeeded();
        });
    }

    private void PromptCanvasSetupIfNeeded()
    {
        if (_helloPage is not null || !Visible || IsDisposed) return;
#if !EXCLUDE_BENCHMARKS
        if (Benchmark.IsRunning) return;
#endif
        if (_workspaceTabs.SelectedView != WorkspaceView.SceneEditor || IsSymbolEditing) return;
        if (ActiveScene() is not { Canvas: null, CanvasWelcomeDismissed: false } scene) return;
        if (HasActiveCanvasPointerInteraction() || !CommitTextEdit()) return;
        if (ShowCanvasSettings()) return;
        scene.DismissCanvasWelcome();
        SetProjectDirty(true);
        UpdateCanvasWorkspace();
        UpdateDocumentInfoPanel();
        _stage.Focus();
    }

    private bool ShowCanvasSettings()
    {
        if (ActiveScene() is not { } scene
            || HasActiveCanvasPointerInteraction() || !CommitTextEdit()) return false;
        StopPlayback();
        FinishPointerInteractionForContextChange();
        CompleteSceneShotEdit();
        BitmapImageRaster? moonTexture = null;
        if (_environmentInspectorPage is not null || scene.Canvas?.BackgroundKind == SceneBackgroundKind.MinecraftEnvironment)
            ResolveNativeMoonTexture(scene.Canvas?.Environment?.MoonPhase ?? 0, ref moonTexture);
        using var dialog = new SceneCanvasDialog(scene.Canvas, _project.ImageAssets, ResolveImageAssetPath,
            _environmentInspectorPage is not null, _frame, _playbackSettings.Fps, moonTexture);
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
        var settings = dialog.Settings;
        ImageAssetDefinition? addedImage = null;
        if (dialog.SelectedImagePath is { Length: > 0 } path
            && settings.BackgroundKind == SceneBackgroundKind.Image)
        {
            if (!TryProbeImageFile(path, out var probe)) return false;
            addedImage = RegisterImageAsset(probe, BitmapImageImportSettings.Default, deferRefresh: true);
            if (addedImage is null) return false;
            settings = settings with { ImageAssetId = addedImage.Id };
        }
        if (!ApplyCanvasSettings(scene, settings, addedImage)) return false;
        if (settings.BackgroundKind == SceneBackgroundKind.MinecraftEnvironment && IsSceneWorkspaceSelected)
            RevealInspectorCategory(InspectorCategory.Environment, "canvas background");
        return true;
    }

    private bool ApplyCanvasSettings(SceneDefinition scene, SceneCanvasSettings settings, ImageAssetDefinition? addedImage = null)
    {
        var previous = scene.Canvas;
        if (previous == settings) return true;
        _changingCanvasSettings = true;
        try
        {
            if (!_project.TrySetSceneCanvas(scene.Id, settings))
            {
                if (addedImage is not null) _project.TryRemoveImageAsset(addedImage.Id, out _);
                ShowImageAssetError("The canvas settings could not be applied.", "");
                return false;
            }
            scene.DismissCanvasWelcome();
            _canvasSettingsRedo.Clear();
            var entry = new CanvasSettingsUndo(_project, scene, previous, settings);
            _canvasSettingsUndo.Push(entry);
            RecordUndoSequence(entry);
            if (_canvasSettingsUndo.Count > MaxUndoSnapshots)
            {
                var retained = _canvasSettingsUndo.Take(MaxUndoSnapshots).Reverse().ToArray();
                _canvasSettingsUndo.Clear();
                foreach (var item in retained) _canvasSettingsUndo.Push(item);
            }
            PruneUndoSequenceEntries();
        }
        finally
        {
            _changingCanvasSettings = false;
        }
        if (previous?.ImageAssetId != settings.ImageAssetId || addedImage is not null)
            _libraryVaultPanel.RefreshProjectObjects();
        RefreshCanvasSettingsPresentation(fitCanvas: previous is null && IsSceneWorkspaceSelected);
        return true;
    }

    private void UpdateCanvasWorkspace()
    {
        if (_stage.IsDisposed) return;
        var scene = ActiveScene();
        var settings = IsSceneWorkspaceSelected ? scene?.Canvas : null;
        var asset = settings is { BackgroundKind: SceneBackgroundKind.Image }
            ? _project.FindImageAsset(settings.ImageAssetId) : null;
        var key = asset is null ? "" : $"{asset.SourcePath}|{asset.Sha256}|{asset.ImportSettings}";
        if (settings != _presentedCanvasSettings || !ReferenceEquals(asset, _presentedCanvasImage)
            || key != _presentedCanvasImageKey)
        {
            _presentedCanvasSettings = settings;
            _presentedCanvasImage = asset;
            _presentedCanvasImageKey = key;
            _canvasBackgroundError = "";
            BitmapImageRaster? raster = null;
            if (asset is not null)
            {
                try
                {
                    if (ResolveImageAssetPath(asset) is not { } source)
                        _canvasBackgroundError = UiLocalization.T("The selected background image is no longer available.");
                    else
                        raster = BitmapImageRasterizer.Decode(source, asset.ImportSettings);
                }
                catch (Exception exception) when (exception is IOException or ArgumentException
                    or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
                {
                    _canvasBackgroundError = exception.Message;
                    AppLog.Error("Unable to prepare scene background image", exception);
                }
            }
            BitmapImageRaster? moonTexture = null;
            if (settings is { BackgroundKind: SceneBackgroundKind.MinecraftEnvironment,
                Environment: { Moon: true, Dimension: EnvironmentDimension.Overworld } environment })
                ResolveNativeMoonTexture(environment.MoonPhase, ref moonTexture);
            _stage.SetCanvasPresentation(settings is null ? null : new SceneCanvasPresentation(
                settings, raster, raster is null ? SizeF.Empty : new SizeF(raster.PixelWidth, raster.PixelHeight),
                asset?.ImportSettings.FilterMode == ImageFilterMode.Point, _playbackSettings.Fps, moonTexture));
        }
        else if (_stage.CanvasPresentation is { } current && current.Fps != _playbackSettings.Fps)
            _stage.SetCanvasPresentation(current with { Fps = _playbackSettings.Fps });
    }

    private bool TryUndoCanvasSettings(long latestOtherSequence)
    {
        if (!_canvasSettingsUndo.TryPeek(out var entry)
            || !ReferenceEquals(entry.Project, _project) || !ReferenceEquals(entry.Scene, ActiveScene())
            || UndoSequence(entry) < latestOtherSequence) return false;
        _changingCanvasSettings = true;
        try
        {
            if (!_project.TrySetSceneCanvas(entry.Scene.Id, entry.Before)) return false;
            _canvasSettingsUndo.Pop();
            _undoSequenceByEntry.Remove(entry);
            _canvasSettingsRedo.Push(entry);
            RefreshCanvasSettingsPresentation();
            return true;
        }
        finally
        {
            _changingCanvasSettings = false;
        }
    }

    private bool RedoCanvasSettings()
    {
        if (!_canvasSettingsRedo.TryPeek(out var entry)
            || !ReferenceEquals(entry.Project, _project) || !ReferenceEquals(entry.Scene, ActiveScene())
            || HasActiveCanvasPointerInteraction()) return false;
        _changingCanvasSettings = true;
        try
        {
            if (!_project.TrySetSceneCanvas(entry.Scene.Id, entry.After)) return false;
            _canvasSettingsRedo.Pop();
            _canvasSettingsUndo.Push(entry);
            RecordUndoSequence(entry);
            RefreshCanvasSettingsPresentation();
            return true;
        }
        finally
        {
            _changingCanvasSettings = false;
        }
    }

    private void RefreshCanvasSettingsPresentation(bool fitCanvas = false)
    {
        UpdateCanvasWorkspace();
        if (fitCanvas) _stage.FitCanvas();
        RefreshNativeEnvironmentInspector();
        UpdateDocumentInfoPanel();
        RefreshShotDirector(force: true);
        UpdateShotFramingGizmo();
        RefreshShotPreview(force: true);
        _stage.InvalidateOverlay();
    }
}
