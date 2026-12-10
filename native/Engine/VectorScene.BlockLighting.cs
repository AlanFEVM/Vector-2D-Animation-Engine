namespace VectorAnimationEngine;

internal sealed partial class VectorScene
{
    internal void AddChunkBlockBitmap(int layer, SceneBlockGrid grid, SceneBlockGrid.Cell cell, BitmapObjectData data)
    {
        var reserved = (long)grid.Columns * grid.Rows * grid.SectionDepth;
        _nextObjectOrder = Math.Max(_nextObjectOrder, reserved);
        var index = AddBitmapObject(layer, grid.ArtworkCenter(cell, data.PlacedSize.Height), data);
        // Keep translucent front cells above the cells behind them, including after edits.
        ObjectOrder[index] = reserved - grid.Encode(cell);
    }

    internal void RestoreKeyedBlockPaintOrder(SceneBlockGrid grid)
    {
        if (grid.SectionDepth <= 0) return;
        var keyedLayers = Timeline.Tracks.Where(track => grid.Layers.Values.Contains(track.TargetId))
            .Select(track => (Layer: Array.IndexOf(LayerIds, track.TargetId),
                Frames: track.Keyframes.Where(key => key.BlockCel is not null).Select(key => key.Frame).ToHashSet()))
            .Where(item => item.Layer >= 0 && item.Frames.Count > 0)
            .ToDictionary(item => item.Layer, item => item.Frames);
        if (keyedLayers.Count == 0) return;

        var reserved = (long)grid.Columns * grid.Rows * grid.SectionDepth;
        var changed = false;
        foreach (var (index, bitmap) in _bitmapObjects)
        {
            if ((uint)index >= ObjectCount || bitmap.BlockGridKey is not { } key || key < 0 || key >= reserved
                || !keyedLayers.TryGetValue(ObjectLayer[index], out var frames) || !frames.Contains(ObjectKeyframeFrame[index])
                || !grid.Layers.TryGetValue(grid.Decode(key).Depth, out var layerId) || layerId != LayerIds[ObjectLayer[index]]
                || ObjectOrder[index] == reserved - key) continue;
            ObjectOrder[index] = reserved - key;
            changed = true;
        }
        if (!changed) return;
        _nextObjectOrder = Math.Max(_nextObjectOrder, reserved);
        GeometryRevision++;
    }

    internal void RestoreFlatGroundCover(SceneBlockGrid grid)
    {
        var groundCoverAssets = grid.Palette.Where(material => BlockGridMaterial.IsFlatGroundCover(material.Name))
            .Select(material => material.AssetId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (groundCoverAssets.Count == 0) return;

        var fullSize = SceneBlockGrid.FaceSize(grid.CellSize, false);
        var flatSize = SceneBlockGrid.FaceSize(grid.CellSize, true);
        var blockCels = new Dictionary<(int Layer, int Frame), SceneBlockCel?>();
        var changed = false;
        // Restore the new projection on legacy grid-owned artwork while preserving its cell and Cel.
        foreach (var index in _bitmapObjects.Keys.ToArray())
        {
            if (!TryGetBitmapObjectData(index, out var bitmap) || bitmap.BlockGridKey is not >= 0
                || !groundCoverAssets.Contains(bitmap.ImageAssetId) || bitmap.PlacedSize != fullSize
                || Width[index] != fullSize.Width || Height[index] != fullSize.Height || Angle[index] != 0
                || bitmap.IsBrokenApart || bitmap.VisibleContours is not null || TryGetObjectDistortionsView(index, out _)) continue;

            var key = bitmap.BlockGridKey.Value;
            if (key / ((long)grid.Columns * grid.Rows) > int.MaxValue) continue;
            var cell = grid.Decode(key);
            var layer = ObjectLayer[index];
            if (!grid.Layers.TryGetValue(cell.Depth, out var layerId) || LayerIds[layer] != layerId) continue;
            var frame = ObjectKeyframeFrame[index];
            if (!blockCels.TryGetValue((layer, frame), out var cel))
            {
                cel = Timeline.FindTrackByTargetId(layerId)?.KeyframeAt(frame)?.BlockCel;
                blockCels.Add((layer, frame), cel);
            }
            var materialIndex = grid.Get(cell);
            if (cel is not null)
            {
                var cellIndex = Array.BinarySearch(cel.Positions, key);
                if (cellIndex < 0) continue;
                materialIndex = cel.Materials[cellIndex];
            }
            if (materialIndex < 0) continue;
            var material = grid.Palette[materialIndex];
            if (material.AssetId != bitmap.ImageAssetId || !BlockGridMaterial.IsFlatGroundCover(material.Name)) continue;

            var shiftY = grid.ArtworkCenter(cell, flatSize.Height).Y - grid.ArtworkCenter(cell).Y;
            TryUpdateBitmapObject(index, bitmap.WithPlacedSize(flatSize), rebuildSpatialIndex: false);
            TranslateObjectForPreview(index, 0, shiftY);
            changed = true;
        }
        if (!changed) return;
        RebuildGeometryIndex();
        RebuildSummaries();
    }

    internal void UpdateBlockLighting(IEnumerable<(int Index, uint Shadows, uint Warmth)> edits)
    {
        foreach (var (index, shadows, warmth) in edits)
        {
            var prior = _bitmapObjects[index];
            _bitmapObjects[index] = prior.WithAppearance(shadows, warmth, prior.LeafTextureVariant);
        }
        GeometryRevision++;
    }

    internal void UpdateBlockAppearance(IReadOnlyList<(int Index, uint Shadows, uint Warmth, byte LeafVariant)> edits)
    {
        foreach (var (index, shadows, warmth, leafVariant) in edits)
            _bitmapObjects[index] = _bitmapObjects[index].WithAppearance(shadows, warmth, leafVariant);
        GeometryRevision++;
    }
}
