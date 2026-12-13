namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    // Transient overrides don't change the document revision. Only bypass batching
    // if one of their targets could actually be in a retained grid texture.
    internal bool PreviewTouchesBlockTiles(VectorScene scene)
    {
        if (ReferenceEquals(_distortPreviewScene, scene))
            foreach (var index in _distortPreviewOverrides.Keys)
                if (IsTile(index)) return true;
        if (ReferenceEquals(_dragPreviewSourceScene, scene))
            foreach (var index in _dragPreviewHiddenObjects)
                if (IsTile(index)) return true;
        if (SelectionDragPreviewActive)
            foreach (var element in _selectedElements)
                if (IsTile(element.Key.ObjectIndex)) return true;
        return false;

        bool IsTile(int index) => (uint)index >= scene.ObjectCount
            || scene.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey.HasValue;
    }
}
