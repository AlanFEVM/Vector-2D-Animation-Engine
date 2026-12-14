namespace VectorAnimationEngine;

internal static class MinecraftBlockEditing
{
    private readonly record struct Stamp(SceneBlockGrid.Cell Cell, string? AssetId, uint ShadowCorners = 0, uint Warmth = 0,
        int? BiomeTintArgb = null, bool BiomeTintGrassSide = false, byte LeafVariant = 0, bool FlatGroundCover = false)
    {
        internal bool HasSameAppearance(Stamp other) => AssetId == other.AssetId
            && BiomeTintArgb == other.BiomeTintArgb && BiomeTintGrassSide == other.BiomeTintGrassSide
            && LeafVariant == other.LeafVariant && FlatGroundCover == other.FlatGroundCover;
    }

    /// <summary>
    /// Hides or shows one depth slice of one chunk. Hidden slices keep their blocks in the grid but
    /// stop projecting faces, so the blocks behind them become visible and nothing hidden is drawn.
    /// </summary>
    internal static bool SetDepthHidden(VectorProject project, SceneDefinition scene, SceneBlockGrid grid,
        SceneBlockChunk chunk, int depth, bool hidden)
    {
        if (scene.BlockGrid is not { SectionDepth: > 0 } || !grid.Layers.ContainsKey(depth)
            || !chunk.ExistsIn(grid) || grid.IsDepthHidden(chunk, depth) == hidden) return false;
        return ApplyChange(project, scene, grid, DepthColumns(grid, chunk),
            () => grid.SetDepthHidden(chunk, depth, hidden),
            () => grid.SetDepthHidden(chunk, depth, !hidden));
    }

    /// <summary>
    /// Hiding a depth turns solid blocks into air, so light can travel into the whole section and
    /// the shading of neighbouring chunks changes with it.
    /// </summary>
    private static IEnumerable<(int X, int Y)> DepthColumns(SceneBlockGrid grid, SceneBlockChunk chunk)
    {
        if (grid.LightDepth > 0)
        {
            for (var y = 0; y < grid.Rows; y++)
                for (var x = 0; x < grid.Columns; x++)
                    yield return (x, y);
            yield break;
        }
        var reach = SceneBlockLightVolume.Reach;
        var top = Math.Min(grid.Rows - 1, (chunk.Y + 1) * SceneBlockChunk.CellCount - 1 + reach);
        var right = Math.Min(grid.Columns - 1, (chunk.X + 1) * SceneBlockChunk.CellCount - 1 + reach);
        for (var y = Math.Max(0, chunk.Y * SceneBlockChunk.CellCount - reach); y <= top; y++)
            for (var x = Math.Max(0, chunk.X * SceneBlockChunk.CellCount - reach); x <= right; x++)
                yield return (x, y);
    }

    internal static bool SetDepthLocked(SceneBlockGrid grid, SceneBlockChunk chunk, int depth, bool locked) =>
        chunk.ExistsIn(grid) && grid.Layers.ContainsKey(depth) && grid.SetDepthLocked(chunk, depth, locked);

    internal static void Append(VectorScene drawing, SceneBlockGrid grid, SceneBlockGrid.Cell cell, int layer, uint shadowCorners, uint warmth) =>
        Add(drawing, grid, layer, grid.Encode(cell), BlockStamp(cell, grid.Palette[grid.Get(cell)], shadowCorners, warmth));

    private static Stamp BlockStamp(SceneBlockGrid.Cell cell, BlockGridMaterial material, uint shadows, uint warmth) =>
        new(cell, material.AssetId, shadows, warmth, material.BiomeTintArgb, material.BiomeTintGrassSide,
            BlockGridMaterial.LeafTextureVariant(material.Name, material.Occludes, cell),
            BlockGridMaterial.IsFlatGroundCover(material.Name));

