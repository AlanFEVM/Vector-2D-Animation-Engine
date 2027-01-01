namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private static readonly SceneEnvironmentSettings DefaultEnvironment = new();
    private MinecraftMoonTextures? _moonTextures;

    partial void CreateNativeEnvironmentInspector(ref Control? panel)
    {
        var editor = new MinecraftEnvironmentPanel();
        editor.EnableRequested += () => ApplyEnvironment(ActiveScene()?.Canvas?.Environment ?? DefaultEnvironment);
        editor.SettingsChanged += ApplyEnvironment;
        editor.PreviewChanged += PreviewEnvironment;
        panel = editor;
    }

    partial void ResolveNativeMoonTexture(int phase, ref BitmapImageRaster? texture)
    {
        _moonTextures ??= new MinecraftMoonTextures(MinecraftSectionImport.EnvironmentTextureDirectory(AppContext.BaseDirectory));
        texture = _moonTextures.Resolve(phase);
    }

    partial void RefreshNativeEnvironmentInspector()
    {
        if (_environmentInspectorPage is not MinecraftEnvironmentPanel editor) return;
        var scene = IsSceneWorkspaceSelected ? ActiveScene() : null;
        var environment = scene?.Canvas?.Environment ?? DefaultEnvironment;
        var minutes = environment.SampleMinutes(_frame, _frame / (double)_playbackSettings.Fps);
        editor.Bind(environment, scene?.Canvas?.BackgroundKind == SceneBackgroundKind.MinecraftEnvironment,
            scene is not null && !IsSymbolEditing, _frame, (int)minutes);
    }

    private void ApplyEnvironment(SceneEnvironmentSettings environment)
    {
        if (!IsSceneWorkspaceSelected || IsSymbolEditing || ActiveScene() is not { } scene
            || HasActiveCanvasPointerInteraction() || !CommitTextEdit()) return;
        StopPlayback();
        CompleteSceneShotEdit();
        var canvas = scene.Canvas ?? new SceneCanvasSettings();
        ApplyCanvasSettings(scene, canvas with
        {
            BackgroundKind = SceneBackgroundKind.MinecraftEnvironment, Environment = environment
        });
    }

    private void PreviewEnvironment(SceneEnvironmentSettings? preview)
    {
        if (_stage.IsDisposed || _stage.CanvasPresentation is not { } current
            || _presentedCanvasSettings is not { BackgroundKind: SceneBackgroundKind.MinecraftEnvironment } committed) return;
        var settings = preview is null ? committed : committed with { Environment = preview };
        _stage.SetCanvasPresentation(current with { Settings = settings });
        RefreshShotPreview(force: true);
    }
}
