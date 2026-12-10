namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private long _gdiBaseFrameActiveContentRevision;

    private bool CanReuseHeldGdiArtwork() => !RendersReferenceProjection
        && UnderlayScene is null && OnionSkinScene is null && SymbolEditingReference is null
        && !_gdiBaseFrameBorrowed && !SelectionMoveFeedbackActive && !SelectionFillDragFrontActive
        && !HasSoftwareDistortionForCurrentFrame()
        && CompositionMasksFor(Scene) is null && !HasSceneCompositionMaskClips(Scene)
        && !HasExternalGdiArtwork();

    private bool HasExternalGdiArtwork()
    {
        foreach (var shape in Scene.ShapeKind.AsSpan(0, Scene.ObjectCount))
            if (shape is ShapeKind.Bitmap or ShapeKind.ImportedSvg) return true;
        return false;
    }

    private bool HeldGdiExposureMatches(int previous, int current)
    {
        foreach (var track in Scene.Timeline.Tracks)
        {
            if (track.EvaluateTween(previous) is not null || track.EvaluateTween(current) is not null) return false;
            var oldExposure = track.EvaluateExposure(previous);
            var newExposure = track.EvaluateExposure(current);
            if (oldExposure.HasContent != newExposure.HasContent
                || oldExposure.HasContent && oldExposure.SourceKeyframeFrame != newExposure.SourceKeyframeFrame) return false;
        }
        return true;
    }
}