    internal static int RefreshLighting(SceneDefinition scene)
    {
        if (scene.BlockGrid is not { } grid) return 0;
        grid.EnsureTreeHorizons();
        var drawing = scene.DrawingScene;
        var volume = grid.LightDepth > 0 ? grid.Lighting(rebuild: true) : null;
        var edits = new List<(int Index, uint Shadows, uint Warmth, byte LeafVariant)>();
        var area = (long)grid.Columns * grid.Rows;
        for (var index = 0; index < drawing.ObjectCount; index++)
        {
            if (drawing.ObjectKeyframeFrame[index] != 0 || !drawing.TryGetBitmapObjectData(index, out var bitmap)
                || bitmap.BlockGridKey is not { } key || key < 0
                || key / area > int.MaxValue
                || bitmap.VisibleContours is not null || bitmap.IsBrokenApart) continue;
            var cell = grid.Decode(key);
            var material = grid.Get(cell);
            if (!grid.Layers.TryGetValue(cell.Depth, out var layerId) || grid.IsDepthHidden(cell)
                || material < 0
                || drawing.ObjectLayer[index] != Array.IndexOf(drawing.LayerIds, layerId)
                || bitmap.ImageAssetId != grid.Palette[material].AssetId) continue;
            var info = grid.Palette[material];
            if (!grid.MatchesArtworkFace(drawing, index, cell, bitmap.PlacedSize,
                    BlockGridMaterial.IsFlatGroundCover(info.Name))) continue;
            var face = volume?.Shade(cell, grid.IsCrossSectionCell(cell))
                ?? new SceneBlockLightVolume.Face(bitmap.ShadowCorners, bitmap.WarmLightCorners);
            var leafVariant = BlockGridMaterial.LeafTextureVariant(info.Name, info.Occludes, cell);
            if (bitmap.ShadowCorners != face.Shadows || bitmap.WarmLightCorners != face.Warmth
                || bitmap.LeafTextureVariant != leafVariant)
                edits.Add((index, face.Shadows, face.Warmth, leafVariant));
        }
        if (edits.Count > 0) drawing.UpdateBlockAppearance(edits);
        grid.LightingProjectionCurrent = true;
        return edits.Count;
    }

    internal static bool Apply(VectorProject project, SceneDefinition scene, SceneBlockGrid.Cell cell, int material, bool restoring = false)
    {
        if (scene.BlockGrid is not { } grid || !grid.Contains(cell.X, cell.Y) || !grid.Layers.ContainsKey(cell.Depth)
            || !restoring && grid.IsDepthLocked(SceneBlockChunk.FromCell(cell.X, cell.Y, cell.Depth), cell.Depth)
            || material < -1 || material >= grid.Palette.Count) return false;
        var original = grid.Get(cell);
        if (original == material) return false;
        if (!restoring && material >= 0 && project.FindImageAsset(grid.Palette[material].AssetId) is null)
            throw MissingTexture();
        if (original < 0 && grid.Count >= 1_000_000) throw Error("The scene block limit has been reached.");

        var from = original < 0 ? null : grid.Palette[original];
        var to = material < 0 ? null : grid.Palette[material];
        var opacityChanged = (from?.Occludes ?? false) != (to?.Occludes ?? false);
        var transmissionChanged = opacityChanged || (from?.LightFilter ?? 0) != (to?.LightFilter ?? 0);
        var emissionChanged = (from?.LightEmission ?? 0) != (to?.LightEmission ?? 0);
        var affected = grid.LightDepth == 0 ? SceneBlockLighting.AffectedColumns(grid, cell, opacityChanged)
            : AffectedColumns(grid, cell, transmissionChanged, emissionChanged, IsFoliage(from) != IsFoliage(to));
        var originalCutFace = grid.CutFaceOverride(cell);
        return ApplyChange(project, scene, grid, affected, () => grid.Set(cell, material), () =>
        {
            grid.Set(cell, original);
            grid.SetCutFaceOverride(cell, originalCutFace);
        });
    }

    // One pointer step of the block brush touches several cells. Batching them keeps a stroke to a
    // single lighting/projection pass and a single undo entry instead of one full scene walk per cell.
    // ignoreDepthLock: the brush writes to the layer selected in the chunk timeline, so the per-depth
    // lock (which protects a depth from the other edit paths) must not block the stroke.
    internal static int ApplyCells(VectorProject project, SceneDefinition scene,
        IReadOnlyList<(SceneBlockGrid.Cell Cell, int Material)> changes, bool restoring = false,
        bool ignoreDepthLock = false) => ApplyCells(project, scene,
            changes.Select(change => new CellEdit(change.Cell, change.Material)).ToArray(), restoring, ignoreDepthLock);

    internal readonly record struct CellEdit(SceneBlockGrid.Cell Cell, int Material, bool? CutFace = null);

