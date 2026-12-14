namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private SceneBlockChunkTimeline? _minecraftChunkEditor;
    private string? _minecraftOuterTrackId;
    private bool _minecraftDepthEventsWired;
    // Set once the chunk session changed blocks, hidden depths or locks, so leaving the chunk can
    // ask for confirmation before the edits show up in the main scene.
    private bool _minecraftChunkChanged;

    /// <summary>
    /// Chunk depth rows own one Z slice of one chunk, so their eye and lock act on the grid
    /// instead of the shared 16-deep scene layer the outer timeline shows.
    /// </summary>
    private void WireMinecraftDepthEvents()
    {
        if (_minecraftDepthEventsWired) return;
        _minecraftDepthEventsWired = true;
        _timeline.ChunkDepthVisibilityRequested += ToggleMinecraftDepthVisibility;
        _timeline.ChunkDepthLockRequested += ToggleMinecraftDepthLock;
    }

    private void ToggleMinecraftDepthVisibility(int depth, bool visible)
    {
        if (_minecraftChunkEditor is not { } editor || ActiveScene() is not { BlockGrid: { } grid } scene
            || !ReferenceEquals(editor.Scene, scene) || !ReferenceEquals(editor.Grid, grid)) return;
        var hidden = !visible;
        if (grid.IsDepthHidden(editor.Chunk, depth) == hidden) return;
        try
        {
            if (!MinecraftBlockEditing.SetDepthHidden(_project, scene, grid, editor.Chunk, depth, hidden)) return;
        }
        catch (InvalidOperationException error)
        {
            ReportMinecraftDepthEdit(error.Message);
            return;
        }
        PushPanelHistory(new(_project, () => Restore(hidden), () => Restore(!hidden)));
        RefreshMinecraftDepthState(scene);
        ReportMinecraftDepthEdit(string.Format(
            UiLocalization.T(hidden ? "Hidden depth {0} in this chunk." : "Showing depth {0} in this chunk."), depth));

        void Restore(bool value)
        {
            MinecraftBlockEditing.SetDepthHidden(_project, scene, grid, editor.Chunk, depth, value);
            RefreshMinecraftDepthState(scene);
        }
    }

    private void ToggleMinecraftDepthLock(int depth)
    {
        if (_minecraftChunkEditor is not { } editor || ActiveScene() is not { BlockGrid: { } grid } scene
            || !ReferenceEquals(editor.Scene, scene) || !ReferenceEquals(editor.Grid, grid)) return;
        var locked = !grid.IsDepthLocked(editor.Chunk, depth);
        if (!MinecraftBlockEditing.SetDepthLocked(grid, editor.Chunk, depth, locked)) return;
        PushPanelHistory(new(_project, () => Set(!locked), () => Set(locked)));
        RefreshMinecraftDepthState(scene);
        ReportMinecraftDepthEdit(string.Format(
            UiLocalization.T(locked ? "Locked depth {0} in this chunk." : "Unlocked depth {0} in this chunk."), depth));

        void Set(bool value)
        {
            MinecraftBlockEditing.SetDepthLocked(grid, editor.Chunk, depth, value);
            RefreshMinecraftDepthState(scene);
        }
    }

    private void RefreshMinecraftDepthState(SceneDefinition scene)
    {
        _minecraftChunkChanged = true;
        MarkProjectDirty();
        if (ReferenceEquals(ActiveScene(), scene) && IsSceneCompositionContext()) RebuildSceneComposition();
        RefreshNativeExtensionInspector();
        RefreshStageLayerContentHighlight();
        _timeline.Invalidate();
        _stage.Invalidate();
    }

    /// <summary>
    /// Leaving the chunk makes the edits visible in the main scene, so ask once before returning.
    /// </summary>
    private bool ConfirmMinecraftChunkExit()
    {
        if (!_minecraftChunkChanged) return true;
        return ModernMessageDialog.Show(
            this,
            UiLocalization.T("You changed blocks or depth layers in this chunk. Apply them and return to the main scene?"),
            UiLocalization.T("MC Chunk"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button1) == DialogResult.Yes;
    }

    private void ReportMinecraftDepthEdit(string message)
    {
        if (_extensionInspectorPage is MinecraftSceneExtensionPanel panel) panel.ReportBlockEdit(message);
    }

    partial void HandleNativeExtensionStageDoubleClick(MouseEventArgs e, ref bool handled)
    {
        if (!_minecraftExtensionEnabled || e.Button != MouseButtons.Left || _minecraftChunkEditor is not null || IsBlockSceneLayerEditing()
            || _tool is not (ToolMode.Select or ToolMode.ObjectSelect)
            || !TryHitMinecraftChunk(e.Location, out var scene, out var chunk, out var depth)) return;
        OpenMinecraftChunk(scene, chunk, depth);
        handled = true;
    }

    private bool TrySelectMinecraftChunk(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _tool is not (ToolMode.Select or ToolMode.ObjectSelect or ToolMode.Transform or ToolMode.Distort)
            || IsSceneMaskEditing() || _playing) return false;
        if (!TryHitMinecraftChunk(e.Location, out var scene, out var chunk, out var depth))
        {
            _stage.SetBlockChunkOutline(null);
            return false;
        }

        ClearSelection();
        _stage.SetBlockChunkOutline(chunk.ArtworkBounds(scene.BlockGrid!, depth ?? chunk.Z * SceneBlockChunk.CellCount));
        return true;
    }

    private bool TryHitMinecraftChunk(Point location, out SceneDefinition scene, out SceneBlockChunk chunk, out int? editDepth)
    {
        scene = null!;
        chunk = default;
        editDepth = null;
        if (!IsScene2DFrontView() || IsShotDirectorContext() || IsSceneMaskEditing()
            || ActiveScene() is not { BlockGrid: { } grid } active
            || !TryGetMinecraftWorld(location, out var world)
            || !grid.TrySynchronizeArtworkOffsets(active.DrawingScene, _project)) return false;

        // Leave a foreground character or drawing to the normal selection routing.
        var objectIndex = -1;
        if (active.Instances.Count > 0 && IsSceneDrawingContext()
            && TryResolveSceneInstanceAt(world, out _)) return false;
        if (_stage.RendersReferenceProjection)
            _stage.TryHitTestProjectedObject(location, 0, out objectIndex);
        else
        {
            var hit = _scene.HitTestElement(world, _frame, 0);
            if (hit.IsValid) objectIndex = hit.Key.ObjectIndex;
        }
        if ((uint)objectIndex < _scene.ObjectCount)
        {
            if (!_scene.TryGetBitmapObjectData(objectIndex, out var bitmap) || bitmap.BlockGridKey is not { } key)
                return false;
            editDepth = grid.Decode(key < 0 ? ~key : key).Depth;
        }
        if (objectIndex < 0 && !grid.Layers.Values.Any(id =>
        {
            var layer = Array.IndexOf(active.DrawingScene.LayerIds, id);
            return layer >= 0 && active.DrawingScene.IsLayerEffectivelyVisible(layer)
                && !active.DrawingScene.IsLayerEffectivelyLocked(layer);
        })) return false;

        var footprintDepth = editDepth ?? grid.Layers.Keys.Min();
        if (active.Timeline.FindTrack(_timeline.ActiveTrackId ?? "")?.TargetId is { } layerId)
        {
            // The outer layer names a 16-deep slab, so the first depth that maps to it is the
            // slab's front depth.
            foreach (var (depth, gridLayerId) in grid.Layers.OrderBy(pair => pair.Key))
            {
                if (gridLayerId != layerId) continue;
                var layer = Array.IndexOf(active.DrawingScene.LayerIds, layerId);
                if (layer >= 0 && active.DrawingScene.IsLayerEffectivelyVisible(layer)
                    && !active.DrawingScene.IsLayerEffectivelyLocked(layer)) footprintDepth = depth;
                break;
            }
        }
        if (!TryGetMinecraftCell(world, grid, footprintDepth, out var x, out var y, out _)) return false;
        var slab = grid.SectionDepth > 0 ? SceneBlockChunk.Bucket(footprintDepth) : 0;
        scene = active;
        chunk = new(SceneBlockChunk.Bucket(x), SceneBlockChunk.Bucket(y), slab);
        if (grid.SectionDepth > 0 && (editDepth is not { } hitDepth || SceneBlockChunk.Bucket(hitDepth) != slab))
        {
            editDepth = null;
            foreach (var (cell, material) in grid.Column(x, y, visibleOnly: true, chunkDepth: slab))
            {
                var layer = Array.IndexOf(active.DrawingScene.LayerIds, grid.Layers[cell.Depth]);
                if (layer < 0 || !active.DrawingScene.IsLayerEffectivelyVisible(layer)
                    || _project.FindImageAsset(grid.Palette[material].AssetId) is null) continue;
                editDepth = cell.Depth;
                break;
            }
        }
        if (editDepth is { } resolvedDepth && grid.LayerOffset(resolvedDepth) != grid.LayerOffset(footprintDepth)
            || editDepth is null && !grid.LayerOffset(footprintDepth).IsEmpty) editDepth = footprintDepth;
        return true;
    }

    private bool TryGetMinecraftWorld(Point location, out PointF world)
    {
        world = default;
        if (_stage.RendersReferenceProjection)
        {
            if (!_stage.TryGetReferenceRay(location, out var ray) || Math.Abs(ray.Direction.Z) < 0.000001f) return false;
            var distance = -ray.Origin.Z / ray.Direction.Z;
            if (distance <= 0) return false;
            var point = ray.Origin + ray.Direction * distance;
            world = new(point.X, point.Y);
        }
        else world = _stage.ScreenToWorld(location);
        return true;
    }

    private bool TryGetMinecraftCell(Point location, SceneBlockGrid grid, int depth, out int x, out int y, out PointF world)
    {
        x = y = -1;
        world = default;
        return TryGetMinecraftWorld(location, out var stageWorld)
            && TryGetMinecraftCell(stageWorld, grid, depth, out x, out y, out world);
    }

    private static bool TryGetMinecraftCell(PointF stageWorld, SceneBlockGrid grid, int depth, out int x, out int y, out PointF world)
    {
        var offset = grid.LayerOffset(depth);
        world = new(stageWorld.X - offset.X, stageWorld.Y - offset.Y);
        x = (int)MathF.Floor(world.X / grid.CellSize + grid.Columns * 0.5f);
        y = (int)MathF.Floor(world.Y / grid.CellSize + grid.Rows * 0.5f);
        return grid.Contains(x, y);
    }

    partial void OpenNativeExtensionChunk(SceneDefinition scene, SceneBlockChunk chunk) => OpenMinecraftChunk(scene, chunk);

    private void OpenMinecraftChunk(SceneDefinition scene, SceneBlockChunk chunk, int? depth = null)
    {
        if (!_minecraftExtensionEnabled || scene.BlockGrid is not { } grid || !chunk.ExistsIn(grid) || !_scenes.Contains(scene)
            || !CommitTextEdit()) return;
        if (IsSymbolEditing && !ExitSceneSymbolEditing()) return;

        CloseNativeExtensionChunk(restoreTimeline: true);
        FinishPointerInteractionForContextChange();
        StopPlayback();
        if (!IsSceneCompositionContext() || !ReferenceEquals(ActiveScene(), scene))
        {
            _workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
            SelectScenePreservingHistory(_scenes.ToList().IndexOf(scene));
        }
        if (!ReferenceEquals(ActiveScene(), scene) || !IsScene2DFrontView() || IsSceneMaskEditing()) return;
        if (!CanEnterBlockBuilding(scene)) return;
        _blockSceneLayerEditing.Remove(scene);

        if (MinecraftBlockEditing.RefreshLighting(scene) > 0)
        {
            MarkProjectDirty();
            RebuildSceneComposition();
        }
        var editor = new SceneBlockChunkTimeline(scene, grid, chunk);
        if (editor.TimelineTargetIds.Count == 0) return;
        _minecraftOuterTrackId = _timeline.ActiveTrackId;
        _minecraftChunkEditor = editor;
        _minecraftChunkChanged = false;
        WireMinecraftDepthEvents();
        ClearSelection();
        ActivateTool(ToolMode.Select);
        _timeline.BindContext(editor);
        if (depth is { } targetDepth && editor.TryGetDepth(SceneBlockChunkTimeline.TargetId(targetDepth), out _)
            && !editor.IsDepthHidden(targetDepth))
            _timeline.SelectSingleLayerTarget(SceneBlockChunkTimeline.TargetId(targetDepth), notifyActiveLayerChanged: false);
        else
        {
            foreach (var target in editor.TimelineTargetIds)
            {
                if (!editor.TryGetDepth(target, out var candidate) || editor.IsDepthHidden(candidate)) continue;
                _timeline.SelectSingleLayerTarget(target, notifyActiveLayerChanged: false);
                break;
            }
        }
        SyncTimelineFrameRange();
        _timeline.CurrentFrame = _frame;
        RefreshNativeExtensionChunkOutline();
        _stage.SetBlockChunkFocus(grid.SectionDepth > 0 ? chunk : null);
        UpdateSymbolEditingBreadcrumb();
        _drawingObjectTabs.ScrollControlIntoView(_symbolEditingReturnButton!);
        LayoutToolPalette();
        RefreshToolButtons();
        OpenMinecraftSceneExtension();
        RefreshNativeExtensionInspector();
        RefreshStageLayerContentHighlight();
        _stage.Focus();
    }

    partial void CloseNativeExtensionChunk(bool restoreTimeline, ref bool handled)
    {
        // A stroke that is still under the pointer belongs to this chunk, so finish it first.
        CommitMinecraftBlockBrush();
        // Returning to the main scene publishes the chunk edits, so confirm that step first.
        if (restoreTimeline && _minecraftChunkEditor is not null && !ConfirmMinecraftChunkExit())
        {
            handled = true;
            return;
        }
        _minecraftChunkChanged = false;
        ClearNativeExtensionSelection();
        _minecraftClipboard = null;
        _stage.SetBlockChunkFocus(null);
        _stage.SetBlockChunkOutline(null);
        if (_minecraftChunkEditor is not { } editor) return;
        var outerTrack = _minecraftOuterTrackId;
        _minecraftChunkEditor = null;
        _minecraftOuterTrackId = null;
        UpdateSymbolEditingBreadcrumb();
        LayoutToolPalette();
        // The block brush only exists inside a chunk, so the tool list must refresh on the way out.
        EnsureToolValidForSceneContext();
        RefreshToolButtons();
        handled = true;
        if (_extensionInspectorPage is MinecraftSceneExtensionPanel panel) panel.EndChunkEditing();
        if (!restoreTimeline || !ReferenceEquals(ActiveScene(), editor.Scene)
            || !ReferenceEquals(_timeline.Context, editor)) return;
        _timeline.BindSceneDefinition(editor.Scene);
        SyncTimelineFrameRange();
        _timeline.CurrentFrame = _frame;
        if (outerTrack is not null)
        {
            var trackIndex = TrackIndex(editor.Scene.Timeline, outerTrack);
            if (trackIndex >= 0) _timeline.ActiveTrackIndex = trackIndex;
        }
        if (IsScene2DFrontView()) _stage.SetBlockChunkOutline(editor.Chunk.ArtworkBounds(editor.Grid,
            editor.Chunk.Z * SceneBlockChunk.CellCount));
        RefreshNativeExtensionInspector();
        RefreshStageLayerContentHighlight();
        _stage.Focus();
    }

    partial void RefreshNativeExtensionChunkOutline()
    {
        if (_minecraftChunkEditor is not { } editor) return;
        var (_, depth) = MinecraftActiveLayer(editor.Scene);
        if (depth < 0) depth = editor.Grid.Layers.Keys.Min();
        _stage.SetBlockChunkOutline(editor.Chunk.ArtworkBounds(editor.Grid, depth), editing: true);
    }
}
