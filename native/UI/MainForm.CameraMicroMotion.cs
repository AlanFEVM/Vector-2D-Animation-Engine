namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private void ApplySceneShotMicroMotion(ShotDirectorMicroMotionEventArgs eventArgs)
    {
        var scene = ActiveScene();
        if (scene?.FindShot(eventArgs.ShotId) is not { } shot || !IsSceneShotAllowed(shot)) return;
        var settings = eventArgs.Settings;
        if (eventArgs.UseHandheldDefaults || settings.Enabled && !shot.MicroMotion.Enabled)
            settings = settings.WithHandheldDefaults(shot.EvaluateSettings(0),
                _stage.CanvasWorldWidth, _stage.CanvasWorldHeight, eventArgs.UseHandheldDefaults);
        ApplySceneShotEdit(scene, () => scene.UpdateShotMicroMotion(shot.Id, settings));
        if (shot.Id == _activeShotId) _shotDirectorPanel.SetSelectedShotMicroMotion(shot.MicroMotion);
        UpdateShotFramingGizmo();
        RefreshShotPreview(force: true);
    }
}