    internal static void ApplyKeyframedStroke(VectorProject project, SceneDefinition scene, SceneBlockGrid source,
        int frame, int depth, IReadOnlyList<CellEdit> edits)
    {
        var drawing = scene.DrawingScene;
        var layerId = source.Layers[depth];
        var grid = new SceneBlockGrid(source.Capture());
        grid.EnsureTreeHorizons();
        var assets = project.ImageAssets.Select(asset => asset.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var edit in edits)
        {
            if (edit.Material >= 0 && (grid.Palette[edit.Material].AssetId is not { } asset || !assets.Contains(asset)))
                throw MissingTexture();
            grid.Set(edit.Cell, edit.Material);
            grid.SetCutFaceOverride(edit.Cell, edit.CutFace);
        }
        if (grid.Count > 1_000_000) throw Error("The scene block limit has been reached.");

        var volume = grid.LightDepth > 0 ? grid.Lighting() : null;
        var projection = new Dictionary<long, Stamp>();
        foreach (var column in grid.Cells().Select(item => (item.Cell.X, item.Cell.Y)).Distinct())
        foreach (var (cell, materialIndex) in grid.Column(column.X, column.Y, visibleOnly: true))
        {
            var material = grid.Palette[materialIndex];
            var key = grid.Encode(cell);
            if (material.AssetId is { } asset && assets.Contains(asset))
            {
                var shade = volume?.Shade(cell, grid.IsCrossSectionCell(cell)) ?? new SceneBlockLightVolume.Face(
                    grid.ProceduralLighting ? SceneBlockLighting.Calculate(cell, grid.IsLightOpaque) : 0, 0);
                projection.Add(key, BlockStamp(cell, material, shade.Shadows, shade.Warmth));
            }
            if (grid.Shadow(cell, materialIndex) is { } shadow && assets.Contains(shadow))
                projection.Add(~key, new(cell, shadow));
        }

        var projectionByLayer = projection.ToLookup(pair => grid.Layers[pair.Value.Cell.Depth], StringComparer.Ordinal);
        var editFrame = drawing.EditFrame;
        using var batch = drawing.Timeline.BeginBatchUpdate();
        try
        {
            drawing.EditFrame = frame;
            foreach (var id in grid.Layers.Values.Distinct(StringComparer.Ordinal))
            {
                var layer = Array.IndexOf(drawing.LayerIds, id);
                var track = drawing.Timeline.FindTrackByTargetId(id);
                if (layer < 0 || track is null) continue;
                var exposure = track.EvaluateExposure(frame);
                if (!exposure.HasContent && id != layerId) continue;
                var oldFaces = BlockFaces(layer, exposure.SourceKeyframeFrame);
                var newFaces = projectionByLayer[id].ToArray();
                if (id != layerId && oldFaces.Length == newFaces.Length && oldFaces.All(FaceMatches)) continue;

                drawing.InsertTimelineKeyframe(layer, frame);
                drawing.Timeline.SetBlockCel(track, frame, grid.CaptureCel(id));
                var faces = BlockFaces(layer, frame);
                var stale = faces.Where(index => !FaceMatches(index)).ToHashSet();
                var retainedKeys = faces.Where(index => !stale.Contains(index))
                    .Select(index => { drawing.TryGetBitmapObjectData(index, out var bitmap); return bitmap.BlockGridKey!.Value; })
                    .ToHashSet();
                var additions = newFaces.Where(pair => !retainedKeys.Contains(pair.Key)).ToArray();
                using (drawing.BeginBulkObjectAppend(additions.Length, [layer]))
                    foreach (var (key, stamp) in additions) Add(drawing, grid, layer, key, stamp);
                drawing.RemoveObjects(stale);
            }
            drawing.RestoreKeyedBlockPaintOrder(grid);
        }
        finally { drawing.EditFrame = editFrame; }

        int[] BlockFaces(int layer, int owner) => drawing.GetCelObjectIndices(layer, owner)
            .Where(index => drawing.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey.HasValue).ToArray();

        bool FaceMatches(int index)
        {
            if (!drawing.TryGetBitmapObjectData(index, out var bitmap)
                || !projection.TryGetValue(bitmap.BlockGridKey!.Value, out var stamp)) return false;
            return bitmap.ImageAssetId == stamp.AssetId && bitmap.ShadowCorners == stamp.ShadowCorners
                && bitmap.WarmLightCorners == stamp.Warmth && bitmap.BiomeTintArgb == stamp.BiomeTintArgb
                && bitmap.BiomeTintGrassSide == stamp.BiomeTintGrassSide && bitmap.LeafTextureVariant == stamp.LeafVariant
                && grid.MatchesArtworkFace(drawing, index, stamp.Cell, bitmap.PlacedSize, stamp.FlatGroundCover)
                && bitmap.VisibleContours is null && !bitmap.IsBrokenApart;
        }
    }

