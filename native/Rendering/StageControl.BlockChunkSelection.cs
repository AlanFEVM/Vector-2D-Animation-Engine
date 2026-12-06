namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private SceneBlockGrid? _blockChunkSelectionGrid;
    private (VectorScene Scene, long Geometry, long Content, long Selection, int Frame)? _blockChunkSelectionKey;
    private readonly Dictionary<(int Layer, SceneBlockChunk Chunk), (int Representative, RectangleF Bounds)> _blockChunkSelectionBoxes = [];

    internal void SetBlockChunkSelectionGrid(SceneBlockGrid? grid)
    {
        if (ReferenceEquals(_blockChunkSelectionGrid, grid)) return;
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

    internal bool UsesOnlyBlockChunkBoxes => _blockChunkSelectionGrid is not null
        && SelectedElements.Count == 0 && SelectedObjects.Count > 0
        && SelectedObjects.All(IsBlockChunkSelectionMember);

    private void EnsureBlockChunkSelectionBoxes()
    {
        var key = (Scene, Scene.GeometryRevision, Scene.ActiveContentRevision, SelectionRenderRevision, Frame);
        if (_blockChunkSelectionKey == key) return;
        _blockChunkSelectionKey = key;
        _blockChunkSelectionBoxes.Clear();
        if (_blockChunkSelectionGrid is null) return;

        foreach (var index in SelectedObjects)
        {
            if (!TryGetBlockChunkSelectionGroup(index, out var group) || !Scene.IsObjectActive(index, Frame)) continue;
            var bounds = Scene.GetObjectWorldBounds(index);
            _blockChunkSelectionBoxes[group] = _blockChunkSelectionBoxes.TryGetValue(group, out var box)
                ? (box.Representative, RectangleF.Union(box.Bounds, bounds)) : (index, bounds);
        }
    }

    internal IEnumerable<RectangleF> BlockChunkSelectionBoxes()
    {
        EnsureBlockChunkSelectionBoxes();
        return _blockChunkSelectionBoxes.Values.Select(box => box.Bounds);
    }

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
        if (_blockChunkSelectionGrid is null || SelectedObjects.Count == 0 || DrawingObjectSelectionVisible
            || !SelectedObjects.All(IsBlockChunkSelectionMember)) return null;
        EnsureBlockChunkSelectionBoxes();
        if (_blockChunkSelectionBoxes.Count == 0) return null;
        if (_blockChunkSelectionBoxes.Count > 1)
            return string.Format(UiLocalization.T("{0} MC chunks"), _blockChunkSelectionBoxes.Count);
        var chunk = _blockChunkSelectionBoxes.Keys.First().Chunk;
        return $"{UiLocalization.T("MC Chunk")} ({chunk.X}, {chunk.Y})";
    }
}
