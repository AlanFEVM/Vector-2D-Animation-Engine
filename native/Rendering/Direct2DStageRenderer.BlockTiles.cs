using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private const int BlockChunkCells = SceneBlockChunk.CellCount;
    private const int MinimumBatchedBlocks = 64;
    private const long MaxBlockChunkBytes = 64L * 1024 * 1024;
    private static readonly long BlockSourceProbeInterval = Math.Max(1, Stopwatch.Frequency / 16);
    private BlockTileCache? _blockTiles;
    private BlockTileKey? _rejectedBlockTiles;
    private BlockTileCache? _shotBlockTiles;
    private BlockTileKey? _rejectedShotBlockTiles;
    internal long BlockTileCacheBuilds { get; private set; }
    internal long BlockTileCacheDraws { get; private set; }
    internal long BlockTileBitmapUploads { get; private set; }
    internal double BlockTileSourceProbeMilliseconds { get; private set; }
    internal bool DrewBlockTilesThisFrame { get; private set; }

    private readonly record struct BlockTileKey(StageControl Stage, VectorScene Scene, long Geometry,
        long ActiveContent, long Summary, long Presentation, int Frame, SceneBlockChunk? Isolation,
        SceneBlockGrid? Grid, long PlacementRevision, object? ReferenceView, bool AllowOverlay, bool Layered,
        IReadOnlyList<SceneCompositionMaskClip>? MaskClips);
    private readonly record struct BlockChunkKey(SceneBlockChunk Coordinate, string? LayerId, int PlacementLayer, int FirstLayerInPass);
    private readonly record struct BlockView(float X, float Y, float Scale);
    private readonly record struct BlockTile(int X, int Y, int Depth, PointF Offset, BitmapObjectData Data);
    private readonly record struct BlockPixel(int X, int Y, BitmapImageRasterKey Appearance, uint Atoms);
    private sealed record BlockChunk(ID2D1Bitmap Bitmap, float X, float Y, int[] CellCounts,
        long[] CellAtoms, int Count, long Atoms, BlockPixel[] Pixels);
    private sealed record BlockTileObjectLayer(int Layer, List<int> Objects);

    private sealed class BlockTileCache(BlockTileKey key, float cellSize,
        Dictionary<string, BitmapImageRasterKey> sources) : IDisposable
    {
        public BlockTileKey Key { get; } = key;
        public float CellSize { get; } = cellSize;
        public int OverlayLayerEnd { get; init; }
        public BlockTileObjectLayer[] PlanarObjectLayers { get; init; } = [];
        public List<int> VisiblePlanarObjects { get; } = [];
        public int[] ReferenceOverlayLayers { get; init; } = [];
        public Dictionary<string, BitmapImageRasterKey> Sources { get; } = sources;
        public Dictionary<BlockChunkKey, BlockChunk> Chunks { get; } = [];
        // Slabs of one footprint share a screen rect, so they must keep the
        // scene painter order instead of relying on dictionary order.
        public List<BlockChunkKey> DrawOrder { get; } = [];
        public BlockView LastView;
        public long LastSourceProbe;

        public void Dispose()
        {
            foreach (var chunk in Chunks.Values) chunk.Bitmap.Dispose();
        }
    }

    private BlockTileCache? PrepareBlockTiles(StageControl stage, bool shotPreview = false, bool layered = false,
        bool isolateShotOverlays = false)
    {
        var scene = stage.Scene;
        var reference = stage.RendersReferenceProjection;
        ref var currentCache = ref (shotPreview ? ref _shotBlockTiles : ref _blockTiles);
        ref var rejectedKey = ref (shotPreview ? ref _rejectedShotBlockTiles : ref _rejectedBlockTiles);
        // Editing a chunk isolates its slab from the sibling depths of the same footprint. The
        // batched path keeps working by dropping those blocks itself (see the tile loop below);
        // falling back to per-object drawing here made pan and zoom crawl on real terrain.
        var isolated = stage.TryGetBlockChunkIsolation(out _, out var isolationChunk);
        if (_target is not ID2D1DeviceContext || scene.ObjectCount < MinimumBatchedBlocks
            || stage.PlanarCanvasRotation != 0 || stage.PlaybackActive && !stage.CanPlayBlockSceneDirectly && stage.HeldBlockPlaybackFrame is null
            || stage.UnderlayScene is { ObjectCount: > 0 }
            || stage.OnionSkinScene is not null || stage.DragPreviewScene is not null
            || stage.InstanceMovePreviewObjects is not null || stage.SelectionMoveFeedbackActive
            || stage.SelectionDragPreviewActive || stage.RequiresObjectRendererForDragPreview(scene)
            || stage.SceneHasDistortionsForRendering(scene)
            || stage.CompositionMasksFor(scene) is not null
            || reference && (!stage.UsesSpatialFrontProjection || !stage.CanRetainReferenceNavigation)
            || Environment.GetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE") == "1") return null;

        var grid = stage.BlockChunkGrid;
        // Both held pins expose one immutable scene: playback pins the playing
        // exposure, scrub dragging pins the exposure the playhead is sweeping.
        // Without the scrub pin the main viewport rebuilds every tile chunk on
        // each dragged frame even though the content cannot change.
        var heldCompositionFrame = stage.HeldBlockPlaybackFrame ?? stage.HeldBlockScrubFrame;
        var contentFrame = stage.Frame;
        if (heldCompositionFrame is { } heldFrame) contentFrame = heldFrame;
        else if (stage.PlaybackActive && !TryGetBlockPlaybackExposure(scene, stage.Frame, out contentFrame)) return null;
        var allowOverlay = (!reference || grid is not null) && (!stage.PlaybackActive || stage.HeldBlockPlaybackFrame is not null)
            && !isolated
            && !stage.IsUnderlayHostScene(scene);
        var maskClips = stage.HasSceneCompositionMaskClips(scene) ? stage.SceneCompositionMaskClips : null;
        if (maskClips is not null && (!shotPreview || !reference || !allowOverlay)) return null;
        var key = new BlockTileKey(stage, scene, scene.GeometryRevision, scene.ActiveContentRevision,
            scene.SummaryRevision, scene.LayerPresentationRevision, contentFrame,
            isolated ? isolationChunk : null, grid, grid?.PlacementRevision ?? 0,
            reference ? stage.CreateReferenceNavigationContentKey(heldCompositionFrame, blockTiles: true) : null,
            allowOverlay, layered, maskClips);
        var now = Stopwatch.GetTimestamp();
        var view = reference
            ? new BlockView(stage.ReferenceTargetX, stage.ReferenceTargetY, stage.ReferenceZoomScale)
            : new BlockView(stage.CameraX, stage.CameraY, stage.Zoom);
        if (rejectedKey == key) return null;
        if (currentCache is { } retained && retained.Key == key)
        {
            var cameraMoved = retained.LastView != view;
            retained.LastView = view;
            // A content or presentation change misses the key immediately.
            // On pure camera motion, bound filesystem probes and still check
            // on a stationary paint so external texture edits stay visible.
            if ((cameraMoved || stage.PlaybackActive) && now - retained.LastSourceProbe < BlockSourceProbeInterval)
                return retained;
            var probeStarted = Stopwatch.GetTimestamp();
            var sourcesMatch = true;
            foreach (var (asset, source) in retained.Sources)
            {
                if (stage.BitmapImageSampling(asset) == BitmapSampling.Point
                    && TryResolveBlockSourceKey(stage, asset, out var current) && source == current) continue;
                sourcesMatch = false;
                break;
            }
            BlockTileSourceProbeMilliseconds = Stopwatch.GetElapsedTime(probeStarted).TotalMilliseconds;
            if (sourcesMatch)
            {
                retained.LastSourceProbe = now;
                return retained;
            }
        }
        var previous = currentCache;
        if (previous is not null && (previous.Key.Stage != stage || previous.Key.Scene != scene))
        {
            previous.Dispose();
            currentCache = null;
            rejectedKey = null;
            previous = null;
        }
        if (scene.HasDisplayLayerEffects && !isolateShotOverlays)
        {
            return Reject();
        }

        var tiles = new Dictionary<int, BlockTile>();
        var isolatedHidden = new HashSet<int>();
        var untaggedSources = new HashSet<string>(StringComparer.Ordinal);
        var cellSize = 0f;
        var seeded = false;
        var admitted = 0;
        PointF origin = default;
        var activeObjects = scene.GetActiveObjectIndices(stage.Frame);
        var layerIds = layered ? new Dictionary<int, string>() : null;
        var hasLayerOffsets = grid is { HasLayerOffsets: true };
        var placementOffsets = new Dictionary<int, PointF>();
        var overlayLayerEnd = 0;
        var splitPlanarPasses = allowOverlay && !reference && !shotPreview && grid is not null;
        var objectLayers = splitPlanarPasses ? new List<int>?[scene.LayerCount] : [];
        if (allowOverlay)
        {
            foreach (var index in activeObjects)
            {
                var layer = scene.ObjectLayer[index];
                if (splitPlanarPasses)
                {
                    if (objectLayers[layer] is null && scene.ShouldRenderLayerContent(layer)
                        && (!TryGetBlockTileData(index, out var bitmap) || bitmap.BlockGridKey is null))
                        objectLayers[layer] = [];
                    continue;
                }
                if (layer >= overlayLayerEnd && scene.ShouldRenderLayerContent(layer)
                    && !TryGetBlockTileData(index, out _))
                    overlayLayerEnd = layer + 1;
            }
        }
        // A normal object layer breaks the terrain pass, including during the
        // memory-budget fallback that merges depth slabs at the same footprint.
        var firstLayerInPass = new int[objectLayers.Length];
        var planarObjectLayers = new List<BlockTileObjectLayer>();
        for (var layer = 0; layer < objectLayers.Length; layer++)
        {
            if (objectLayers[layer] is { } layerObjects) planarObjectLayers.Add(new(layer, layerObjects));
            firstLayerInPass[layer] = planarObjectLayers.Count == 0 ? 0 : planarObjectLayers[^1].Layer + 1;
        }
        // The ordinary reference pass applies the overlay masks after terrain.
        // A mask that touches a batched block must use the full object path.
        if (maskClips is not null && maskClips.Any(clip => ReferenceEquals(clip.TargetScene, scene)
            && clip.TargetObjectIndices.Any(index => (uint)index < scene.ObjectCount
                && scene.ObjectLayer[index] >= overlayLayerEnd))) return Reject();
        if (scene.RequiresIsolatedLayerCompositing && Enumerable.Range(overlayLayerEnd, scene.LayerCount - overlayLayerEnd)
            .Any(layer => scene.LayerBlendModes[layer] != LayerBlendMode.Normal)) return Reject();
        foreach (var index in activeObjects)
        {
            var layer = scene.ObjectLayer[index];
            if (layer < overlayLayerEnd || !scene.ShouldRenderLayerContent(layer)) continue;
            if (splitPlanarPasses && objectLayers[layer] is { } layerObjects)
            {
                layerObjects.Add(index);
                continue;
            }
            if (!TryGetBlockTileData(index, out var data)) return Reject();
            if (!seeded)
            {
                cellSize = scene.Width[index];
                if (!float.IsFinite(cellSize) || cellSize < 1) return Reject();
                origin = grid is not null && grid.CellSize == cellSize
                    ? new PointF(-grid.Columns * cellSize * .5f, -grid.Rows * cellSize * .5f)
                    : new PointF(scene.X[index] - cellSize * .5f, scene.Y[index] - cellSize * .5f);
                seeded = true;
            }
            var offset = PointF.Empty;
            if (hasLayerOffsets)
            {
                // Translated slabs still have the same logical grid cells. Verify
                // the persisted placement against live artwork before batching.
                if (grid!.CellSize != cellSize || data.BlockGridKey is not >= 0) return Reject();
                var cell = grid.Decode(data.BlockGridKey.Value);
                offset = grid.LayerOffset(cell.Depth);
                var expected = grid.ArtworkCenter(cell);
                if (MathF.Abs(scene.X[index] - expected.X) > .01f || MathF.Abs(scene.Y[index] - expected.Y) > .01f
                    || placementOffsets.TryGetValue(layer, out var previousOffset) && previousOffset != offset) return Reject();
                placementOffsets[layer] = offset;
            }
            if (scene.Width[index] != cellSize
                || !TryGetBlockCell((scene.X[index] - offset.X - cellSize * .5f - origin.X) / cellSize, out var x)
                || !TryGetBlockCell((scene.Y[index] - offset.Y - cellSize * .5f - origin.Y) / cellSize, out var y))
                return Reject();
            // Sectioned terrain keeps one editable chunk per 16-deep slab, so the
            // cell depth joins the chunk identity instead of being flattened.
            // Legacy grids (SectionDepth 0) keep their existing merged chunks.
            var depth = grid is { SectionDepth: > 0 } && data.BlockGridKey is { } blockKey
                ? grid.Decode(blockKey).Depth
                : 0;
            // The opened chunk hides the sibling slabs of its own footprint. Dropping them here
            // reproduces the isolated view without paying one draw call per block.
            admitted++;
            if (isolated && StageControl.IsOtherSlabOfFocusedChunk(isolationChunk, x, y, depth))
            {
                isolatedHidden.Add(index);
                continue;
            }
            if (layerIds is not null)
            {
                // Each bitmap receives a single transform. Layer order is sufficient only for
                // direct artwork on the scene plane, with no per-instance transform or depth.
                if (!reference || stage.SceneCompositionResult is not { } composition
                    || !composition.TryGetOwner(index, out var owner) || string.IsNullOrEmpty(owner.SceneLayerId)
                    || !string.IsNullOrEmpty(owner.InstanceId)
                    || !composition.TryGetPose(index, out var pose) || pose != SceneCompositionObjectPose.Identity
                    || (layerIds.TryGetValue(layer, out var layerId) && layerId != owner.SceneLayerId)) return Reject();
                layerIds[layer] = owner.SceneLayerId;
            }
            tiles.Add(index, new BlockTile(x, y, depth, offset, data));
            if (data.BlockGridKey is null) untaggedSources.Add(data.ImageAssetId);
        }
        // The batch threshold guards against tiles for a small scene, so it counts every admitted
        // block: the opened chunk may hide most of them while the batched path stays worthwhile.
        if (admitted < MinimumBatchedBlocks || tiles.Count == 0) return Reject();
        foreach (var layer in planarObjectLayers)
            layer.Objects.Sort((a, b) => SceneRenderOrderBuffer.CompareObjects(scene, a, b));

        var sources = new Dictionary<string, BitmapImageRasterKey>(StringComparer.Ordinal);
        var texelWidth = 1;
        var texelHeight = 1;
        foreach (var tile in tiles.Values)
        {
            var asset = tile.Data.ImageAssetId;
            if (sources.ContainsKey(asset)) continue;
            if (stage.BitmapImageSampling(asset) != BitmapSampling.Point
                || !TryResolveBlockSourceKey(stage, asset, out var source)
                // Older imports have no block metadata. Admit only their regular
                // 16x16 point textures after proving the shared grid above.
                || untaggedSources.Contains(asset) && (source.PixelWidth != 16 || source.PixelHeight != 16)
                || !TryGetCommonTexelSize(texelWidth, source.PixelWidth, out texelWidth)
                || !TryGetCommonTexelSize(texelHeight, source.PixelHeight, out texelHeight))
            {
                return null;
            }
            sources.Add(asset, source);
        }

        // Use the same painter order even when transparent foliage overlaps a
        // block on another depth layer. The reference plan is built unculled once.
        int[] order;
        if (reference)
        {
            var wasRecording = stage.ReferenceNavigationRecording;
            Reference3DRenderItem[] items;
            stage.ReferenceNavigationRecording = true;
            try { items = stage.GetReference3DSceneRenderItems(); }
            finally { stage.ReferenceNavigationRecording = wasRecording; }
            var planned = new int[items.Length];
            var plannedCount = 0;
            var seen = new HashSet<int>();
            var reachedOverlay = false;
            for (var i = 0; i < items.Length; i++)
            {
                var item = items[i];
                // Draw the ordinary layers on top only when the reference painter
                // orders the entire terrain batch before them.
                if (item.LayerIndex < overlayLayerEnd)
                {
                    reachedOverlay = true;
                    if (item.FragmentClip is not null || item.SecondaryObjectIndex >= 0
                        || !HasPlanarBlockPose(stage, item.ObjectIndex)) return Reject();
                    continue;
                }
                // The unculled plan still lists the sibling slabs that the opened chunk hides,
                // so they leave the order instead of rejecting the whole batched path.
                if (isolatedHidden.Contains(item.ObjectIndex)) continue;
                if (reachedOverlay || item.Kind != Reference3DRenderKind.FrontFill || item.MaterialOpacity != 1
                    || item.FragmentClip is not null || item.SecondaryObjectIndex >= 0
                    || !tiles.ContainsKey(item.ObjectIndex) || !seen.Add(item.ObjectIndex)) return Reject();
                planned[plannedCount++] = item.ObjectIndex;
            }
            if (plannedCount != tiles.Count) return Reject();
            order = plannedCount == planned.Length ? planned : planned[..plannedCount];
        }
        else
        {
            order = tiles.Keys.OrderByDescending(index => scene.ObjectLayer[index])
                .ThenBy(index => scene.ObjectOrder[index]).ThenBy(index => scene.ObjectSubOrder[index])
                .ThenBy(index => index).ToArray();
        }

        // Slabs of one footprint each keep their own bitmap, which is what makes
        // every 16-deep layer an independent chunk. If that exceeds the GPU
        // budget the cache falls back to merged footprint chunks instead of
        // dropping batching entirely for large sectioned terrain.
        BlockChunkKey ChunkKey(int index, bool mergeDepth)
        {
            var tile = tiles[index];
            return new BlockChunkKey(SceneBlockChunk.FromCell(tile.X, tile.Y, mergeDepth ? 0 : tile.Depth),
                layerIds?[scene.ObjectLayer[index]], hasLayerOffsets ? scene.ObjectLayer[index] : -1,
                splitPlanarPasses ? firstLayerInPass[scene.ObjectLayer[index]] : 0);
        }
        // A source layer must form one contiguous painter pass. Parallax can make different
        // footprints overlap, so keep those passes in the order of the reference render plan.
        if (layerIds is not null)
        {
            var seenLayers = new HashSet<string>(StringComparer.Ordinal);
            string? previousLayer = null;
            foreach (var index in order)
            {
                var layerId = layerIds[scene.ObjectLayer[index]];
                if (layerId == previousLayer) continue;
                if (!seenLayers.Add(layerId)) return Reject();
                previousLayer = layerId;
            }
        }
        if (hasLayerOffsets)
        {
            // Different translated layers can overlap in world space. Each
            // layer must remain a contiguous painter pass, even under the
            // memory-budget fallback that merges depth slabs.
            var seenLayers = new HashSet<int>();
            var previousLayer = -1;
            foreach (var index in order)
            {
                var layer = scene.ObjectLayer[index];
                if (layer == previousLayer) continue;
                if (!seenLayers.Add(layer)) return Reject();
                previousLayer = layer;
            }
        }
        var groups = order.ToLookup(index => ChunkKey(index, mergeDepth: false));
        var width = BlockChunkCells * texelWidth;
        var height = BlockChunkCells * texelHeight;
        if ((long)groups.Count * width * height * 4 > MaxBlockChunkBytes)
        {
            var merged = order.ToLookup(index => ChunkKey(index, mergeDepth: true));
            if ((long)merged.Count * width * height * 4 > MaxBlockChunkBytes) return null;
            groups = merged;
        }
        var cache = new BlockTileCache(key, cellSize, sources)
        {
            OverlayLayerEnd = overlayLayerEnd,
            PlanarObjectLayers = planarObjectLayers.ToArray(),
            ReferenceOverlayLayers = reference ? Enumerable.Range(0, overlayLayerEnd).Reverse().ToArray() : [],
            LastView = view, LastSourceProbe = now
        };
        var reused = new HashSet<BlockChunkKey>();
        try
        {
            var pixels = new byte[width * height * 4];
            var decoded = new Dictionary<string, BitmapImageRaster>(StringComparer.Ordinal);
            foreach (var group in groups)
            {
                var chunkX = group.Key.Coordinate.X * BlockChunkCells;
                var chunkY = group.Key.Coordinate.Y * BlockChunkCells;
                var placement = tiles[group.First()].Offset;
                var worldX = origin.X + chunkX * cellSize + placement.X;
                var worldY = origin.Y + chunkY * cellSize + placement.Y;
                var entries = new BlockPixel[group.Count()];
                var entryIndex = 0;
                foreach (var index in group)
                {
                    var tile = tiles[index];
                    entries[entryIndex++] = new(tile.X - chunkX, tile.Y - chunkY,
                        BitmapImageRasterizer.ObjectAppearanceKey(sources[tile.Data.ImageAssetId], tile.Data), scene.AtomCount[index]);
                }
                if (previous is not null && previous.CellSize == cellSize
                    && previous.Chunks.TryGetValue(group.Key, out var unchanged)
                    && unchanged.X == worldX && unchanged.Y == worldY
                    && unchanged.Bitmap.PixelSize.Width == width && unchanged.Bitmap.PixelSize.Height == height
                    && unchanged.Pixels.AsSpan().SequenceEqual(entries))
                {
                    cache.Chunks.Add(group.Key, unchanged);
                    cache.DrawOrder.Add(group.Key);
                    reused.Add(group.Key);
                    continue;
                }

                Array.Clear(pixels);
                var cellCounts = new int[BlockChunkCells * BlockChunkCells];
                var cellAtoms = new long[cellCounts.Length];
                var count = 0;
                long atoms = 0;
                foreach (var index in group)
                {
                    var tile = tiles[index];
                    var asset = tile.Data.ImageAssetId;
                    if (!decoded.TryGetValue(asset, out var raster))
                    {
                        if (!stage.TryDecodeBitmapImage(asset, out raster) || raster.Key != sources[asset])
                    {
                        return null;
                    }
                        decoded.Add(asset, raster);
                    }
                    var entry = entries[count];
                    raster = BitmapImageRasterizer.ApplyObjectAppearance(raster, entry.Appearance);
                    var x = entry.X;
                    var y = entry.Y;
                    CompositeBlockTile(pixels, width * 4, x * texelWidth, y * texelHeight, texelWidth, texelHeight, raster);
                    cellCounts[y * BlockChunkCells + x]++;
                    cellAtoms[y * BlockChunkCells + x] += entry.Atoms;
                    count++;
                    atoms += entry.Atoms;
                }
                cache.Chunks.Add(group.Key, new BlockChunk(UploadBlockChunk(pixels, width, height),
                    worldX, worldY, cellCounts, cellAtoms, count, atoms, entries));
                cache.DrawOrder.Add(group.Key);
                BlockTileBitmapUploads++;
            }
            if (previous is not null)
            {
                foreach (var coordinate in reused) previous.Chunks.Remove(coordinate);
                previous.Dispose();
            }
            currentCache = cache;
            rejectedKey = null;
            BlockTileCacheBuilds++;
            return cache;
        }
        finally
        {
            if (!ReferenceEquals(currentCache, cache))
            {
                foreach (var coordinate in reused) cache.Chunks.Remove(coordinate);
                cache.Dispose();
            }
        }

        bool TryGetBlockTileData(int index, out BitmapObjectData data)
        {
            data = default!;
            return scene.ShapeKind[index] == ShapeKind.Bitmap && (uint)scene.Argb[index] >> 24 == 255
                && scene.Angle[index] == 0 && scene.Width[index] == scene.Height[index]
                && scene.TryGetBitmapObjectData(index, out data)
                && data.BlockGridKey is not < 0 && data.VisibleContours is null && !data.IsBrokenApart
                && (!reference || HasPlanarBlockPose(stage, index));
        }

        BlockTileCache? Reject()
        {
            if (shotPreview) _rejectedShotBlockTiles = key;
            else _rejectedBlockTiles = key;
            return null;
        }
    }

    private static bool TryGetBlockPlaybackExposure(VectorScene scene, int frame, out int start)
    {
        // The latest boundary across the terrain tracks identifies the interval
        // during which they all hold the same Cels, including blank exposures.
        start = 0;
        for (var layer = 0; layer < scene.LayerCount; layer++)
        {
            if (!scene.ShouldRenderLayerContent(layer)
                || scene.Timeline.FindTrackByTargetId(scene.LayerIds[layer]) is not { } track) continue;
            if (track.EvaluateTween(frame) is not null) return false;
            var boundary = frame >= track.Duration ? track.Duration : track.EvaluateExposure(frame).SourceKeyframeFrame;
            start = Math.Max(start, boundary);
        }
        return true;
    }

    private static bool HasPlanarBlockPose(StageControl stage, int index)
    {
        if (stage.SceneCompositionResult?.TryGetPose(index, out var pose) != true) return true;
        var matrix = pose.FlatToScene;
        matrix.M43 = 0;
        return matrix == Matrix4x4.Identity && pose.ExtrusionVector == Vector3.Zero;
    }

    private static bool TryResolveBlockSourceKey(StageControl stage, string asset, out BitmapImageRasterKey key)
    {
        if (stage.TryGetBitmapImageKey(asset, out key)) return true;
        // A newly saved project can remap assets to another managed path.
        // A cold source stamp is not a missing image, and the decoded bytes
        // can still match the chunks already retained by this renderer.
        if (!stage.TryDecodeBitmapImage(asset, out var raster)) return false;
        key = raster.Key;
        return true;
    }

    private static bool TryGetBlockCell(float position, out int cell)
    {
        cell = (int)MathF.Round(position);
        return MathF.Abs(position) < 1_000_000 && MathF.Abs(position - cell) <= .0001f;
    }

    private static bool TryGetCommonTexelSize(int current, int size, out int result)
    {
        result = current;
        if (size is <= 0 or > 64) return false;
        while (result % size != 0 && result <= 64) result += current;
        return result <= 64;
    }

    private static void CompositeBlockTile(byte[] pixels, int stride, int x, int y, int width, int height, BitmapImageRaster raster)
    {
        var scaleX = width / raster.PixelWidth;
        var scaleY = height / raster.PixelHeight;
        for (var row = 0; row < height; row++)
        {
            var source = row / scaleY * raster.Stride;
            var destination = (y + row) * stride + x * 4;
            for (var col = 0; col < width; col++, destination += 4)
            {
                var offset = source + col / scaleX * 4;
                var alpha = raster.Pixels[offset + 3];
                if (alpha == 0) continue;
                var inverse = 255 - alpha;
                for (var c = 0; c < 4; c++)
                    pixels[destination + c] = (byte)(raster.Pixels[offset + c]
                        + (pixels[destination + c] * inverse + 127) / 255);
            }
        }
    }

    private ID2D1Bitmap UploadBlockChunk(byte[] pixels, int width, int height)
    {
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var format = new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied);
            return _target!.CreateBitmap(new SizeI(width, height), handle.AddrOfPinnedObject(), (uint)(width * 4),
                new BitmapProperties(format, 96, 96));
        }
        finally { handle.Free(); }
    }

    private bool TryGetBlockTileView(StageControl stage, BlockTileCache cache, out PointF origin, out float scale)
    {
        if (stage.RendersReferenceProjection)
        {
            if (!stage.TryProjectScenePosition(Vector3.Zero, out origin, out _)
                || !stage.TryProjectScenePosition(new Vector3(1024, 0, 0), out var right, out _))
            { scale = 0; return false; }
            scale = (right.X - origin.X) / 1024;
        }
        else
        {
            origin = stage.WorldToScreen(0, 0);
            scale = stage.WorldLengthToScreen(1);
        }
        return scale * cache.CellSize >= 1;
    }

    private RenderStats DrawShotBlockTiles(StageControl stage, BlockTileCache cache, PointF origin, float scale,
        IReadOnlyDictionary<string, Matrix4x4>? layerTransforms, Matrix3x2? outputTransform)
    {
        if (layerTransforms is null)
            return DrawBlockTiles(stage, cache, origin, scale, shotPreview: true, outputTransform: outputTransform);

        // Adjacent chunks share exact edges. Aliased coverage keeps them joined without
        // rounding each rectangle and changing its texel scale as the camera moves.
        var target = _target!;
        var antialias = target.AntialiasMode;
        target.AntialiasMode = AntialiasMode.Aliased;
        try { return DrawBlockTiles(stage, cache, origin, scale, layerTransforms, shotPreview: true); }
        finally { target.AntialiasMode = antialias; }
    }

    private RenderStats DrawBlockTiles(StageControl stage, BlockTileCache cache, PointF origin, float scale,
        IReadOnlyDictionary<string, Matrix4x4>? layerTransforms = null, bool shotPreview = false,
        Matrix3x2? outputTransform = null)
    {
        var visible = 0;
        var draws = 0;
        long atoms = 0;
        var extent = BlockChunkCells * cache.CellSize;
        var alignOutput = outputTransform is { M12: 0, M21: 0, M11: > 0, M22: > 0 };
        var output = outputTransform.GetValueOrDefault();
        var objectLayers = cache.PlanarObjectLayers;
        var nextObjectLayer = objectLayers.Length - 1;
        var objectDrawn = 0;
        var scanned = 0;
        var worldBounds = nextObjectLayer >= 0 ? stage.VisibleWorldBounds() : RectangleF.Empty;
        foreach (var coordinate in cache.DrawOrder)
        {
            DrawPlanarObjectLayers(coordinate.FirstLayerInPass);
            if (!cache.Chunks.TryGetValue(coordinate, out var chunk)) continue;
            var chunkOrigin = origin;
            var chunkScale = scale;
            if (coordinate.LayerId is { } layerId && layerTransforms?.TryGetValue(layerId, out var transform) == true)
            {
                chunkOrigin = new PointF(origin.X + transform.M41 * scale, origin.Y + transform.M42 * scale);
                chunkScale *= transform.M11;
            }
            var cell = cache.CellSize * chunkScale;
            var x = chunkOrigin.X + chunk.X * chunkScale;
            var y = chunkOrigin.Y + chunk.Y * chunkScale;
            var left = Snap(x, output.M11, output.M31);
            var top = Snap(y, output.M22, output.M32);
            var right = Snap(chunkOrigin.X + (chunk.X + extent) * chunkScale, output.M11, output.M31);
            var bottom = Snap(chunkOrigin.Y + (chunk.Y + extent) * chunkScale, output.M22, output.M32);
            if (right <= 0 || bottom <= 0 || left >= stage.Width || top >= stage.Height) continue;
            if (left >= 0 && top >= 0 && right <= stage.Width && bottom <= stage.Height)
            {
                visible += chunk.Count;
                atoms += chunk.Atoms;
            }
            else
            {
                // Only partially visible chunks need per-cell accounting.
                var minX = Math.Clamp((int)MathF.Floor(-x / cell), 0, BlockChunkCells);
                var minY = Math.Clamp((int)MathF.Floor(-y / cell), 0, BlockChunkCells);
                var maxX = Math.Clamp((int)MathF.Ceiling((stage.Width - x) / cell), 0, BlockChunkCells);
                var maxY = Math.Clamp((int)MathF.Ceiling((stage.Height - y) / cell), 0, BlockChunkCells);
                var partialCount = 0;
                long partialAtoms = 0;
                for (var row = minY; row < maxY; row++)
                    for (var col = minX; col < maxX; col++)
                    {
                        var index = row * BlockChunkCells + col;
                        partialCount += chunk.CellCounts[index];
                        partialAtoms += chunk.CellAtoms[index];
                    }
                if (partialCount == 0) continue;
                visible += partialCount;
                atoms += partialAtoms;
            }
            _target!.DrawBitmap(chunk.Bitmap, Rect(left, top, right - left, bottom - top), 1,
                BitmapInterpolationMode.NearestNeighbor, Rect(0, 0, chunk.Bitmap.PixelSize.Width, chunk.Bitmap.PixelSize.Height));
            draws++;
        }
        DrawPlanarObjectLayers(0);
        BlockTileCacheDraws++;
        DrewBlockTilesThisFrame = true;
        return new RenderStats(visible + objectDrawn, visible + objectDrawn, atoms, draws, scanned, false);

        void DrawPlanarObjectLayers(int firstLayer)
        {
            var scene = stage.Scene;
            while (nextObjectLayer >= 0 && objectLayers[nextObjectLayer].Layer >= firstLayer)
            {
                var layer = objectLayers[nextObjectLayer--];
                var visibleObjects = cache.VisiblePlanarObjects;
                visibleObjects.Clear();
                scanned += layer.Objects.Count;
                foreach (var index in layer.Objects)
                {
                    var bounds = scene.GetObjectWorldBounds(index);
                    if (bounds.Right < worldBounds.Left || bounds.Left > worldBounds.Right
                        || bounds.Bottom < worldBounds.Top || bounds.Top > worldBounds.Bottom) continue;
                    visibleObjects.Add(index);
                    atoms += scene.AtomCount[index];
                }
                if (visibleObjects.Count == 0) continue;
                DrawLayerObjects(stage, scene, layer.Layer, visibleObjects, 0);
                objectDrawn += visibleObjects.Count;
            }
        }

        float Snap(float coordinate, float outputScale, float outputOffset)
        {
            if (alignOutput)
                return (MathF.Floor(coordinate * outputScale + outputOffset + .5f) - outputOffset) / outputScale;
            return shotPreview ? coordinate : MathF.Floor(coordinate + .5f);
        }
    }

    private RenderStats DrawBlockTileOverlay(StageControl stage, int layerEnd)
    {
        var scene = stage.Scene;
        _renderOrder.Collect(scene, stage.VisibleWorldBounds(), stage.Frame);
        var visible = 0;
        long atoms = 0;
        for (var layer = 0; layer < layerEnd; layer++)
        {
            var objects = _renderOrder.GetLayerObjects(layer);
            visible += objects.Count;
            foreach (var index in objects) atoms += scene.AtomCount[index];
        }
        var drawn = _renderOrder.DrawLayers(scene, int.MaxValue,
            (layer, objects, start) => DrawLayerObjects(stage, scene, layer, objects, start), endLayer: layerEnd);
        return new RenderStats(visible, drawn, atoms, 0, _renderOrder.ScannedCount, false);
    }

    private void ClearBlockTiles()
    {
        _blockTiles?.Dispose();
        _blockTiles = null;
        _rejectedBlockTiles = null;
        _shotBlockTiles?.Dispose();
        _shotBlockTiles = null;
        _rejectedShotBlockTiles = null;
    }
}