    internal static int ApplyCells(VectorProject project, SceneDefinition scene,
        IReadOnlyList<CellEdit> changes, bool restoring = false, bool ignoreDepthLock = false, bool exactCutFaces = false)
    {
        if (scene.BlockGrid is not { } grid || changes.Count == 0) return 0;
        var accepted = new List<(CellEdit Before, CellEdit After)>(changes.Count);
        var affected = new HashSet<(int X, int Y)>();
        var added = 0;
        foreach (var (cell, material, requestedCutFace) in changes)
        {
            if (!grid.Contains(cell.X, cell.Y) || !grid.Layers.ContainsKey(cell.Depth)
                || !restoring && !ignoreDepthLock
                && grid.IsDepthLocked(SceneBlockChunk.FromCell(cell.X, cell.Y, cell.Depth), cell.Depth)
                || material < -1 || material >= grid.Palette.Count) continue;
            var original = grid.Get(cell);
            var originalCutFace = grid.CutFaceOverride(cell);
            var cutFace = material < 0 || !grid.SupportsSectionDrawing(cell.Depth) ? null
                : restoring || exactCutFaces ? requestedCutFace : requestedCutFace ?? originalCutFace;
            if (original == material && originalCutFace == cutFace) continue;
            if (!restoring && material >= 0 && project.FindImageAsset(grid.Palette[material].AssetId) is null)
                throw MissingTexture();
            if (original < 0) added++;
            else if (material < 0) added--;
            var from = original < 0 ? null : grid.Palette[original];
            var to = material < 0 ? null : grid.Palette[material];
            var opacityChanged = (from?.Occludes ?? false) != (to?.Occludes ?? false);
            var transmissionChanged = opacityChanged || (from?.LightFilter ?? 0) != (to?.LightFilter ?? 0);
            var emissionChanged = (from?.LightEmission ?? 0) != (to?.LightEmission ?? 0);
            IEnumerable<(int X, int Y)> columns = grid.LightDepth == 0
                ? SceneBlockLighting.AffectedColumns(grid, cell, opacityChanged)
                : AffectedColumns(grid, cell, transmissionChanged, emissionChanged, IsFoliage(from) != IsFoliage(to));
            foreach (var column in columns) affected.Add(column);
            accepted.Add((new(cell, original, originalCutFace), new(cell, material, cutFace)));
        }
        if (accepted.Count == 0) return 0;
        if (added > 0 && grid.Count + added > 1_000_000) throw Error("The scene block limit has been reached.");
        return ApplyChange(project, scene, grid, affected,
            () =>
            {
                foreach (var (_, after) in accepted) Set(after);
            },
            () =>
            {
                foreach (var (before, _) in accepted) Set(before);
            })
            ? accepted.Count
            : 0;

        void Set(CellEdit edit)
        {
            if (grid.Get(edit.Cell) != edit.Material) grid.Set(edit.Cell, edit.Material);
            grid.SetCutFaceOverride(edit.Cell, edit.CutFace);
        }
    }

    internal static bool ApplyLight(VectorProject project, SceneDefinition scene, SceneBlockGrid.Cell cell, int level, bool restoring = false)
    {
        if (scene.BlockGrid is not { LightDepth: > 0 } grid || !grid.Contains(cell.X, cell.Y)
            || !grid.Layers.ContainsKey(cell.Depth)
            || !restoring && grid.IsDepthLocked(SceneBlockChunk.FromCell(cell.X, cell.Y, cell.Depth), cell.Depth)
            || level is < 0 or > SceneBlockLightVolume.MaximumLevel) return false;
        var original = grid.GetLight(cell);
        if (original == level) return false;
        if (!restoring && level > 0 && grid.IsOpaque(cell)) throw Error("Place light points in air or on a non-solid block.");
        if (original == 0 && grid.LightPointCount >= 16_384) throw Error("The scene light point limit has been reached.");
        return ApplyChange(project, scene, grid, AffectedColumns(grid, cell, transmission: false, emission: true),
            () => grid.SetLight(cell, level), () => grid.SetLight(cell, original));
    }

    private static bool IsFoliage(BlockGridMaterial? material) => material is { Occludes: false }
        && BlockGridMaterial.IsFoliage(material.Name);

