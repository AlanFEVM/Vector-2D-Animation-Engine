namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private bool EditStageSelection(Action<int[]>? geometry, Action<DrawingObjectInstanceDefinition, int>? instanceEdit,
        bool rebuildTopology = true)
    {
        if (_playing || IsShotDirectorContext() || HasActiveCanvasPointerInteraction()) return false;
        var instances = SelectedSceneInstances().ToArray();
        var hasGeometry = geometry is not null && !IsSceneCompositionContext() && SelectedActiveDrawingObjectIndices().Length > 0;
        if (!hasGeometry && instances.Length == 0) return false;
        if (hasGeometry && DrawingToolsBlocked()) return false;
        var owner = ActiveDrawingObject();
        var scene = ActiveScene();
        var instanceSnapshot = IsSceneCompositionContext() ? null : owner?.CreateInstanceSnapshot();
        var sceneUndo = IsSceneCompositionContext() && scene is not null
            ? CaptureSceneInstanceEdit(scene, instances, null, null) : null;
        var translation = sceneUndo is null ? null : CaptureSceneTranslation(sceneUndo);
        var snapshot = !IsSceneCompositionContext()
            ? hasGeometry ? CreateCanvasMutationSnapshot() : _scene.CreateSnapshot() : null;
        int[] targets = [];
        if (hasGeometry && snapshot is not null && !TryPrepareSelectedDrawingObjectsForCommand(snapshot, out targets)) return false;
        if (targets.Any(i => !_scene.IsObjectSelectable(i, _frame)))
        { if (snapshot is not null) RestoreCanvasMutationSnapshot(snapshot); return false; }
        try
        {
            geometry?.Invoke(targets);
            ClearInstanceTimelineEditTracking();
            if (instanceEdit is not null)
                foreach (var instance in instances) instanceEdit(instance, PrepareInstanceStateTimelineEdit(instance));
            if (hasGeometry)
            {
                _scene.CompleteDeferredBuild();
                SetSelection(targets);
                if (rebuildTopology)
                {
                    ApplySelectedFillOverwriteAfterGeometryEdit();
                    MergeSelectedFillsAfterGeometryEdit(connectNearby: true);
                    MergeCompatibleLinesAfterDrawingOperation(LocalLineMergeScope(_selectedObjects));
                    MaterializeEditedStrokeIntersections(_selectedObjects.ToArray());
                }
            }
            if (sceneUndo?.InstanceEdits is null) RefreshEditedInstanceTimelineTweens();
            ClearInstanceTimelineEditTracking();
            _sceneInstanceTimelineDirty = false;
            if (sceneUndo is not null) PushSceneEditHistory(sceneUndo);
            else if (snapshot is not null) PushUndoSnapshot(snapshot, owner, instanceSnapshot);
        }
        catch
        {
            if (snapshot is not null) RestoreCanvasMutationSnapshot(snapshot);
            if (instanceSnapshot is not null) owner?.RestoreInstanceSnapshot(instanceSnapshot);
            if (sceneUndo is not null) RestoreInstanceEdits(sceneUndo);
            if (sceneUndo?.Snapshot is { } timelineSnapshot) sceneUndo.Scene.Timeline.RestoreSnapshot(timelineSnapshot);
            ClearInstanceTimelineEditTracking();
            RebuildEditableInstanceComposition();
            throw;
        }
        var retainedGeometry = !IsSceneCompositionContext() ? _selectedObjects.ToArray() : [];
        if (translation is null) RebuildEditableInstanceComposition();
        else RebuildSceneCompositionCore(false, false, false, translation);
        SetMixedSelection(retainedGeometry, instances, instances.LastOrDefault());
        _hierarchyPanel.RefreshScene();
        if (sceneUndo is not { Snapshot: null }) _timeline.RefreshTimeline();
        UpdateInspector();
        ResetSmartSnapping();
        _stage.Invalidate();
        return true;
    }
}
