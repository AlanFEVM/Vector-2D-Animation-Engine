namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    // scripts/animate/V2DTimeline.jsfl puts exactly one graphic on a disposable
    // stage. Its placement is incidental. Its local coordinates are stage pixels.
    private static bool IsAnimateTimelineTransfer(string name)
    {
        const string prefix = "V2D_Timeline_v1_";
        return name.Length == prefix.Length + 13 && name.StartsWith(prefix, StringComparison.Ordinal)
            && name.AsSpan(prefix.Length).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private void PasteAnimateTimeline(VectorProject source, DrawingObjectDefinition transfer, PointF offset)
    {
        var context = _timeline.Context;
        var scene = context as SceneDefinition;
        var drawing = scene is null ? context as DrawingObjectDefinition ?? ActiveDrawingObject() : null;
        var target = scene?.DrawingScene ?? drawing?.Scene;
        if (target is null || scene is null && !ReferenceEquals(target, _scene))
            throw new InvalidOperationException(UiLocalization.T("Select a visible, unlocked content layer to paste."));

        var anchor = _frame;
        var before = new TimelinePasteUndoState(Math.Max(0, context.FrameCount - 1),
            drawing?.Scene.CreateSnapshot(), drawing, drawing?.CreateInstanceSnapshot(),
            scene?.Timeline.CreateSnapshot(), scene?.CreateInstanceSnapshot(), null,
            scene?.CreateLayerSnapshot(), _timeline.CaptureSelectionSnapshot(), scene?.CreateShotSnapshot());
        var library = _project.CaptureLibraryHistory();
        var wasDirty = _projectDirty;
        var previousEditFrame = target.EditFrame;
        try
        {
            // Scene masks have a different ownership model. Keep linked rows
            // together inside one editable symbol instead of separating them.
            if (transfer.Scene.LayerKinds.Any(kind => kind != DrawingLayerKind.Drawing))
                transfer = WrapAnimateTimeline(source, transfer);

            var input = transfer.Scene;
            var ids = new string[input.LayerCount];
            for (var layer = 0; layer < input.LayerCount; layer++)
            {
                var name = input.LayerNames[layer];
                if (scene is null)
                {
                    var added = target.AddLayer(name);
                    ids[layer] = target.LayerIds[added];
                    target.MoveLayer(added, layer);
                }
                else
                {
                    var added = scene.AddLayer(_project, name);
                    added.Visible = input.LayerVisible[layer];
                    added.BlendMode = input.LayerBlendModes[layer];
                    added.ColorArgb = input.LayerColorArgb[layer];
                    added.Outline = input.LayerOutline[layer];
                    ids[layer] = added.Id;
                    scene.MoveLayer(_project, added.Id, layer);
                }
            }

            var layers = ids.Select(id => Array.IndexOf(target.LayerIds, id)).ToArray();
            var assets = ImportAnimateArtworkAssets(source, input);
            CopyAnimateArtwork(input, target, layers, anchor, offset, assets);

            if (transfer.Instances.Count != 0)
            {
                var roots = transfer.Instances.Select(item => item.DrawingObjectId).Distinct().ToArray();
                var package = DrawingObjectSymbolPackageService.CreatePackage(source, roots);
                DrawingObjectSymbolPackageService.Import(_project, package, out var symbols);
                foreach (var original in transfer.Instances)
                {
                    var instance = new DrawingObjectInstanceDefinition
                    {
                        DrawingObjectId = symbols[original.DrawingObjectId].Id,
                        SceneLayerId = ids[Array.IndexOf(input.LayerIds, original.SceneLayerId)],
                        Name = original.Name, EditorHidden = original.EditorHidden, EditorLocked = original.EditorLocked
                    };
                    InstanceFrameState Place(InstanceFrameState state) =>
                        state with { X = state.X + offset.X, Y = state.Y + offset.Y };
                    instance.SetStateAtFrame(0, Place(original.EvaluateState(0)));
                    foreach (var key in original.StateKeyframes)
                        instance.SetStateAtFrame(anchor + key.Frame, Place(key.State));
                    if (scene is not null) scene.AddInstance(_project, instance);
                    else drawing!.AddInstance(_project, instance);
                }
            }

            // Attaching instances can populate frame zero. Apply the original
            // exposure spans last, including the blank lead-in at the playhead.
            var timeline = target.Timeline.CreateSnapshot();
            for (var i = 0; i < ids.Length; i++)
            {
                var layer = layers[i];
                target.LayerVisible[layer] = input.LayerVisible[i];
                target.LayerLocked[layer] = input.LayerLocked[i];
                target.LayerOpacity[layer] = input.LayerOpacity[i];
                target.LayerBlendModes[layer] = input.LayerBlendModes[i];
                target.LayerColorArgb[layer] = input.LayerColorArgb[i];
                target.LayerOutline[layer] = input.LayerOutline[i];
                target.SetLayerSymbolFilters(layer, input.GetLayerSymbolFilters(i));
                var index = Array.FindIndex(timeline.Tracks, track => track.TargetId == ids[i]);
                var track = timeline.Tracks[index];
                var original = input.Timeline.FindTrackByTargetId(input.LayerIds[i])!;
                var keys = original.Keyframes.Select(key => key with { Frame = anchor + key.Frame });
                if (anchor > 0) keys = keys.Prepend(new TimelineKeyframe(0, TimelineKeyframeKind.Blank));
                timeline.Tracks[index] = new AnimationTimelineTrackSnapshot
                {
                    Id = track.Id, TargetId = track.TargetId, TabGroupId = track.TabGroupId,
                    Duration = checked(anchor + original.Duration), Keyframes = keys.ToArray(),
                    Tweens = original.Tweens.Select(tween => tween with
                    {
                        StartFrame = tween.StartFrame + anchor, EndFrame = tween.EndFrame + anchor
                    }).ToArray()
                };
            }
            target.Timeline.RestoreSnapshot(timeline);
            if (scene is not null) scene.SetActiveLayer(ids[0]);
            else target.ActiveLayer = layers[0];
        }
        catch
        {
            _project.RestoreLibraryHistory(library);
            RestoreTimelinePasteUndoState(context, before);
            SetProjectDirty(wasDirty);
            throw;
        }
        finally
        {
            target.EditFrame = previousEditFrame;
        }

        if (scene is not null)
            PushSceneTimelineUndo(scene, before.SceneTimelineSnapshot!, before.SceneLayerSnapshot,
                before.SceneInstanceSnapshot, anchor, before.TimelineSelection, shotSnapshot: before.ShotSnapshot);
        else
            PushUndoSnapshot(before.DrawingSnapshot!, drawing, before.DrawingInstanceSnapshot,
                playheadFrame: anchor, timelineSelection: before.TimelineSelection);
        RefreshDrawingObjectAssetPresentation();
        CompleteTimelineMutation(context, drawing?.Scene, before.PreviousLastFrame, finalPlayheadFrame: anchor);
        _timeline.SelectModelActiveTrack(clearFrameSelection: true);
    }

    private Dictionary<string, string> ImportAnimateArtworkAssets(VectorProject project, VectorScene input)
    {
        var images = new HashSet<string>(StringComparer.Ordinal);
        var svgs = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < input.ObjectCount; i++)
        {
            if (input.TryGetBitmapObjectData(i, out var bitmap)) images.Add(bitmap.ImageAssetId);
            if (input.TryGetImportedSvgAssetId(i, out var svg)) svgs.Add(svg);
        }
        return ImportClipboardAssets(project, images, svgs, [], []);
    }

    private static void CopyAnimateArtwork(VectorScene input, VectorScene target, int[] layers,
        int anchor, PointF offset, IReadOnlyDictionary<string, string> assets)
    {
        using var batch = target.Timeline.BeginBatchUpdate();
        foreach (var cel in Enumerable.Range(0, input.ObjectCount)
                     .GroupBy(i => (Layer: layers[input.ObjectLayer[i]], Frame: input.ObjectKeyframeFrame[i])))
        {
            var layer = cel.Key.Layer;
            target.EditFrame = checked(anchor + cel.Key.Frame);
            target.InsertTimelineBlankKeyframe(layer, target.EditFrame);
            using var append = target.BeginBulkObjectAppend(cel.Count(), [layer]);
            foreach (var index in cel)
                target.AppendClipboardObject(input, index, layer, offset, detachFromBlockGrid: true, assetIds: assets);
        }
    }

    private static DrawingObjectDefinition WrapAnimateTimeline(VectorProject source, DrawingObjectDefinition symbol)
    {
        symbol.Name = UiLocalization.T("Animate Timeline");
        var wrapper = source.AddDrawingObject(symbol.Name);
        wrapper.Scene.RenameLayer(0, symbol.Name);
        var instance = new DrawingObjectInstanceDefinition
        {
            DrawingObjectId = symbol.Id, Name = symbol.Name, SceneLayerId = wrapper.Scene.LayerIds[0],
            PlaybackMode = DrawingObjectPlaybackMode.HoldFrame, ScaleZ = 0
        };
        for (var frame = 1; frame < symbol.FrameCount; frame++)
            instance.SetStateAtFrame(frame, instance.EvaluateState(0) with { HoldFrame = frame });
        wrapper.AddInstance(source, instance);
        wrapper.Timeline.SetTrackDuration(wrapper.Timeline.Tracks[0].Id, symbol.FrameCount);
        return wrapper;
    }
}