    private static IEnumerable<(int X, int Y)> AffectedColumns(SceneBlockGrid grid, SceneBlockGrid.Cell cell,
        bool transmission, bool emission, bool foliage = false)
    {
        var sampleReach = transmission ? grid.LightQuality switch
        {
            SceneBlockLightQuality.High => SceneBlockLightVolume.HighFaceSampleReach,
            SceneBlockLightQuality.HighDetailed => Math.Max(SceneBlockLightVolume.HighFaceSampleReach, SceneBlockLightVolume.DetailedOcclusionReach),
            _ => 1
        } : emission ? 1 : 0;
        var radius = transmission || emission ? SceneBlockLightVolume.Reach + sampleReach
            : foliage ? SceneBlockLightVolume.FoliageOcclusionReach : 0;
        var left = transmission ? 0 : Math.Max(0, cell.X - radius);
        var right = transmission ? grid.Columns - 1 : Math.Min(grid.Columns - 1, cell.X + radius);
        var top = Math.Max(0, cell.Y - radius);
        var bottom = transmission ? grid.Rows - 1 : Math.Min(grid.Rows - 1, cell.Y + radius);
        for (var y = top; y <= bottom; y++)
            for (var x = left; x <= right; x++)
                yield return (x, y);
    }

    private static bool ApplyChange(VectorProject project, SceneDefinition scene, SceneBlockGrid grid,
        IEnumerable<(int X, int Y)> affected, Action apply, Action revert)
    {
        if (!grid.LightingProjectionCurrent) RefreshLighting(scene);
        var assetIds = project.ImageAssets.Select(asset => asset.Id).ToHashSet(StringComparer.Ordinal);
        var before = ProjectNeighbourhood(shade: false);
        var drawing = scene.DrawingScene;
        for (var index = 0; index < drawing.ObjectCount; index++)
            if (drawing.ObjectKeyframeFrame[index] == 0 && drawing.TryGetBitmapObjectData(index, out var bitmap)
                && bitmap.BlockGridKey is { } key && before.TryGetValue(key, out var stamp))
                before[key] = stamp with { ShadowCorners = bitmap.ShadowCorners, Warmth = bitmap.WarmLightCorners,
                    LeafVariant = bitmap.LeafTextureVariant };
        try
        {
            apply();
            // The volume is read again after the change so re-lit faces pick up the new light.
            ApplyProjection(project, scene, grid, before, ProjectNeighbourhood(shade: true));
        }
        catch
        {
            revert();
            throw;
        }
        return true;

        Dictionary<long, Stamp> ProjectNeighbourhood(bool shade)
        {
            var volume = shade && grid.LightDepth > 0 ? grid.Lighting() : null;
            Func<SceneBlockGrid.Cell, bool> opaque = grid.IsLightOpaque;
            var result = new Dictionary<long, Stamp>();
            foreach (var (x, y) in affected)
                foreach (var (candidate, candidateMaterial) in grid.Column(x, y, visibleOnly: true))
                {
                    var material = grid.Palette[candidateMaterial];
                    var key = grid.Encode(candidate);
                    // Removing an image from the Vault removes its placements but leaves its grid cells.
                    // Include unassigned textures so the existing check still catches newly exposed faces.
                    if (material.AssetId is null || assetIds.Contains(material.AssetId))
                    {
                        var face = volume?.Shade(candidate, grid.IsCrossSectionCell(candidate))
                            ?? new SceneBlockLightVolume.Face(
                                shade && grid.ProceduralLighting ? SceneBlockLighting.Calculate(candidate, opaque) : 0, 0);
                        result.Add(key, BlockStamp(candidate, material, face.Shadows, face.Warmth));
                    }
                    if (grid.Shadow(candidate, candidateMaterial) is { } shadow && assetIds.Contains(shadow))
                        result.Add(~key, new(candidate, shadow));
                }
            return result;
        }
    }

