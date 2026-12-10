namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private SceneLayerSnapshot? _sceneShotEditLayerSnapshot;

    private void InitializeCameraParallax()
    {
        var editor = _shotDirectorPanel.ParallaxEditor;
        var layerPreviewTimer = new System.Windows.Forms.Timer { Interval = 16 };
        void RefreshLayerPreview()
        {
            layerPreviewTimer.Stop();
            RefreshShotPreview();
            // Both shot preview paths resolve parallax from the live layers when they draw.
            _stage.InvalidateOverlay();
        }

        layerPreviewTimer.Tick += (_, _) => RefreshLayerPreview();
        editor.Disposed += (_, _) => layerPreviewTimer.Dispose();
        editor.FramingAlignmentChanged += (shotId, layerId) =>
        {
            if (ActiveScene() is { } scene)
                ApplySceneShotEdit(scene, () => scene.SetShotFramingAlignmentLayer(shotId, layerId));
        };
        editor.EditStarted += (_, _) =>
        {
            var scene = ActiveScene();
            if (scene is null) return;
            BeginSceneShotEdit(scene);
            _sceneShotEditLayerSnapshot ??= scene.CreateLayerSnapshot();
        };
        editor.EditCompleted += (_, _) =>
        {
            if (layerPreviewTimer.Enabled) RefreshLayerPreview();
            CompleteSceneShotEdit();
        };
        editor.EditCanceled += (_, _) =>
        {
            layerPreviewTimer.Stop();
            CancelSceneShotEdit();
        };
        editor.SettingsChanged += (_, eventArgs) =>
        {
            ApplySceneShotFramingEdit(eventArgs.ShotId, SceneShotCameraKind.TwoD, current => current with
            {
                Z = eventArgs.CameraZ ?? current.Z,
                Parallax = eventArgs.Settings
            });
            if (IsShotDirectorContext() && ActiveScene() is { BlockGrid: not null } scene)
            {
                var requiredSurface = ShouldUseSceneDrawingSurface(scene) ? scene.DrawingScene : _sceneEditStage;
                if (!ReferenceEquals(_scene, requiredSurface))
                {
                    if (_playing) StopPlayback();
                    RebuildSceneComposition();
                }
            }
            _shotDirectorFramingPushed = null;
            PushShotDirectorFraming();
            RefreshShotPreview();
            _stage.Invalidate();
        };
        editor.LayerChanged += (_, eventArgs) =>
        {
            var scene = ActiveScene();
            if (scene is null) return;
            var changed = scene.SetLayerParallax(eventArgs.LayerId, eventArgs.Depth, eventArgs.Enabled);
            var layers = scene.Layers.Where(layer => layer.Kind == SceneLayerKind.Content)
                .Select(layer => new CameraParallaxLayer(layer.Id, layer.Name, layer.ColorArgb,
                    layer.ParallaxDepth, layer.ParallaxEnabled)).ToArray();
            _shotDirectorPanel.SetParallaxLayers(layers);
            if (!changed) return;
            // The field and diagram display every edit. The Stage and monitor only need the latest depth.
            if (editor.IsDraggingDepth)
            {
                // Completing the gesture records the undo entry and invalidates composition caches.
                SetProjectDirty(true);
                layerPreviewTimer.Start();
            }
            else
            {
                MarkProjectDirty();
                RefreshLayerPreview();
            }
        };
    }

    private static bool ParallaxLayersEqual(SceneLayerSnapshot? before, SceneDefinition scene) =>
        before is null || before.Layers.Select(layer => (layer.Id, layer.ParallaxDepth, layer.ParallaxEnabled))
            .SequenceEqual(scene.Layers.Select(layer => (layer.Id, layer.ParallaxDepth, layer.ParallaxEnabled)));
}
