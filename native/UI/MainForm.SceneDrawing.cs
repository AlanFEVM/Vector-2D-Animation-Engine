namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private void EnsureSceneDrawingSurface()
    {
        if (!IsSceneDrawingAvailable() || IsSceneDrawingContext()) return;
        var scene = ActiveScene();
        if (scene is null) return;
        FinishPointerInteractionForContextChange();
        _scene = scene.DrawingScene;
        BindSceneEditStage(resetView: false);
    }

    private bool DeleteSceneDrawingSelection()
    {
        var scene = ActiveScene();
        if (scene is null || DrawingToolsBlocked()) return false;
        var targets = SelectedActiveDrawingObjectIndices();
        var instances = SelectedSceneInstances().ToArray();
        if (targets.Length == 0 && instances.Length == 0) return false;
        var layers = scene.CreateLayerSnapshot();
        var timeline = scene.Timeline.CreateSnapshot();
        var instanceSnapshot = scene.CreateInstanceSnapshot();
        if (targets.Length > 0 && !TryDeleteSelectedDrawingGeometry(targets, out _))
        {
            _scene.RestoreSnapshot(layers.DrawingScene!);
            _scene.EditFrame = _frame;
            SyncSelectionToStage();
            return false;
        }
        foreach (var instance in instances)
        {
            if (_project.TryRemoveSceneInstance(scene.Id, instance.Id, out _)) continue;
            scene.RestoreInstanceSnapshot(instanceSnapshot);
            scene.RestoreLayerSnapshot(layers);
            scene.Timeline.RestoreSnapshot(timeline);
            return false;
        }
        // Commit the selection cuts and keep the original geometry for Undo.
        if (_marqueeMaterializationSession is { } marquee && ReferenceEquals(marquee.Scene, _scene))
        {
            _marqueeMaterializationSession = null;
            var beforeSelection = marquee.Snapshot;
            if (_undoStack.TryPeek(out var selectionUndo) && ReferenceEquals(selectionUndo.Snapshot, beforeSelection))
            {
                _undoStack.Pop();
                _undoSequenceByEntry.Remove(selectionUndo);
                beforeSelection = ResolveUndoSnapshotAndConsumeMarqueeHistory(selectionUndo);
            }
            layers = layers with { DrawingScene = beforeSelection };
        }
        PushSceneTimelineUndo(scene, timeline, layers, instanceSnapshot, playheadFrame: _frame);
        ClearSelection();
        _timeline.RefreshTimeline();
        RebuildSceneComposition();
        UpdateInspector();
        return true;
    }

    private List<DrawingObjectInstanceDefinition> PasteSceneDrawingInstances(SceneDefinition scene,
        IReadOnlyList<ClipboardDrawingObjectInstance> instances, PointF offset)
    {
        var pasted = new List<DrawingObjectInstanceDefinition>();
        foreach (var item in instances)
        {
            var state = item.BaseState with
            {
                X = VectorUnits.Quantize(item.BaseState.X + offset.X),
                Y = VectorUnits.Quantize(item.BaseState.Y + offset.Y)
            };
            if (!_project.TryAddSceneInstance(scene.Id, item.DrawingObjectId, state.Position, state.Z,
                scene.ActiveLayerId, out var instance) || instance is null) continue;
            instance.Name = item.Name;
            instance.SetStateAtFrame(0, state);
            instance.RestoreStateKeyframes(item.StateKeyframes.Select(keyframe => keyframe with
            {
                State = keyframe.State with
                {
                    X = VectorUnits.Quantize(keyframe.State.X + offset.X),
                    Y = VectorUnits.Quantize(keyframe.State.Y + offset.Y)
                }
            }));
            pasted.Add(instance);
        }
        return pasted;
    }
}