    private static void ApplyProjection(VectorProject project, SceneDefinition scene, SceneBlockGrid grid,
        Dictionary<long, Stamp> before, Dictionary<long, Stamp> after)
    {
        var remove = before.Where(pair => !after.TryGetValue(pair.Key, out var next) || next != pair.Value)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        var add = after.Where(pair => !before.TryGetValue(pair.Key, out var previous) || previous != pair.Value).ToArray();
        var drawing = scene.DrawingScene;
        var layers = new Dictionary<int, int>();
        foreach (var stamp in remove.Values.Concat(add.Select(pair => pair.Value)))
        {
            if (layers.ContainsKey(stamp.Cell.Depth)) continue;
            var index = Array.IndexOf(drawing.LayerIds, grid.Layers[stamp.Cell.Depth]);
            if (index < 0 || drawing.GetLayerKind(index) != DrawingLayerKind.Drawing)
                throw Error("A scene block layer is missing or has changed.");
            layers.Add(stamp.Cell.Depth, index);
        }

        foreach (var (_, stamp) in add)
            if (project.FindImageAsset(stamp.AssetId) is null)
                throw MissingTexture();

        if (remove.Count != 0 || add.Length != 0)
        {
            var indices = new Dictionary<long, int>();
            var additions = add.Select(pair => pair.Key).ToHashSet();
            for (var index = 0; index < drawing.ObjectCount; index++)
            {
                if (drawing.ObjectKeyframeFrame[index] != 0 || !drawing.TryGetBitmapObjectData(index, out var bitmap)
                    || bitmap.BlockGridKey is not { } key) continue;
                if (!remove.TryGetValue(key, out var stamp))
                {
                    if (additions.Contains(key)) throw EditConflict();
                    continue;
                }
                if (drawing.ObjectLayer[index] != layers[stamp.Cell.Depth]
                    || !grid.MatchesArtworkFace(drawing, index, stamp.Cell, bitmap.PlacedSize, stamp.FlatGroundCover)
                    || bitmap.ImageAssetId != stamp.AssetId || bitmap.VisibleContours is not null || bitmap.IsBrokenApart
                    || bitmap.ShadowCorners != stamp.ShadowCorners || bitmap.WarmLightCorners != stamp.Warmth
                    || bitmap.BiomeTintArgb != stamp.BiomeTintArgb || bitmap.BiomeTintGrassSide != stamp.BiomeTintGrassSide
                    || bitmap.LeafTextureVariant != stamp.LeafVariant
                    || !indices.TryAdd(key, index)) throw EditConflict();
            }
            if (indices.Count != remove.Count) throw EditConflict();
            var editFrame = drawing.EditFrame;
            drawing.EditFrame = 0;
            try
            {
                // Retain order and object identity for blocks that only changed lighting.
                var relit = add.Where(pair => remove.TryGetValue(pair.Key, out var old) && old.HasSameAppearance(pair.Value)).ToArray();
                if (relit.Length > 0)
                    drawing.UpdateBlockLighting(relit.Select(pair => (indices[pair.Key], pair.Value.ShadowCorners, pair.Value.Warmth)));
                foreach (var (key, _) in relit) indices.Remove(key);
                var relitKeys = relit.Select(pair => pair.Key).ToHashSet();
                add = add.Where(pair => !relitKeys.Contains(pair.Key)).ToArray();
                // Append the new faces before dropping the stale ones, so anything that paints in
                // between shows overlapping blocks instead of a hole towards the background.
                if (add.Length != 0)
                {
                    using var batch = drawing.BeginBulkObjectAppend(add.Length,
                        add.Select(pair => layers[pair.Value.Cell.Depth]).Distinct().ToArray());
                    foreach (var (key, stamp) in add) Add(drawing, grid, layers[stamp.Cell.Depth], key, stamp);
                }
                if (indices.Count != 0) drawing.RemoveObjects(indices.Values);
            }
            finally { drawing.EditFrame = editFrame; }
        }
    }

    private static void Add(VectorScene drawing, SceneBlockGrid grid, int layer, long key, Stamp stamp)
    {
        var bitmap = new BitmapObjectData
        {
            BlockGridKey = key,
            ShadowCorners = stamp.ShadowCorners,
            WarmLightCorners = stamp.Warmth,
            BiomeTintArgb = stamp.BiomeTintArgb,
            BiomeTintGrassSide = stamp.BiomeTintGrassSide,
            LeafTextureVariant = stamp.LeafVariant,
            ImageAssetId = stamp.AssetId ?? throw EditConflict(),
            PlacedSize = SceneBlockGrid.FaceSize(grid.CellSize, stamp.FlatGroundCover)
        };
        if (grid.SectionDepth > 0)
            drawing.AddChunkBlockBitmap(layer, grid, stamp.Cell, bitmap);
        else drawing.AddBitmapObject(layer, grid.ArtworkCenter(stamp.Cell, bitmap.PlacedSize.Height), bitmap);
    }

    private static InvalidOperationException EditConflict() => Error("These scene blocks were changed outside the block editor.");
    private static InvalidOperationException MissingTexture() => Error("This edit would reveal a block or shadow with a missing texture.");
    private static InvalidOperationException Error(string text) => new(UiLocalization.T(text));
}
