using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed partial class MainForm : Form
{
    private sealed record TimelinePasteUndoState(
        int PreviousLastFrame,
        VectorSceneSnapshot? DrawingSnapshot,
        DrawingObjectDefinition? DrawingObject,
        DrawingObjectInstanceDefinition[]? DrawingInstanceSnapshot,
        AnimationTimelineSnapshot? SceneTimelineSnapshot,
        DrawingObjectInstanceDefinition[]? SceneInstanceSnapshot,
        SceneLightDefinition[]? SceneLightSnapshot,
        SceneLayerSnapshot? SceneLayerSnapshot,
        TimelineSelectionSnapshot TimelineSelection,
        SceneShotSnapshot[]? ShotSnapshot = null,
        bool HasPendingChanges = false);

    private VectorScene?[] _sceneMaskTimelineClipboardSources = [];
    private readonly Dictionary<object, long> _undoSequenceByEntry = new(ReferenceEqualityComparer.Instance);
    private long _nextUndoSequence;

    private sealed record TimelineTabGroupEditSession(
        ITimelineContext Context,
        AnimationTimelineSnapshot Timeline,
        VectorSceneSnapshot? Drawing,
        SceneLayerSnapshot? SceneLayers,
        TimelineSelectionSnapshot Selection,
        int Frame);

    private TimelineTabGroupEditSession? _timelineTabGroupEdit;

    private void BeginTimelineTabGroupEdit()
    {
        var context = _timeline.Context;
        var drawing = context switch
        {
            VectorScene scene => scene,
            DrawingObjectDefinition definition => definition.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        _timelineTabGroupEdit = new TimelineTabGroupEditSession(
            context, context.Timeline.CreateSnapshot(), drawing?.CreateSnapshot(), (context as SceneDefinition)?.CreateLayerSnapshot(),
            _timeline.CaptureSelectionSnapshot(), _frame);
    }

    private void CompleteTimelineTabGroupEdit()
    {
        var session = _timelineTabGroupEdit;
        _timelineTabGroupEdit = null;
        if (session is null || !ReferenceEquals(session.Context, _timeline.Context)) return;
        var current = session.Context.Timeline.CreateSnapshot();
        if (session.Timeline.TabGroups.SequenceEqual(current.TabGroups)
            && session.Timeline.TabGroupOrderingEnabled == current.TabGroupOrderingEnabled
            && session.Timeline.Tracks.Select(track => (track.Id, track.TabGroupId))
                .SequenceEqual(current.Tracks.Select(track => (track.Id, track.TabGroupId)))) return;

        if (session.Context is SceneDefinition scene)
        {
            PushSceneTimelineUndo(scene, session.Timeline, session.SceneLayers,
                playheadFrame: session.Frame, timelineSelection: session.Selection);
        }
        else if (session.Drawing is not null)
        {
            PushUndoSnapshot(session.Drawing, session.Context as DrawingObjectDefinition,
                playheadFrame: session.Frame, timelineSelection: session.Selection);
        }
        _timeline.RefreshTimeline();
        if (session.Context is SceneDefinition) RebuildSceneComposition();
        else
        {
            if (session.Context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
            _hierarchyPanel.RefreshScene();
            _stage.Invalidate();
        }
    }

    internal static bool BlocksModelCommandDuringPointerInteraction(Keys keyData)
    {
        return keyData is (Keys.Control | Keys.N)
            or (Keys.Control | Keys.O)
            or (Keys.Control | Keys.S)
            or (Keys.Control | Keys.Shift | Keys.S)
            or (Keys.Control | Keys.Z)
            or (Keys.Control | Keys.A)
            or (Keys.Control | Keys.X)
            or (Keys.Control | Keys.C)
            or (Keys.Control | Keys.V)
            or (Keys.Control | Keys.Up)
            or (Keys.Control | Keys.Down)
            or Keys.F8
            or Keys.F
            or Keys.Delete
            || IsTimelineEditShortcut(keyData);
    }

    private void RefreshTransformModifierCursor(Keys key)
    {
        if (_tool != ToolMode.Transform || _lastMouse is not null || !_stage.IsHandleCreated) return;
        if (key is Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey
            or Keys.ControlKey or Keys.LControlKey or Keys.RControlKey
            or Keys.Menu or Keys.LMenu or Keys.RMenu)
            RefreshInteractionCursorAtPointer();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        RefreshTransformModifierCursor(e.KeyCode);
        if (e.KeyCode == Keys.Space)
        {
            if (!TryHoldTemporaryCanvasPan()) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey)
        {
            if (!RefreshPenModifierPreview() && !RefreshTraditionalPenModifierPreview()) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode is not (Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey)) return;
        if (RefreshActiveLineDrawingPreview())
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (!ShowBrushColorPalette()) return;
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // Alt+Tab away while Alt is held means the matching system key-up is never delivered.
        CancelTemporaryEyedropper();
        // Losing activation while F5 is held means no key-up will arrive; settle the coalesced
        // gesture here so its deferred refresh is not stranded.
        FinishTimelineRepeatGesture();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        RefreshTransformModifierCursor(e.KeyCode);
        var profile = ShortcutProfiles.ResolveProfile(
            _applicationSettings.ActiveShortcutProfileId,
            _applicationSettings.CustomShortcutProfiles);
        if (_canvasRotationHeld && profile.Bindings.Any(binding => binding.CommandId == ShortcutCommandIds.RotateCanvas
            && binding.Gestures.Any(gesture => ShortcutProfiles.TryGetKeyData(gesture, out var rotationKey)
                && (rotationKey & Keys.KeyCode) == e.KeyCode)))
        { EndCanvasRotation(); e.Handled = true; return; }
        if (profile.Bindings.Any(binding => binding.CommandId is ShortcutCommandIds.InsertFrame or ShortcutCommandIds.RemoveFrame
            && binding.Gestures.Any(gesture => ShortcutProfiles.TryGetKeyData(gesture, out var keyData)
                && (keyData & Keys.KeyCode) == e.KeyCode)))
        {
            // Releasing the held insert/remove shortcut settles the coalesced gesture: the deferred
            // timeline, shot, and inspector refresh runs once instead of once per key repeat.
            FinishTimelineRepeatGesture();
        }
        if (e.KeyCode == Keys.Space)
        {
            var wasHeld = _spacePanHeld;
            _spacePanKeyDown = false;
            ReleaseTemporaryCanvasPan();
            if (!wasHeld) return;
            e.Handled = true;
            return;
        }
        if (e.KeyCode is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey)
        {
            if (!RefreshPenModifierPreview() && !RefreshTraditionalPenModifierPreview()) return;
            e.Handled = true;
            return;
        }
        if (e.KeyCode is not (Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey)) return;
        if ((ModifierKeys & Keys.Shift) != Keys.None) return;
        if (RefreshActiveLineDrawingPreview())
        {
            e.Handled = true;
            return;
        }
        HideBrushColorPalette();
        e.Handled = true;
    }

    private bool RefreshActiveLineDrawingPreview()
    {
        if (_tool != ToolMode.Line || _startWorld is not { } start || _lastMouse is not { } pointer) return false;
        UpdateDrawingPreview(start, _stage.ScreenToWorld(pointer), ToolMode.Line);
        return true;
    }

    private bool RefreshPenModifierPreview()
    {
        if (_tool != ToolMode.SimplePen
            || _penSegmentDragging
            || !IsEditableDrawingContext()
            || !_stage.IsHandleCreated)
        {
            return false;
        }
        var pointer = _stage.PointToClient(Cursor.Position);
        if (!_stage.ClientRectangle.Contains(pointer)) return false;
        UpdatePenHover(pointer);
        return true;
    }

    private bool RefreshTraditionalPenModifierPreview()
    {
        if (_tool != ToolMode.Pen
            || _traditionalPenPointerDown
            || _traditionalPenAnchorEditing
            || !IsEditableDrawingContext()
            || !_stage.IsHandleCreated)
        {
            return false;
        }

        var pointer = _stage.PointToClient(Cursor.Position);
        if (!_stage.ClientRectangle.Contains(pointer)) return false;
        UpdateTraditionalPenHover(pointer);
        return true;
    }

    private bool ShowBrushColorPalette()
    {
        if (_brushColorPaletteActive) return true;
        if (!IsBrushTool(_tool)
            || _freehandDrawing
            || _lastMouse is not null
            || !IsEditableDrawingContext()
            || ContainsFocusedEditor(this))
        {
            return false;
        }

        var center = _stage.PointToClient(Cursor.Position);
        if (!_stage.ClientRectangle.Contains(center)) return false;
        var colors = _materialEditor.RecentColors.Take(8).ToArray();
        if (colors.Length == 0) colors = [ActiveColor()];

        _brushColorPaletteActive = true;
        _brushColorPaletteColors = colors;
        _brushColorPaletteCenter = center;
        _brushColorPaletteHoverIndex = -1;
        _stage.ClearBrushTipCursor();
        _stage.SetBrushColorPalette(center, colors);
        // Picking a fill color is an explicit color action; bring that page forward.
        RevealInspectorCategory(InspectorCategory.Color, "brush color palette");
        return true;
    }

    private void UpdateBrushColorPaletteHover(Point screen)
    {
        if (!_brushColorPaletteActive) return;
        var hoveredIndex = _stage.HitTestBrushColorPalette(screen);
        if (hoveredIndex == _brushColorPaletteHoverIndex) return;

        _brushColorPaletteHoverIndex = hoveredIndex;
        _stage.SetBrushColorPalette(_brushColorPaletteCenter, _brushColorPaletteColors, hoveredIndex);
        if ((uint)hoveredIndex >= (uint)_brushColorPaletteColors.Length) return;
        _materialEditor.SetFillColorForBrush(_brushColorPaletteColors[hoveredIndex]);
    }

    private void HideBrushColorPalette()
    {
        if (!_brushColorPaletteActive && !_stage.BrushColorPaletteVisible) return;
        _brushColorPaletteActive = false;
        _brushColorPaletteColors = [];
        _brushColorPaletteHoverIndex = -1;
        _stage.ClearBrushColorPalette();
        if (!IsDisposed) RefreshInteractionCursorAtPointer();
    }

    private static bool IsTimelineEditShortcut(Keys keyData)
    {
        return keyData is Keys.F5
            or (Keys.Shift | Keys.F5)
            or Keys.F6
            or (Keys.Shift | Keys.F6)
            or Keys.F7;
    }

    private bool AllowsTimelineCellsInCurrentWorkspace(IReadOnlyList<TimelineFrameCell> cells)
    {
        if (_timeline.Context is not SceneDefinition scene) return !IsShotDirectorContext();
        var camerasOnly = IsShotDirectorContext() && (_timeline.HasShotFilter
            || scene.Timeline.ActiveTabGroupId != AnimationTimeline.AllTabGroupId);
        if (camerasOnly && cells.Count == 0) return false;

        return cells.All(cell =>
        {
            var track = scene.Timeline.FindTrack(cell.TrackId);
            if (track is null) return false;
            var shot = scene.FindShot(track.TargetId);
            return shot is null ? !camerasOnly : !shot.Locked;
        });
    }

    private bool AllowsActiveTimelineTrackInCurrentWorkspace()
    {
        if (!IsShotDirectorContext()) return true;
        if (_timeline.Context is not SceneDefinition scene) return false;
        var track = scene.Timeline.FindTrack(_timeline.ActiveTrackId ?? "");
        return track is not null && scene.FindShot(track.TargetId) is not null;
    }

    /// <summary>
    /// Tracks a held F5/Shift+F5 as one continuous gesture so Windows key auto-repeat does not turn
    /// every repeat into a fresh snapshot, undo unit, and full timeline/inspector refresh.
    /// </summary>
    private sealed record TimelineRepeatGesture(
        TimelineEditKind Edit,
        string[] TrackIds)
    {
        /// <summary>
        /// True once a repeat actually skipped the presentation refresh, so settling knows whether
        /// there is deferred work to replay. A single tap never defers and never re-refreshes.
        /// </summary>
        public bool DeferredRefresh { get; set; }
    }

    private TimelineRepeatGesture? _timelineRepeatGesture;

    private static bool IsRepeatableTimelineEdit(TimelineEditKind edit)
    {
        // Insert/Remove Frame (F5/Shift+F5) and Insert Keyframe / Insert Blank Keyframe (F6/F7) all
        // arrive as a stream of separate shortcut presses under Windows key auto-repeat. Coalescing
        // them keeps one snapshot and one undo unit per hold; without it every F6/F7 repeat paid a
        // fresh deep snapshot clone plus a full timeline/shot/inspector refresh, which is what made a
        // held F6 stutter on the timeline panel.
        return edit is TimelineEditKind.InsertFrame
            or TimelineEditKind.RemoveFrame
            or TimelineEditKind.InsertKeyframe
            or TimelineEditKind.InsertBlankKeyframe;
    }

    /// <summary>
    /// True when a repeat of the same held shortcut may extend the open gesture instead of opening a
    /// new undo unit. The shortcut retargets the active track as the playhead advances, so a repeat
    /// continues the gesture only while it still covers exactly the same set of tracks.
    /// </summary>
    internal static bool TimelineRepeatGestureContinues(
        IReadOnlyCollection<string> gestureTrackIds,
        IEnumerable<TimelineFrameCell> repeatCells)
    {
        if (gestureTrackIds.Count == 0) return false;
        var repeatTrackIds = repeatCells
            .Select(cell => cell.TrackId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return repeatTrackIds.Length == gestureTrackIds.Count
            && repeatTrackIds.All(trackId => gestureTrackIds.Contains(trackId, StringComparer.Ordinal));
    }

    private void FinishTimelineRepeatGesture()
    {
        if (_timelineRepeatGesture is not { } gesture) return;
        _timelineRepeatGesture = null;
        if (!gesture.DeferredRefresh) return;
        _timeline.RefreshTimeline();
        RefreshShotDirector(force: true);
        UpdateInspector();
        RefreshTweenCurveInspector();
        _stage.Invalidate();
    }

    /// <summary>
    /// A held key that never reported a key-up (for example the window lost focus mid-hold) must not
    /// keep deferring refreshes forever. Repeats arrive far faster than this window, so a gesture that
    /// lapses is settled on the next shortcut evaluation.
    /// </summary>
    private void SettleTimelineRepeatGestureIfStale()
    {
        if (_timelineRepeatGesture is null) return;
        if (Stopwatch.GetElapsedTime(_timelineRepeatGestureLastRepeatAt)
            < TimeSpan.FromMilliseconds(TimelineRepeatStaleGestureMilliseconds))
        {
            return;
        }
        FinishTimelineRepeatGesture();
    }

    private const int TimelineRepeatStaleGestureMilliseconds = 400;
    private long _timelineRepeatGestureLastRepeatAt;

    private bool HandleTimelineShortcut(Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Enter:
                TogglePlaybackCore(fromEnter: true);
                return true;
            case Keys.Oemcomma:
                StopPlayback();
                SetFrame(_frame - 1);
                return true;
            case Keys.OemPeriod:
                StopPlayback();
                SetFrame(_frame + 1);
                return true;
            case Keys.Shift | Keys.Oemcomma:
                StopPlayback();
                SetFrame(GetActivePlaybackRange().Start);
                return true;
            case Keys.Shift | Keys.OemPeriod:
                StopPlayback();
                SetFrame(GetActivePlaybackRange().End);
                return true;
            case Keys.F5:
                if (!AllowsActiveTimelineTrackInCurrentWorkspace()) return false;
                return ExecuteTimelineEdit(
                    TimelineEditKind.InsertFrame,
                    keepPlayheadForInsertFrame: true);
            case Keys.Shift | Keys.F5:
                if (!AllowsActiveTimelineTrackInCurrentWorkspace()) return false;
                return ExecuteTimelineEdit(TimelineEditKind.RemoveFrame);
            case Keys.F6:
                if (!AllowsActiveTimelineTrackInCurrentWorkspace()) return false;
                return ExecuteTimelineEdit(TimelineEditKind.InsertKeyframe);
            case Keys.Shift | Keys.F6:
                if (!AllowsActiveTimelineTrackInCurrentWorkspace()) return false;
                return ExecuteTimelineEdit(TimelineEditKind.ClearKeyframe);
            case Keys.F7:
                if (!AllowsActiveTimelineTrackInCurrentWorkspace()) return false;
                return ExecuteTimelineEdit(TimelineEditKind.InsertBlankKeyframe);
            default:
                return false;
        }
    }

    private bool ExecuteTimelineEdit(
        TimelineEditKind edit,
        IReadOnlyList<TimelineFrameCell>? selectedCells = null,
        bool keepPlayheadForInsertFrame = false)
    {
        if (!CommitTextEdit()) return false;
        // A new shortcut evaluation ends any held-key gesture that already lapsed, so its deferred
        // refresh is applied before this press opens a fresh undo unit.
        SettleTimelineRepeatGestureIfStale();
        var context = _timeline.Context;
        context.SynchronizeTimelineTracks();
        var previousLastFrame = Math.Max(0, context.FrameCount - 1);
        var previousPlayheadFrame = _frame;
        var previousTimelineSelection = edit is TimelineEditKind.InsertKeyframe or TimelineEditKind.InsertBlankKeyframe
            ? _timeline.CaptureSelectionSnapshot()
            : null;
        var timeline = context.Timeline;
        var cells = (selectedCells ?? _timeline.SelectedFrameCells)
            .Where(cell => timeline.FindTrack(cell.TrackId) is not null)
            .Distinct()
            .ToArray();
        if (selectedCells is null
            && edit is TimelineEditKind.InsertKeyframe or TimelineEditKind.InsertBlankKeyframe
            && cells.Length <= 1
            && !string.IsNullOrWhiteSpace(_timeline.ActiveTrackId))
        {
            cells = [ResolveTimelineKeyframeInsertionCell(
                timeline,
                _timeline.ActiveTrackId,
                _frame,
                cells.FirstOrDefault())];
        }
        if (cells.Length == 0 && !string.IsNullOrWhiteSpace(_timeline.ActiveTrackId))
        {
            cells = [new TimelineFrameCell(_timeline.ActiveTrackId, _frame)];
        }
        if (context is SceneDefinition editScene)
            cells = cells.Where(cell => editScene.FindShot(timeline.FindTrack(cell.TrackId)?.TargetId)?.Locked != true).ToArray();
        if (cells.Length == 0) return false;
        if (!AllowsTimelineCellsInCurrentWorkspace(cells)) return false;
        if (edit == TimelineEditKind.ClearFrames && !CanClearTimelineFrames(context, timeline, cells)) return false;

        var preservedInstanceSelectionIds = edit == TimelineEditKind.InsertKeyframe
            ? _selectedSceneInstanceIds.ToArray()
            : [];
        var preservedPrimaryInstanceId = edit == TimelineEditKind.InsertKeyframe
            ? _selectedSceneInstanceId
            : "";
        var singleKeyframeInsertion = cells.Length == 1
            && edit is TimelineEditKind.InsertKeyframe or TimelineEditKind.InsertBlankKeyframe;
        var singleKeyframeInsertionBeyondTrackEnd = singleKeyframeInsertion
            && TimelineCellIsBeyondTrackEnd(timeline, cells[0]);
        var singleKeyframeInsertionAtTrackEnd = singleKeyframeInsertion
            && TimelineCellIsAtTrackEnd(timeline, cells[0]);
        var advanceSingleKeyframeInsertion = singleKeyframeInsertion
            && TimelineKeyframeInsertionShouldAdvance(timeline, cells[0])
            && !IsEditableTweenInterior(context, timeline, cells[0], edit);
        int? singleKeyframeDestinationFrame = null;
        if (advanceSingleKeyframeInsertion)
        {
            var advancedCell = AdvanceTimelineKeyframeShortcutCell(cells[0]);
            if (advancedCell == cells[0]) return false;
            cells = [advancedCell];
        }

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        // A held F5/Shift+F5 arrives as a stream of separate shortcut presses. Only the first press
        // opens the undo unit; later repeats of the same track selection reuse the gesture anchor and
        // skip the deep snapshot clones that dominated each repeat.
        var continuingGesture = IsRepeatableTimelineEdit(edit)
            && _timelineRepeatGesture is { } activeGesture
            && activeGesture.Edit == edit
            && TimelineRepeatGestureContinues(activeGesture.TrackIds, cells);
        var drawingObjectDefinition = context as DrawingObjectDefinition;
        var sceneDefinition = context as SceneDefinition;
        var vectorSnapshot = continuingGesture
            ? null
            : drawingScene?.CreateSnapshot();
        var drawingObjectInstanceSnapshot = continuingGesture
            ? null
            : drawingObjectDefinition?.CreateInstanceSnapshot();
        var hasSceneMaskCells = sceneDefinition is not null
            && cells.Any(cell => IsSceneMaskTrack(sceneDefinition, timeline.FindTrack(cell.TrackId)));
        var hasSceneShotCells = sceneDefinition is not null
            && cells.Any(cell => sceneDefinition.FindShot(timeline.FindTrack(cell.TrackId)?.TargetId) is not null);
        var sceneSnapshot = continuingGesture || sceneDefinition is null ? null : timeline.CreateSnapshot();
        var sceneInstanceSnapshot = continuingGesture ? null : sceneDefinition?.CreateInstanceSnapshot();
        var sceneLightSnapshot = continuingGesture ? null : sceneDefinition?.Lights.Select(light => light.Clone()).ToArray();
        var sceneLayerSnapshot = !continuingGesture && sceneDefinition is not null ? sceneDefinition.CreateLayerSnapshot() : null;
        var sceneShotSnapshot = !continuingGesture && hasSceneShotCells ? sceneDefinition!.CreateShotSnapshot() : null;
        var changed = false;
        var refreshCurrentComposition = edit != TimelineEditKind.InsertFrame;

        if (singleKeyframeInsertion)
        {
            changed |= EnsureTimelineCellFramesExistForContext(context, timeline, cells);
            ApplyBoundTimelineDuration(previousLastFrame, refreshClampedFrame: false);
            var wasSyncingFrame = _syncingFrame;
            _syncingFrame = true;
            try
            {
                _timeline.SelectSingleFrame(cells[0].TrackId, cells[0].Frame);
                singleKeyframeDestinationFrame = _timeline.CurrentFrame;
            }
            finally
            {
                _syncingFrame = wasSyncingFrame;
            }
        }

        using (timeline.BeginBatchUpdate())
        {
            foreach (var group in cells.GroupBy(cell => cell.TrackId, StringComparer.Ordinal))
            {
                var track = timeline.FindTrack(group.Key);
                if (track is null) continue;
                var layer = drawingScene is null ? -1 : Array.IndexOf(drawingScene.LayerIds, track.TargetId);
                var ranges = TimelineFrameRanges(group.Select(cell => cell.Frame));
                if (edit is TimelineEditKind.InsertFrame or TimelineEditKind.RemoveFrame)
                {
                    foreach (var range in ranges.Reverse())
                    {
                        var rangeChanged = ApplyTimelineRangeEdit(
                            edit,
                            context,
                            timeline,
                            track,
                            drawingScene,
                            layer,
                            range.Frame,
                            range.Count);
                        changed |= rangeChanged;
                        if (rangeChanged
                            && edit == TimelineEditKind.InsertFrame
                            && TimelineInsertRequiresCompositionRefresh(_frame, range.Frame))
                        {
                            refreshCurrentComposition = true;
                        }
                    }
                    continue;
                }

                if (edit == TimelineEditKind.ClearFrames)
                {
                    foreach (var range in ranges.Reverse())
                    {
                        changed |= ClearTimelineFrameRange(context, timeline, track, drawingScene, layer, range.Frame, range.Count);
                    }
                    continue;
                }

                if (edit == TimelineEditKind.InsertBlankKeyframe)
                {
                    foreach (var plan in ResolveTimelineBlankKeyframeRangePlans(group.Select(cell => cell.Frame)))
                    {
                        foreach (var frame in plan.ExtensionFrames)
                        {
                            changed |= ApplyTimelineCellEdit(
                                TimelineEditKind.ClearKeyframe,
                                context,
                                timeline,
                                track,
                                drawingScene,
                                layer,
                                frame);
                        }

                        changed |= ApplyTimelineCellEdit(
                            TimelineEditKind.InsertBlankKeyframe,
                            context,
                            timeline,
                            track,
                            drawingScene,
                            layer,
                            plan.BlankFrame);
                    }
                    continue;
                }

                foreach (var frame in group.Select(cell => cell.Frame).OrderBy(frame => frame))
                {
                    var exposure = track.EvaluateExposure(frame);
                    var cellEdit = edit;
                    switch (edit)
                    {
                        case TimelineEditKind.ConvertToKeyframe:
                            if (frame < 0 || frame >= track.Duration
                                || (exposure.IsKeyframe && !IsTimelineTweenInterior(track, frame))) continue;
                            cellEdit = exposure.HasContent || IsTimelineTweenInterior(track, frame)
                                ? TimelineEditKind.InsertKeyframe
                                : TimelineEditKind.InsertBlankKeyframe;
                            break;
                        case TimelineEditKind.ConvertToBlankKeyframe:
                            if (exposure is { IsKeyframe: true, HasContent: false } || frame < 0 || frame >= track.Duration) continue;
                            cellEdit = TimelineEditKind.InsertBlankKeyframe;
                            break;
                        case TimelineEditKind.ClearKeyframe:
                            if (!exposure.IsKeyframe || IsTimelineTweenInterior(track, frame)) continue;
                            break;
                    }
                    changed |= edit == TimelineEditKind.ClearKeyframe
                        ? ClearTimelineKeyframeWithTween(context, timeline, track, drawingScene, layer, frame)
                        : ApplyTimelineCellEdit(cellEdit, context, timeline, track, drawingScene, layer, frame);
                }
            }
        }

        if (!changed)
        {
            if (singleKeyframeDestinationFrame is { } destinationFrame && destinationFrame != _frame)
            {
                SetFrame(destinationFrame);
            }
            if (preservedInstanceSelectionIds.Length > 0)
            {
                RestoreTimelineInstanceSelection(preservedInstanceSelectionIds, preservedPrimaryInstanceId);
                UpdateInspector();
            }
            if (advanceSingleKeyframeInsertion) PlayTimelineEditFeedback(edit, cells);
            return advanceSingleKeyframeInsertion;
        }
        var undoPlayheadFrame = edit is TimelineEditKind.InsertKeyframe or TimelineEditKind.InsertBlankKeyframe
            ? previousPlayheadFrame
            : (int?)null;
        if (continuingGesture)
        {
            // The open gesture already owns this edit's undo unit; nothing new is recorded.
        }
        else
        {
            if (vectorSnapshot is not null && sceneDefinition is null)
            {
                PushUndoSnapshot(
                    vectorSnapshot,
                    drawingObjectDefinition,
                    drawingObjectInstanceSnapshot,
                    playheadFrame: undoPlayheadFrame,
                    timelineSelection: previousTimelineSelection);
            }
            if (sceneDefinition is not null && sceneSnapshot is not null)
            {
                PushSceneTimelineUndo(
                    sceneDefinition,
                    sceneSnapshot,
                    layerSnapshot: sceneLayerSnapshot,
                    instanceSnapshot: sceneInstanceSnapshot,
                    playheadFrame: undoPlayheadFrame,
                    timelineSelection: previousTimelineSelection,
                    lightSnapshot: sceneLightSnapshot,
                    shotSnapshot: sceneShotSnapshot);
            }
        }

        if (!advanceSingleKeyframeInsertion
            && edit is TimelineEditKind.InsertKeyframe or TimelineEditKind.InsertBlankKeyframe)
        {
            EnsureTimelineCellFramesExistForContext(
                context,
                timeline,
                cells,
                trailingFrames: singleKeyframeInsertionBeyondTrackEnd || singleKeyframeInsertionAtTrackEnd
                    ? 0
                    : 1);
        }

        CompleteTimelineMutation(
            context,
            drawingScene,
            previousLastFrame,
            refreshCurrentComposition,
            preservedInstanceSelectionIds,
            preservedPrimaryInstanceId,
            singleKeyframeDestinationFrame,
            // Only an extending repeat defers; the first press of a gesture refreshes normally so a
            // single tap, a context-menu insert, or a scripted call keeps its established behavior.
            deferPresentationRefresh: continuingGesture);
        if (keepPlayheadForInsertFrame && edit == TimelineEditKind.InsertFrame)
        {
            // Adobe Animate parity: F5 inserts a frame without moving the playhead. Frames before the
            // insertion point are unchanged, so the content under the cursor is unchanged too, and an
            // insert at or after the cursor leaves the cursor on the same frame number as before.
            SetFrame(ResolveTimelinePlayheadAfterInsert(previousPlayheadFrame, _frame));
        }
        if (IsRepeatableTimelineEdit(edit))
        {
            // Keep the gesture open across key auto-repeat so the next repeat can extend this undo unit.
            if (continuingGesture && _timelineRepeatGesture is { } open)
            {
                open.DeferredRefresh = true;
                _timelineRepeatGestureLastRepeatAt = Stopwatch.GetTimestamp();
            }
            else
            {
                // A different edit replaces the gesture; replay whatever the previous one deferred.
                FinishTimelineRepeatGesture();
                _timelineRepeatGesture = new TimelineRepeatGesture(
                    edit,
                    cells.Select(cell => cell.TrackId).Distinct(StringComparer.Ordinal).ToArray());
                _timelineRepeatGestureLastRepeatAt = Stopwatch.GetTimestamp();
            }
        }
        else
        {
            // Any other timeline command ends an open held-key gesture.
            FinishTimelineRepeatGesture();
        }
        PlayTimelineEditFeedback(edit, cells);
        return true;
    }

    private void PlayTimelineEditFeedback(TimelineEditKind edit, IReadOnlyList<TimelineFrameCell> cells)
    {
        var command = edit switch
        {
            TimelineEditKind.InsertFrame => TimelineCommand.InsertFrames,
            TimelineEditKind.RemoveFrame => TimelineCommand.DeleteFrames,
            TimelineEditKind.InsertKeyframe => TimelineCommand.InsertKeyframes,
            TimelineEditKind.InsertBlankKeyframe => TimelineCommand.InsertBlankKeyframes,
            TimelineEditKind.ConvertToKeyframe => TimelineCommand.ConvertToKeyframes,
            TimelineEditKind.ConvertToBlankKeyframe => TimelineCommand.ConvertToBlankKeyframes,
            TimelineEditKind.ClearFrames => TimelineCommand.ClearFrames,
            TimelineEditKind.ClearKeyframe => TimelineCommand.ClearKeyframes,
            _ => (TimelineCommand?)null
        };
        if (command is { } value) _timeline.PlayCommandFeedback(value, cells);
    }

    internal static TimelineFrameCell AdvanceTimelineKeyframeShortcutCell(TimelineFrameCell cell)
    {
        return cell.Frame >= int.MaxValue - 1
            ? cell
            : cell with { Frame = cell.Frame + 1 };
    }

    internal static bool TimelineKeyframeInsertionShouldAdvance(
        AnimationTimeline timeline,
        TimelineFrameCell cell)
    {
        var track = timeline.FindTrack(cell.TrackId);
        return track is not null
            && cell.Frame >= 0
            && cell.Frame < track.Duration
            && track.EvaluateExposure(cell.Frame).IsKeyframe;
    }

    private static bool IsEditableTweenInterior(
        ITimelineContext context,
        AnimationTimeline timeline,
        TimelineFrameCell cell,
        TimelineEditKind edit)
    {
        if (timeline.FindTrack(cell.TrackId) is not { } track
            || (edit != TimelineEditKind.InsertBlankKeyframe
                && context is SceneDefinition sceneDefinition && sceneDefinition.FindShot(track.TargetId) is not null)
            || track.EvaluateTween(cell.Frame) is not { } tween)
        {
            return false;
        }

        return cell.Frame > tween.StartFrame && cell.Frame < tween.EndFrame;
    }

    internal static bool TimelineCellIsBeyondTrackEnd(AnimationTimeline timeline, TimelineFrameCell cell)
    {
        var track = timeline.FindTrack(cell.TrackId);
        return track is not null && cell.Frame >= track.Duration;
    }

    internal static bool TimelineCellIsAtTrackEnd(AnimationTimeline timeline, TimelineFrameCell cell)
    {
        var track = timeline.FindTrack(cell.TrackId);
        return track is not null
            && track.Duration > 0
            && cell.Frame == track.Duration - 1;
    }

    internal static TimelineFrameCell ResolveTimelineKeyframeInsertionCell(
        AnimationTimeline timeline,
        string activeTrackId,
        int playheadFrame,
        TimelineFrameCell selectedCell = default)
    {
        var playheadCell = new TimelineFrameCell(activeTrackId, Math.Max(0, playheadFrame));
        return string.Equals(selectedCell.TrackId, activeTrackId, StringComparison.Ordinal)
            && TimelineCellIsBeyondTrackEnd(timeline, selectedCell)
                ? selectedCell
                : playheadCell;
    }

    internal static bool TimelineInsertRequiresCompositionRefresh(int currentFrame, int insertionFrame)
    {
        return Math.Max(0, insertionFrame) < Math.Max(0, currentFrame);
    }

    // Adobe Animate parity for Insert Frame (F5): the command changes the exposure under the
    // playhead but leaves the playhead itself alone. The cursor therefore keeps its frame number
    // regardless of how far the insertion extended the exposure, or whether the insertion point sat
    // before, at, or after the cursor. This replaces the earlier behavior that moved the playhead to
    // the newly extended exposure end.
    internal static int ResolveTimelinePlayheadAfterInsert(int currentFrame, int exposureEndFrame)
    {
        _ = exposureEndFrame;
        return Math.Max(0, currentFrame);
    }

    internal static IReadOnlyList<TimelineBlankKeyframeRangePlan> ResolveTimelineBlankKeyframeRangePlans(
        IEnumerable<int> frames)
    {
        return TimelineFrameRanges(frames)
            .Select(range => new TimelineBlankKeyframeRangePlan(
                Enumerable.Range(range.Frame, Math.Max(0, range.Count - 1))
                    .Where(frame => frame > 0)
                    .ToArray(),
                range.Frame + range.Count - 1))
            .ToArray();
    }

    private bool ApplyTimelineRangeEdit(
        TimelineEditKind edit,
        ITimelineContext context,
        AnimationTimeline timeline,
        AnimationTimelineTrack track,
        VectorScene? drawingScene,
        int layer,
        int frame,
        int count)
    {
        bool changed;
        if (context is SceneDefinition lightSceneDefinition
            && lightSceneDefinition.FindLight(track.TargetId) is not null)
        {
            return edit == TimelineEditKind.InsertFrame
                ? lightSceneDefinition.InsertLightTimelineFrame(track.TargetId, frame, count)
                : lightSceneDefinition.RemoveLightTimelineFrame(track.TargetId, frame, count);
        }

        if (context is SceneDefinition shotSceneDefinition
            && shotSceneDefinition.FindShot(track.TargetId) is not null)
        {
            return edit == TimelineEditKind.InsertFrame
                ? shotSceneDefinition.InsertShotTimelineFrame(track.TargetId, frame, count)
                : shotSceneDefinition.RemoveShotTimelineFrame(track.TargetId, frame, count);
        }

        if (context is SceneDefinition sceneDefinition
            && IsSceneMaskTrack(sceneDefinition, track))
        {
            changed = edit == TimelineEditKind.InsertFrame
                ? _project.TryInsertSceneMaskTimelineFrame(
                    sceneDefinition.Id,
                    track.TargetId,
                    frame,
                    count)
                : _project.TryRemoveSceneMaskTimelineFrame(
                    sceneDefinition.Id,
                    track.TargetId,
                    frame,
                    count);
            return changed;
        }

        if (drawingScene is not null && layer >= 0)
        {
            changed = edit == TimelineEditKind.InsertFrame
                ? drawingScene.InsertTimelineFrame(layer, frame, count)
                : drawingScene.RemoveTimelineFrame(layer, frame, count);
        }
        else
        {
            changed = edit == TimelineEditKind.InsertFrame
                ? timeline.InsertFrame(track.Id, frame, count)
                : timeline.RemoveFrame(track.Id, frame, count);
        }

        if (!changed) return false;
        UpdateInstanceStateFrames(context, track.TargetId, edit, frame, count);
        if (context is DrawingObjectDefinition drawingObject)
        {
            drawingObject.RefreshInstanceTimelineTweenMaterializationsInLayer(track.TargetId);
        }
        else if (context is SceneDefinition tweenSceneDefinition)
        {
            tweenSceneDefinition.RefreshInstanceTimelineTweenMaterializationsInLayer(track.TargetId);
        }
        return true;
    }

    private bool ApplyTimelineCellEdit(
        TimelineEditKind edit,
        ITimelineContext context,
        AnimationTimeline timeline,
        AnimationTimelineTrack track,
        VectorScene? drawingScene,
        int layer,
        int frame)
    {
        if (edit != TimelineEditKind.InsertBlankKeyframe
            || track.EvaluateTween(frame) is not { Kind: TimelineTweenKind.Classic } tween
            || frame <= tween.StartFrame || frame >= tween.EndFrame
            || !RemoveMaterializedTimelineTween(context, track, tween))
        {
            return ApplyTimelineCellEditCore(edit, context, timeline, track, drawingScene, layer, frame);
        }

        ApplyTimelineCellEditCore(edit, context, timeline, track, drawingScene, layer, frame);
        timeline.TryAddDisplayTween(track.Id, tween);
        return true;
    }

    private bool ApplyTimelineCellEditCore(
        TimelineEditKind edit,
        ITimelineContext context,
        AnimationTimeline timeline,
        AnimationTimelineTrack track,
        VectorScene? drawingScene,
        int layer,
        int frame)
    {
        bool changed;
        TimelineKeyframeKind? insertedSceneKeyframeKind = null;
        if (context is SceneDefinition shotSceneDefinition
            && shotSceneDefinition.FindShot(track.TargetId) is not null)
        {
            return edit switch
            {
                TimelineEditKind.InsertKeyframe =>
                    shotSceneDefinition.InsertShotTimelineKeyframe(track.TargetId, frame),
                TimelineEditKind.InsertBlankKeyframe =>
                    shotSceneDefinition.InsertShotTimelineBlankKeyframe(track.TargetId, frame),
                TimelineEditKind.ClearKeyframe =>
                    shotSceneDefinition.ClearShotTimelineKeyframe(track.TargetId, frame),
                _ => false
            };
        }

        if (context is SceneDefinition lightSceneDefinition
            && lightSceneDefinition.FindLight(track.TargetId) is not null)
        {
            return edit switch
            {
                TimelineEditKind.InsertKeyframe =>
                    lightSceneDefinition.InsertLightTimelineKeyframe(track.TargetId, frame),
                TimelineEditKind.InsertBlankKeyframe =>
                    lightSceneDefinition.InsertLightTimelineBlankKeyframe(track.TargetId, frame),
                TimelineEditKind.ClearKeyframe =>
                    lightSceneDefinition.ClearLightTimelineKeyframe(track.TargetId, frame),
                _ => false
            };
        }

        if (context is SceneDefinition maskSceneDefinition
            && IsSceneMaskTrack(maskSceneDefinition, track))
        {
            changed = edit switch
            {
                TimelineEditKind.InsertKeyframe => _project.TryInsertSceneMaskTimelineKeyframe(
                    maskSceneDefinition.Id,
                    track.TargetId,
                    frame),
                TimelineEditKind.InsertBlankKeyframe => _project.TryInsertSceneMaskTimelineBlankKeyframe(
                    maskSceneDefinition.Id,
                    track.TargetId,
                    frame),
                TimelineEditKind.ClearKeyframe => _project.TryClearSceneMaskTimelineKeyframe(
                    maskSceneDefinition.Id,
                    track.TargetId,
                    frame),
                _ => false
            };
            return changed;
        }

        if (edit == TimelineEditKind.InsertKeyframe && timeline.TrySplitTweenAtKeyframe(track.Id, frame))
        {
            return true;
        }

        if (drawingScene is not null && layer >= 0)
        {
            changed = edit switch
            {
                TimelineEditKind.InsertKeyframe => drawingScene.InsertTimelineKeyframe(layer, frame),
                TimelineEditKind.InsertBlankKeyframe => drawingScene.InsertTimelineBlankKeyframe(layer, frame),
                TimelineEditKind.ClearKeyframe => drawingScene.ClearTimelineKeyframe(layer, frame),
                _ => false
            };
        }

        else if (context is SceneDefinition sceneDefinition
                 && edit == TimelineEditKind.InsertKeyframe)
        {
            var requestedKind = track.EvaluateExposure(frame).SourceKind
                ?? TimelineKeyframeKind.Blank;
            insertedSceneKeyframeKind = sceneDefinition.ResolveKeyframeKindForLayerContent(
                track.TargetId,
                requestedKind,
                frame);
            changed = insertedSceneKeyframeKind == TimelineKeyframeKind.Populated
                ? timeline.InsertKeyframe(track.Id, frame)
                : timeline.InsertBlankKeyframe(track.Id, frame);
        }

        else
        {
            changed = edit switch
            {
                TimelineEditKind.InsertKeyframe => timeline.InsertKeyframe(track.Id, frame),
                TimelineEditKind.InsertBlankKeyframe => timeline.InsertBlankKeyframe(track.Id, frame),
                TimelineEditKind.ClearKeyframe => timeline.ClearKeyframe(track.Id, frame),
                _ => false
            };
        }

        if (changed
            && (edit is (TimelineEditKind.InsertBlankKeyframe or TimelineEditKind.ClearKeyframe)
                || insertedSceneKeyframeKind == TimelineKeyframeKind.Blank))
        {
            RemoveInstanceStateKeyframes(context, track.TargetId, frame);
        }
        else if (changed && edit == TimelineEditKind.InsertKeyframe)
        {
            CaptureInstanceStateKeyframes(context, track.TargetId, frame);
        }

        return changed;
    }

    private static bool IsSceneMaskTrack(
        SceneDefinition sceneDefinition,
        AnimationTimelineTrack? track)
    {
        return track is not null
            && sceneDefinition.FindLayer(track.TargetId)?.Kind == SceneLayerKind.Mask;
    }

    private static void UpdateInstanceStateFrames(
        ITimelineContext context,
        string layerId,
        TimelineEditKind edit,
        int frame,
        int count)
    {
        if (context is DrawingObjectDefinition drawingObject)
        {
            if (edit == TimelineEditKind.InsertFrame) drawingObject.InsertInstanceStateFrames(layerId, frame, count);
            else drawingObject.RemoveInstanceStateFrames(layerId, frame, count);
        }
        else if (context is SceneDefinition scene)
        {
            if (edit == TimelineEditKind.InsertFrame) scene.InsertInstanceStateFrames(layerId, frame, count);
            else scene.RemoveInstanceStateFrames(layerId, frame, count);
        }
    }

    private static void RemoveInstanceStateKeyframes(ITimelineContext context, string layerId, int frame)
    {
        if (context is DrawingObjectDefinition drawingObject)
        {
            drawingObject.RemoveInstanceStateKeyframes(layerId, frame);
        }
        else if (context is SceneDefinition scene)
        {
            scene.RemoveInstanceStateKeyframes(layerId, frame);
        }
    }

    private static bool CaptureInstanceStateKeyframes(ITimelineContext context, string layerId, int frame)
    {
        if (frame <= 0) return false;
        var changed = false;
        foreach (var instance in TimelineInstancesInLayer(context, layerId))
        {
            changed |= instance.SetStateAtFrame(frame, instance.EvaluateState(frame));
        }

        return changed;
    }

    internal static bool CanClearTimelineFrames(
        ITimelineContext context,
        AnimationTimeline timeline,
        IReadOnlyList<TimelineFrameCell> cells)
    {
        var hasContent = false;
        foreach (var group in cells.GroupBy(cell => cell.TrackId, StringComparer.Ordinal))
        {
            if (timeline.FindTrack(group.Key) is not { } track) return false;
            var ranges = TimelineFrameRanges(group.Where(cell => cell.Frame < track.Duration).Select(cell => cell.Frame));
            if (ranges.Count == 0) continue;
            var mask = context is SceneDefinition scene && IsSceneMaskTrack(scene, track)
                ? scene.FindMaskScene(track.TargetId)
                : null;
            if (context is SceneDefinition maskOwner && IsSceneMaskTrack(maskOwner, track)
                && (mask is null || mask.LayerCount == 0)) return false;

            foreach (var (start, count) in ranges)
            {
                var end = start + count;
                if (HasTweenCrossingClearBoundary(track, start, end)) return false;
                if (mask is not null && mask.Timeline.Tracks.Any(inner =>
                    inner.Duration < end || HasTweenCrossingClearBoundary(inner, start, end))) return false;
                hasContent |= TrackHasContentInRange(track, start, end)
                    || mask is not null && mask.Timeline.Tracks.Any(inner => TrackHasContentInRange(inner, start, end));
            }
        }
        return hasContent;
    }

    internal static bool IsTimelineTweenInterior(AnimationTimelineTrack track, int frame)
    {
        return IsMaterializedTimelineTweenFrame(track, frame)
            || (track.EvaluateExposure(frame) is not { IsKeyframe: true, HasContent: false }
                && track.EvaluateInterruptedTween(frame) is { } span
                && span.StartFrame < frame && frame < span.EndFrame);
    }

    private static bool IsMaterializedTimelineTweenFrame(AnimationTimelineTrack track, int frame) =>
        track.EvaluateTween(frame) is { } tween && tween.StartFrame < frame && frame < tween.EndFrame;

    private bool ClearTimelineKeyframeWithTween(
        ITimelineContext context, AnimationTimeline timeline, AnimationTimelineTrack track,
        VectorScene? drawingScene, int layer, int frame)
    {
        if (frame == 0 && !track.EvaluateExposure(frame).HasContent) return false;
        var endpointTweens = track.Tweens.Concat(track.InterruptedTweens.Where(tween => tween.IsEmptyPlaceholder))
            .Where(tween => tween.StartFrame == frame || tween.EndFrame == frame)
            .OrderBy(tween => tween.StartFrame)
            .ToArray();
        var cleared = new List<TimelineTween>(endpointTweens.Length);
        foreach (var tween in endpointTweens)
        {
            var removed = tween.IsEmptyPlaceholder
                ? timeline.RemoveDisplayTween(track.Id, tween.StartFrame, tween.EndFrame)
                : RemoveMaterializedTimelineTween(context, track, tween);
            if (removed) cleared.Add(tween);
        }

        var changed = ApplyTimelineCellEditCore(TimelineEditKind.ClearKeyframe, context, timeline, track, drawingScene, layer, frame);
        foreach (var tween in cleared)
        {
            timeline.TryAddDisplayTween(track.Id, tween with
            {
                IsEmptyPlaceholder = false,
                ClearedEndpoint = tween.StartFrame == frame ? ClearedTweenEndpoint.Start : ClearedTweenEndpoint.End
            });
        }
        return changed || cleared.Count > 0;
    }

    private static bool RemoveMaterializedTimelineTween(
        ITimelineContext context, AnimationTimelineTrack track, TimelineTween tween) => context switch
    {
        SceneDefinition scene => scene.RemoveTimelineTween(track.TargetId, tween.StartFrame, tween.EndFrame),
        DrawingObjectDefinition drawing => drawing.RemoveTimelineTween(
            Array.IndexOf(drawing.Scene.LayerIds, track.TargetId), tween.StartFrame, tween.EndFrame),
        VectorScene drawing => drawing.RemoveTimelineTween(
            Array.IndexOf(drawing.LayerIds, track.TargetId), tween.StartFrame, tween.EndFrame),
        _ => false
    };

    private static bool HasTweenCrossingClearBoundary(AnimationTimelineTrack track, int start, int end)
    {
        return track.Tweens.Concat(track.InterruptedTweens).Any(tween =>
            tween.StartFrame < end && tween.EndFrame >= start
            && (tween.StartFrame < start || tween.EndFrame >= end));
    }

    private static bool TrackHasContentInRange(AnimationTimelineTrack track, int start, int end)
    {
        return track.EvaluateExposure(start).HasContent || track.Keyframes.Any(key =>
            key.Frame > start && key.Frame < end && key.Kind == TimelineKeyframeKind.Populated);
    }

    private bool ClearTimelineFrameRange(
        ITimelineContext context,
        AnimationTimeline timeline,
        AnimationTimelineTrack track,
        VectorScene? drawingScene,
        int layer,
        int start,
        int count)
    {
        if (start >= track.Duration) return false;
        var end = start + Math.Min(count, track.Duration - start);
        var maskTracks = context is SceneDefinition scene && IsSceneMaskTrack(scene, track)
            ? scene.FindMaskScene(track.TargetId)?.Timeline.Tracks
            : null;
        if (!TrackHasContentInRange(track, start, end)
            && !(maskTracks?.Any(inner => TrackHasContentInRange(inner, start, end)) ?? false)) return false;

        var innerKeys = track.Keyframes.Concat(maskTracks?.SelectMany(inner => inner.Keyframes) ?? [])
            .Where(key => key.Frame > start && key.Frame < end)
            .Select(key => key.Frame).Distinct().ToArray();
        // 先固化右边界的原曝光，再移除选区内可能被右边界继承的关键帧。
        var changed = false;
        if (end < track.Duration)
        {
            var exposure = track.EvaluateExposure(end);
            var restoreMask = maskTracks?.Any(inner => end < inner.Duration && !inner.EvaluateExposure(end).IsKeyframe) == true;
            if (!exposure.IsKeyframe || restoreMask)
            {
                var restoreEdit = maskTracks is not null || exposure.HasContent
                    ? TimelineEditKind.InsertKeyframe
                    : TimelineEditKind.InsertBlankKeyframe;
                changed |= ApplyTimelineCellEdit(restoreEdit, context, timeline, track, drawingScene, layer, end);
            }
        }

        foreach (var frame in innerKeys)
        {
            changed |= ApplyTimelineCellEdit(TimelineEditKind.ClearKeyframe, context, timeline, track, drawingScene, layer, frame);
        }

        changed |= ApplyTimelineCellEdit(TimelineEditKind.InsertBlankKeyframe, context, timeline, track, drawingScene, layer, start);
        return changed;
    }

    private static IReadOnlyList<(int Frame, int Count)> TimelineFrameRanges(IEnumerable<int> frames)
    {
        var ordered = frames.Where(frame => frame >= 0).Distinct().OrderBy(frame => frame).ToArray();
        if (ordered.Length == 0) return [];

        var ranges = new List<(int Frame, int Count)>();
        var start = ordered[0];
        var previous = start;
        for (var index = 1; index < ordered.Length; index++)
        {
            if (ordered[index] == previous + 1)
            {
                previous = ordered[index];
                continue;
            }

            ranges.Add((start, previous - start + 1));
            start = previous = ordered[index];
        }

        ranges.Add((start, previous - start + 1));
        return ranges;
    }

    private void CompleteTimelineMutation(
        ITimelineContext context,
        VectorScene? drawingScene,
        int previousLastFrame,
        bool refreshCurrentComposition = true,
        IReadOnlyCollection<string>? preservedInstanceSelectionIds = null,
        string? preservedPrimaryInstanceId = null,
        int? finalPlayheadFrame = null,
        bool deferPresentationRefresh = false)
    {
        StopPlayback();
        ClearSelection();
        // Held-key repeats keep the gesture open: the model and playhead still update every repeat,
        // but the structural timeline/shot/inspector rebuild waits until the gesture settles.
        if (!deferPresentationRefresh)
        {
            _timeline.RefreshTimeline();
            RefreshShotDirector(force: true);
        }
        var frameRefreshed = ApplyBoundTimelineDuration(
            previousLastFrame,
            refreshClampedFrame: finalPlayheadFrame is null);
        if (finalPlayheadFrame is { } destinationFrame)
        {
            frameRefreshed = SetFrame(destinationFrame);
        }
        if (drawingScene is not null)
        {
            if (refreshCurrentComposition)
            {
                _hierarchyPanel.RefreshScene();
                if (!frameRefreshed) RebuildDrawingObjectUnderlay();
            }
            else if (drawingScene.OnionSkinEnabled)
            {
                RebuildOnionSkinPreview();
            }
            _stage.Invalidate();
        }
        else if (refreshCurrentComposition && !frameRefreshed)
        {
            RebuildSceneComposition();
        }
        else
        {
            _stage.Invalidate();
        }

        if (preservedInstanceSelectionIds is { Count: > 0 })
        {
            RestoreTimelineInstanceSelection(preservedInstanceSelectionIds, preservedPrimaryInstanceId);
        }
        if (deferPresentationRefresh) return;
        UpdateInspector();
        RefreshTweenCurveInspector();
    }

    private void HandleTimelineCommand(TimelineCommand command, IReadOnlyList<TimelineFrameCell> cells)
    {
        if (_timeline.Context is SceneBlockChunkTimeline) return;
        // Frame edits filter locked rows as a batch in ExecuteTimelineEdit.
        if (command is not (TimelineCommand.InsertFrames or TimelineCommand.DeleteFrames
            or TimelineCommand.InsertKeyframes or TimelineCommand.InsertBlankKeyframes
            or TimelineCommand.ConvertToKeyframes or TimelineCommand.ConvertToBlankKeyframes
            or TimelineCommand.ClearFrames or TimelineCommand.ClearKeyframes)
            && !AllowsTimelineCellsInCurrentWorkspace(cells)) return;

        switch (command)
        {
            case TimelineCommand.CopyFrames:
                CopyTimelineFrames(cells);
                break;
            case TimelineCommand.PasteFrames:
                if (!TryPasteClipboardResource(animateOnly: true)) PasteTimelineFrames(cells);
                break;
            case TimelineCommand.ReverseFrames:
                ReverseTimelineFrames(cells);
                break;
            case TimelineCommand.InsertFrames:
                ExecuteTimelineEdit(TimelineEditKind.InsertFrame, cells);
                break;
            case TimelineCommand.DeleteFrames:
                ExecuteTimelineEdit(TimelineEditKind.RemoveFrame, cells);
                break;
            case TimelineCommand.InsertKeyframes:
                ExecuteTimelineEdit(TimelineEditKind.InsertKeyframe, cells);
                break;
            case TimelineCommand.InsertBlankKeyframes:
                ExecuteTimelineEdit(TimelineEditKind.InsertBlankKeyframe, cells);
                break;
            case TimelineCommand.ConvertToKeyframes:
                ExecuteTimelineEdit(TimelineEditKind.ConvertToKeyframe, cells);
                break;
            case TimelineCommand.ConvertToBlankKeyframes:
                ExecuteTimelineEdit(TimelineEditKind.ConvertToBlankKeyframe, cells);
                break;
            case TimelineCommand.ClearFrames:
                ExecuteTimelineEdit(TimelineEditKind.ClearFrames, cells);
                break;
            case TimelineCommand.ClearKeyframes:
                ExecuteTimelineEdit(TimelineEditKind.ClearKeyframe, cells);
                break;
            case TimelineCommand.ClassicTween:
                ExecuteTimelineTween(cells, TimelineTweenKind.Classic);
                break;
            case TimelineCommand.ShapeTween:
                ExecuteTimelineTween(cells, TimelineTweenKind.Shape);
                break;
            case TimelineCommand.RemoveTween:
                ExecuteRemoveTimelineTween(cells);
                break;
        }
    }

    private bool ExecuteRemoveTimelineTween(IReadOnlyList<TimelineFrameCell> requestedCells)
    {
        if (!AllowsTimelineCellsInCurrentWorkspace(requestedCells)) return false;

        var context = _timeline.Context;
        var sceneDefinition = context as SceneDefinition;
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        var tweenSelection = TimelineStrip.ResolveSingleTweenSelection(context.Timeline, requestedCells, includeDisplayTweens: true);
        if (drawingScene is null && sceneDefinition is null || tweenSelection is not { } selection) return false;

        var track = context.Timeline.FindTrack(selection.TrackId);
        if (track is null) return false;
        var layer = drawingScene is null ? -1 : Array.IndexOf(drawingScene.LayerIds, track.TargetId);
        if (sceneDefinition is null && drawingScene is not null && (uint)layer >= drawingScene.LayerCount
            || sceneDefinition is not null
                && sceneDefinition.FindLayer(track.TargetId)?.Kind != SceneLayerKind.Content
                && sceneDefinition.FindLight(track.TargetId) is null
                && sceneDefinition.FindShot(track.TargetId) is null)
        {
            return false;
        }

        var previousLastFrame = Math.Max(0, context.FrameCount - 1);
        var timelineSelection = _timeline.CaptureSelectionSnapshot();
        var contextDrawingObject = context as DrawingObjectDefinition;
        var drawingSnapshot = drawingScene?.CreateSnapshot();
        var sceneDrawingSnapshot = sceneDefinition?.CreateLayerSnapshot();
        var sceneTimelineSnapshot = sceneDefinition?.Timeline.CreateSnapshot();
        var sceneLightSnapshot = sceneDefinition?.Lights.Select(light => light.Clone()).ToArray();
        var sceneShotSnapshot = sceneDefinition is not null
            && sceneDefinition.FindShot(track.TargetId) is not null
                ? sceneDefinition.CreateShotSnapshot()
                : null;
        var removed = context.Timeline.RemoveDisplayTween(track.Id, selection.StartFrame, selection.EndFrame)
            || (sceneDefinition is not null
            ? sceneDefinition.RemoveTimelineTween(track.TargetId, selection.StartFrame, selection.EndFrame)
            : contextDrawingObject is not null
                ? contextDrawingObject.RemoveTimelineTween(layer, selection.StartFrame, selection.EndFrame)
                : drawingScene!.RemoveTimelineTween(layer, selection.StartFrame, selection.EndFrame));
        if (!removed) return false;

        var preservedInstanceSelectionIds = _selectedSceneInstanceIds.ToArray();
        var preservedPrimaryInstanceId = _selectedSceneInstanceId;

        if (sceneDefinition is not null && sceneTimelineSnapshot is not null)
        {
            PushSceneTimelineUndo(
                sceneDefinition,
                sceneTimelineSnapshot,
                layerSnapshot: sceneDrawingSnapshot,
                playheadFrame: _frame,
                timelineSelection: timelineSelection,
                lightSnapshot: sceneLightSnapshot,
                shotSnapshot: sceneShotSnapshot);
        }
        else if (drawingSnapshot is not null)
        {
            PushUndoSnapshot(
                drawingSnapshot,
                drawingObject: contextDrawingObject,
                playheadFrame: _frame,
                timelineSelection: timelineSelection);
        }
        CompleteTimelineMutation(
            context,
            drawingScene,
            previousLastFrame,
            preservedInstanceSelectionIds: preservedInstanceSelectionIds,
            preservedPrimaryInstanceId: preservedPrimaryInstanceId);
        _timeline.PlayCommandFeedback(TimelineCommand.RemoveTween, requestedCells);
        return true;
    }

    private bool ExecuteTimelineTween(
        IReadOnlyList<TimelineFrameCell> requestedCells,
        TimelineTweenKind kind)
    {
        if (!AllowsTimelineCellsInCurrentWorkspace(requestedCells)) return false;

        var context = _timeline.Context;
        var sceneDefinition = context as SceneDefinition;
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        if (drawingScene is null && sceneDefinition is null || requestedCells.Count == 0) return false;

        var cells = requestedCells
            .Where(cell => context.Timeline.FindTrack(cell.TrackId) is not null)
            .Distinct()
            .ToArray();
        if (cells.Length == 0 || cells.Any(cell => !string.Equals(cell.TrackId, cells[0].TrackId, StringComparison.Ordinal)))
        {
            return false;
        }

        var track = context.Timeline.FindTrack(cells[0].TrackId);
        if (track is null) return false;
        var layer = drawingScene is null ? -1 : Array.IndexOf(drawingScene.LayerIds, track.TargetId);
        if (sceneDefinition is null && drawingScene is not null
            && ((uint)layer >= drawingScene.LayerCount
                || !VectorScene.SupportsTimelineTweenLayer(drawingScene.GetLayerKind(layer), kind))
            || sceneDefinition is not null
                && sceneDefinition.FindLayer(track.TargetId)?.Kind != SceneLayerKind.Content
                && sceneDefinition.FindLight(track.TargetId) is null
                && sceneDefinition.FindShot(track.TargetId) is null)
        {
            return false;
        }

        if (!track.TryResolveTweenSpan(
                cells.Min(cell => cell.Frame),
                cells.Max(cell => cell.Frame),
                out var startFrame,
                out var endFrame,
                allowBlankEndpoints: TimelineStrip.AllowsBlankTweenEndpoints(sceneDefinition, drawingScene, track.TargetId, kind)))
        {
            return false;
        }

        var previousLastFrame = Math.Max(0, context.FrameCount - 1);
        var contextDrawingObject = context as DrawingObjectDefinition;
        var drawingSnapshot = drawingScene?.CreateSnapshot();
        var sceneDrawingSnapshot = sceneDefinition?.CreateLayerSnapshot();
        var drawingInstanceSnapshot = contextDrawingObject?.CreateInstanceSnapshot();
        var sceneTimelineSnapshot = sceneDefinition?.Timeline.CreateSnapshot();
        var sceneInstanceSnapshot = sceneDefinition?.CreateInstanceSnapshot();
        var sceneLightSnapshot = sceneDefinition?.Lights.Select(light => light.Clone()).ToArray();
        var sceneShotSnapshot = sceneDefinition?.CreateShotSnapshot();
        var selection = _timeline.CaptureSelectionSnapshot();
        var error = string.Empty;
        var created = !track.EvaluateExposure(startFrame).HasContent
            ? context.Timeline.TryCreateEmptyTween(track.Id, startFrame, endFrame, kind)
            : sceneDefinition is not null
            ? sceneDefinition.TryCreateTimelineTween(track.TargetId, startFrame, endFrame, kind, out error)
            : contextDrawingObject is not null
                ? contextDrawingObject.TryCreateTimelineTween(layer, startFrame, endFrame, kind, out error)
                : drawingScene!.TryCreateTimelineTween(layer, startFrame, endFrame, kind, out error);
        if (!created)
        {
            if (!string.IsNullOrWhiteSpace(error))
            {
                ModernMessageDialog.Show(
                    this,
                    UiLocalization.T(error),
                    kind == TimelineTweenKind.Classic ? "Classic Tween" : "Shape Tween",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            return false;
        }

        if (sceneDefinition is not null && sceneTimelineSnapshot is not null)
        {
            PushSceneTimelineUndo(
                sceneDefinition,
                sceneTimelineSnapshot,
                layerSnapshot: sceneDrawingSnapshot,
                instanceSnapshot: sceneInstanceSnapshot,
                playheadFrame: _frame,
                timelineSelection: selection,
                lightSnapshot: sceneLightSnapshot,
                shotSnapshot: sceneShotSnapshot);
        }
        else if (drawingSnapshot is not null)
        {
            PushUndoSnapshot(
                drawingSnapshot,
                drawingObject: contextDrawingObject,
                instanceSnapshot: drawingInstanceSnapshot,
                playheadFrame: _frame,
                timelineSelection: selection);
        }
        var preservedInstanceSelectionIds = _selectedSceneInstanceIds.ToArray();
        var preservedPrimaryInstanceId = _selectedSceneInstanceId;
        CompleteTimelineMutation(
            context,
            drawingScene,
            previousLastFrame,
            preservedInstanceSelectionIds: preservedInstanceSelectionIds,
            preservedPrimaryInstanceId: preservedPrimaryInstanceId);
        _timeline.PlayCommandFeedback(
            kind == TimelineTweenKind.Classic ? TimelineCommand.ClassicTween : TimelineCommand.ShapeTween,
            cells);
        return true;
    }

    private readonly record struct TweenCurveEditTarget(
        TimelineTweenSelection Selection,
        TimelineTween Tween,
        ITimelineContext Context,
        AnimationTimelineTrack Track,
        VectorScene? DrawingScene,
        DrawingObjectDefinition? DrawingObject,
        SceneDefinition? SceneDefinition,
        int DrawingLayer);

    private void RefreshTweenCurveInspector()
    {
        var resolved = TryResolveSelectedTimelineTween(out var target);
        var shotTween = resolved
            && IsSceneWorkspaceSelected
            && target.SceneDefinition is not null
            && target.SceneDefinition.FindShot(target.Track.TargetId) is not null;
        var sceneTween = resolved
            && _workspaceTabs.SelectedView == WorkspaceView.SceneEditor
            && target.SceneDefinition is not null
            && !IsSceneMaskEditing();
        var drawingTween = resolved
            && IsDrawingWorkspaceContext
            && target.DrawingScene is not null;
        var visible = shotTween || sceneTween || drawingTween;
        var visibilityChanged = _tweenCurveEditorPanel.Visible != visible;
        var previousParent = _tweenCurveEditorPanel.Parent;
        if (shotTween)
        {
            _shotDirectorPanel.AttachTweenCurveEditor(_tweenCurveEditorPanel);
        }
        else
        {
            _shotDirectorPanel.DetachTweenCurveEditor(_tweenCurveEditorPanel);
        }

        var targetParent = _basicInspectorPage.Content;
        var parentChanged = visible && !shotTween && !ReferenceEquals(previousParent, targetParent);
        if (parentChanged)
        {
            _tweenCurveEditorPanel.Dock = DockStyle.Top;
            targetParent.Controls.Add(_tweenCurveEditorPanel);
        }
        if (!visible)
        {
            if (_tweenCurveEditorPanel.Visible) _tweenCurveEditorPanel.Visible = false;
            _tweenCurveEditorPanel.ClearTween();
        }
        else
        {
            _tweenCurveEditorPanel.SetTween(target.Selection, target.Tween);
            _tweenCurveEditorPanel.Visible = true;
            if (shotTween) _shotDirectorPanel.PerformLayout();
            else ArrangeBasicDrawingInspectorPanels();
        }

        if (!visibilityChanged && !parentChanged) return;
        if (ReferenceEquals(previousParent, _basicInspectorPage.Content)) _basicInspectorPage.Content.PerformLayout();
        if (ReferenceEquals(previousParent, _sceneEditPage.Content)) _sceneEditPage.Content.PerformLayout();
        if (shotTween) _shotDirectorPanel.PerformLayout();
        else targetParent.PerformLayout();
    }

    private bool TryResolveSelectedTimelineTween(out TweenCurveEditTarget target)
    {
        target = default;
        if (_timeline.SelectedTween is not { } selected) return false;

        var context = _timeline.Context;
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition definition => definition.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        var drawingObject = context as DrawingObjectDefinition;
        var sceneDefinition = context as SceneDefinition;
        if (drawingScene is null && sceneDefinition is null) return false;

        var resolved = context.Timeline.EvaluateTween(selected.TrackId, selected.StartFrame);
        if (resolved is not { } span
            || span.StartFrame != selected.StartFrame
            || span.EndFrame != selected.EndFrame)
        {
            return false;
        }

        var track = context.Timeline.FindTrack(selected.TrackId);
        if (track is null) return false;
        if (sceneDefinition?.FindShot(track.TargetId)?.Locked == true) return false;
        if (IsShotDirectorContext() && sceneDefinition?.FindShot(track.TargetId) is null) return false;
        var layer = drawingScene is null ? -1 : Array.IndexOf(drawingScene.LayerIds, track.TargetId);
        if (sceneDefinition is null && drawingScene is not null && (uint)layer >= drawingScene.LayerCount
            || sceneDefinition is not null
                && sceneDefinition.FindLayer(track.TargetId)?.Kind != SceneLayerKind.Content
                && sceneDefinition.FindLight(track.TargetId) is null
                && sceneDefinition.FindShot(track.TargetId) is null)
        {
            return false;
        }

        target = new TweenCurveEditTarget(
            selected,
            span,
            context,
            track,
            drawingScene,
            drawingObject,
            sceneDefinition,
            layer);
        return true;
    }

    private void BeginTweenCurveEdit()
    {
        if (_tweenCurveEditSession is not null
            || !TryResolveSelectedTimelineTween(out var target))
        {
            return;
        }

        _tweenCurveEditSession = new TweenCurveEditSession
        {
            Target = target,
            TimelineSelection = _timeline.CaptureSelectionSnapshot(),
            DrawingSnapshot = target.DrawingScene?.CreateSnapshot(),
            SceneLayerSnapshot = target.SceneDefinition?.CreateLayerSnapshot(),
            SceneTimelineSnapshot = target.SceneDefinition?.Timeline.CreateSnapshot(),
            InstanceSnapshot = target.DrawingObject?.CreateInstanceSnapshot()
                ?? target.SceneDefinition?.CreateInstanceSnapshot(),
            LightSnapshot = target.SceneDefinition?.Lights.Select(light => light.Clone()).ToArray(),
            ShotSnapshot = target.SceneDefinition is { } scene
                && scene.FindShot(target.Track.TargetId) is not null
                    ? scene.CreateShotSnapshot()
                    : null
        };
    }

    private void ApplyTweenCurve(TweenCurveAnchor[] anchors)
    {
        var session = _tweenCurveEditSession;
        if (session is null
            || !TryResolveSelectedTimelineTween(out var target)
            || target.Selection != session.Target.Selection
            || !ReferenceEquals(target.Context, session.Target.Context))
        {
            return;
        }

        var changed = target.SceneDefinition is not null
            ? target.SceneDefinition.ReplaceTimelineTweenCurve(
                target.Track.TargetId,
                target.Selection.StartFrame,
                target.Selection.EndFrame,
                anchors)
            : target.DrawingObject is not null
                ? target.DrawingObject.ReplaceTimelineTweenCurve(
                    target.DrawingLayer,
                    target.Selection.StartFrame,
                    target.Selection.EndFrame,
                    anchors)
                : target.DrawingScene!.ReplaceTimelineTweenCurve(
                    target.DrawingLayer,
                    target.Selection.StartFrame,
                    target.Selection.EndFrame,
                    anchors);
        if (!changed) return;

        session.Changed = true;
        if (target.SceneDefinition is not null)
        {
            RebuildSceneComposition(refreshScenePanels: false);
        }
        else
        {
            target.DrawingScene!.EditFrame = _frame;
            RebuildDrawingObjectUnderlay();
            if (target.DrawingScene.OnionSkinEnabled) RebuildOnionSkinPreview();
            _stage.Invalidate();
        }
    }

    private void CompleteTweenCurveEdit()
    {
        var session = _tweenCurveEditSession;
        _tweenCurveEditSession = null;
        if (session is null) return;
        if (session.Changed && session.Target.SceneDefinition is { } sceneDefinition)
        {
            PushSceneTimelineUndo(
                sceneDefinition,
                session.SceneTimelineSnapshot!,
                layerSnapshot: session.SceneLayerSnapshot,
                instanceSnapshot: session.InstanceSnapshot,
                playheadFrame: _frame,
                timelineSelection: session.TimelineSelection,
                lightSnapshot: session.LightSnapshot,
                shotSnapshot: session.ShotSnapshot);
        }
        else if (session.Changed)
        {
            PushUndoSnapshot(
                session.DrawingSnapshot!,
                drawingObject: session.Target.DrawingObject,
                instanceSnapshot: session.InstanceSnapshot,
                playheadFrame: _frame,
                timelineSelection: session.TimelineSelection);
        }
        RefreshTweenCurveInspector();
    }

    private void CancelTweenCurveEdit()
    {
        var session = _tweenCurveEditSession;
        _tweenCurveEditSession = null;
        if (session is null || !session.Changed)
        {
            RefreshTweenCurveInspector();
            return;
        }

        if (session.Target.SceneDefinition is { } sceneDefinition)
        {
            if (session.SceneLayerSnapshot is not null) sceneDefinition.RestoreLayerSnapshot(session.SceneLayerSnapshot);
            if (session.LightSnapshot is not null)
            {
                sceneDefinition.RestoreLights(session.LightSnapshot, lightsWerePresent: true);
            }
            if (session.ShotSnapshot is not null)
            {
                sceneDefinition.RestoreShotSnapshot(session.ShotSnapshot);
            }
            if (session.InstanceSnapshot is not null)
            {
                sceneDefinition.RestoreInstanceSnapshot(session.InstanceSnapshot);
            }
            sceneDefinition.Timeline.RestoreSnapshot(session.SceneTimelineSnapshot!);
            sceneDefinition.SynchronizeTimelineTracks();
        }
        else
        {
            session.Target.DrawingScene!.RestoreSnapshot(session.DrawingSnapshot!);
            if (session.Target.DrawingObject is not null && session.InstanceSnapshot is not null)
            {
                session.Target.DrawingObject.RestoreInstanceSnapshot(session.InstanceSnapshot);
            }
            session.Target.DrawingScene.EditFrame = _frame;
        }
        _timeline.RefreshTimeline();
        _timeline.RestoreSelectionSnapshot(session.TimelineSelection);
        if (session.Target.SceneDefinition is not null) RebuildSceneComposition();
        else
        {
            _hierarchyPanel.RefreshScene();
            RebuildDrawingObjectUnderlay();
        }
        SyncSelectionToStage();
        RefreshTweenCurveInspector();
        _stage.Invalidate();
    }

    private bool ReverseTimelineFrames(IReadOnlyList<TimelineFrameCell> requestedCells)
    {
        if (!CommitTextEdit()) return false;

        var context = _timeline.Context;
        context.SynchronizeTimelineTracks();
        var timeline = context.Timeline;
        var cells = requestedCells
            .Where(cell => cell.Frame >= 0 && timeline.FindTrack(cell.TrackId) is not null)
            .Distinct()
            .ToArray();
        if (!AllowsTimelineCellsInCurrentWorkspace(cells)) return false;
        if (!TimelineStrip.CanReverseFrameSelection(cells)) return false;

        var previousClipboard = _timelineClipboard;
        var previousMaskSources = _sceneMaskTimelineClipboardSources;
        try
        {
            if (!CopyTimelineFrames(cells, playFeedback: false)
                || _timelineClipboard is not { } clipboard)
            {
                return false;
            }

            var reversedCells = ReverseTimelineClipboardCells(cells, clipboard.Cells);
            if (reversedCells.Length == 0) return false;

            _timelineClipboard = new TimelineFrameClipboard
            {
                DrawingSource = clipboard.DrawingSource,
                Cells = reversedCells
            };
            return PasteTimelineFrames(cells, TimelineCommand.ReverseFrames);
        }
        finally
        {
            _timelineClipboard = previousClipboard;
            _sceneMaskTimelineClipboardSources = previousMaskSources;
        }
    }

    private bool TransformTimelineFrames(TimelineFrameTransformRequestedEventArgs request)
    {
        if (!CommitTextEdit()
            || request.Mode == TimelineFrameTransformMode.None
            || request.Cells.Count == 0)
        {
            return false;
        }

        var context = _timeline.Context;
        context.SynchronizeTimelineTracks();
        var timeline = context.Timeline;
        var pairs = request.Cells
            .Where(pair => pair.Source.Frame >= 0
                && pair.Source.Frame < timeline.FindTrack(pair.Source.TrackId)?.Duration
                && pair.Destination.Frame >= 0
                && pair.Destination.Frame < int.MaxValue
                && timeline.FindTrack(pair.Source.TrackId) is not null
                && timeline.FindTrack(pair.Destination.TrackId) is not null)
            .GroupBy(pair => pair.Destination)
            .Select(group => group.First())
            .ToArray();
        if (pairs.Length == 0) return false;
        var keyframePairs = new List<TimelineFrameTransformCell>();
        foreach (var destinationTrackPairs in pairs.GroupBy(pair => pair.Destination.TrackId))
        {
            TimelineFrameTransformCell? previous = null;
            var previousSourceKeyframe = -1;
            foreach (var pair in destinationTrackPairs.OrderBy(pair => pair.Destination.Frame))
            {
                var sourceTrack = timeline.FindTrack(pair.Source.TrackId)!;
                if (IsMaterializedTimelineTweenFrame(sourceTrack, pair.Source.Frame)) continue;
                var sourceKeyframe = sourceTrack.EvaluateExposure(pair.Source.Frame).SourceKeyframeFrame;
                if (previous is not { } previousPair
                    || previousPair.Destination.Frame + 1 != pair.Destination.Frame
                    || previousPair.Source.TrackId != pair.Source.TrackId
                    || previousSourceKeyframe != sourceKeyframe)
                {
                    keyframePairs.Add(pair);
                }
                previous = pair;
                previousSourceKeyframe = sourceKeyframe;
            }
        }
        if (keyframePairs.Count == 0 || !TryPlanTimelineTweenMoves(timeline, keyframePairs, out var tweenMoves))
            return false;
        if (_timeline.Context is SceneDefinition
            && (!AllowsTimelineCellsInCurrentWorkspace(pairs.Select(pair => pair.Source).ToArray())
                || !AllowsTimelineCellsInCurrentWorkspace(pairs.Select(pair => pair.Destination).ToArray())))
        {
            return false;
        }

        var sourceCells = keyframePairs
            .Select(pair => pair.Source)
            .Distinct()
            .OrderBy(cell => TrackIndex(timeline, cell.TrackId))
            .ThenBy(cell => cell.Frame)
            .ToArray();
        var previousClipboard = _timelineClipboard;
        var previousMaskSources = _sceneMaskTimelineClipboardSources;
        try
        {
            if (!CopyTimelineFrames(sourceCells, playFeedback: false)
                || _timelineClipboard is not { } clipboard
                || clipboard.Cells.Length != sourceCells.Length)
            {
                return false;
            }

            var sourceIndexes = sourceCells
                .Select((cell, index) => (cell, index))
                .ToDictionary(item => item.cell, item => item.index);
            var sceneDefinition = context as SceneDefinition;
            var drawingScene = context switch
            {
                VectorScene vectorScene => vectorScene,
                DrawingObjectDefinition drawingObject => drawingObject.Scene,
                SceneDefinition sceneContext => sceneContext.DrawingScene,
                _ => null
            };
            foreach (var pair in keyframePairs)
            {
                if (!sourceIndexes.TryGetValue(pair.Source, out var sourceIndex)
                    || !CanTransformTimelineCell(
                        context,
                        timeline,
                        pair,
                        clipboard.Cells[sourceIndex],
                        sourceIndex < _sceneMaskTimelineClipboardSources.Length
                            ? _sceneMaskTimelineClipboardSources[sourceIndex]
                            : null))
                {
                    return false;
                }
            }

            var destinationCells = pairs
                .Select(pair => pair.Destination)
                .Distinct()
                .OrderBy(cell => TrackIndex(timeline, cell.TrackId))
                .ThenBy(cell => cell.Frame)
                .ToArray();
            var anchorTrack = destinationCells.Min(cell => TrackIndex(timeline, cell.TrackId));
            var anchorFrame = destinationCells.Min(cell => cell.Frame);
            if (anchorTrack < 0) return false;

            var transformedClipboard = new TimelineClipboardCell[keyframePairs.Count];
            var transformedMaskSources = new VectorScene?[keyframePairs.Count];
            for (var index = 0; index < keyframePairs.Count; index++)
            {
                var pair = keyframePairs[index];
                var sourceIndex = sourceIndexes[pair.Source];
                var source = clipboard.Cells[sourceIndex];
                transformedClipboard[index] = source with
                {
                    TrackOffset = TrackIndex(timeline, pair.Destination.TrackId) - anchorTrack,
                    FrameOffset = pair.Destination.Frame - anchorFrame
                };
                transformedMaskSources[index] = sourceIndex < _sceneMaskTimelineClipboardSources.Length
                    ? _sceneMaskTimelineClipboardSources[sourceIndex]
                    : null;
            }

            var drawingObjectContext = context as DrawingObjectDefinition;
            var undoState = new TimelinePasteUndoState(
                Math.Max(0, context.FrameCount - 1),
                drawingScene?.CreateSnapshot(),
                drawingObjectContext,
                drawingObjectContext?.CreateInstanceSnapshot(),
                sceneDefinition?.Timeline.CreateSnapshot(),
                sceneDefinition?.CreateInstanceSnapshot(),
                sceneDefinition?.Lights.Select(light => light.Clone()).ToArray(),
                sceneDefinition?.CreateLayerSnapshot(),
                _timeline.CaptureSelectionSnapshot(),
                sceneDefinition?.CreateShotSnapshot());

            _timelineClipboard = new TimelineFrameClipboard
            {
                DrawingSource = clipboard.DrawingSource,
                Cells = transformedClipboard
            };
            _sceneMaskTimelineClipboardSources = transformedMaskSources;

            var destinationKeyframes = keyframePairs.Select(pair => pair.Destination).ToHashSet();
            bool pasted;
            using (timeline.BeginBatchUpdate())
            {
                var changed = false;
                foreach (var move in tweenMoves)
                {
                    var sourceTrack = timeline.FindTrack(move.SourceTrackId)!;
                    var removed = move.DisplayOnly
                        ? timeline.RemoveDisplayTween(sourceTrack.Id, move.Original.StartFrame, move.Original.EndFrame)
                        : RemoveMaterializedTimelineTween(context, sourceTrack, move.Original);
                    if (!removed)
                    {
                        RestoreTimelinePasteUndoState(context, undoState);
                        return false;
                    }
                    changed = true;
                }
                foreach (var sourceCell in sourceCells)
                {
                    var sourceTrack = timeline.FindTrack(sourceCell.TrackId);
                    if (sourceTrack is null) continue;
                    var sourceLayer = drawingScene is null
                        ? -1
                        : Array.IndexOf(drawingScene.LayerIds, sourceTrack.TargetId);
                    changed |= ApplyTimelineCellEdit(
                        sourceTrack.EvaluateExposure(sourceCell.Frame).IsKeyframe
                            ? TimelineEditKind.ClearKeyframe
                            : TimelineEditKind.InsertBlankKeyframe,
                        context,
                        timeline,
                        sourceTrack,
                        drawingScene,
                        sourceLayer,
                        sourceCell.Frame);
                }

                foreach (var destinationCell in destinationCells)
                {
                    var destinationTrack = timeline.FindTrack(destinationCell.TrackId)!;
                    if (destinationCell.Frame >= destinationTrack.Duration)
                        changed |= timeline.SetTrackDuration(destinationTrack.Id, destinationCell.Frame + 1);
                    if (destinationKeyframes.Contains(destinationCell)
                        || !destinationTrack.EvaluateExposure(destinationCell.Frame).IsKeyframe)
                    {
                        continue;
                    }
                    var destinationLayer = drawingScene is null
                        ? -1
                        : Array.IndexOf(drawingScene.LayerIds, destinationTrack.TargetId);
                    changed |= ApplyTimelineCellEdit(
                        TimelineEditKind.ClearKeyframe,
                        context,
                        timeline,
                        destinationTrack,
                        drawingScene,
                        destinationLayer,
                        destinationCell.Frame);
                }

                pasted = PasteTimelineFramesCore(destinationCells, TimelineCommand.PasteFrames,
                    undoState with { HasPendingChanges = changed }, RestoreMovedTweens);
                if (!pasted)
                {
                    RestoreTimelinePasteUndoState(context, undoState);
                    return false;
                }
            }

            _timeline.SelectFrameCells(destinationCells, destinationCells[0]);
            return true;

            bool RestoreMovedTweens()
            {
                foreach (var move in tweenMoves)
                {
                    var track = timeline.FindTrack(move.DestinationTrackId)!;
                    if (move.DisplayOnly
                        ? !timeline.TryAddDisplayTween(track.Id, move.Destination)
                        : !TryRebuildMovedTimelineTween(context, track, move.Destination)) return false;
                }
                return true;
            }
        }
        finally
        {
            _timelineClipboard = previousClipboard;
            _sceneMaskTimelineClipboardSources = previousMaskSources;
        }
    }

    private readonly record struct TimelineTweenMove(
        string SourceTrackId, string DestinationTrackId, TimelineTween Original, TimelineTween Destination, bool DisplayOnly);

    private static bool TryPlanTimelineTweenMoves(
        AnimationTimeline timeline, IReadOnlyList<TimelineFrameTransformCell> pairs, out List<TimelineTweenMove> moves)
    {
        moves = [];
        var destinations = pairs.ToLookup(pair => pair.Source, pair => pair.Destination);
        foreach (var group in pairs.GroupBy(pair => pair.Source.TrackId))
        {
            var track = timeline.FindTrack(group.Key)!;
            foreach (var tween in track.Tweens.Concat(track.InterruptedTweens))
            {
                if (!group.Any(pair => tween.Contains(pair.Source.Frame))) continue;
                var displayOnly = track.InterruptedTweens.Contains(tween);
                var start = MapKey(tween.StartFrame);
                var end = MapKey(tween.EndFrame);
                if (start.TrackId != end.TrackId || start.Frame >= end.Frame) return false;
                if (displayOnly && start.TrackId != track.Id && track.Keyframes.Any(key =>
                    key.Frame > tween.StartFrame && key.Frame < tween.EndFrame && MapKey(key.Frame).TrackId != start.TrackId))
                    return false;
                moves.Add(new(track.Id, start.TrackId, tween,
                    tween with { StartFrame = start.Frame, EndFrame = end.Frame }, displayOnly));
            }

            TimelineFrameCell MapKey(int frame)
            {
                var source = new TimelineFrameCell(track.Id, frame);
                return destinations[source].FirstOrDefault(source);
            }
        }

        // A drop onto an unrelated tween cannot overwrite one of its generated Cels or endpoints.
        var movedSpans = moves.Select(move => (move.SourceTrackId, move.Original)).ToHashSet();
        foreach (var group in pairs.GroupBy(pair => pair.Destination.TrackId))
        {
            var track = timeline.FindTrack(group.Key)!;
            if (track.Tweens.Any(tween => !movedSpans.Contains((track.Id, tween))
                && group.Any(pair => tween.Contains(pair.Destination.Frame)))) return false;
        }
        return true;
    }

    private static bool TryRebuildMovedTimelineTween(
        ITimelineContext context, AnimationTimelineTrack track, TimelineTween tween)
    {
        var start = tween.StartFrame;
        var end = tween.EndFrame;
        if (track.EvaluateExposure(start).EndFrame != end - 1) return false;
        var drawing = context as DrawingObjectDefinition;
        var scene = drawing?.Scene ?? context as VectorScene;
        var layer = scene is null ? -1 : Array.IndexOf(scene.LayerIds, track.TargetId);
        if (context is SceneDefinition sceneDefinition)
        {
            return sceneDefinition.TryCreateTimelineTween(track.TargetId, start, end, tween.Kind, out _)
                && (tween.IsLinearCurve || sceneDefinition.ReplaceTimelineTweenCurve(track.TargetId, start, end, tween.CurveAnchors));
        }
        if (drawing is not null)
        {
            return drawing.TryCreateTimelineTween(layer, start, end, tween.Kind, out _)
                && (tween.IsLinearCurve || drawing.ReplaceTimelineTweenCurve(layer, start, end, tween.CurveAnchors));
        }
        return scene is not null && scene.TryCreateTimelineTween(layer, start, end, tween.Kind, out _)
            && (tween.IsLinearCurve || scene.ReplaceTimelineTweenCurve(layer, start, end, tween.CurveAnchors));
    }

    private static bool CanTransformTimelineCell(
        ITimelineContext context,
        AnimationTimeline timeline,
        TimelineFrameTransformCell pair,
        TimelineClipboardCell source,
        VectorScene? maskSource)
    {
        var sourceTrack = timeline.FindTrack(pair.Source.TrackId);
        var destinationTrack = timeline.FindTrack(pair.Destination.TrackId);
        if (sourceTrack is null || destinationTrack is null) return false;

        if (context is SceneDefinition sceneDefinition)
        {
            var sourceCamera = sceneDefinition.FindShot(sourceTrack.TargetId);
            var destinationCamera = sceneDefinition.FindShot(destinationTrack.TargetId);
            if (sourceCamera is not null || destinationCamera is not null)
                return source.IsCamera && sourceCamera is not null && destinationCamera is not null;
            var sourceLight = sceneDefinition.FindLight(sourceTrack.TargetId);
            var destinationLight = sceneDefinition.FindLight(destinationTrack.TargetId);
            if (sourceLight is not null || destinationLight is not null)
            {
                return source.LightKind is { } lightKind
                    && sourceLight?.Kind == lightKind
                    && destinationLight?.Kind == lightKind;
            }

            var sourceIsMask = IsSceneMaskTrack(sceneDefinition, sourceTrack);
            var destinationIsMask = IsSceneMaskTrack(sceneDefinition, destinationTrack);
            return sourceIsMask == destinationIsMask && (!sourceIsMask || maskSource is not null);
        }

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        return drawingScene is not null
            && Array.IndexOf(drawingScene.LayerIds, sourceTrack.TargetId) >= 0
            && Array.IndexOf(drawingScene.LayerIds, destinationTrack.TargetId) >= 0
            && source.SourceLayer >= 0;
    }

    private void RestoreTimelinePasteUndoState(
        ITimelineContext context,
        TimelinePasteUndoState state)
    {
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        if (context is SceneDefinition sceneDefinition)
        {
            if (state.SceneInstanceSnapshot is not null) sceneDefinition.RestoreInstanceSnapshot(state.SceneInstanceSnapshot);
            if (state.SceneLayerSnapshot is not null) sceneDefinition.RestoreLayerSnapshot(state.SceneLayerSnapshot);
            if (state.SceneLightSnapshot is not null)
            {
                sceneDefinition.RestoreLights(state.SceneLightSnapshot, lightsWerePresent: true);
                _selectedSceneLightId = string.Empty;
            }
            if (state.ShotSnapshot is not null) sceneDefinition.RestoreShotSnapshot(state.ShotSnapshot);
            if (state.SceneTimelineSnapshot is not null) sceneDefinition.Timeline.RestoreSnapshot(state.SceneTimelineSnapshot);
        }
        else if (drawingScene is not null && state.DrawingSnapshot is not null)
        {
            drawingScene.RestoreSnapshot(state.DrawingSnapshot);
            if (state.DrawingObject is not null && state.DrawingInstanceSnapshot is not null)
            {
                state.DrawingObject.RestoreInstanceSnapshot(state.DrawingInstanceSnapshot);
            }
        }

        _timeline.RestoreSelectionSnapshot(state.TimelineSelection);
        if (context is SceneDefinition) RebuildSceneComposition();
        else if (context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
        else if (drawingScene is not null) RebuildDrawingObjectUnderlay();
        UpdateInspector();
        RefreshTweenCurveInspector();
        _stage.Invalidate();
    }

    internal static TimelineClipboardCell[] ReverseTimelineClipboardCells(
        IReadOnlyList<TimelineFrameCell> cells,
        IReadOnlyList<TimelineClipboardCell> clipboardCells)
    {
        if (cells.Count == 0 || cells.Count != clipboardCells.Count) return [];

        var frameBounds = cells
            .GroupBy(cell => cell.TrackId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (First: group.Min(cell => cell.Frame), Last: group.Max(cell => cell.Frame)),
                StringComparer.Ordinal);
        var anchorFrame = cells.Min(cell => cell.Frame);
        var reversed = new TimelineClipboardCell[clipboardCells.Count];
        for (var index = 0; index < clipboardCells.Count; index++)
        {
            if (!frameBounds.TryGetValue(cells[index].TrackId, out var bounds)) return [];

            var destinationFrame = (int)((long)bounds.First + bounds.Last - cells[index].Frame);
            reversed[index] = clipboardCells[index] with
            {
                FrameOffset = destinationFrame - anchorFrame
            };
        }

        return reversed;
    }

    private bool CopyTimelineFrames(
        IReadOnlyList<TimelineFrameCell>? requestedCells = null,
        bool playFeedback = true)
    {
        var context = _timeline.Context;
        context.SynchronizeTimelineTracks();
        var timeline = context.Timeline;
        var cells = (requestedCells ?? _timeline.SelectedFrameCells)
            .Where(cell => timeline.FindTrack(cell.TrackId) is not null)
            .Distinct()
            .ToArray();
        if (cells.Length == 0 && !string.IsNullOrWhiteSpace(_timeline.ActiveTrackId))
        {
            cells = [new TimelineFrameCell(_timeline.ActiveTrackId, _frame)];
        }
        if (cells.Length == 0) return false;
        if (!AllowsTimelineCellsInCurrentWorkspace(cells)) return false;

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        VectorScene? drawingSource = null;
        if (drawingScene is not null)
        {
            drawingSource = new VectorScene();
            drawingSource.RestoreSnapshot(drawingScene.CreateSnapshot());
        }
        var sceneDefinition = context as SceneDefinition;
        var sceneMaskSources = CaptureSceneMaskTimelineClipboardSources(sceneDefinition, timeline, cells);

        var anchorTrack = cells.Min(cell => TrackIndex(timeline, cell.TrackId));
        var anchorFrame = cells.Min(cell => cell.Frame);
        _timelineClipboard = new TimelineFrameClipboard
        {
            DrawingSource = drawingSource,
            Cells = cells.Select(cell =>
            {
                var track = timeline.FindTrack(cell.TrackId)!;
                var evaluatedFrame = Math.Min(cell.Frame, track.Duration - 1);
                var exposure = track.EvaluateExposure(evaluatedFrame);
                var sourceLayer = drawingScene is null ? -1 : Array.IndexOf(drawingScene.LayerIds, track.TargetId);
                var sourceCamera = sceneDefinition?.FindShot(track.TargetId);
                var sourceKind = sourceCamera is not null ? exposure.SourceKind ?? TimelineKeyframeKind.Blank
                    : sceneDefinition?.ResolveKeyframeKindForLayerContent(
                    track.TargetId,
                    exposure.SourceKind ?? TimelineKeyframeKind.Blank,
                    cell.Frame) ?? exposure.SourceKind ?? TimelineKeyframeKind.Blank;
                var sourceLight = sceneDefinition?.FindLight(track.TargetId);
                SceneLightSettings? sourceLightSettings = null;
                if (sourceLight is not null
                    && sourceKind == TimelineKeyframeKind.Populated
                    && sceneDefinition!.TryEvaluateLightSettings(sourceLight.Id, evaluatedFrame, out var evaluatedLight))
                {
                    sourceLightSettings = evaluatedLight;
                }
                var sourceInstances = exposure.HasContent
                    ? TimelineInstancesInLayer(context, track.TargetId).ToArray()
                    : Array.Empty<DrawingObjectInstanceDefinition>();
                var instanceStateEntries = sourceInstances
                    .Select(instance => new TimelineClipboardInstanceState(
                        instance.Id,
                        instance.DrawingObjectId,
                        instance.EvaluateState(cell.Frame)))
                    .ToArray();
                return new TimelineClipboardCell(
                    TrackIndex(timeline, cell.TrackId) - anchorTrack,
                    cell.Frame - anchorFrame,
                    sourceLayer,
                    cell.Frame,
                    sourceKind,
                    instanceStateEntries.ToDictionary(
                        entry => entry.InstanceId,
                        entry => entry.State,
                        StringComparer.Ordinal),
                    sourceLight?.Kind,
                    sourceLightSettings,
                    sourceCamera is not null,
                    sourceCamera is not null && exposure.HasContent
                        && sceneDefinition!.TryEvaluateShotSettings(sourceCamera.Id, evaluatedFrame, out var cameraSettings)
                            ? cameraSettings : null)
                {
                    InstanceStateEntries = instanceStateEntries
                };
            }).ToArray()
        };
        _sceneMaskTimelineClipboardSources = sceneMaskSources;
        if (playFeedback)
        {
            _internalClipboardSequence = GetClipboardSequenceNumber();
            _stageClipboardWasLastCopied = false;
        }
        if (playFeedback) _timeline.PlayCommandFeedback(TimelineCommand.CopyFrames, cells);
        return true;
    }

    private static VectorScene?[] CaptureSceneMaskTimelineClipboardSources(
        SceneDefinition? sceneDefinition,
        AnimationTimeline timeline,
        IReadOnlyList<TimelineFrameCell> cells)
    {
        var sources = new VectorScene?[cells.Count];
        if (sceneDefinition is null || cells.Count == 0) return sources;

        var frozenScenes = new Dictionary<string, VectorScene>(StringComparer.Ordinal);
        for (var index = 0; index < cells.Count; index++)
        {
            var track = timeline.FindTrack(cells[index].TrackId);
            if (!IsSceneMaskTrack(sceneDefinition, track)
                || sceneDefinition.FindMaskScene(track!.TargetId) is not { } maskScene)
            {
                continue;
            }

            if (!frozenScenes.TryGetValue(track.TargetId, out var frozenScene))
            {
                frozenScene = new VectorScene();
                frozenScene.RestoreSnapshot(maskScene.CreateSnapshot());
                frozenScenes.Add(track.TargetId, frozenScene);
            }
            sources[index] = frozenScene;
        }

        return sources;
    }

    private bool PasteTimelineFrames(
        IReadOnlyList<TimelineFrameCell>? requestedCells = null,
        TimelineCommand feedbackCommand = TimelineCommand.PasteFrames,
        TimelinePasteUndoState? undoState = null) => PasteTimelineFramesCore(requestedCells, feedbackCommand, undoState);

    private bool PasteTimelineFramesCore(
        IReadOnlyList<TimelineFrameCell>? requestedCells,
        TimelineCommand feedbackCommand,
        TimelinePasteUndoState? undoState,
        Func<bool>? finishTransform = null)
    {
        var clipboard = _timelineClipboard;
        if (clipboard is null || clipboard.Cells.Length == 0) return false;

        var context = _timeline.Context;
        context.SynchronizeTimelineTracks();
        var timeline = context.Timeline;
        var destinationCells = (requestedCells ?? _timeline.SelectedFrameCells)
            .Where(cell => timeline.FindTrack(cell.TrackId) is not null)
            .ToArray();
        if (!AllowsTimelineCellsInCurrentWorkspace(destinationCells)) return false;
        var anchorTrack = destinationCells.Length > 0
            ? destinationCells.Min(cell => TrackIndex(timeline, cell.TrackId))
            : TrackIndex(timeline, _timeline.ActiveTrackId);
        var anchorFrame = destinationCells.Length > 0 ? destinationCells.Min(cell => cell.Frame) : _frame;
        if (anchorTrack < 0) return false;

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        var sceneDefinition = context as SceneDefinition;
        var previousLastFrame = undoState?.PreviousLastFrame ?? Math.Max(0, context.FrameCount - 1);
        var vectorSnapshot = undoState?.DrawingSnapshot ?? drawingScene?.CreateSnapshot();
        var drawingObjectDefinition = undoState?.DrawingObject ?? context as DrawingObjectDefinition;
        var drawingInstanceSnapshot = undoState?.DrawingInstanceSnapshot ?? drawingObjectDefinition?.CreateInstanceSnapshot();
        var sceneSnapshot = undoState?.SceneTimelineSnapshot ?? (sceneDefinition is null ? null : timeline.CreateSnapshot());
        var sceneInstanceSnapshot = undoState?.SceneInstanceSnapshot ?? sceneDefinition?.CreateInstanceSnapshot();
        var sceneLightSnapshot = undoState?.SceneLightSnapshot ?? sceneDefinition?.Lights.Select(light => light.Clone()).ToArray();
        var timelineSelection = undoState?.TimelineSelection ?? _timeline.CaptureSelectionSnapshot();
        var sceneLayerSnapshot = undoState?.SceneLayerSnapshot ?? sceneDefinition?.CreateLayerSnapshot();
        var shotSnapshot = undoState?.ShotSnapshot ?? sceneDefinition?.CreateShotSnapshot();
        var changed = undoState?.HasPendingChanges == true;
        var pastedCells = new List<TimelineFrameCell>();

        using (timeline.BeginBatchUpdate())
        {
            for (var sourceIndex = 0; sourceIndex < clipboard.Cells.Length; sourceIndex++)
            {
                var source = clipboard.Cells[sourceIndex];
                var destinationTrackIndex = anchorTrack + source.TrackOffset;
                var destinationFrame = (int)Math.Clamp(
                    (long)anchorFrame + source.FrameOffset,
                    0L,
                    int.MaxValue);
                if (destinationTrackIndex < 0 || destinationTrackIndex >= timeline.Tracks.Count) continue;
                var track = timeline.Tracks[destinationTrackIndex];
                var destinationCamera = sceneDefinition?.FindShot(track.TargetId);
                if (destinationCamera is not null || source.IsCamera)
                {
                    if (destinationCamera is null || !source.IsCamera) continue;
                    if (source.Kind == TimelineKeyframeKind.Populated && source.CameraSettings is { } cameraSettings)
                    {
                        changed |= sceneDefinition!.InsertShotTimelineKeyframe(destinationCamera.Id, destinationFrame);
                        changed |= sceneDefinition.UpdateShotAtFrame(destinationCamera.Id, destinationFrame, cameraSettings);
                    }
                    else if (source.Kind == TimelineKeyframeKind.Blank)
                        changed |= sceneDefinition!.InsertShotTimelineBlankKeyframe(destinationCamera.Id, destinationFrame);
                    pastedCells.Add(new TimelineFrameCell(track.Id, destinationFrame));
                    continue;
                }
                var destinationLight = sceneDefinition?.FindLight(track.TargetId);
                if (destinationLight is not null || source.LightKind is not null)
                {
                    if (sceneDefinition is null
                        || destinationLight is null
                        || source.LightKind != destinationLight.Kind)
                    {
                        continue;
                    }

                    pastedCells.Add(new TimelineFrameCell(track.Id, destinationFrame));
                    if (source.Kind == TimelineKeyframeKind.Populated
                        && source.LightSettings is { } lightSettings)
                    {
                        changed |= sceneDefinition.InsertLightTimelineKeyframe(destinationLight.Id, destinationFrame);
                        changed |= sceneDefinition.UpdateLightAtFrame(
                            destinationLight.Id,
                            destinationLight.Name,
                            lightSettings,
                            destinationFrame);
                    }
                    else if (source.Kind == TimelineKeyframeKind.Blank)
                    {
                        changed |= sceneDefinition.InsertLightTimelineBlankKeyframe(
                            destinationLight.Id,
                            destinationFrame);
                    }
                    continue;
                }

                if (sceneDefinition is not null && IsSceneMaskTrack(sceneDefinition, track))
                {
                    var maskSource = sourceIndex < _sceneMaskTimelineClipboardSources.Length
                        ? _sceneMaskTimelineClipboardSources[sourceIndex]
                        : null;
                    if (maskSource is null) continue;
                    pastedCells.Add(new TimelineFrameCell(track.Id, destinationFrame));
                    changed |= _project.TryPasteSceneMaskTimelineFrame(
                        sceneDefinition.Id,
                        track.TargetId,
                        maskSource,
                        Math.Clamp(source.SourceFrame, 0, Math.Max(0, maskSource.FrameCount - 1)),
                        destinationFrame);
                    continue;
                }

                var sourceHasDrawing = clipboard.DrawingSource is { } clipboardDrawing
                    && source.SourceLayer >= 0
                    && Enumerable.Range(0, clipboardDrawing.ObjectCount).Any(index =>
                        clipboardDrawing.ObjectLayer[index] == source.SourceLayer
                        && clipboardDrawing.IsObjectActive(index, source.SourceFrame));
                var effectiveKind = sourceHasDrawing ? source.Kind : sceneDefinition?.ResolveKeyframeKindForLayerContent(
                    track.TargetId,
                    source.Kind,
                    destinationFrame) ?? source.Kind;
                pastedCells.Add(new TimelineFrameCell(track.Id, destinationFrame));
                var destinationLayer = drawingScene is null ? -1 : Array.IndexOf(drawingScene.LayerIds, track.TargetId);
                if (drawingScene is not null
                    && destinationLayer >= 0
                    && source.SourceLayer >= 0
                    && clipboard.DrawingSource is not null)
                {
                    changed |= drawingScene.CopyTimelineFrameFrom(
                        clipboard.DrawingSource,
                        source.SourceLayer,
                        source.SourceFrame,
                        destinationLayer,
                        destinationFrame);
                    if (effectiveKind == TimelineKeyframeKind.Populated && source.InstanceStates.Count > 0)
                    {
                        changed |= timeline.InsertKeyframe(track.Id, destinationFrame);
                    }
                    changed |= ApplyClipboardInstanceStates(
                        context,
                        track.TargetId,
                        destinationFrame,
                        effectiveKind,
                        source);
                    continue;
                }

                if (destinationFrame >= track.Duration) timeline.SetTrackDuration(track.Id, destinationFrame + 1);
                changed |= effectiveKind == TimelineKeyframeKind.Populated
                    ? timeline.InsertKeyframe(track.Id, destinationFrame)
                    : timeline.InsertBlankKeyframe(track.Id, destinationFrame);
                changed |= ApplyClipboardInstanceStates(
                    context,
                    track.TargetId,
                    destinationFrame,
                    effectiveKind,
                    source);
            }
            if (finishTransform?.Invoke() == false) return false;
        }

        if (!changed) return false;
        if (vectorSnapshot is not null && sceneDefinition is null)
        {
            PushUndoSnapshot(
                vectorSnapshot,
                drawingObject: drawingObjectDefinition,
                instanceSnapshot: drawingInstanceSnapshot,
                playheadFrame: _frame,
                timelineSelection: timelineSelection);
        }
        if (sceneDefinition is not null && sceneSnapshot is not null)
        {
            PushSceneTimelineUndo(
                sceneDefinition,
                sceneSnapshot,
                layerSnapshot: sceneLayerSnapshot,
                instanceSnapshot: sceneInstanceSnapshot,
                playheadFrame: _frame,
                timelineSelection: timelineSelection,
                lightSnapshot: sceneLightSnapshot,
                shotSnapshot: shotSnapshot);
        }
        CompleteTimelineMutation(context, drawingScene, previousLastFrame);
        _timeline.PlayCommandFeedback(feedbackCommand, pastedCells);
        return true;
    }

    private static IReadOnlyList<DrawingObjectInstanceDefinition> TimelineInstancesInLayer(
        ITimelineContext context,
        string layerId)
    {
        return context switch
        {
            DrawingObjectDefinition drawingObject => drawingObject.InstancesInLayer(layerId),
            SceneDefinition scene => scene.InstancesInLayer(layerId),
            _ => []
        };
    }

    private static bool ApplyClipboardInstanceStates(
        ITimelineContext context,
        string layerId,
        int frame,
        TimelineKeyframeKind kind,
        TimelineClipboardCell source)
    {
        var destinationInstances = TimelineInstancesInLayer(context, layerId);
        var changed = false;
        if (kind == TimelineKeyframeKind.Blank)
        {
            foreach (var instance in destinationInstances)
            {
                changed |= instance.RemoveStateKeyframe(frame);
            }

            return changed;
        }

        var sourceStates = source.InstanceStateEntries.Count > 0
            ? source.InstanceStateEntries
            : source.InstanceStates
                .Select(item => new TimelineClipboardInstanceState(item.Key, string.Empty, item.Value))
                .ToArray();
        if (sourceStates.Count == 0) return changed;

        var usedSourceStates = new HashSet<int>();
        foreach (var destination in destinationInstances)
        {
            var sourceIndex = FindClipboardInstanceState(
                sourceStates,
                usedSourceStates,
                entry => string.Equals(entry.InstanceId, destination.Id, StringComparison.Ordinal));
            if (sourceIndex < 0 && !string.IsNullOrWhiteSpace(destination.DrawingObjectId))
            {
                sourceIndex = FindClipboardInstanceState(
                    sourceStates,
                    usedSourceStates,
                    entry => string.Equals(entry.DrawingObjectId, destination.DrawingObjectId, StringComparison.Ordinal));
            }
            if (sourceIndex < 0)
            {
                sourceIndex = FindClipboardInstanceState(sourceStates, usedSourceStates, static _ => true);
            }

            if (sourceIndex < 0)
            {
                changed |= destination.RemoveStateKeyframe(frame);
                continue;
            }

            usedSourceStates.Add(sourceIndex);
            changed |= destination.SetStateAtFrame(frame, sourceStates[sourceIndex].State);
        }

        return changed;
    }

    private static int FindClipboardInstanceState(
        IReadOnlyList<TimelineClipboardInstanceState> states,
        IReadOnlySet<int> usedStates,
        Func<TimelineClipboardInstanceState, bool> predicate)
    {
        for (var index = 0; index < states.Count; index++)
        {
            if (!usedStates.Contains(index) && predicate(states[index])) return index;
        }

        return -1;
    }

    private void MoveTimelineLayerOutOfMask()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        context.SynchronizeTimelineTracks();
        var track = context.Timeline.FindTrack(_timeline.ActiveTrackId ?? "");
        if (track is null) return;

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is not null)
        {
            var contentLayer = Array.IndexOf(drawingScene.LayerIds, track.TargetId);
            if (contentLayer < 0) return;
            var snapshot = drawingScene.CreateSnapshot();
            if (!drawingScene.MoveLayerOutOfMask(contentLayer)) return;
            PushUndoSnapshot(snapshot);
            _timeline.RefreshTimeline();
            RebuildDrawingObjectUnderlay();
            _hierarchyPanel.RefreshScene();
            UpdateInspector();
            _stage.Invalidate();
            return;
        }

        if (context is not SceneDefinition sceneDefinition) return;
        var contentSceneLayer = sceneDefinition.FindLayer(track.TargetId);
        if (contentSceneLayer?.Kind != SceneLayerKind.Content) return;
        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        if (!_project.TryMoveSceneLayerOutOfMask(sceneDefinition.Id, contentSceneLayer.Id)) return;
        PushSceneTimelineUndo(sceneDefinition, timelineSnapshot, layerSnapshot);
        _timeline.RefreshTimeline();
        RebuildSceneComposition();
        UpdateInspector();
    }

    private void MoveTimelineLayer(
        string trackId,
        string targetTrackId,
        TimelineLayerDropPlacement placement,
        bool moveOutOfMask = false)
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        context.SynchronizeTimelineTracks();
        var track = context.Timeline.FindTrack(trackId);
        var targetTrack = context.Timeline.FindTrack(targetTrackId);
        if (track is null || targetTrack is null || track.Id == targetTrack.Id) return;
        if (track.TabGroupId == AnimationTimeline.ShotTabGroupId
            || targetTrack.TabGroupId == AnimationTimeline.ShotTabGroupId) return;
        var changesGroup = !string.Equals(track.TabGroupId, targetTrack.TabGroupId, StringComparison.Ordinal);
        var transferGroup = changesGroup && (context.Timeline.TabGroupOrderingEnabled
            || context.Timeline.ActiveTabGroupId == AnimationTimeline.AllTabGroupId);
        var destinationGroupId = targetTrack.TabGroupId;
        if (transferGroup && !_timeline.ConfirmTabGroupMove(destinationGroupId)) return;

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is not null)
        {
            var sourceLayer = Array.IndexOf(drawingScene.LayerIds, track.TargetId);
            var targetLayer = Array.IndexOf(drawingScene.LayerIds, targetTrack.TargetId);
            if (sourceLayer < 0 || targetLayer < 0 || sourceLayer == targetLayer) return;
            if (placement != TimelineLayerDropPlacement.Mask)
            {
                var requestedParent = placement == TimelineLayerDropPlacement.Inside
                    ? targetLayer : drawingScene.GetLayerParentIndex(targetLayer);
                if (drawingScene.IsLayerDescendantOf(targetLayer, sourceLayer)
                    || !drawingScene.CanSetLayerParent(sourceLayer, requestedParent)) return;
            }
            var snapshot = drawingScene.CreateSnapshot();
            var changed = placement == TimelineLayerDropPlacement.Mask
                ? LinkTimelineMaskLayers(drawingScene, track.TargetId, targetTrack.TargetId)
                : MoveTimelineDrawingLayer(
                    drawingScene,
                    track.TargetId,
                    targetTrack.TargetId,
                    placement,
                    moveOutOfMask);
            if (transferGroup) changed |= drawingScene.Timeline.SetTrackTabGroup(track.Id, destinationGroupId);
            if (!changed) return;
            PushUndoSnapshot(snapshot);
            _timeline.RefreshTimeline();
            RebuildDrawingObjectUnderlay();
            _hierarchyPanel.RefreshScene();
            UpdateInspector();
            _stage.Invalidate();
            return;
        }

        if (context is not SceneDefinition sceneDefinition) return;
        var sceneSourceLayer = sceneDefinition.FindLayer(track.TargetId);
        var sceneTargetLayer = sceneDefinition.FindLayer(targetTrack.TargetId);
        if (sceneSourceLayer is null || sceneTargetLayer is null) return;
        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        if (sceneSourceLayer.Kind == SceneLayerKind.Folder || sceneTargetLayer.Kind == SceneLayerKind.Folder
            || sceneSourceLayer.ParentLayerId.Length > 0 || sceneTargetLayer.ParentLayerId.Length > 0)
        {
            if (!_project.TryMoveSceneFolderLayerBlock(sceneDefinition.Id, sceneSourceLayer.Id, sceneTargetLayer.Id,
                    after: placement == TimelineLayerDropPlacement.After,
                    inside: placement == TimelineLayerDropPlacement.Inside,
                    transferGroup: transferGroup)) return;
            PushSceneTimelineUndo(sceneDefinition, timelineSnapshot, layerSnapshot);
            _timeline.RefreshTimeline();
            RebuildSceneComposition();
            UpdateInspector();
            return;
        }
        var changedScene = moveOutOfMask
            && _project.TryMoveSceneLayerOutOfMask(sceneDefinition.Id, sceneSourceLayer.Id);
        var sourceIndex = sceneDefinition.Layers
            .Select((layer, index) => (layer, index))
            .First(item => string.Equals(item.layer.Id, sceneSourceLayer.Id, StringComparison.Ordinal))
            .index;
        var targetIndex = sceneDefinition.Layers
            .Select((layer, index) => (layer, index))
            .First(item => string.Equals(item.layer.Id, sceneTargetLayer.Id, StringComparison.Ordinal))
            .index;
        var sceneDestinationLayer = ResolveSceneLayerDestinationIndex(
            sourceIndex,
            targetIndex,
            placement,
            sceneDefinition.Layers.Count);
        if (sceneDestinationLayer >= 0)
        {
            changedScene |= _project.TryMoveSceneLayer(sceneDefinition.Id, sceneSourceLayer.Id, sceneDestinationLayer);
        }
        if (transferGroup) changedScene |= sceneDefinition.Timeline.SetTrackTabGroup(track.Id, destinationGroupId);
        if (!changedScene) return;
        PushSceneTimelineUndo(sceneDefinition, timelineSnapshot, layerSnapshot);
        _timeline.RefreshTimeline();
        RebuildSceneComposition();
        UpdateInspector();
    }

    internal static int ResolveSceneLayerDestinationIndex(
        int sourceIndex,
        int targetIndex,
        TimelineLayerDropPlacement placement,
        int layerCount)
    {
        if (layerCount <= 0
            || (uint)sourceIndex >= layerCount
            || (uint)targetIndex >= layerCount
            || sourceIndex == targetIndex
            || placement is not TimelineLayerDropPlacement.Before and not TimelineLayerDropPlacement.After)
        {
            return -1;
        }

        var insertionIndex = placement == TimelineLayerDropPlacement.Before
            ? targetIndex
            : targetIndex + 1;
        if (sourceIndex < insertionIndex) insertionIndex--;
        return Math.Clamp(insertionIndex, 0, layerCount - 1);
    }

    private static bool MoveTimelineDrawingLayer(
        VectorScene drawingScene,
        string sourceLayerId,
        string targetLayerId,
        TimelineLayerDropPlacement placement,
        bool moveOutOfMask = false)
    {
        var sourceLayer = Array.IndexOf(drawingScene.LayerIds, sourceLayerId);
        var targetLayer = Array.IndexOf(drawingScene.LayerIds, targetLayerId);
        if (sourceLayer < 0 || targetLayer < 0 || sourceLayer == targetLayer) return false;
        var changed = moveOutOfMask && drawingScene.MoveLayerOutOfMask(sourceLayer);

        sourceLayer = Array.IndexOf(drawingScene.LayerIds, sourceLayerId);
        targetLayer = Array.IndexOf(drawingScene.LayerIds, targetLayerId);
        if (sourceLayer < 0 || targetLayer < 0) return changed;
        if (drawingScene.IsLayerDescendantOf(targetLayer, sourceLayer)) return changed;

        var requestedParent = placement == TimelineLayerDropPlacement.Inside
            ? targetLayer
            : drawingScene.GetLayerParentIndex(targetLayer);
        if (!drawingScene.CanSetLayerParent(sourceLayer, requestedParent)) return changed;

        changed |= drawingScene.SetLayerParent(sourceLayer, requestedParent);
        sourceLayer = Array.IndexOf(drawingScene.LayerIds, sourceLayerId);
        targetLayer = Array.IndexOf(drawingScene.LayerIds, targetLayerId);
        if (sourceLayer < 0 || targetLayer < 0) return changed;
        changed |= placement == TimelineLayerDropPlacement.Before
            ? drawingScene.MoveLayerBefore(sourceLayer, targetLayer)
            : drawingScene.MoveLayerAfter(sourceLayer, targetLayer);
        return changed;
    }

    private static bool LinkTimelineMaskLayers(VectorScene drawingScene, string sourceLayerId, string targetLayerId)
    {
        var sourceLayer = Array.IndexOf(drawingScene.LayerIds, sourceLayerId);
        var targetLayer = Array.IndexOf(drawingScene.LayerIds, targetLayerId);
        if (sourceLayer < 0 || targetLayer < 0) return false;

        var sourceKind = drawingScene.GetLayerKind(sourceLayer);
        var targetKind = drawingScene.GetLayerKind(targetLayer);
        var sourceIsMask = sourceKind == DrawingLayerKind.Mask && targetKind == DrawingLayerKind.Drawing;
        var targetIsMask = sourceKind == DrawingLayerKind.Drawing && targetKind == DrawingLayerKind.Mask;
        if (!sourceIsMask && !targetIsMask) return false;

        var maskLayerId = sourceIsMask ? sourceLayerId : targetLayerId;
        var contentLayerId = sourceIsMask ? targetLayerId : sourceLayerId;
        var maskLayer = Array.IndexOf(drawingScene.LayerIds, maskLayerId);
        var contentLayer = Array.IndexOf(drawingScene.LayerIds, contentLayerId);
        if (maskLayer < 0 || contentLayer < 0) return false;

        var changed = sourceIsMask
            ? drawingScene.ClearMaskLayerLinks(maskLayer)
            : drawingScene.ClearLayerMask(contentLayer);
        maskLayer = Array.IndexOf(drawingScene.LayerIds, maskLayerId);
        contentLayer = Array.IndexOf(drawingScene.LayerIds, contentLayerId);
        if (maskLayer < 0 || contentLayer < 0) return changed;

        var requestedParent = sourceIsMask
            ? drawingScene.GetLayerParentIndex(contentLayer)
            : drawingScene.GetLayerParentIndex(maskLayer);
        changed |= drawingScene.SetLayerParent(sourceIsMask ? maskLayer : contentLayer, requestedParent);

        maskLayer = Array.IndexOf(drawingScene.LayerIds, maskLayerId);
        contentLayer = Array.IndexOf(drawingScene.LayerIds, contentLayerId);
        if (maskLayer < 0 || contentLayer < 0) return changed;
        changed |= sourceIsMask
            ? drawingScene.MoveLayerBefore(maskLayer, contentLayer)
            : drawingScene.MoveLayerAfter(contentLayer, maskLayer);

        maskLayer = Array.IndexOf(drawingScene.LayerIds, maskLayerId);
        contentLayer = Array.IndexOf(drawingScene.LayerIds, contentLayerId);
        return maskLayer >= 0 && contentLayer >= 0 && (drawingScene.SetLayerMask(contentLayer, maskLayer) || changed);
    }

    private IReadOnlyList<string> SelectedTimelineLayerTargetIds()
    {
        var selected = _timeline.SelectedLayerTargetIds;
        if (selected.Count > 0) return selected;
        var active = _timeline.Context.Timeline.FindTrack(_timeline.ActiveTrackId ?? "");
        return active is null ? [] : [active.TargetId];
    }

    private void RefreshLayerBlendModePanel()
    {
        RefreshLayerBlendModePanel(_layerBlendModePanel);
        RefreshLayerBlendModePanel(_documentInfoPanel.LayerPanel);
    }

    private void RefreshLayerBlendModePanel(LayerBlendModePanel panel)
    {
        var context = _timeline.Context;
        var activeTargetId = _timeline.BoundTimeline.FindTrack(_timeline.ActiveTrackId ?? "")?.TargetId;
        if (string.IsNullOrWhiteSpace(activeTargetId))
        {
            panel.ClearLayer();
            return;
        }

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is not null)
        {
            var layer = Array.IndexOf(drawingScene.LayerIds, activeTargetId);
            if ((uint)layer < drawingScene.LayerCount && layer < drawingScene.LayerBlendModes.Length)
            {
                panel.SetLayer(drawingScene.LayerNames[layer], drawingScene.LayerBlendModes[layer], drawingScene.GetLayerColor(layer));
                return;
            }
        }
        else if (context is SceneDefinition sceneDefinition
            && sceneDefinition.FindLayer(activeTargetId) is { } sceneLayer)
        {
            panel.SetLayer(sceneLayer.Name, sceneLayer.BlendMode, Color.FromArgb(sceneLayer.ColorArgb));
            return;
        }

        panel.ClearLayer();
    }

    private void ApplySelectedLayerBlendMode(LayerBlendMode blendMode)
    {
        if (IsShotDirectorContext()) return;
        if (!Enum.IsDefined(blendMode)) return;
        var context = _timeline.Context;
        var targetIds = SelectedTimelineLayerTargetIds();
        if (targetIds.Count == 0) return;

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is not null)
        {
            var layers = targetIds
                .Select(targetId => Array.IndexOf(drawingScene.LayerIds, targetId))
                .Where(layer => layer >= 0)
                .Distinct()
                .ToArray();
            if (layers.Length == 0) return;

            var snapshot = drawingScene.CreateSnapshot();
            var changed = false;
            foreach (var layer in layers) changed |= drawingScene.SetLayerBlendMode(layer, blendMode);
            if (!changed)
            {
                RefreshLayerBlendModePanel();
                return;
            }

            PushUndoSnapshot(snapshot);
            _timeline.Invalidate();
            if (context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
            _hierarchyPanel.RefreshScene();
            RefreshLayerBlendModePanel();
            _stage.Invalidate();
            return;
        }

        if (context is not SceneDefinition sceneDefinition) return;
        var layerIds = targetIds
            .Where(targetId => sceneDefinition.FindLayer(targetId) is not null)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (layerIds.Length == 0) return;

        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        var sceneChanged = false;
        foreach (var layerId in layerIds)
        {
            sceneChanged |= _project.TrySetSceneLayerBlendMode(sceneDefinition.Id, layerId, blendMode);
        }
        if (!sceneChanged)
        {
            RefreshLayerBlendModePanel();
            return;
        }

        PushSceneTimelineUndo(sceneDefinition, timelineSnapshot, layerSnapshot);
        RebuildSceneComposition();
        _timeline.Invalidate();
        RefreshLayerBlendModePanel();
        _stage.Invalidate();
    }

    private void RemoveTimelineLayers()
    {
        var context = _timeline.Context;
        var targetIds = _timeline.SelectedRemovableLayerTargetIds;
        if (targetIds.Count == 0) return;

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is not null)
        {
            var removal = drawingScene.ResolveLayerRemovalIndices(targetIds);
            if (!ConfirmTimelineLayerRemoval(removal.Length, drawingScene.LayerCount)) return;

            var sceneSnapshot = drawingScene.CreateSnapshot();
            DrawingObjectInstanceDefinition[]? instanceSnapshot = null;
            bool changed;
            if (context is DrawingObjectDefinition drawingObject)
            {
                instanceSnapshot = drawingObject.CreateInstanceSnapshot();
                changed = _project.TryRemoveDrawingObjectLayers(drawingObject.Id, targetIds);
            }
            else
            {
                changed = drawingScene.RemoveLayers(targetIds);
            }
            if (!changed) return;

            PushUndoSnapshot(sceneSnapshot, context as DrawingObjectDefinition, instanceSnapshot);
            ClearSelection();
            _timeline.RefreshTimeline();
            _timeline.SelectModelActiveTrack();
            RebuildDrawingObjectUnderlay();
            _hierarchyPanel.RefreshScene();
            UpdateInspector();
            _stage.Invalidate();
            return;
        }

        if (context is not SceneDefinition sceneDefinition) return;
        var sceneRemovalCount = targetIds
            .Distinct(StringComparer.Ordinal)
            .Count(targetId => sceneDefinition.FindLayer(targetId) is not null);
        var shotIds = targetIds
            .Where(targetId => sceneDefinition.FindShot(targetId) is { } shot && IsSceneShotAllowed(shot))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (!ConfirmTimelineLayerRemoval(sceneRemovalCount, sceneDefinition.Layers.Count, shotIds.Length)) return;

        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        var sceneInstanceSnapshot = sceneDefinition.CreateInstanceSnapshot();
        var shotSnapshot = sceneDefinition.CreateShotSnapshot();
        var selectionSnapshot = _timeline.CaptureSelectionSnapshot();
        if (sceneRemovalCount > 0 && !_project.TryRemoveSceneLayers(sceneDefinition.Id, targetIds)) return;
        foreach (var shotId in shotIds) sceneDefinition.TryRemoveShot(shotId);
        if (shotIds.Contains(_activeShotId, StringComparer.Ordinal)) SetActiveShotState(sceneDefinition, "");

        PushSceneTimelineUndo(sceneDefinition, timelineSnapshot, layerSnapshot, sceneInstanceSnapshot,
            playheadFrame: _frame, timelineSelection: selectionSnapshot, shotSnapshot: shotSnapshot);
        ClearSelection();
        _timeline.RefreshTimeline();
        _timeline.SelectModelActiveTrack();
        RefreshShotDirector(force: true);
        RebuildSceneComposition();
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
    }

    private bool ConfirmTimelineLayerRemoval(int removalCount, int layerCount, int shotRemovalCount = 0)
    {
        if (removalCount + shotRemovalCount <= 0) return false;
        if (removalCount > 0 && removalCount >= layerCount)
        {
            ModernMessageDialog.Show(
                this,
                UiLocalization.T("At least one layer must remain."),
                UiLocalization.T("Delete Layers"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return false;
        }
        removalCount += shotRemovalCount;
        if (removalCount == 1) return true;

        var prompt = string.Format(
            UiLocalization.T("Delete {0} layers and all of their contents?"),
            removalCount);
        return ModernMessageDialog.Show(
            this,
            prompt,
            UiLocalization.T("Delete Layers"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private void ChooseTimelineLayerColor()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        var targetIds = SelectedTimelineLayerTargetIds();
        if (targetIds.Count == 0) return;

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        var activeTargetId = context.Timeline.FindTrack(_timeline.ActiveTrackId ?? "")?.TargetId;
        if (drawingScene is not null)
        {
            var layers = targetIds
                .Select(targetId => Array.IndexOf(drawingScene.LayerIds, targetId))
                .Where(layer => layer >= 0)
                .Distinct()
                .ToArray();
            if (layers.Length == 0) return;
            var activeLayer = string.IsNullOrWhiteSpace(activeTargetId)
                ? -1
                : Array.IndexOf(drawingScene.LayerIds, activeTargetId);
            var snapshot = drawingScene.CreateSnapshot();
            var drawingOriginalColors = layers.Select(drawingScene.GetLayerColor).Select(color => color.ToArgb()).ToArray();
            var drawingCurrentColor = drawingScene.GetLayerColor(activeLayer >= 0 && layers.Contains(activeLayer) ? activeLayer : layers[0]);
            using var picker = new LayerColorDialog(drawingCurrentColor);
            picker.ColorChanged += (_, _) =>
            {
                foreach (var layer in layers) drawingScene.SetLayerColor(layer, picker.Color);
                RefreshTimelineLayerDisplay(context);
            };
            if (picker.ShowDialog(this) != DialogResult.OK)
            {
                for (var index = 0; index < layers.Length; index++)
                    drawingScene.SetLayerColor(layers[index], Color.FromArgb(drawingOriginalColors[index]));
                RefreshTimelineLayerDisplay(context);
                return;
            }
            if (!layers.Select((layer, index) => drawingScene.GetLayerColor(layer).ToArgb() != drawingOriginalColors[index]).Any(changed => changed)) return;
            PushUndoSnapshot(snapshot);
            RefreshTimelineLayerDisplay(context);
            return;
        }

        if (context is not SceneDefinition sceneDefinition) return;
        var sceneLayerIds = targetIds
            .Where(targetId => sceneDefinition.FindLayer(targetId) is not null)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (sceneLayerIds.Length == 0) return;
        var activeSceneLayer = !string.IsNullOrWhiteSpace(activeTargetId)
            ? sceneDefinition.FindLayer(activeTargetId)
            : null;
        var current = activeSceneLayer is not null && sceneLayerIds.Contains(activeSceneLayer.Id, StringComparer.Ordinal)
            ? Color.FromArgb(activeSceneLayer.ColorArgb)
            : Color.FromArgb(sceneDefinition.FindLayer(sceneLayerIds[0])!.ColorArgb);
        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        var originalColors = sceneLayerIds.Select(layerId => sceneDefinition.FindLayer(layerId)!.ColorArgb).ToArray();
        using (var picker = new LayerColorDialog(current))
        {
            picker.ColorChanged += (_, _) =>
            {
                foreach (var layerId in sceneLayerIds) sceneDefinition.SetLayerColor(layerId, picker.Color);
                RefreshTimelineLayerDisplay(context);
            };
            if (picker.ShowDialog(this) != DialogResult.OK)
            {
                for (var index = 0; index < sceneLayerIds.Length; index++)
                    sceneDefinition.SetLayerColor(sceneLayerIds[index], Color.FromArgb(originalColors[index]));
                RefreshTimelineLayerDisplay(context);
                return;
            }
            var changed = sceneLayerIds
                .Select((layerId, index) => sceneDefinition.FindLayer(layerId)!.ColorArgb != originalColors[index])
                .Any(value => value);
            if (!changed) return;
            PushSceneTimelineUndo(sceneDefinition, timelineSnapshot, layerSnapshot);
        }
        RefreshTimelineLayerDisplay(context);
    }

    private void RefreshTimelineLayerDisplay(ITimelineContext context)
    {
        RefreshLayerBlendModePanel();
        _timeline.Invalidate();
        if (context is SceneDefinition) RebuildSceneComposition();
        else if (context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
        else RebuildOnionSkinPreview();
        RefreshStageLayerContentHighlight();
        _stage.Invalidate();
    }

    private void RenameTimelineLayer()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        var track = context.Timeline.FindTrack(_timeline.ActiveTrackId ?? "");
        if (track is null) return;

        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is not null)
        {
            var layer = Array.IndexOf(drawingScene.LayerIds, track.TargetId);
            if (layer < 0
                || !DrawingObjectNameDialog.TryAsk(this, "Rename Layer", "Layer name", drawingScene.LayerNames[layer], out var name))
            {
                return;
            }

            var snapshot = drawingScene.CreateSnapshot();
            if (!drawingScene.RenameLayer(layer, name)) return;
            PushUndoSnapshot(snapshot);
            _timeline.Invalidate();
            _hierarchyPanel.RefreshScene();
            UpdateInspector();
            return;
        }

        if (context is not SceneDefinition sceneDefinition || sceneDefinition.FindLayer(track.TargetId) is not { } sceneLayer) return;
        if (!DrawingObjectNameDialog.TryAsk(this, "Rename Layer", "Layer name", sceneLayer.Name, out var sceneName)) return;
        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        if (!_project.TryRenameSceneLayer(sceneDefinition.Id, sceneLayer.Id, sceneName)) return;
        PushSceneTimelineUndo(sceneDefinition, timelineSnapshot, layerSnapshot);
        _timeline.Invalidate();
        UpdateInspector();
    }

    private void ToggleTimelineLayerLock()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        if (drawingScene is null) return;
        var layers = SelectedTimelineLayerTargetIds()
            .Select(targetId => Array.IndexOf(drawingScene.LayerIds, targetId))
            .Where(layer => layer >= 0)
            .Distinct()
            .ToArray();
        if (layers.Length == 0) return;
        var activeTargetId = context.Timeline.FindTrack(_timeline.ActiveTrackId ?? "")?.TargetId;
        var activeLayer = string.IsNullOrWhiteSpace(activeTargetId)
            ? -1
            : Array.IndexOf(drawingScene.LayerIds, activeTargetId);
        var lockLayers = !drawingScene.LayerLocked[layers.Contains(activeLayer) ? activeLayer : layers[0]];

        var sceneDefinition = context as SceneDefinition;
        var sceneLayers = sceneDefinition?.CreateLayerSnapshot();
        var snapshot = drawingScene.CreateSnapshot();
        var changed = false;
        foreach (var layer in layers) changed |= drawingScene.SetLayerLocked(layer, lockLayers);
        if (!changed) return;
        if (sceneDefinition is not null)
        {
            PushSceneTimelineUndo(sceneDefinition, snapshot.Timeline!, layerSnapshot: sceneLayers);
            ClearSelection();
            RebuildSceneComposition();
        }
        else
        {
            PushUndoSnapshot(snapshot);
            ClearInactiveSelection();
        }
        _timeline.Invalidate();
        if (context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
        else RebuildOnionSkinPreview();
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        RefreshToolButtons();
        _stage.Invalidate();
    }

    /// <summary>
    /// Locks every layer except the selected ones, the lock-side counterpart of solo visibility.
    /// </summary>
    private void SoloUnlockSelectedTimelineLayers()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        if (drawingScene is null || drawingScene.LayerCount == 0) return;
        var selectedLayers = SelectedTimelineLayerTargetIds()
            .Select(targetId => Array.IndexOf(drawingScene.LayerIds, targetId))
            .Where(layer => layer >= 0)
            .Distinct()
            .ToArray();
        if (selectedLayers.Length == 0) return;

        var sceneDefinition = context as SceneDefinition;
        var sceneLayers = sceneDefinition?.CreateLayerSnapshot();
        var snapshot = drawingScene.CreateSnapshot();
        var unlockedLayers = new HashSet<int>(selectedLayers);
        // Parent folders stay unlocked too; locking an ancestor would keep the selected child locked.
        foreach (var layer in selectedLayers)
        {
            var parent = drawingScene.GetLayerParentIndex(layer);
            for (var hop = 0; parent >= 0 && hop < drawingScene.LayerCount; hop++)
            {
                if (!unlockedLayers.Add(parent)) break;
                parent = drawingScene.GetLayerParentIndex(parent);
            }
        }

        var changed = false;
        for (var layer = 0; layer < drawingScene.LayerCount; layer++)
        {
            changed |= drawingScene.SetLayerLocked(layer, !unlockedLayers.Contains(layer));
        }

        if (!changed) return;
        if (sceneDefinition is not null)
        {
            PushSceneTimelineUndo(sceneDefinition, snapshot.Timeline!, layerSnapshot: sceneLayers);
            ClearSelection();
            RebuildSceneComposition();
        }
        else
        {
            PushUndoSnapshot(snapshot);
            ClearInactiveSelection();
        }

        _timeline.Invalidate();
        if (context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
        else RebuildOnionSkinPreview();
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        RefreshToolButtons();
        _stage.Invalidate();
    }

    private void ToggleAllTimelineLayerVisibility()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is not null)
        {
            var layers = Enumerable.Range(0, drawingScene.LayerCount).ToArray();
            if (layers.Length == 0) return;

            var drawingObject = context as DrawingObjectDefinition;
            var showLayers = layers.Any(layer => !drawingScene.LayerVisible[layer])
                || drawingObject?.Instances.Any(instance => !instance.Visible) == true;
            var snapshot = drawingScene.CreateSnapshot();
            var instanceSnapshot = drawingObject?.CreateInstanceSnapshot();
            var changed = false;
            foreach (var layer in layers) changed |= drawingScene.SetLayerVisible(layer, showLayers);
            if (drawingObject is not null)
            {
                foreach (var instance in drawingObject.Instances)
                {
                    if (instance.Visible == showLayers) continue;
                    instance.Visible = showLayers;
                    changed = true;
                }
            }

            if (!changed) return;
            PushUndoSnapshot(snapshot, drawingObject, instanceSnapshot);
            ClearInactiveSelection();
            RefreshTimelineLayerDisplay(context);
            _hierarchyPanel.RefreshScene();
            UpdateInspector();
            return;
        }

        if (context is not SceneDefinition sceneDefinition || sceneDefinition.Layers.Count == 0) return;
        var showSceneLayers = sceneDefinition.Layers.Any(layer => !layer.Visible);
        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        var sceneChanged = false;
        foreach (var layer in sceneDefinition.Layers)
        {
            sceneChanged |= sceneDefinition.SetLayerVisible(layer.Id, showSceneLayers);
        }

        if (!sceneChanged) return;
        PushSceneTimelineUndo(sceneDefinition, timelineSnapshot, layerSnapshot);
        ClearInactiveSelection();
        RefreshTimelineLayerDisplay(context);
        UpdateInspector();
    }

    private void ToggleAllTimelineLayerLocks()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        if (drawingScene is null || drawingScene.LayerCount == 0) return;

        var layers = Enumerable.Range(0, drawingScene.LayerCount).ToArray();
        var lockLayers = layers.Any(layer => !drawingScene.LayerLocked[layer]);
        var sceneDefinition = context as SceneDefinition;
        var sceneLayers = sceneDefinition?.CreateLayerSnapshot();
        var snapshot = drawingScene.CreateSnapshot();
        var changed = false;
        foreach (var layer in layers) changed |= drawingScene.SetLayerLocked(layer, lockLayers);
        if (!changed) return;

        if (sceneDefinition is not null)
        {
            PushSceneTimelineUndo(sceneDefinition, snapshot.Timeline!, layerSnapshot: sceneLayers);
            ClearSelection();
            RebuildSceneComposition();
        }
        else
        {
            PushUndoSnapshot(snapshot);
            ClearInactiveSelection();
        }
        _timeline.Invalidate();
        if (context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
        else RebuildOnionSkinPreview();
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        RefreshToolButtons();
        _stage.Invalidate();
    }

    private void ToggleTimelineLayerOutline()
    {
        if (IsShotDirectorContext()) return;
        SetTimelineLayerOutline(SelectedTimelineLayerTargetIds(), outline: null);
    }

    private void ToggleAllTimelineLayerOutlines()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        var targetIds = context switch
        {
            VectorScene vectorScene => vectorScene.LayerIds,
            DrawingObjectDefinition drawingObject => drawingObject.Scene.LayerIds,
            SceneDefinition sceneDefinition => sceneDefinition.Layers.Select(layer => layer.Id).ToArray(),
            _ => []
        };
        SetTimelineLayerOutline(targetIds, outline: null);
    }

    private void SetTimelineLayerOutline(IReadOnlyList<string> targetIds, bool? outline)
    {
        if (targetIds.Count == 0) return;
        var context = _timeline.Context;
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is not null)
        {
            var layers = targetIds
                .Select(targetId => Array.IndexOf(drawingScene.LayerIds, targetId))
                .Where(layer => layer >= 0)
                .Distinct()
                .ToArray();
            if (layers.Length == 0) return;
            var activeTargetId = context.Timeline.FindTrack(_timeline.ActiveTrackId ?? "")?.TargetId;
            var activeLayer = string.IsNullOrWhiteSpace(activeTargetId)
                ? layers[0]
                : Array.IndexOf(drawingScene.LayerIds, activeTargetId);
            if (!layers.Contains(activeLayer)) activeLayer = layers[0];
            var next = outline ?? !drawingScene.LayerOutline[activeLayer];
            if (targetIds.Count == drawingScene.LayerCount) next = outline ?? layers.Any(layer => !drawingScene.LayerOutline[layer]);

            var snapshot = drawingScene.CreateSnapshot();
            var changed = false;
            foreach (var layer in layers) changed |= drawingScene.SetLayerOutline(layer, next);
            if (!changed) return;
            PushUndoSnapshot(snapshot);
            RefreshTimelineLayerDisplay(context);
            return;
        }

        if (context is not SceneDefinition sceneDefinition) return;
        var layerIds = targetIds
            .Where(targetId => sceneDefinition.FindLayer(targetId) is not null)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (layerIds.Length == 0) return;
        var activeSceneTargetId = context.Timeline.FindTrack(_timeline.ActiveTrackId ?? "")?.TargetId;
        var activeSceneLayer = !string.IsNullOrWhiteSpace(activeSceneTargetId)
            ? sceneDefinition.FindLayer(activeSceneTargetId)
            : null;
        activeSceneLayer ??= sceneDefinition.FindLayer(layerIds[0]);
        var sceneNext = outline ?? !(activeSceneLayer?.Outline == true);
        if (layerIds.Length == sceneDefinition.Layers.Count)
        {
            sceneNext = outline ?? layerIds.Any(layerId => sceneDefinition.FindLayer(layerId)?.Outline != true);
        }

        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        var sceneChanged = false;
        foreach (var layerId in layerIds) sceneChanged |= sceneDefinition.SetLayerOutline(layerId, sceneNext);
        if (!sceneChanged) return;
        PushSceneTimelineUndo(sceneDefinition, timelineSnapshot, layerSnapshot);
        RefreshTimelineLayerDisplay(context);
    }

    private VectorScene? TimelineOnionSkinDrawingScene() => _timeline.Context switch
    {
        VectorScene vectorScene => vectorScene,
        DrawingObjectDefinition drawingObject => drawingObject.Scene,
        _ => null
    };

    private void ToggleTimelineOnionSkin()
    {
        if (TimelineOnionSkinDrawingScene() is { } drawingScene)
        {
            var snapshot = drawingScene.CreateSnapshot();
            if (!drawingScene.ToggleOnionSkin()) return;
            PushUndoSnapshot(snapshot);
        }
        else if (_timeline.Context is SceneDefinition sceneDefinition)
        {
            var previousState = sceneDefinition.CreateOnionSkinState();
            if (!sceneDefinition.ToggleOnionSkin()) return;
            PushSceneOnionSkinUndo(sceneDefinition, previousState);
        }
        else
        {
            return;
        }

        RebuildOnionSkinPreview();
        _timeline.RefreshOnionSkinControls();
        _stage.Invalidate();
        RebuildMotionTrackPreview();
        _timeline.RefreshMotionTrackControls();
    }

    private void SetTimelineOnionSkinRange(int previousFrames, int nextFrames)
    {
        if (TimelineOnionSkinDrawingScene() is { } drawingScene)
        {
            var enableOnionSkin = !drawingScene.OnionSkinEnabled
                && (previousFrames > 0 || nextFrames > 0);
            var session = _onionSkinRangeEditSession;
            var snapshot = session is null || !ReferenceEquals(session.Scene, drawingScene)
                ? drawingScene.CreateSnapshot()
                : null;
            var rangeChanged = drawingScene.SetOnionSkinRange(previousFrames, nextFrames);
            if (!rangeChanged && !enableOnionSkin) return;
            if (enableOnionSkin) drawingScene.SetOnionSkinEnabled(true);
            if (session is not null && ReferenceEquals(session.Scene, drawingScene)) session.Changed = true;
            else if (snapshot is not null) PushUndoSnapshot(snapshot);
        }
        else if (_timeline.Context is SceneDefinition sceneDefinition)
        {
            var enableOnionSkin = !sceneDefinition.OnionSkinEnabled
                && (previousFrames > 0 || nextFrames > 0);
            var session = _sceneOnionSkinRangeEditSession;
            var previousState = session is null || !ReferenceEquals(session.Scene, sceneDefinition)
                ? sceneDefinition.CreateOnionSkinState()
                : (SceneOnionSkinState?)null;
            var rangeChanged = sceneDefinition.SetOnionSkinRange(previousFrames, nextFrames);
            if (!rangeChanged && !enableOnionSkin) return;
            if (enableOnionSkin) sceneDefinition.SetOnionSkinEnabled(true);
            var rangeDragActive = session is not null && ReferenceEquals(session.Scene, sceneDefinition);
            if (rangeDragActive) session!.Changed = true;
            else if (previousState is { } state) PushSceneOnionSkinUndo(sceneDefinition, state);

            // A scene preview re-composes every neighbouring frame, so while the
            // range handle is being dragged only the handles and headers follow;
            // completing the drag rebuilds the preview once.
            if (rangeDragActive)
            {
                _timeline.RefreshOnionSkinControls();
                _stage.Invalidate();
                return;
            }
        }
        else
        {
            return;
        }

        RebuildOnionSkinPreview();
        _timeline.RefreshOnionSkinControls();
        _stage.Invalidate();
        RebuildMotionTrackPreview();
        _timeline.RefreshMotionTrackControls();
    }

    private void BeginTimelineOnionSkinRangeEdit()
    {
        if (TimelineOnionSkinDrawingScene() is { } drawingScene)
        {
            if (_onionSkinRangeEditSession is not null) return;
            _onionSkinRangeEditSession = new OnionSkinRangeEditSession
            {
                Scene = drawingScene,
                Snapshot = drawingScene.CreateSnapshot()
            };
            return;
        }

        if (_sceneOnionSkinRangeEditSession is not null) return;
        if (_timeline.Context is not SceneDefinition sceneDefinition) return;
        _sceneOnionSkinRangeEditSession = new SceneOnionSkinRangeEditSession
        {
            Scene = sceneDefinition,
            Snapshot = sceneDefinition.CreateOnionSkinState()
        };
    }

    private void CompleteTimelineOnionSkinRangeEdit()
    {
        var session = _onionSkinRangeEditSession;
        _onionSkinRangeEditSession = null;
        if (session is not null && session.Changed) PushUndoSnapshot(session.Snapshot);

        var sceneSession = _sceneOnionSkinRangeEditSession;
        _sceneOnionSkinRangeEditSession = null;
        if (sceneSession is not null && sceneSession.Changed)
        {
            PushSceneOnionSkinUndo(sceneSession.Scene, sceneSession.Snapshot);
            RebuildOnionSkinPreview();
            _stage.Invalidate();
        }
    }

    private void CancelTimelineOnionSkinRangeEdit()
    {
        var session = _onionSkinRangeEditSession;
        _onionSkinRangeEditSession = null;
        if (session is not null && session.Changed)
        {
            session.Scene.RestoreSnapshot(session.Snapshot);
            RebuildOnionSkinPreview();
            _timeline.RefreshOnionSkinControls();
            _stage.Invalidate();
        }

        var sceneSession = _sceneOnionSkinRangeEditSession;
        _sceneOnionSkinRangeEditSession = null;
        if (sceneSession is null || !sceneSession.Changed) return;

        sceneSession.Scene.RestoreOnionSkinState(sceneSession.Snapshot);
        RebuildOnionSkinPreview();
        _timeline.RefreshOnionSkinControls();
        _stage.Invalidate();
    }

    private static int TrackIndex(AnimationTimeline timeline, string? trackId)
    {
        if (string.IsNullOrWhiteSpace(trackId)) return -1;
        for (var index = 0; index < timeline.Tracks.Count; index++)
        {
            if (string.Equals(timeline.Tracks[index].Id, trackId, StringComparison.Ordinal)) return index;
        }

        return -1;
    }

    private static void EnsureTimelineFrameExists(AnimationTimeline timeline, int frame)
    {
        if (frame < 0) return;
        using var batchUpdate = timeline.BeginBatchUpdate();
        foreach (var track in timeline.Tracks)
        {
            if (track.Duration <= frame) timeline.SetTrackDuration(track.Id, frame + 1);
        }
    }

    internal static void EnsureTimelineCellFramesExist(
        AnimationTimeline timeline,
        IEnumerable<TimelineFrameCell> cells,
        int trailingFrames = 0)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(cells);
        trailingFrames = Math.Max(0, trailingFrames);
        using var batchUpdate = timeline.BeginBatchUpdate();
        foreach (var group in cells
                     .Where(cell => cell.Frame >= 0)
                     .GroupBy(cell => cell.TrackId, StringComparer.Ordinal))
        {
            var track = timeline.FindTrack(group.Key);
            if (track is null) continue;
            var lastFrame = group.Max(cell => cell.Frame);
            var requiredDuration = lastFrame >= int.MaxValue - trailingFrames
                ? int.MaxValue
                : lastFrame + trailingFrames + 1;
            if (track.Duration < requiredDuration) timeline.SetTrackDuration(track.Id, requiredDuration);
        }
    }

    private bool EnsureTimelineCellFramesExistForContext(
        ITimelineContext context,
        AnimationTimeline timeline,
        IEnumerable<TimelineFrameCell> cells,
        int trailingFrames = 0)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(cells);
        trailingFrames = Math.Max(0, trailingFrames);
        var maskChanged = false;
        using var batchUpdate = timeline.BeginBatchUpdate();
        foreach (var group in cells
                     .Where(cell => cell.Frame >= 0)
                     .GroupBy(cell => cell.TrackId, StringComparer.Ordinal))
        {
            var track = timeline.FindTrack(group.Key);
            if (track is null) continue;
            var lastFrame = group.Max(cell => cell.Frame);
            var requiredDuration = lastFrame >= int.MaxValue - trailingFrames
                ? int.MaxValue
                : lastFrame + trailingFrames + 1;
            if (track.Duration >= requiredDuration) continue;

            if (context is SceneDefinition sceneDefinition
                && IsSceneMaskTrack(sceneDefinition, track))
            {
                maskChanged |= _project.TryInsertSceneMaskTimelineFrame(
                    sceneDefinition.Id,
                    track.TargetId,
                    track.Duration,
                    requiredDuration - track.Duration);
                continue;
            }

            timeline.SetTrackDuration(track.Id, requiredDuration);
        }

        return maskChanged;
    }

    private void AddTimelineLayer()
    {
        if (IsShotDirectorContext())
        {
            AddSceneShot();
            return;
        }
        var context = _timeline.Context;
        if (context.Timeline.ActiveTabGroupId == AnimationTimeline.TerrainTabGroupId
            && CanOfferRandomFractureCollisionTerrain())
        {
            AddRandomFractureCollisionTerrain();
            return;
        }
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };

        if (drawingScene is not null)
        {
            var snapshot = drawingScene.CreateSnapshot();
            var timelineSelection = _timeline.CaptureSelectionSnapshot();
            var targetLayerId = _timeline.ActiveTrackId is not null
                ? drawingScene.LayerIds[drawingScene.ActiveLayer] : null;
            var targetGroupId = targetLayerId is not null
                ? drawingScene.Timeline.FindTrackByTargetId(targetLayerId)?.TabGroupId : null;
            var addedLayer = drawingScene.AddLayer();
            var addedLayerId = drawingScene.LayerIds[addedLayer];
            if (targetGroupId is not null
                && drawingScene.Timeline.FindTrackByTargetId(addedLayerId) is { } addedTrack)
            {
                drawingScene.Timeline.SetTrackTabGroup(addedTrack.Id, targetGroupId);
            }
            if (targetLayerId is not null)
            {
                MoveTimelineDrawingLayer(drawingScene, addedLayerId, targetLayerId,
                    TimelineLayerDropPlacement.Before, moveOutOfMask: false);
            }
            PushUndoSnapshot(snapshot, playheadFrame: _frame, timelineSelection: timelineSelection);
            _timeline.RefreshTimeline();
            _timeline.SelectModelActiveTrack(clearFrameSelection: true);
            if (context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
            _hierarchyPanel.RefreshScene();
            UpdateInspector();
            _stage.Invalidate();
            return;
        }

        if (context is not SceneDefinition sceneDefinition) return;
        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        var shotSnapshot = sceneDefinition.CreateShotSnapshot();
        var selectionSnapshot = _timeline.CaptureSelectionSnapshot();
        var targetSceneLayer = _timeline.ActiveTrackId is not null
            ? sceneDefinition.FindLayer(sceneDefinition.ActiveLayerId) : null;
        var targetSceneLayerId = targetSceneLayer is { MaskLayerId.Length: > 0 }
            ? targetSceneLayer.MaskLayerId : targetSceneLayer?.Id;
        var targetSceneGroupId = targetSceneLayerId is not null
            ? sceneDefinition.Timeline.FindTrackByTargetId(targetSceneLayerId)?.TabGroupId : null;
        if (!_project.TryAddSceneLayer(sceneDefinition.Id, out var addedSceneLayer)
            || addedSceneLayer is null) return;
        if (targetSceneGroupId is not null
            && sceneDefinition.Timeline.FindTrackByTargetId(addedSceneLayer.Id) is { } addedSceneTrack)
        {
            sceneDefinition.Timeline.SetTrackTabGroup(addedSceneTrack.Id, targetSceneGroupId);
        }
        var targetSceneLayerIndex = sceneDefinition.Layers.ToList()
            .FindIndex(layer => layer.Id == targetSceneLayerId);
        if (targetSceneLayer?.Kind == SceneLayerKind.Folder)
        {
            _project.TryMoveSceneFolderLayerBlock(sceneDefinition.Id, addedSceneLayer.Id, targetSceneLayer.Id,
                after: false, inside: true);
        }
        else if (targetSceneLayerIndex >= 0)
        {
            _project.TryMoveSceneLayer(sceneDefinition.Id, addedSceneLayer.Id, targetSceneLayerIndex);
        }

        // A layer created while a shot is active joins that shot, inside the same undo entry.
        AssignActiveLayerToActiveShot(sceneDefinition);
        PushSceneTimelineUndo(
            sceneDefinition,
            timelineSnapshot,
            layerSnapshot,
            playheadFrame: _frame,
            timelineSelection: selectionSnapshot,
            shotSnapshot: shotSnapshot);
        _timeline.RefreshTimeline();
        _timeline.SelectModelActiveTrack(clearFrameSelection: true);
        RebuildSceneComposition();
        UpdateInspector();
        _stage.Invalidate();
    }

    private void AddTimelineFolderLayer()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        if (context is SceneDefinition scene)
        {
            var layerId = _timeline.ActiveTrackId is { } trackId ? scene.Timeline.FindTrack(trackId)?.TargetId : null;
            var timelineBefore = scene.Timeline.CreateSnapshot();
            var layersBefore = scene.CreateLayerSnapshot();
            var selectionBefore = _timeline.CaptureSelectionSnapshot();
            if (!_project.TryAddSceneFolderLayer(scene.Id, layerId)) return;
            PushSceneTimelineUndo(scene, timelineBefore, layersBefore, playheadFrame: _frame,
                timelineSelection: selectionBefore);
            _timeline.RefreshTimeline();
            _timeline.SelectModelActiveTrack(clearFrameSelection: true);
            RebuildSceneComposition();
            UpdateInspector();
            _stage.Invalidate();
            return;
        }
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is null) return;

        var snapshot = drawingScene.CreateSnapshot();
        var timelineSelection = _timeline.CaptureSelectionSnapshot();
        drawingScene.AddFolderLayer();
        PushUndoSnapshot(snapshot, playheadFrame: _frame, timelineSelection: timelineSelection);
        _timeline.RefreshTimeline();
        _timeline.SelectModelActiveTrack(clearFrameSelection: true);
        if (context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
    }

    private void AddTimelineMaskLayer()
    {
        if (IsShotDirectorContext()) return;
        var context = _timeline.Context;
        var drawingScene = context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            _ => null
        };
        if (drawingScene is not null)
        {
            var snapshot = drawingScene.CreateSnapshot();
            var drawingSelection = _timeline.CaptureSelectionSnapshot();
            drawingScene.AddMaskLayer();
            PushUndoSnapshot(snapshot, playheadFrame: _frame, timelineSelection: drawingSelection);
            _timeline.RefreshTimeline();
            _timeline.SelectModelActiveTrack(clearFrameSelection: true);
            if (context is DrawingObjectDefinition) RebuildDrawingObjectUnderlay();
            _hierarchyPanel.RefreshScene();
            UpdateInspector();
            _stage.Invalidate();
            return;
        }

        if (context is not SceneDefinition sceneDefinition
            || sceneDefinition.FindLayer(sceneDefinition.ActiveLayerId) is not
            {
                Kind: SceneLayerKind.Content,
                MaskLayerId: ""
            } contentLayer)
        {
            return;
        }

        var timelineSnapshot = sceneDefinition.Timeline.CreateSnapshot();
        var layerSnapshot = sceneDefinition.CreateLayerSnapshot();
        var shotSnapshot = sceneDefinition.CreateShotSnapshot();
        var timelineSelection = _timeline.CaptureSelectionSnapshot();
        if (!_project.TryAddSceneMaskLayer(
                sceneDefinition.Id,
                contentLayer.Id,
                out var maskLayer)
            || maskLayer?.MaskScene is not { } maskScene)
        {
            return;
        }

        AssignActiveLayerToActiveShot(sceneDefinition);
        PushSceneTimelineUndo(
            sceneDefinition,
            timelineSnapshot,
            layerSnapshot,
            playheadFrame: _frame,
            timelineSelection: timelineSelection,
            shotSnapshot: shotSnapshot);
        _timeline.RefreshTimeline();
        _timeline.SelectModelActiveTrack(clearFrameSelection: true);
        if (!ReferenceEquals(_scene, maskScene)) HandleSceneLayerEditingContextChanged();
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
    }

    private enum TimelineEditKind
    {
        InsertFrame,
        RemoveFrame,
        InsertKeyframe,
        InsertBlankKeyframe,
        ConvertToKeyframe,
        ConvertToBlankKeyframe,
        ClearFrames,
        ClearKeyframe
    }

    private bool ActivateDrawingShortcut(ToolMode tool)
    {
        if (tool == ToolMode.Transform && IsScene3DView()) tool = ToolMode.Transform3D;
        if (!CanActivateTool(tool)) return false;
        ActivateTool(tool);
        return true;
    }

    private bool TryActivateConfiguredToolShortcut(Keys keyData)
    {
        var profile = ShortcutProfiles.ResolveProfile(
            _applicationSettings.ActiveShortcutProfileId,
            _applicationSettings.CustomShortcutProfiles);
        if (ToolShortcutMap.IsVaultShortcut(profile, keyData))
        {
            ToggleVaultDrawer();
            return true;
        }

        var tool = ToolShortcutMap.ResolveTool(
            profile,
            keyData,
            _selectionToolGroup.ActiveTool,
            _activeShapeTool,
            _activeLineTool,
            _activeBrushTool,
            _paintToolGroup.ActiveTool);
        return tool is { } selected && ActivateDrawingShortcut(selected);
    }

    private bool AdjustFreehandWidth(bool increase)
    {
        if (!IsFreehandTool(_tool)) return false;
        var current = Math.Max(VectorUnits.MinimumStrokePoints, _materialEditor.StrokeWidth);
        var next = increase ? current * 1.25f : current / 1.25f;
        _materialEditor.StrokeWidth = Math.Clamp(next, VectorUnits.MinimumStrokePoints, 32f);
        return true;
    }

    private bool HandleBlender3DShortcut(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        var control = (keyData & Keys.Control) == Keys.Control;
        switch (key)
        {
            case Keys.NumPad1:
                _stage.SetReferenceCameraOrientation(
                    control ? MathF.PI : 0,
                    0,
                    ReferenceCameraMotion.Animated);
                UpdateStatusBar();
                return true;
            case Keys.NumPad3:
                _stage.SetReferenceCameraOrientation(
                    control ? -MathF.PI / 2f : MathF.PI / 2f,
                    0,
                    ReferenceCameraMotion.Animated);
                UpdateStatusBar();
                return true;
            case Keys.NumPad7:
                _stage.SetReferenceCameraOrientation(
                    0,
                    control ? -1.5f : 1.5f,
                    ReferenceCameraMotion.Animated);
                UpdateStatusBar();
                return true;
            case Keys.NumPad5:
                ToggleActiveSceneProjection();
                return true;
            case Keys.Home:
                _stage.ResetReferenceCameraView(ReferenceCameraMotion.Animated);
                UpdateStatusBar();
                return true;
            default:
                return false;
        }
    }

    private void ToggleActiveSceneProjection()
    {
        if (!_applicationSettings.Experimental3DEnabled) return;
        if (!IsSceneWorkspaceSelected || !IsSceneCompositionContext()) return;
        var scene = ActiveScene();
        if (scene is null) return;
        scene.Camera.Projection = scene.Camera.Projection == CameraProjection.Perspective
            ? CameraProjection.Orthographic
            : CameraProjection.Perspective;
        if (ActiveSceneViewDimension() == SceneDimension.TwoD
            && scene.Camera.Projection == CameraProjection.Perspective)
        {
            scene.Camera.Depth = Math.Max(scene.Camera.Depth, 1000);
        }
        MarkProjectDirty();
        _stage.ConfigureReferenceView(
            scene,
            ActiveSceneViewDimension(),
            ReferenceCameraMotion.Animated);
        _sceneEditorPanel.BindProject(_scenes, _activeSceneIndex, _drawingObjects);
        UpdateSceneDimensionButton();
        UpdateStatusBar();
        _stage.Focus();
    }

    private bool CycleActiveToolGroup(bool reverse)
    {
        if (_selectionToolGroup.Contains(_tool)) return CycleToolPairGroup(_selectionToolGroup, reverse);
        if (_lassoToolGroup?.Contains(_tool) == true) return CycleToolPairGroup(_lassoToolGroup, reverse);
        if (_transformToolGroup?.Contains(_tool) == true) return CycleToolPairGroup(_transformToolGroup, reverse);
        if (_paintToolGroup.Contains(_tool)) return CycleToolPairGroup(_paintToolGroup, reverse);
        if (!IsEditableDrawingContext()) return false;

        if (IsLineTool(_tool))
        {
            var index = Array.IndexOf(_lineTools, _activeLineTool);
            if (index < 0) index = 0;
            var next = reverse
                ? (index - 1 + _lineTools.Length) % _lineTools.Length
                : (index + 1) % _lineTools.Length;
            ActivateTool(_lineTools[next]);
            ShowLineToolFlyout();
            ScheduleLineToolFlyoutHideAfter(2000);
            return true;
        }

        if (IsBrushTool(_tool))
        {
            var index = Array.IndexOf(_brushTools, _activeBrushTool);
            if (index < 0) index = 0;
            var next = reverse
                ? (index - 1 + _brushTools.Length) % _brushTools.Length
                : (index + 1) % _brushTools.Length;
            ActivateTool(_brushTools[next]);
            ShowBrushToolFlyout();
            ScheduleBrushToolFlyoutHideAfter(2000);
            return true;
        }

        var shapeIndex = Array.IndexOf(_shapeTools, _activeShapeTool);
        if (shapeIndex < 0) shapeIndex = 0;
        var shapeNext = reverse
            ? (shapeIndex - 1 + _shapeTools.Length) % _shapeTools.Length
            : (shapeIndex + 1) % _shapeTools.Length;
        ActivateTool(_shapeTools[shapeNext]);
        ShowShapeToolFlyout();
        ScheduleShapeToolFlyoutHideAfter(2000);
        return true;
    }

    private bool CycleToolPairGroup(ToolPairGroup group, bool reverse)
    {
        var availableTools = group.Tools.Where(CanActivateTool).ToArray();
        if (availableTools.Length == 0) return false;
        var next = CycleToolGroupMember(availableTools, group.ActiveTool, reverse);
        ActivateTool(next);
        ShowToolPairFlyout(group);
        ScheduleToolPairFlyoutHideAfter(group, 2000);
        return true;
    }

    internal static ToolMode CycleToolGroupMember(IReadOnlyList<ToolMode> tools, ToolMode activeTool, bool reverse)
    {
        if (tools.Count == 0) return activeTool;
        var index = -1;
        for (var candidate = 0; candidate < tools.Count; candidate++)
        {
            if (tools[candidate] != activeTool) continue;
            index = candidate;
            break;
        }
        if (index < 0) index = 0;
        return reverse
            ? tools[(index - 1 + tools.Count) % tools.Count]
            : tools[(index + 1) % tools.Count];
    }

    private (int Start, int End) GetActivePlaybackRange()
    {
        if (_postWorkspace) return (0, _timeline.EndFrame);
        var lastFrame = Math.Max(0, _timeline.Context.FrameCount - 1);
        if (!_playbackSettings.LoopPlayback) return (0, lastFrame);

        var end = Math.Min(_playbackSettings.EndFrame, lastFrame);
        return (Math.Min(_playbackSettings.StartFrame, end), end);
    }

    private void SyncTimelineFrameRange()
    {
        _timeline.SetLoopRange(_playbackSettings.StartFrame, _playbackSettings.EndFrame);
    }

    private void ApplyProjectPlaybackSettingsToCurrentContext()
    {
        var timelineLastFrame = Math.Max(0, _timeline.Context.FrameCount - 1);
        var endFrame = Math.Clamp(_project.PlaybackEndFrame, 0, timelineLastFrame);
        var startFrame = Math.Clamp(_project.PlaybackStartFrame, 0, endFrame);

        _syncingProjectPlaybackSettings = true;
        try
        {
            _playbackSettings.Fps = _project.PlaybackFps;
            _playbackSettings.LoopPlayback = _project.LoopPlayback;
            _playbackSettings.SetFrameRange(startFrame, endFrame, notifyChanged: false);
        }
        finally
        {
            _syncingProjectPlaybackSettings = false;
        }
    }

    private void PersistProjectPlaybackFps()
    {
        if (_syncingProjectPlaybackSettings) return;
        _project.TrySetPlaybackFps(_playbackSettings.Fps);
    }

    private void PersistProjectLoopPlayback()
    {
        if (_syncingProjectPlaybackSettings) return;
        _project.TrySetLoopPlayback(_playbackSettings.LoopPlayback);
    }

    private void PersistProjectPlaybackRange()
    {
        if (_syncingProjectPlaybackSettings) return;
        _project.TrySetPlaybackRange(_playbackSettings.StartFrame, _playbackSettings.EndFrame);
    }

    private bool ApplyBoundTimelineDuration(
        int previousLastFrame = -1,
        bool refreshClampedFrame = true)
    {
        var lastFrame = Math.Max(0, _timeline.Context.FrameCount - 1);
        var followTimelineEnd = previousLastFrame >= 0 && _project.PlaybackEndFrame == previousLastFrame;
        var endFrame = followTimelineEnd
            ? lastFrame
            : Math.Clamp(_project.PlaybackEndFrame, 0, lastFrame);
        var startFrame = Math.Clamp(_project.PlaybackStartFrame, 0, endFrame);
        if (startFrame != _playbackSettings.StartFrame || endFrame != _playbackSettings.EndFrame)
        {
            _playbackSettings.SetFrameRange(startFrame, endFrame, notifyChanged: false);
            if (followTimelineEnd) PersistProjectPlaybackRange();
        }

        SyncTimelineFrameRange();
        var clampedFrame = Math.Clamp(_frame, 0, lastFrame);
        if (!refreshClampedFrame || clampedFrame == _frame) return false;
        return SetFrame(clampedFrame);
    }

    private void BeginMaterialContinuousEdit()
    {
        if (_materialEditSession is not null || _drawingToolPaint is null
            || !IsEditableDrawingContext() || IsTextEditActive()) return;
        _fillMergePendingAfterMaterialEdit = false;
        _lineMergePendingAfterMaterialEdit = false;
        _materialEditSession = new MaterialEditSession
        {
            Scene = _scene,
            Snapshot = _scene.CreateSnapshot(),
            SelectedObjects = _selectedObjects.ToArray(),
            SelectedElements = _selectedElements.ToArray(),
            PrimaryElement = _selectedElement
        };
    }

    private void CompleteMaterialContinuousEdit()
    {
        var session = _materialEditSession;
        var mergeFills = _fillMergePendingAfterMaterialEdit;
        var mergeLines = _lineMergePendingAfterMaterialEdit;
        _fillMergePendingAfterMaterialEdit = false;
        _lineMergePendingAfterMaterialEdit = false;
        _materialEditSession = null;
        if (session is { AutoKeyframeChanged: true, UndoPushed: false })
        {
            RestoreCanvasMutationSnapshot(session.Snapshot);
            return;
        }
        var hierarchyChanged = session?.HierarchyDirty == true;
        var inspectorChanged = session?.InspectorDirty == true;
        if (mergeFills) hierarchyChanged |= MergeSelectedFillsAfterGeometryEdit(connectNearby: true);
        if (mergeLines)
        {
            hierarchyChanged |= MergeCompatibleLinesAfterDrawingOperation(LocalLineMergeScope(_selectedObjects));
            hierarchyChanged |= MaterializeEditedStrokeIntersections(_selectedObjects.ToArray());
        }
        if (hierarchyChanged) _hierarchyPanel.RefreshScene();
        if (hierarchyChanged || inspectorChanged) UpdateInspector();
        if (hierarchyChanged || inspectorChanged) _stage.Invalidate();
    }

    private void CancelMaterialContinuousEdit()
    {
        var session = _materialEditSession;
        _fillMergePendingAfterMaterialEdit = false;
        _lineMergePendingAfterMaterialEdit = false;
        _materialEditSession = null;
        if (session is null || !ReferenceEquals(session.Scene, _scene)) return;

        if (session.UndoPushed
            && _undoStack.TryPeek(out var undo)
            && ReferenceEquals(undo.Snapshot, session.Snapshot))
        {
            _undoStack.Pop();
            RestoreCancelledMarqueeHistory(undo);
        }

        _scene.RestoreSnapshot(session.Snapshot);
        if (session.SelectedElements.Length > 0)
        {
            SetSelection(session.SelectedElements, session.PrimaryElement);
        }
        else if (session.SelectedObjects.Length > 0)
        {
            SetSelection(session.SelectedObjects);
        }
        else
        {
            ClearSelection();
        }

        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
    }

    private void PushMaterialUndoSnapshot(VectorSceneSnapshot fallbackSnapshot)
    {
        var session = _materialEditSession;
        if (session is null || !ReferenceEquals(session.Scene, _scene))
        {
            PushUndoSnapshot(fallbackSnapshot);
            return;
        }

        if (session.UndoPushed) return;
        PushUndoSnapshot(session.Snapshot);
        session.UndoPushed = true;
    }

    private VectorSceneSnapshot CreateMaterialUndoSnapshot()
    {
        var session = _materialEditSession;
        if (session is not null && ReferenceEquals(session.Scene, _scene))
        {
            if (!session.AutoKeyframePreparationAttempted)
            {
                session.AutoKeyframePreparationAttempted = true;
                session.AutoKeyframeChanged = MaterializeAutomaticKeyframesForCanvasEdit();
            }
            return session.Snapshot;
        }

        var snapshot = _scene.CreateSnapshot();
        MaterializeAutomaticKeyframesForCanvasEdit();
        return snapshot;
    }

    private void RefreshHierarchyAfterMaterialChange(bool hierarchyChanged)
    {
        if (!hierarchyChanged) return;
        var session = _materialEditSession;
        if (session is not null && ReferenceEquals(session.Scene, _scene))
        {
            session.HierarchyDirty = true;
            return;
        }

        _hierarchyPanel.RefreshScene();
    }

    private void RefreshInspectorAfterMaterialChange()
    {
        _scene.RefreshTimelineTweenMaterializationsAtEndpointFrame(_frame);
        var session = _materialEditSession;
        if (session is not null && ReferenceEquals(session.Scene, _scene))
        {
            session.InspectorDirty = true;
            return;
        }

        UpdateInspector();
    }

    private void CaptureUndoSnapshot(
        IEnumerable<int>? affectedObjects = null,
        IEnumerable<int>? affectedLayers = null)
    {
        var snapshot = _scene.CreateSnapshot();
        PushUndoSnapshot(snapshot);
        MaterializeAutomaticKeyframesForCanvasEdit(affectedObjects, affectedLayers);
    }

    private VectorSceneSnapshot CreateCanvasMutationSnapshot(
        IEnumerable<int>? affectedObjects = null,
        IEnumerable<int>? affectedLayers = null)
    {
        var snapshot = _scene.CreateSnapshot();
        MaterializeAutomaticKeyframesForCanvasEdit(affectedObjects, affectedLayers);
        return snapshot;
    }

    private VectorSceneSnapshot CreateCanvasGeometryMutationSnapshot(IEnumerable<int> affectedObjects)
    {
        var targets = affectedObjects.Distinct().ToArray();
        if (AutomaticKeyframesEnabledForCurrentScene())
        {
            return CreateCanvasMutationSnapshot(targets);
        }

        var snapshot = _scene.CreateWholeObjectTranslationSnapshot();
        snapshot.DetachSharedGeometry(targets);
        return snapshot;
    }

    private bool MaterializeAutomaticKeyframesForCanvasEdit(
        IEnumerable<int>? affectedObjects = null,
        IEnumerable<int>? affectedLayers = null)
    {
        if (!AutomaticKeyframesEnabledForCurrentScene()) return false;
        var previousLastFrame = Math.Max(0, _timeline.Context.FrameCount - 1);
        var layers = ResolveAutomaticKeyframeLayers(affectedObjects, affectedLayers);
        if (layers.Count == 0) return false;

        var changed = false;
        using (_scene.Timeline.BeginBatchUpdate())
        {
            foreach (var layer in layers)
            {
                changed |= _scene.MaterializeAutoKeyframeInPlace(layer, _frame);
            }
        }
        if (!changed) return false;

        RefreshAutomaticKeyframePresentation(previousLastFrame);
        return true;
    }

    private bool AutomaticKeyframesEnabledForCurrentScene()
    {
        if (!_timeline.AutoKeyframeEnabled || !IsEditableDrawingContext()) return false;
        if (IsSceneMaskEditing())
        {
            return ReferenceEquals(ActiveScene()?.ActiveMaskScene(), _scene);
        }
        var drawingScene = _timeline.Context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition drawingObject => drawingObject.Scene,
            SceneDefinition sceneContext => sceneContext.DrawingScene,
            _ => null
        };
        return ReferenceEquals(drawingScene, _scene);
    }

    private IReadOnlyList<int> ResolveAutomaticKeyframeLayers(
        IEnumerable<int>? affectedObjects,
        IEnumerable<int>? affectedLayers)
    {
        var layers = new HashSet<int>();
        if (affectedLayers is not null)
        {
            foreach (var layer in affectedLayers)
            {
                if ((uint)layer < _scene.LayerCount) layers.Add(layer);
            }
        }

        var objects = affectedObjects?.ToArray()
            ?? _selectedObjects
                .Concat(_selectedElements.Select(hit => hit.Key.ObjectIndex))
                .Append(_selectedObject)
                .ToArray();
        foreach (var objectIndex in objects)
        {
            if ((uint)objectIndex < _scene.ObjectCount) layers.Add(_scene.ObjectLayer[objectIndex]);
        }
        return layers.OrderBy(layer => layer).ToArray();
    }

    private void RefreshAutomaticKeyframePresentation(int previousLastFrame)
    {
        _timeline.RefreshTimeline();
        if (_timeline.Context.FrameCount - 1 != previousLastFrame) ApplyBoundTimelineDuration(previousLastFrame);
        _hierarchyPanel.RefreshScene();
        RebuildDrawingObjectUnderlay();
        _stage.Invalidate();
    }

    private void RestoreCanvasMutationSnapshot(VectorSceneSnapshot snapshot)
    {
        _scene.RestoreSnapshot(snapshot);
        _scene.EditFrame = _frame;
        _timeline.RefreshTimeline();
        _hierarchyPanel.RefreshScene();
        RebuildDrawingObjectUnderlay();
        SyncSelectionToStage();
        UpdateInspector();
        _stage.Invalidate();
    }

    private void PushUndoSnapshot(
        VectorSceneSnapshot snapshot,
        DrawingObjectDefinition? drawingObject = null,
        DrawingObjectInstanceDefinition[]? instanceSnapshot = null,
        DrawingObjectSnapPointDefinition[]? snapPointSnapshot = null,
        int? playheadFrame = null,
        TimelineSelectionSnapshot? timelineSelection = null,
        string? drawingObjectName = null,
        string? createdDrawingObjectId = null,
        IEditableSnapPointOwner? snapPointOwner = null)
    {
        MarkProjectDirty();
        var marqueeSession = _marqueeMaterializationSession;
        VectorSceneSnapshot? marqueeSnapshot = null;
        if (marqueeSession is not null
            && ReferenceEquals(marqueeSession.Scene, _scene)
            && _undoStack.TryPeek(out var selectionUndo)
            && ReferenceEquals(selectionUndo.Snapshot, marqueeSession.Snapshot))
        {
            marqueeSnapshot = selectionUndo.MarqueeSnapshot ?? selectionUndo.Snapshot;
        }
        else
        {
            marqueeSession = null;
        }
        _marqueeMaterializationSession = null;
        PruneUndoSequenceEntries();
        var entry = new DrawingUndoEntry(
            snapshot,
            drawingObject,
            instanceSnapshot,
            snapPointSnapshot,
            playheadFrame,
            timelineSelection,
            drawingObjectName,
            createdDrawingObjectId,
            snapshot.EstimateMemoryBytes()
                + ((drawingObjectName?.Length ?? 0) + (createdDrawingObjectId?.Length ?? 0)) * sizeof(char)
                + (marqueeSnapshot?.EstimateMemoryBytes() ?? 0)
                + (marqueeSession is not null && !ReferenceEquals(marqueeSession.Snapshot, marqueeSnapshot)
                    ? marqueeSession.Snapshot.EstimateMemoryBytes()
                    : 0)
                + (long)(marqueeSession?.IndependentStrokeObjects.Length ?? 0) * sizeof(int),
            marqueeSession,
            marqueeSnapshot,
            snapPointOwner ?? drawingObject);
        _undoStack.Push(entry);
        RecordUndoSequence(entry);
        var snapshots = _undoStack.ToArray();
        var retainedCount = 0;
        long retainedBytes = 0;
        foreach (var item in snapshots)
        {
            var itemBytes = item.MemoryBytes;
            if (retainedCount > 0
                && (retainedCount >= MaxUndoSnapshots || retainedBytes + itemBytes > MaxUndoSnapshotBytes))
            {
                break;
            }

            retainedBytes += itemBytes;
            retainedCount++;
        }

        if (retainedCount == snapshots.Length) return;
        _undoStack.Clear();
        for (var index = retainedCount - 1; index >= 0; index--) _undoStack.Push(snapshots[index]);
        PruneUndoSequenceEntries();
    }

    private VectorSceneSnapshot ResolveUndoSnapshotAndConsumeMarqueeHistory(DrawingUndoEntry entry)
    {
        // Selection cuts are temporary topology, not an extra edit to undo after a move.
        var snapshot = entry.MarqueeSnapshot;
        if (snapshot is null) return entry.Snapshot;
        while (_undoStack.TryPeek(out var pending)
            && (ReferenceEquals(pending.Snapshot, snapshot)
                || ReferenceEquals(pending.MarqueeSnapshot, snapshot)))
        {
            _undoStack.Pop();
            _undoSequenceByEntry.Remove(pending);
        }
        return snapshot;
    }

    private void RestoreCancelledMarqueeHistory(DrawingUndoEntry entry)
    {
        _undoSequenceByEntry.Remove(entry);
        _marqueeMaterializationSession = entry.MarqueeSession is { } session
            && ReferenceEquals(session.Scene, _scene)
                ? session
                : null;
        if (_marqueeMaterializationSession is { } restored
            && (!_undoStack.TryPeek(out var pending)
                || !ReferenceEquals(pending.Snapshot, restored.Snapshot)))
        {
            var originSnapshot = ReferenceEquals(restored.Snapshot, entry.MarqueeSnapshot)
                ? null
                : entry.MarqueeSnapshot;
            var origin = new DrawingUndoEntry(
                restored.Snapshot,
                MemoryBytes: restored.Snapshot.EstimateMemoryBytes()
                    + (originSnapshot?.EstimateMemoryBytes() ?? 0),
                MarqueeSnapshot: originSnapshot);
            _undoStack.Push(origin);
            RecordUndoSequence(origin);
        }
    }

    private sealed record InstanceFrameEdit(int Frame, InstanceFrameState? State);

    // A transform writes one source key per placement. Auto Key additionally
    // materializes that key for the other placements on the same layer.
    private SceneTimelineUndoEntry CaptureSceneInstanceEdit(
        SceneDefinition scene, IReadOnlyList<DrawingObjectInstanceDefinition> instances,
        int? playhead, TimelineSelectionSnapshot? selection, bool structural = false)
    {
        var timeline = SceneInstanceEditTimeline(scene)!;
        if (structural || scene.BlockGrid is not null || timeline.Tracks.Any(track =>
                track.Tweens.Count != 0 || track.InterruptedTweens.Count != 0))
            return new(scene, timeline.CreateSnapshot(), InstanceSnapshot: scene.CreateInstanceSnapshot(),
                PlayheadFrame: playhead, TimelineSelection: selection);

        var auto = _timeline.AutoKeyframeEnabled;
        var edits = new Dictionary<string, InstanceFrameEdit>(StringComparer.Ordinal);
        foreach (var group in instances.GroupBy(instance => instance.SceneLayerId, StringComparer.Ordinal))
        {
            var frame = ResolveInstanceStateEditFrame(timeline, group.Key, _frame, auto);
            IEnumerable<DrawingObjectInstanceDefinition> affected = auto && frame > 0
                ? scene.InstancesInLayer(group.Key) : group;
            foreach (var instance in affected)
                edits.Add(instance.Id, new(frame, instance.CaptureExplicitState(frame)));
        }
        return new(scene, auto ? timeline.CreateSnapshot() : null,
            PlayheadFrame: playhead, TimelineSelection: selection) { InstanceEdits = edits };
    }

    // Validate the entire edit before moving either history stack. A missing
    // member must never leave the rest of a group partially restored.
    private static bool CanReplayInstanceEdits(SceneTimelineUndoEntry history) =>
        history.InstanceEdits is not { } edits || edits.Keys.All(id => history.Scene.InstanceIndex(id) >= 0);

    private static Dictionary<string, InstanceFrameEdit>? CaptureInverseInstanceEdits(SceneTimelineUndoEntry history)
    {
        if (history.InstanceEdits is not { } edits) return null;
        var inverse = new Dictionary<string, InstanceFrameEdit>(edits.Count, StringComparer.Ordinal);
        foreach (var (id, edit) in edits)
        {
            var instance = history.Scene.FindInstance(id)!;
            inverse.Add(id, new(edit.Frame, instance.CaptureExplicitState(edit.Frame)));
        }
        return inverse;
    }

    private static void RestoreInstanceEdits(SceneTimelineUndoEntry history)
    {
        if (history.InstanceSnapshot is { } snapshot) history.Scene.RestoreInstanceSnapshot(snapshot);
        if (history.InstanceEdits is not { } edits) return;
        // A later structural operation may have restored clones. Resolve stable
        // IDs against the current scene, without replacing unrelated instances.
        foreach (var (id, edit) in edits)
        {
            if (history.Scene.FindInstance(id) is not { } instance) continue;
            if (edit.State is { } state) instance.SetStateAtFrame(edit.Frame, state);
            else instance.RemoveStateKeyframe(edit.Frame);
        }
    }

    private void PushSceneTimelineUndo(
        SceneDefinition scene,
        AnimationTimelineSnapshot snapshot,
        SceneLayerSnapshot? layerSnapshot = null,
        DrawingObjectInstanceDefinition[]? instanceSnapshot = null,
        int? playheadFrame = null,
        TimelineSelectionSnapshot? timelineSelection = null,
        string? createdDrawingObjectId = null,
        SceneLightDefinition[]? lightSnapshot = null,
        string? selectedLightId = null,
        SceneShotSnapshot[]? shotSnapshot = null,
        bool preserveCurrentComposition = false)
    {
        var entry = new SceneTimelineUndoEntry(
            scene,
            snapshot,
            layerSnapshot,
            instanceSnapshot,
            playheadFrame,
            timelineSelection,
            createdDrawingObjectId,
            lightSnapshot,
            selectedLightId ?? (lightSnapshot is null ? null : _selectedSceneLightId),
            ShotSnapshot: shotSnapshot);
        PushSceneEditHistory(entry, preserveCurrentComposition);
    }

    private void PushSceneEditHistory(SceneTimelineUndoEntry entry, bool preserveCurrentComposition = false)
    {
        MarkProjectDirtyCore(preserveCurrentComposition);
        PruneUndoSequenceEntries();
        _sceneTimelineUndoStack.Push(entry);
        RecordUndoSequence(entry);
        while (_sceneTimelineUndoStack.Count > MaxUndoSnapshots)
        {
            var snapshots = _sceneTimelineUndoStack.Take(MaxUndoSnapshots).Reverse().ToArray();
            _sceneTimelineUndoStack.Clear();
            foreach (var item in snapshots) _sceneTimelineUndoStack.Push(item);
        }
        PruneUndoSequenceEntries();
    }

    private void PushSceneOnionSkinUndo(SceneDefinition scene, SceneOnionSkinState previousState)
    {
        MarkProjectDirty();
        PruneUndoSequenceEntries();
        var entry = new SceneTimelineUndoEntry(
            scene,
            scene.Timeline.CreateSnapshot(),
            OnionSkinState: previousState);
        _sceneTimelineUndoStack.Push(entry);
        RecordUndoSequence(entry);
        while (_sceneTimelineUndoStack.Count > MaxUndoSnapshots)
        {
            var snapshots = _sceneTimelineUndoStack.Take(MaxUndoSnapshots).Reverse().ToArray();
            _sceneTimelineUndoStack.Clear();
            foreach (var item in snapshots) _sceneTimelineUndoStack.Push(item);
        }

        PruneUndoSequenceEntries();
    }

    private void RecordUndoSequence(object entry)
    {
        if (!_replayingDocumentHistory)
        {
            _documentRedo.Clear();
            _canvasSettingsRedo.Clear();
        }
        _undoSequenceByEntry[entry] = ++_nextUndoSequence;
    }

    private long UndoSequence(object entry)
    {
        return _undoSequenceByEntry.GetValueOrDefault(entry);
    }

    private void PruneUndoSequenceEntries()
    {
        if (_undoSequenceByEntry.Count == 0) return;
        var retained = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var entry in _undoStack) retained.Add(entry);
        foreach (var entry in _sharedAssetUndoStack) retained.Add(entry);
        foreach (var entry in _sceneTimelineUndoStack) retained.Add(entry);
        foreach (var entry in _canvasSettingsUndo) retained.Add(entry);
        foreach (var entry in _symbolDeletionUndo) retained.Add(entry);
        foreach (var entry in _panelCommandUndo) retained.Add(entry);
        foreach (var entry in _scenePanelHistories.Values.SelectMany(history => history.Entries)) retained.Add(entry);
        foreach (var entry in _undoSequenceByEntry.Keys.Where(entry => !retained.Contains(entry)).ToArray())
        {
            _undoSequenceByEntry.Remove(entry);
        }
    }

    private void CapturePointerUndoSnapshot(bool allowSharedGeometry = false)
    {
        if (_undoCapturedForPointerEdit) return;
        var shareGeometry = allowSharedGeometry && !AutomaticKeyframesEnabledForCurrentScene();
        VectorSceneSnapshot snapshot;
        if (_mixedSelectionMove is { } move && IsSceneDrawingContext() && ActiveScene() is { } scene)
        {
            // Wait for successful part detachment before publishing one scene undo entry.
            var layers = scene.CreateLayerSnapshot();
            snapshot = layers.DrawingScene!;
            shareGeometry = false;
            move.PendingSceneUndo = new(scene, scene.Timeline.CreateSnapshot(), layers,
                scene.CreateInstanceSnapshot(), _frame, _timeline.CaptureSelectionSnapshot());
        }
        else
        {
            snapshot = shareGeometry
                ? _scene.CreateWholeObjectTranslationSnapshot()
                : _scene.CreateSnapshot();
            if (_mixedSelectionMove is not null && ActiveDrawingObject() is { } owner)
                PushUndoSnapshot(snapshot, owner, owner.CreateInstanceSnapshot());
            else PushUndoSnapshot(snapshot);
        }
        if (_timeline.AutoKeyframeEnabled)
            MaterializeAutomaticKeyframesForCanvasEdit(DrawingMotionEditTargets());
        _undoCapturedForPointerEdit = true;
        _pointerUndoSnapshot = snapshot;
        _pointerUndoSnapshotWithSharedGeometry = shareGeometry ? snapshot : null;
    }

    private void FinalizePointerUndoSnapshot()
    {
        var snapshot = _pointerUndoSnapshotWithSharedGeometry;
        if (snapshot is null) return;
        _pointerUndoSnapshotWithSharedGeometry = null;
        snapshot.DetachSharedGeometry();
    }

    private bool UndoLastEditCore()
    {
        if (_objectDrawingPenCommit is not null)
        {
            CancelTraditionalPenPath();
            CancelPenCurve();
        }
        // Undo is a hard boundary for a held-key gesture: settle its deferred refresh first, then the
        // single gesture-wide undo entry restores the state from before the whole hold.
        FinishTimelineRepeatGesture();
        _marqueeMaterializationSession = null;
        PruneUndoSequenceEntries();
        SceneTimelineUndoEntry? timelineUndo = null;
        var canUndoSceneTimeline = IsSceneBuildingContext()
            && _timeline.Context is SceneDefinition activeTimelineScene
            && _sceneTimelineUndoStack.TryPeek(out timelineUndo)
            && ReferenceEquals(timelineUndo.Scene, activeTimelineScene);
        DrawingUndoEntry? drawingUndo = null;
        var canUndoDrawing = IsEditableDrawingContext()
            && _undoStack.TryPeek(out drawingUndo);
        var undoSceneTimeline = canUndoSceneTimeline
            && (!canUndoDrawing
                || UndoSequence(timelineUndo!) >= UndoSequence(drawingUndo!));
        var latestOtherSequence = Math.Max(canUndoSceneTimeline ? UndoSequence(timelineUndo!) : 0,
            canUndoDrawing ? UndoSequence(drawingUndo!) : 0);
        if (_sharedAssetUndoStack.TryPeek(out var latestAssetUndo) && ReferenceEquals(latestAssetUndo.Project, _project))
            latestOtherSequence = Math.Max(latestOtherSequence, UndoSequence(latestAssetUndo));
        var symbolUndo = _symbolDeletionUndo.TryPeek(out var symbolHistory)
            && ReferenceEquals(symbolHistory.Project, _project) ? symbolHistory : null;
        var latestSequence = Math.Max(latestOtherSequence, symbolUndo is null ? 0 : UndoSequence(symbolUndo));
        var latestCanvasSequence = _canvasSettingsUndo.TryPeek(out var pendingCanvas)
            && ReferenceEquals(pendingCanvas.Project, _project) && ReferenceEquals(pendingCanvas.Scene, ActiveScene())
                ? UndoSequence(pendingCanvas) : 0;
        if (TryUndoPanelCommand(Math.Max(latestSequence, latestCanvasSequence))) return true;
        if (TryUndoCanvasSettings(latestSequence))
        {
            if (_canvasSettingsRedo.TryPeek(out var canvasRedo)) CaptureDocumentRedo(canvasRedo);
            return true;
        }
        if (symbolUndo is not null && UndoSequence(symbolUndo) >= latestOtherSequence)
        {
            CaptureDocumentRedo(symbolUndo);
            _symbolDeletionUndo.Pop();
            _undoSequenceByEntry.Remove(symbolUndo);
            RestoreSymbolDeletionHistory(symbolUndo);
            return true;
        }
        if (_sharedAssetUndoStack.TryPeek(out var assetUndo)
            && ReferenceEquals(assetUndo.Project, _project)
            && (!canUndoDrawing || UndoSequence(assetUndo) >= UndoSequence(drawingUndo!))
            && (!canUndoSceneTimeline || UndoSequence(assetUndo) >= UndoSequence(timelineUndo!)))
        {
            CaptureDocumentRedo(assetUndo);
            _sharedAssetUndoStack.Pop();
            _undoSequenceByEntry.Remove(assetUndo);
            RestoreSharedAssetUndo(assetUndo);
            return true;
        }
        if (undoSceneTimeline)
        {
            var sceneUndo = timelineUndo!;
            if (!CanReplayInstanceEdits(sceneUndo)) return false;
            var translation = CaptureSceneTranslation(sceneUndo);
            CaptureDocumentRedo(sceneUndo);
            var activeScene = sceneUndo.Scene;
            var wasSceneMaskEditing = IsSceneMaskEditing();
            var previousLastFrame = Math.Max(0, activeScene.FrameCount - 1);
            _sceneTimelineUndoStack.Pop();
            _undoSequenceByEntry.Remove(sceneUndo);
            // Drop newly pasted instances before layer normalization can turn
            // their missing layer IDs into extra legacy scene layers.
            RestoreInstanceEdits(sceneUndo);
            if (sceneUndo.LayerSnapshot is not null) activeScene.RestoreLayerSnapshot(sceneUndo.LayerSnapshot);
            if (sceneUndo.LightSnapshot is not null)
            {
                activeScene.RestoreLights(sceneUndo.LightSnapshot, lightsWerePresent: true);
                _selectedSceneLightId = sceneUndo.SelectedLightId ?? string.Empty;
            }
            if (sceneUndo.OnionSkinState is { } onionSkinState)
            {
                activeScene.RestoreOnionSkinState(onionSkinState);
            }
            if (sceneUndo.ShotSnapshot is not null)
            {
                activeScene.RestoreShotSnapshot(sceneUndo.ShotSnapshot);
                _shotDirectorFingerprint = int.MinValue;
            }
            if (sceneUndo.Snapshot is { } timelineSnapshot)
            {
                activeScene.Timeline.RestoreSnapshot(timelineSnapshot);
                activeScene.SynchronizeTimelineTracks();
            }
            if (sceneUndo.CreatedDrawingObjectId is { Length: > 0 } createdDrawingObjectId
                && !_project.TryRemoveDrawingObject(createdDrawingObjectId, out _))
            {
                AppLog.Error($"Scene undo could not remove created symbol: {createdDrawingObjectId}");
            }
            foreach (var id in sceneUndo.CreatedDrawingObjectIds) _project.TryRemoveDrawingObject(id, out _);
            if (sceneUndo.LayerSnapshot is not null
                && (wasSceneMaskEditing || IsSceneMaskEditing()))
            {
                var retainedCanvasUndo = _undoStack.ToArray();
                HandleSceneLayerEditingContextChanged();
                for (var index = retainedCanvasUndo.Length - 1; index >= 0; index--)
                {
                    _undoStack.Push(retainedCanvasUndo[index]);
                }
            }
            if (sceneUndo.Snapshot is not null)
            {
                _timeline.RefreshTimeline();
                RefreshShotDirector();
                RebuildOnionSkinPreview();
                ApplyBoundTimelineDuration(previousLastFrame, refreshClampedFrame: false);
            }
            if (sceneUndo.Snapshot is null) MarkProjectDirty();
            SetFrameCore(sceneUndo.PlayheadFrame ?? _frame, invalidate: true,
                refreshScenePanels: sceneUndo.Snapshot is not null || sceneUndo.PlayheadFrame != _frame,
                reuseCachedSceneComposition: false, translation: translation);
            ClearSelection();
            if (sceneUndo.TimelineSelection is { } sceneTimelineSelection)
            {
                _timeline.RestoreSelectionSnapshot(sceneTimelineSelection);
            }
            UpdateInspector();
            if (sceneUndo.CreatedDrawingObjectId is not null || sceneUndo.CreatedDrawingObjectIds.Length > 0) RefreshDrawingObjectAssetPresentation();
            if (sceneUndo.Snapshot is not null) MarkProjectDirty();
            return true;
        }

        if (!IsEditableDrawingContext()) return false;
        if (!canUndoDrawing || drawingUndo is null) return false;
        CaptureDocumentRedo(drawingUndo);
        var previousDrawingLastFrame = Math.Max(0, _scene.FrameCount - 1);
        _undoStack.Pop();
        _undoSequenceByEntry.Remove(drawingUndo);
        var createdDrawingObjectRemoved = drawingUndo.CreatedDrawingObjectId is not null
            && _project.TryRemoveDrawingObject(drawingUndo.CreatedDrawingObjectId, out _);
        if (drawingUndo.SnapPointOwner is not null && drawingUndo.SnapPointSnapshot is not null)
        {
            drawingUndo.SnapPointOwner.RestoreSnapPointSnapshot(drawingUndo.SnapPointSnapshot);
        }
        var drawingObjectNameRestored = drawingUndo.DrawingObject is not null
            && drawingUndo.DrawingObjectName is not null
            && _project.TryRenameDrawingObject(
                drawingUndo.DrawingObject.Id,
                drawingUndo.DrawingObjectName);
        foreach (var id in drawingUndo.CreatedDrawingObjectIds) _project.TryRemoveDrawingObject(id, out _);
        var restoredDrawing = ResolveUndoSnapshotAndConsumeMarqueeHistory(drawingUndo);
        _scene.RestoreSnapshot(restoredDrawing);
        if (drawingUndo.DrawingObject is not null && drawingUndo.InstanceSnapshot is not null)
        {
            // Redo may recreate the destination rows. Resolve placements only
            // after those IDs exist, then restore their exact exposure spans.
            drawingUndo.DrawingObject.RestoreInstanceSnapshot(drawingUndo.InstanceSnapshot);
            if (restoredDrawing.Timeline is not null) _scene.Timeline.RestoreSnapshot(restoredDrawing.Timeline);
        }
        _scene.EditFrame = _frame;
        SynchronizeActiveSceneMaskTimelineContent(refreshTimeline: false);
        ClearSelection();
        _geometryDirty = false;
        CancelTraditionalPenPath();
        CancelPenCurve();
        CancelFreehandStroke();
        _stage.ClearDrawingPreview();
        _stage.ClearMarquee();
        _hierarchyPanel.RefreshScene();
        _timeline.RefreshTimeline();
        ApplyBoundTimelineDuration(previousDrawingLastFrame, refreshClampedFrame: false);
        SetFrame(drawingUndo.PlayheadFrame ?? _frame);
        if (drawingUndo.TimelineSelection is { } drawingTimelineSelection)
        {
            _timeline.RestoreSelectionSnapshot(drawingTimelineSelection);
        }
        UpdateInspector();
        RefreshTweenCurveInspector();
        if (drawingObjectNameRestored || createdDrawingObjectRemoved || drawingUndo.CreatedDrawingObjectIds.Length > 0) RefreshDrawingObjectAssetPresentation();
        UpdateSnapPointOverlay();
        _stage.Invalidate();
        MarkProjectDirty();
        return true;
    }

    private bool CutSelectedObjects()
    {
        if (IsShotDirectorContext()) return false;
        return CopySelectedObjects() && DeleteSelectedObject();
    }

    private bool CopySelectedObjects()
    {
        if (IsShotDirectorContext()) return false;
        var selectedInstances = SelectedSceneInstances();
        var targets = _selectedObjects
            .Where(index => index >= 0 && index < _scene.ObjectCount && _scene.IsObjectActive(index, _frame))
            .ToArray();
        if (targets.Length == 0
            && _selectedObject >= 0
            && _selectedObject < _scene.ObjectCount
            && _scene.IsObjectActive(_selectedObject, _frame))
        {
            targets = new[] { _selectedObject };
        }
        if (targets.Length == 0 && selectedInstances.Count == 0) return false;

        VectorSceneSnapshot? restoreAfterCopy = null;
        if (targets.Length > 0 && _selectedElements.Count > 0)
        {
            restoreAfterCopy = _scene.CreateSnapshot();
            var materialized = _scene.MaterializeSelectedParts(_selectedElements.Select(hit => hit.Key).ToArray(), _frame);
            if (!materialized.Success)
            {
                _scene.RestoreSnapshot(restoreAfterCopy);
                return false;
            }

            targets = materialized.Parts.Select(part => part.Result.ObjectIndex).Distinct().ToArray();
        }

        try
        {
            CaptureStageClipboard(_scene, targets, selectedInstances, IsSceneDrawingContext() ? ActiveScene() : null);
            _stageClipboardProject = _project;
            _stageClipboardWasLastCopied = true;
            _internalClipboardSequence = GetClipboardSequenceNumber();
            return _clipboardObjects.Count > 0 || _clipboardDrawingObjectInstances.Count > 0;
        }
        finally
        {
            if (restoreAfterCopy is not null)
            {
                _scene.RestoreSnapshot(restoreAfterCopy);
                SyncSelectionToStage();
                _stage.Invalidate();
            }
        }
    }

    private void CaptureStageClipboard(VectorScene source, int[] targets,
        IEnumerable<DrawingObjectInstanceDefinition> selectedInstances, SceneDefinition? sourceScene)
    {
        targets = targets.OrderByDescending(index => source.ObjectLayer[index])
            .ThenBy(index => source.ObjectOrder[index]).ThenBy(index => source.ObjectSubOrder[index])
            .ThenBy(index => index).ToArray();
        _clipboardObjects.Clear();
        _clipboardDrawingObjectInstances.Clear();
        foreach (var instance in selectedInstances)
        {
            _clipboardDrawingObjectInstances.Add(new ClipboardDrawingObjectInstance(
                instance.DrawingObjectId,
                instance.SceneLayerId,
                instance.Name,
                instance.EvaluateState(0),
                instance.StateKeyframes.ToArray()));
        }
        var clipboardGeometry = targets.Length > 0 ? source.CreateClipboardScene(targets) : null;
        var blockGrid = sourceScene?.BlockGrid;
        var clipboardIndex = 0;
        foreach (var index in targets)
        {
            PointF[][]? pathContours = null;
            if (source.ShapeKind[index] == ShapeKind.Path && source.TryGetPathWorldContours(index, out var contours)) pathContours = contours;
            else if (IsFreehandShape(source.ShapeKind[index]) && source.TryGetFreehandWorldPoints(index, out var freehandPoints)) pathContours = new[] { freehandPoints };
            var freehandBezierNodes = source.ShapeKind[index] == ShapeKind.Freeform
                && source.TryGetFreehandBezierWorldNodes(index, out var worldBezierNodes)
                    ? worldBezierNodes
                    : null;
            var mixingRegion = source.TryGetMixingBrushWorldRegion(index, out var worldRegion)
                ? worldRegion
                : null;
            var mixingSamples = source.TryGetMixingStrokeWorldSamples(index, out var worldSamples)
                ? worldSamples
                : null;
            _clipboardObjects.Add(new ClipboardObject(
                source.ObjectLayer[index],
                new PointF(source.X[index], source.Y[index]),
                new SizeF(source.Width[index], source.Height[index]),
                source.Angle[index],
                source.Stroke[index],
                Color.FromArgb(source.Argb[index]),
                Color.FromArgb(source.StrokeArgb[index]),
                source.AtomCount[index],
                source.ShapeKind[index],
                source.GetShapeVertexCount(index),
                new PointF(source.CurveControlX[index], source.CurveControlY[index]),
                new PointF(source.CurveControl2X[index], source.CurveControl2Y[index]),
                pathContours,
                freehandBezierNodes,
                source.GetLineEndpointStyle(index, startEndpoint: true),
                source.GetLineEndpointStyle(index, startEndpoint: false),
                source.TryGetImportedSvgSource(index, out var importedSvgSource) ? importedSvgSource : null,
                source.TryGetImportedSvgName(index, out var importedSvgName) ? importedSvgName : null,
                source.TryGetTextObjectData(index, out var textData) ? textData : null,
                mixingRegion,
                mixingSamples,
                source.TryGetBitmapObjectData(index, out var bitmapData) ? bitmapData : null)
            {
                QuadraticLineEditing = source.IsQuadraticLine(index),
                Geometry = clipboardGeometry,
                GeometryIndex = clipboardIndex++,
                TerrainSceneId = bitmapData?.UsesAlignedTileEdges == true ? sourceScene?.Id : null,
                BlockChunk = blockGrid is not null && SceneBlockChunk.TryFromArtwork(blockGrid, source, index, out var chunk)
                    ? chunk : null
            });
        }
    }

    private bool PasteCopiedObjects() => PasteCopiedObjectsWithOffset(new PointF(PasteOffsetUnits, PasteOffsetUnits));

    private bool PasteCopiedObjectsWithOffset(PointF offset, bool preserveOverlap = false)
    {
        if (IsShotDirectorContext()) return false;
        if (_stageClipboardProject is { } source && (!ReferenceEquals(source, _project) || HasCrossSceneTerrain))
            return PasteFromProjectClipboard(source, offset, preserveOverlap);
        return PasteStageClipboard(_clipboardObjects, _clipboardDrawingObjectInstances, offset, preserveOverlap);
    }

    private bool PasteStageClipboard(IReadOnlyList<ClipboardObject> objects,
        IReadOnlyList<ClipboardDrawingObjectInstance> instances, PointF offset, bool preserveOverlap,
        int? targetLayer = null, IReadOnlyDictionary<string, string>? assetIds = null)
    {
        if (IsShotDirectorContext()) return false;
        if (objects.Count > 0) EnsureSceneDrawingSurface();
        if (IsSceneCompositionContext() && (!IsSceneDrawingContext() || objects.Count == 0))
            return PasteCopiedSceneInstancesWithOffset(instances, offset);
        if (DrawingToolsBlocked()) return false;
        if (objects.Count == 0 && instances.Count == 0) return false;
        var sceneContainer = IsSceneDrawingContext() ? ActiveScene() : null;
        var sceneLayers = sceneContainer?.CreateLayerSnapshot();
        var sceneInstances = sceneContainer?.CreateInstanceSnapshot();
        var container = sceneContainer is null ? ActiveDrawingObject() : null;
        if (container is null && sceneContainer is null) return false;
        int ResolveLayer(ClipboardObject item) => targetLayer ?? Math.Clamp(item.Layer, 0, Math.Max(0, _scene.LayerCount - 1));
        var layers = objects.Select(ResolveLayer).ToArray();
        var snapshot = CreateCanvasMutationSnapshot(affectedLayers: layers);
        var instanceSnapshot = instances.Count > 0
            ? container?.CreateInstanceSnapshot()
            : null;
        // The whole paste is one append batch, so the spatial index and summaries are completed
        // once for the run instead of once per pasted object, and the undo snapshot is only taken
        // after every Append* call has finished.
        using var bulkAppend = _scene.BeginBulkObjectAppend(objects.Count, layers);
        var pasted = new List<int>(objects.Count);
        var originalObjectCount = _scene.ObjectCount;
        var pastedComponents = new Dictionary<(int Component, int Layer, SceneBlockChunk? Chunk), int>();
        HashSet<int>? occupiedComponents = null;
        var nextComponent = 0;
        foreach (var item in objects)
        {
            var layer = ResolveLayer(item);
            int index;
            if (item.Geometry is { } geometry)
            {
                index = _scene.AppendClipboardObject(geometry, item.GeometryIndex, layer, offset,
                    detachFromBlockGrid: true, assetIds: assetIds);
            }
            else if (item.Shape == ShapeKind.ImportedSvg && !string.IsNullOrWhiteSpace(item.ImportedSvgSource))
            {
                var center = new PointF(item.Center.X + offset.X, item.Center.Y + offset.Y);
                index = _scene.AddImportedSvgObject(
                    layer,
                    center,
                    item.Size,
                    item.Angle,
                    item.ImportedSvgSource,
                    item.ImportedSvgName);
            }
            else if (item.Shape == ShapeKind.Bitmap && item.BitmapData is { } bitmapData)
            {
                var center = new PointF(item.Center.X + offset.X, item.Center.Y + offset.Y);
                // A pasted bitmap keeps pointing at the same image asset: the payload is a
                // reference, not pixels, so the copy shares the library entry.
                index = _scene.AddBitmapObject(layer, center, bitmapData.WithPlacedSize(item.Size), item.Angle);
            }
            else if (item.Shape == ShapeKind.Bitmap)
            {
                index = -1;
            }
            else if (item.Shape == ShapeKind.Text && item.TextData is { } textData)
            {
                var center = new PointF(item.Center.X + offset.X, item.Center.Y + offset.Y);
                index = _scene.AppendTextObject(
                    layer,
                    center,
                    item.Size,
                    item.Angle,
                    textData,
                    item.FillColor.ToArgb());
            }
            else if (item.Shape == ShapeKind.Text)
            {
                index = -1;
            }
            else if (item.Shape == ShapeKind.MixingStroke && item.MixingRegion is { } mixingRegion)
            {
                var shiftedVertices = mixingRegion.Vertices
                    .Select(vertex => vertex with
                    {
                        Point = new PointF(vertex.Point.X + offset.X, vertex.Point.Y + offset.Y)
                    })
                    .ToArray();
                index = _scene.AppendMixingBrushRegion(
                    layer,
                    new MixingBrushRegionData(shiftedVertices, mixingRegion.TriangleIndices.ToArray()),
                    item.Atoms);
            }
            else if (item.Shape == ShapeKind.MixingStroke && item.MixingSamples is { Length: > 0 } mixingSamples)
            {
                var shiftedSamples = mixingSamples
                    .Select(sample => sample with
                    {
                        Point = new PointF(sample.Point.X + offset.X, sample.Point.Y + offset.Y)
                    })
                    .ToArray();
                index = _scene.AppendMixingBrushStroke(layer, shiftedSamples, item.Atoms);
            }
            else if (item.Shape == ShapeKind.MixingStroke)
            {
                index = -1;
            }
            else if (item.Shape == ShapeKind.Path && item.PathWorldContours is { Length: > 0 } pathContours)
            {
                var shifted = pathContours
                    .Select(contour => contour.Select(point => new PointF(point.X + offset.X, point.Y + offset.Y)).ToArray())
                    .ToArray();
                index = _scene.AddPathObjectContours(layer, shifted, item.Stroke, item.FillColor, item.StrokeColor, item.Atoms);
            }
            else if (item.Shape == ShapeKind.Freeform
                && item.FreehandBezierWorldNodes is { Length: >= 2 } freehandBezierNodes)
            {
                var shifted = freehandBezierNodes
                    .Select(node => new PathBezierNode(
                        new PointF(node.Anchor.X + offset.X, node.Anchor.Y + offset.Y),
                        new PointF(node.IncomingControl.X + offset.X, node.IncomingControl.Y + offset.Y),
                        new PointF(node.OutgoingControl.X + offset.X, node.OutgoingControl.Y + offset.Y)))
                    .ToArray();
                index = _scene.AddFreehandBezierStroke(
                    layer,
                    shifted,
                    item.Stroke,
                    item.StrokeColor,
                    item.Atoms);
            }
            else if (IsFreehandShape(item.Shape) && item.PathWorldContours is { Length: > 0 } freehandContours)
            {
                var shifted = freehandContours[0]
                    .Select(point => new PointF(point.X + offset.X, point.Y + offset.Y))
                    .ToArray();
                var color = item.Shape == ShapeKind.BrushStroke ? item.FillColor : item.StrokeColor;
                index = _scene.AddFreehandStroke(layer, shifted, item.Stroke, color, item.Shape == ShapeKind.BrushStroke, item.Atoms);
            }
            else
            {
                var center = new PointF(item.Center.X + offset.X, item.Center.Y + offset.Y);
                index = _scene.AddObject(
                    layer,
                    center,
                    item.Size,
                    item.Angle,
                    item.Stroke,
                    item.FillColor,
                    item.StrokeColor,
                    item.Atoms,
                    item.Shape,
                    item.ShapeVertexCount);
                if (item.Shape == ShapeKind.Line)
                {
                    _scene.QuadraticLineEditing[index] = item.QuadraticLineEditing;
                    _scene.CurveControlX[index] = item.CurveControl.X + offset.X;
                    _scene.CurveControlY[index] = item.CurveControl.Y + offset.Y;
                    _scene.CurveControl2X[index] = item.CurveControl2.X + offset.X;
                    _scene.CurveControl2Y[index] = item.CurveControl2.Y + offset.Y;
                    _scene.SetLineEndpointStyle(index, startEndpoint: true, item.StartEndpointStyle);
                    _scene.SetLineEndpointStyle(index, startEndpoint: false, item.EndEndpointStyle);
                }
            }

            if (index < 0) continue;

            // Keep each source chunk or existing component independently selectable.
            var sourceComponent = _scene.GetImportedComponent(index);
            if (item.BlockChunk is not null || sourceComponent > 0)
            {
                var key = item.BlockChunk is { } chunk
                    ? (0, item.Layer, (SceneBlockChunk?)chunk) : (sourceComponent, 0, null);
                if (!pastedComponents.TryGetValue(key, out var component))
                {
                    occupiedComponents ??= _scene.ObjectImportedComponent.Take(originalObjectCount).ToHashSet();
                    do { component = ++nextComponent; } while (!occupiedComponents.Add(component));
                    pastedComponents.Add(key, component);
                }
                _scene.ObjectImportedComponent[index] = component;
            }
            pasted.Add(index);
        }

        var previousGroups = CapturePrivateGroupIds();
        var pastedInstances = sceneContainer is not null
            ? PasteSceneDrawingInstances(sceneContainer, instances, offset)
            : PasteCopiedDrawingObjectInstances(container!, instances, offset);
        // The batch must be complete before the snapshot, selection or merge sees the new objects.
        bulkAppend.Dispose();
        if (pasted.Count == 0 && pastedInstances.Count == 0)
        {
            if (instanceSnapshot is not null) container!.RestoreInstanceSnapshot(instanceSnapshot);
            if (sceneContainer is not null && sceneInstances is not null) sceneContainer.RestoreInstanceSnapshot(sceneInstances);
            RestoreCanvasMutationSnapshot(snapshot);
            return false;
        }
        if (sceneContainer is not null)
            PushSceneTimelineUndo(sceneContainer, snapshot.Timeline!, sceneLayers, sceneInstances, playheadFrame: _frame);
        else PushUndoSnapshot(snapshot, container, instanceSnapshot);
        RecordCreatedPrivateGroups(previousGroups);
        SetMixedSelection(
            pasted,
            pastedInstances,
            pastedInstances.Count > 0 ? pastedInstances[^1] : null);
        if (pasted.Count > 0 && !preserveOverlap)
        {
            MergeSelectedFillsAfterGeometryEdit(connectNearby: true);
            MergeCompatibleLinesAfterDrawingOperation(LocalLineMergeScope(_selectedObjects));
            MaterializeEditedStrokeIntersections(_selectedObjects.ToArray());
        }
        if (pastedInstances.Count > 0)
        {
            SetSceneInstanceSelectionCore(
                pastedInstances,
                pastedInstances[^1],
                preserveDrawingSelection: true);
        }
        _hierarchyPanel.RefreshScene();
        _timeline.RefreshTimeline();
        if (pastedInstances.Count > 0 || IsSceneMaskEditing()) RebuildDrawingObjectUnderlay();
        if (pastedInstances.Count > 0) RefreshDrawingObjectAssetPresentation();
        UpdateInspector();
        _stage.Invalidate();
        return true;
    }

    private int[] SelectedActiveDrawingObjectIndices()
    {
        var targets = _selectedObjects
            .Where(index => (uint)index < _scene.ObjectCount && _scene.IsObjectActive(index, _frame))
            .Distinct()
            .ToArray();
        if (targets.Length == 0
            && (uint)_selectedObject < _scene.ObjectCount
            && _scene.IsObjectActive(_selectedObject, _frame))
        {
            targets = [_selectedObject];
        }
        return targets;
    }

    private bool TryPrepareSelectedDrawingObjectsForCommand(
        VectorSceneSnapshot snapshot,
        out int[] targets)
    {
        targets = SelectedActiveDrawingObjectIndices();
        if (targets.Length == 0) return false;
        if (_selectedElements.Count == 0) return true;

        var materialized = _scene.MaterializeSelectedParts(
            _selectedElements.Select(hit => hit.Key).ToArray(),
            _frame);
        if (materialized.Success && materialized.Parts.Length > 0)
        {
            targets = materialized.Parts
                .Select(part => part.Result.ObjectIndex)
                .Distinct()
                .ToArray();
            return targets.Length > 0;
        }

        _scene.RestoreSnapshot(snapshot);
        _scene.EditFrame = _frame;
        SyncSelectionToStage();
        return false;
    }

    private bool FlipSelectedDrawingObjects(bool horizontal)
    {
        if (DrawingToolsBlocked()) return false;
        if (SelectedSceneInstances().Count > 0)
        {
            return FlipSelectedNestedDrawingObjects(horizontal);
        }
        var snapshot = CreateCanvasMutationSnapshot();
        if (!TryPrepareSelectedDrawingObjectsForCommand(snapshot, out var targets)
            || targets.Any(index => IsWholeObjectOnlyObject(index)
                && _scene.ShapeKind[index] != ShapeKind.Bitmap)
            || !_scene.FlipObjects(targets, horizontal))
        {
            RestoreCanvasMutationSnapshot(snapshot);
            return false;
        }

        SetSelection(targets);
        ApplySelectedFillOverwriteAfterGeometryEdit();
        MergeSelectedFillsAfterGeometryEdit(connectNearby: true);
        MergeCompatibleLinesAfterDrawingOperation(LocalLineMergeScope(_selectedObjects));
        MaterializeEditedStrokeIntersections(_selectedObjects.ToArray());
        PushUndoSnapshot(snapshot);
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
        return true;
    }

    private List<DrawingObjectInstanceDefinition> PasteCopiedDrawingObjectInstances(
        DrawingObjectDefinition container, IReadOnlyList<ClipboardDrawingObjectInstance> instances, PointF offset)
    {
        var targetLayerId = container.Scene.ResolveInstanceLayerId(null);
        var pasted = new List<DrawingObjectInstanceDefinition>(instances.Count);
        foreach (var item in instances)
        {
            var baseState = item.BaseState with
            {
                X = VectorUnits.Quantize(item.BaseState.X + offset.X),
                Y = VectorUnits.Quantize(item.BaseState.Y + offset.Y)
            };
            if (!_project.TryAddDrawingObjectInstance(
                    container.Id,
                    item.DrawingObjectId,
                    baseState.Position,
                    targetLayerId,
                    out var instance)
                || instance is null)
            {
                continue;
            }

            instance.Name = item.Name;
            instance.SetStateAtFrame(0, baseState);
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

    private bool PasteCopiedSceneInstancesWithOffset(IReadOnlyList<ClipboardDrawingObjectInstance> instances, PointF offset)
    {
        if (IsShotDirectorContext()) return false;
        var scene = ActiveScene();
        if (scene is null || instances.Count == 0) return false;

        var targetLayerId = scene.ActiveLayerId;
        var timelineSnapshot = scene.Timeline.CreateSnapshot();
        var instanceSnapshot = scene.CreateInstanceSnapshot();
        var timelineSelection = _timeline.CaptureSelectionSnapshot();
        var pasted = new List<DrawingObjectInstanceDefinition>(instances.Count);
        var previousGroups = CapturePrivateGroupIds();
        foreach (var item in instances)
        {
            var baseState = item.BaseState with
            {
                X = VectorUnits.Quantize(item.BaseState.X + offset.X),
                Y = VectorUnits.Quantize(item.BaseState.Y + offset.Y)
            };
            if (!_project.TryAddSceneInstance(
                    scene.Id,
                    item.DrawingObjectId,
                    baseState.Position,
                    baseState.Z,
                    targetLayerId,
                    out var instance)
                || instance is null)
            {
                continue;
            }

            instance.Name = item.Name;
            instance.SetStateAtFrame(0, baseState);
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

        if (pasted.Count == 0)
        {
            scene.RestoreInstanceSnapshot(instanceSnapshot);
            scene.Timeline.RestoreSnapshot(timelineSnapshot);
            scene.SynchronizeTimelineTracks();
            return false;
        }

        PushSceneTimelineUndo(
            scene,
            timelineSnapshot,
            instanceSnapshot: instanceSnapshot,
            playheadFrame: _frame,
            timelineSelection: timelineSelection);
        RecordCreatedPrivateGroups(previousGroups);
        _timeline.RefreshTimeline();
        SetSceneInstanceSelection(pasted, pasted[^1]);
        RebuildSceneComposition();
        _hierarchyPanel.RefreshScene();
        _sceneEditorPanel.BindProject(_scenes, _activeSceneIndex, _drawingObjects);
        UpdateInspector();
        _stage.Invalidate();
        return true;
    }

    private bool MoveSelectedDrawingObjectsInStack(int direction)
    {
        if (IsShotDirectorContext() || direction == 0) return false;
        if (IsSceneCompositionContext() && SelectedSceneInstances().Count > 0) return MoveSelectedSceneInstancesInStack(direction);
        if (DrawingToolsBlocked()) return false;
        if (SelectedSceneInstances().Count > 0)
        {
            return MoveSelectedNestedDrawingObjectsInStack(direction);
        }
        var snapshot = CreateCanvasMutationSnapshot();
        if (!TryPrepareSelectedDrawingObjectsForCommand(snapshot, out var targets)
            || !_scene.MoveObjectsInLayerStack(targets, direction, _frame))
        {
            RestoreCanvasMutationSnapshot(snapshot);
            return false;
        }

        SetSelection(targets);
        PushUndoSnapshot(snapshot);
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
        return true;
    }

    private bool FlipSelectedNestedDrawingObjects(bool horizontal)
    {
        if (!IsEditableDrawingContext()) return false;
        var instances = SelectedSceneInstances();
        if (instances.Count == 0 || !TryGetSelectedSceneInstanceBounds(out var bounds)) return false;

        var centerX = bounds.Left + bounds.Width * 0.5f;
        var centerY = bounds.Top + bounds.Height * 0.5f;
        var changed = false;
        _sceneInstanceTimelineEnsuredKeys.Clear();
        _sceneInstanceTimelineEditedFrames.Clear();
        foreach (var instance in instances)
        {
            var editFrame = PrepareInstanceStateTimelineEdit(instance);
            var state = instance.EvaluateState(editFrame);
            changed |= instance.SetStateAtFrame(
                editFrame,
                horizontal
                    ? state with
                    {
                        X = VectorUnits.Quantize(centerX * 2 - state.X),
                        ScaleX = -state.ScaleX
                    }
                    : state with
                    {
                        Y = VectorUnits.Quantize(centerY * 2 - state.Y),
                        ScaleY = -state.ScaleY
                    });
        }
        if (!changed)
        {
            ClearInstanceTimelineEditTracking();
            return false;
        }

        RefreshEditedInstanceTimelineTweens();
        ClearInstanceTimelineEditTracking();
        _sceneInstanceTimelineDirty = false;
        _timeline.RefreshTimeline();
        RebuildDrawingObjectUnderlay();
        SetSceneInstanceSelection(instances, instances.FirstOrDefault(instance =>
            string.Equals(instance.Id, _selectedSceneInstanceId, StringComparison.Ordinal)));
        UpdateInspector();
        _stage.Invalidate();
        return true;
    }

    private bool CanMoveSelectedInstancesInStack(int direction)
    {
        var instanceIds = SelectedSceneInstances().Select(instance => instance.Id).ToArray();
        if (direction == 0 || instanceIds.Length == 0) return false;
        if (IsSceneCompositionContext())
        {
            var scene = ActiveScene();
            return scene is not null
                && !IsScene3DView()
                && _project.CanMoveSceneInstancesInLayer(scene.Id, instanceIds, direction);
        }

        var container = ActiveDrawingObject();
        return container is not null
            && _project.CanMoveDrawingObjectInstancesInLayer(container.Id, instanceIds, direction);
    }

    private bool MoveSelectedSceneInstancesInStack(int direction)
    {
        if (IsShotDirectorContext()
            || !IsSceneCompositionContext()
            || IsScene3DView()
            || direction == 0)
        {
            return false;
        }
        var scene = ActiveScene();
        var instanceIds = SelectedSceneInstances().Select(instance => instance.Id).ToArray();
        if (scene is null
            || instanceIds.Length == 0
            || !_project.CanMoveSceneInstancesInLayer(scene.Id, instanceIds, direction))
        {
            return false;
        }

        var timelineSnapshot = scene.Timeline.CreateSnapshot();
        var instanceSnapshot = scene.CreateInstanceSnapshot();
        var playheadFrame = _frame;
        var timelineSelection = _timeline.CaptureSelectionSnapshot();
        var primaryInstanceId = _selectedSceneInstanceId;
        if (!_project.TryMoveSceneInstancesInLayer(scene.Id, instanceIds, direction)) return false;

        PushSceneTimelineUndo(
            scene,
            timelineSnapshot,
            instanceSnapshot: instanceSnapshot,
            playheadFrame: playheadFrame,
            timelineSelection: timelineSelection);
        _timeline.RefreshTimeline();
        RebuildSceneComposition();
        RestoreTimelineInstanceSelection(instanceIds, primaryInstanceId);
        _hierarchyPanel.RefreshScene();
        _sceneEditorPanel.BindProject(_scenes, _activeSceneIndex, _drawingObjects);
        UpdateInspector();
        _stage.Invalidate();
        return true;
    }

    private bool MoveSelectedNestedDrawingObjectsInStack(int direction)
    {
        if (IsSceneCompositionContext() || direction == 0) return false;
        var container = ActiveDrawingObject();
        var instances = SelectedSceneInstances();
        var instanceIds = instances.Select(instance => instance.Id).ToArray();
        if (container is null
            || instanceIds.Length == 0
            || !_project.TryMoveDrawingObjectInstancesInLayer(container.Id, instanceIds, direction))
        {
            return false;
        }

        RebuildDrawingObjectUnderlay();
        SetSceneInstanceSelection(instances, instances.FirstOrDefault(instance =>
            string.Equals(instance.Id, _selectedSceneInstanceId, StringComparison.Ordinal)));
        UpdateInspector();
        _stage.Invalidate();
        return true;
    }

}
