namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private SceneBlockGrid? _blockChunkSelectionGrid;
    private (VectorScene Scene, long Geometry, long Content, int[] Selection, int Frame)? _blockChunkSelectionKey;
    private readonly Dictionary<(int Layer, SceneBlockChunk Chunk), (int Representative, RectangleF Bounds)> _blockChunkSelectionBoxes = [];
    private bool _selectionContainsOnlyBlockChunks;
    private (VectorScene Scene, int Frame, int[] Selection)? _blockChunkDrag;
    private PointF _blockChunkDragOffset;

    internal bool BlockChunkDragActive => _blockChunkDrag is { } drag && ReferenceEquals(drag.Scene, Scene)
        && drag.Frame == Frame && ReferenceEquals(drag.Selection, _selectedObjects);
    internal PointF BlockChunkDragOffset => BlockChunkDragActive ? _blockChunkDragOffset : PointF.Empty;

    internal bool TryBeginBlockChunkDrag()
    {
        if (!UsesOnlyBlockChunkBoxes || RendersReferenceProjection || PlanarCanvasRotation != 0
            || Scene.HasDisplayLayerEffects || Scene.RequiresIsolatedLayerCompositing
            || SceneHasDistortionsForRendering(Scene) || RequiresObjectRendererForDragPreview(Scene)
            || CompositionMasksFor(Scene) is not null || HasSceneCompositionMaskClips(Scene)
            || ShotWorkspacePreviewActive || PlaybackActive || BlockChunkIsolationActive
            || UnderlayScene is not null || OnionSkinScene is not null || DragPreviewScene is not null)
            return false;

        // The regular drag dims overlapping, unselected artwork in front of the selection.
        // With the entire visible scene selected, both complete passes can share the tile cache.
        var selected = _selectedObjects.ToHashSet();
        foreach (var index in Scene.GetActiveObjectIndices(Frame))
        {
            var layer = Scene.ObjectLayer[index];
            if (!selected.Remove(index) || !Scene.ShouldRenderLayerContent(layer) || Scene.LayerOpacity[layer] != 1f
                || !Scene.IsObjectSelectable(index, Frame) || IsObjectHiddenForRendering(Scene, index)) return false;
        }
        if (selected.Count != 0) return false;

        _blockChunkDrag = (Scene, Frame, _selectedObjects);
        return true;
    }

    internal void SetBlockChunkDragOffset(PointF offset)
    {
        if (!BlockChunkDragActive || offset == _blockChunkDragOffset
            || !float.IsFinite(offset.X) || !float.IsFinite(offset.Y)) return;
        _blockChunkDragOffset = offset;
        RequestStageFrame(basePresentationChanged: false, preserveSelectionRenderCache: true);
    }

    internal bool ClearBlockChunkDrag(bool invalidate = true)
    {
        if (_blockChunkDrag is null) return false;
        _blockChunkDrag = null;
        _blockChunkDragOffset = PointF.Empty;
        if (invalidate) RequestStageFrame(basePresentationChanged: false, preserveSelectionRenderCache: true);
        return true;
    }

    internal T DrawTranslatedBlockChunkArtwork<T>(Func<T> draw)
    {
        var offset = BlockChunkDragOffset;
        var camera = new PointF(CameraX, CameraY);
        CameraX -= offset.X;
        CameraY -= offset.Y;
        try { return draw(); }
        finally
        {
            CameraX = camera.X;
            CameraY = camera.Y;
        }
    }

    internal void SetBlockChunkSelectionGrid(SceneBlockGrid? grid)
    {
        if (ReferenceEquals(_blockChunkSelectionGrid, grid)) return;
        ClearBlockChunkDrag(invalidate: false);
        _blockChunkSelectionGrid = grid;
        _blockChunkSelectionKey = null;
        SelectionRenderRevision++;
        InvalidateOverlay();
    }

    internal bool TryGetBlockChunkSelectionGroup(int index, out (int Layer, SceneBlockChunk Chunk) group)
    {
        group = default;
        if (_blockChunkSelectionGrid is not { } grid || !SceneBlockChunk.TryFromArtwork(grid, Scene, index, out var chunk))
            return false;
        group = (Scene.ObjectLayer[index], chunk);
        return true;
    }

    internal bool IsBlockChunkSelectionMember(int index) => TryGetBlockChunkSelectionGroup(index, out _);

    internal bool UsesOnlyBlockChunkBoxes
    {
        get
        {
            if (_blockChunkSelectionGrid is null || SelectedElements.Count != 0 || SelectedObjects.Count == 0) return false;
            EnsureBlockChunkSelectionBoxes();
            return _selectionContainsOnlyBlockChunks;
        }
    }

    private void EnsureBlockChunkSelectionBoxes()
    {
        var key = (Scene, Scene.GeometryRevision, Scene.ActiveContentRevision, _selectedObjects, Frame);
        if (_blockChunkSelectionKey == key) return;
        _blockChunkSelectionKey = key;
        _blockChunkSelectionBoxes.Clear();
        _selectionContainsOnlyBlockChunks = _blockChunkSelectionGrid is not null && SelectedObjects.Count > 0;
        if (_blockChunkSelectionGrid is null) return;

        foreach (var index in SelectedObjects)
        {
            if (!TryGetBlockChunkSelectionGroup(index, out var group))
            {
                _selectionContainsOnlyBlockChunks = false;
                continue;
            }
            if (!Scene.IsObjectActive(index, Frame)) continue;
            var bounds = Scene.GetObjectWorldBounds(index);
            _blockChunkSelectionBoxes[group] = _blockChunkSelectionBoxes.TryGetValue(group, out var box)
                ? (box.Representative, RectangleF.Union(box.Bounds, bounds)) : (index, bounds);
        }
    }

    internal IEnumerable<RectangleF> BlockChunkSelectionBoxes()
    {
        EnsureBlockChunkSelectionBoxes();
        var offset = BlockChunkDragOffset;
        foreach (var box in _blockChunkSelectionBoxes.Values)
        {
            var bounds = box.Bounds;
            bounds.Offset(offset);
            yield return bounds;
        }
    }

    internal (PointF TopLeft, PointF TopRight, PointF BottomRight, PointF BottomLeft) BlockChunkScreenCorners(RectangleF bounds) =>
        (WorldToScreen(bounds.Left, bounds.Top), WorldToScreen(bounds.Right, bounds.Top),
            WorldToScreen(bounds.Right, bounds.Bottom), WorldToScreen(bounds.Left, bounds.Bottom));

    internal bool TryHitSelectedBlockChunk(PointF world, out int representative)
    {
        EnsureBlockChunkSelectionBoxes();
        foreach (var box in _blockChunkSelectionBoxes.Values)
        {
            if (!box.Bounds.Contains(world) || !Scene.IsObjectSelectable(box.Representative, Frame)) continue;
            representative = box.Representative;
            return true;
        }
        representative = -1;
        return false;
    }

    internal string? GetBlockChunkSelectionLabel()
    {
        if (DrawingObjectSelectionVisible || !UsesOnlyBlockChunkBoxes) return null;
        if (_blockChunkSelectionBoxes.Count == 0) return null;
        if (_blockChunkSelectionBoxes.Count > 1)
            return string.Format(UiLocalization.T("{0} MC chunks"), _blockChunkSelectionBoxes.Count);
        var chunk = _blockChunkSelectionBoxes.Keys.First().Chunk;
        return $"{UiLocalization.T("MC Chunk")} ({chunk.X}, {chunk.Y})";
    }
}
