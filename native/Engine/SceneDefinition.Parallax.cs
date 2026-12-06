namespace VectorAnimationEngine;

internal sealed partial class SceneDefinition
{
    internal SceneShotSettings ResolveShotParallaxAnchor(string shotId, int frame) =>
        ResolveShotParallaxAnchor(shotId, frame, out _);

    internal SceneShotSettings ResolveShotParallaxAnchor(string shotId, int frame, out int anchorFrame)
    {
        anchorFrame = 0;
        var shot = FindShot(shotId);
        if (shot is null) return SceneShotSettings.Default;
        var track = FindShotTrack(shotId);
        if (track is null) return shot.Settings;

        var anchor = shot.Settings;
        // Discrete camera settings are held from the source keyframe through a Classic tween.
        var exposure = track.EvaluateExposure(frame);
        while (exposure.HasContent)
        {
            var settings = shot.EvaluateSettings(exposure.SourceKeyframeFrame);
            if (!settings.PinsPlanarRotation || !settings.Parallax.Enabled) break;
            anchor = settings;
            anchorFrame = exposure.SourceKeyframeFrame;
            exposure = track.EvaluateExposure(exposure.SourceKeyframeFrame - 1);
        }
        return anchor;
    }

    internal bool SetLayerParallax(string layerId, float depth, bool enabled)
    {
        if (!float.IsFinite(depth) || Math.Abs(depth) > SceneShotSettings.MaximumPosition
            || FindLayer(layerId) is not { Kind: SceneLayerKind.Content } layer) return false;
        if (layer.ParallaxDepth == depth && layer.ParallaxEnabled == enabled) return false;
        layer.ParallaxDepth = depth;
        layer.ParallaxEnabled = enabled;
        if (FindLayer(layer.MaskLayerId) is { } mask)
        {
            mask.ParallaxDepth = depth;
            mask.ParallaxEnabled = enabled;
        }
        return true;
    }
}
