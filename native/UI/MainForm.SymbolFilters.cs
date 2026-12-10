namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private void ApplySelectedDrawingObjectBlendMode(LayerBlendMode mode)
    {
        if (!Enum.IsDefined(mode)) return;
        CompleteInstanceAppearanceEdit();
        BeginInstanceAppearanceEdit();
        var session = _instanceAppearanceEditSession;
        if (session is null) return;
        foreach (var instance in ActiveEditableInstances().Where(instance =>
                     session.SelectedInstanceIds.Contains(instance.Id, StringComparer.Ordinal)))
        {
            var state = instance.EvaluateState(ResolveInstanceStateEditFrameForCurrentContext(instance));
            if (state.BlendMode == mode) continue;
            var editFrame = PrepareInstanceStateTimelineEdit(instance);
            session.Changed |= instance.SetStateAtFrame(editFrame, state with { BlendMode = mode });
        }
        if (session.Changed)
        {
            _sceneInstanceTimelineDirty = true;
            QueueInstanceAppearancePreview();
        }
        CompleteInstanceAppearanceEdit();
    }

    private void ApplySelectedDrawingObjectFilters(SymbolFiltersChangedEventArgs change)
    {
        BeginInstanceAppearanceEdit();
        var session = _instanceAppearanceEditSession;
        if (session is null) return;

        var changed = false;
        var colorOnly = true;
        var timeline = session.Scene?.Timeline ?? session.DrawingObject?.Timeline;
        foreach (var instance in ActiveEditableInstances().Where(instance =>
                     session.SelectedInstanceIds.Contains(instance.Id, StringComparer.Ordinal)))
        {
            var editFrame = ResolveInstanceStateEditFrameForCurrentContext(instance);
            var state = instance.EvaluateState(editFrame);
            var filters = change.Update(state.Filters);
            if (!filters.IsValid || filters == state.Filters) continue;
            var canUpdateColor = state.Filters.ColorTransform.Enabled && filters.ColorTransform.Enabled
                && filters == (state.Filters with { ColorTransform = filters.ColorTransform })
                && (!_timeline.AutoKeyframeEnabled
                    || timeline?.EvaluateTargetExposure(instance.SceneLayerId, editFrame) is
                        { IsKeyframe: true, HasContent: true });
            editFrame = PrepareInstanceStateTimelineEdit(instance);
            if (!instance.SetStateAtFrame(editFrame, state with { Filters = filters })) continue;
            changed = true;
            colorOnly &= canUpdateColor;
            if (canUpdateColor) session.PendingColorInstances.Add(instance.Id);
        }
        if (!changed) return;
        session.Changed = true;
        _sceneInstanceTimelineDirty = true;
        QueueInstanceAppearancePreview(colorOnly);
    }

    private bool TryUpdateInstanceColors(InstanceAppearanceEditSession session)
    {
        if (session.PendingColorInstances.Count == 0 || session.Frame != _frame || _playing
            || _sceneInstancePreviewDirty || _stage.RendersReferenceProjection || _stage.ShotWorkspacePreviewActive
            || _stage.OnionSkinScene is not null || IsTimelineOnionSkinEnabled() || _motionTrackEnabled) return false;

        int frameCount;
        if (session.Scene is { } definition)
        {
            if (!IsSceneCompositionContext() || !ReferenceEquals(ActiveScene(), definition)
                || _sceneCompositionCacheFrame != _frame
                || !SceneCompositionSourcesMatch(definition, allowDrawingUnderlay: true)) return false;
            frameCount = definition.FrameCount;
        }
        else if (session.DrawingObject is { } drawingObject && !IsSceneBuildingContext()
                 && ReferenceEquals(ActiveDrawingObject(), drawingObject))
        {
            frameCount = drawingObject.FrameCount;
        }
        else return false;

        var scene = ActiveInstanceCompositionScene();
        if (!ReferenceEquals(scene, _stage.Scene) && !ReferenceEquals(scene, _stage.UnderlayScene)) return false;
        var groups = ActiveInstanceCompositionResult().InstanceAppearanceLayers;
        var frame = Math.Clamp(_frame, 0, Math.Max(0, frameCount - 1));
        var updates = new List<(int Layer, SymbolFlashColorTransform Color)>(session.PendingColorInstances.Count);
        foreach (var instance in ActiveEditableInstances())
        {
            if (!session.PendingColorInstances.Contains(instance.Id)) continue;
            if (!groups.TryGetValue(instance.Id, out var layer)) return false;
            var filters = instance.EvaluateState(frame).Filters;
            var previous = scene.GetLayerSymbolFilters(layer);
            if (!previous.ColorTransform.Enabled || !filters.ColorTransform.Enabled
                || filters != (previous with { ColorTransform = filters.ColorTransform })) return false;
            updates.Add((layer, filters.ColorTransform));
        }
        if (updates.Count != session.PendingColorInstances.Count) return false;

        // Other frames can hold the edited keyframe or sample a tween endpoint.
        // Drop the snapshots before changing the live composition in place.
        _sceneFrameCompositions.Clear();
        ClearPreparedWorkspaceFrames();
        var changed = false;
        foreach (var (layer, color) in updates) changed |= scene.UpdateLayerColorTransform(layer, color);
        if (changed) _stage.InvalidateCompositionAppearance();
        return true;
    }
}
