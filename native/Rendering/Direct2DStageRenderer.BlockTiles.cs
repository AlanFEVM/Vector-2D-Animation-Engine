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
    private const float BlockCellSampleBias = .5f / BlockChunkCells;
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
    internal long BlockTileCompositionReuses { get; private set; }
    internal double BlockTileSourceProbeMilliseconds { get; private set; }
    internal bool DrewBlockTilesThisFrame { get; private set; }

    private readonly record struct BlockTileKey(StageControl Stage, VectorScene Scene, long Geometry,
        long ActiveContent, long Summary, long Presentation, int Frame, SceneBlockChunk? Isolation,
        SceneBlockGrid? Grid, long PlacementRevision, object? ReferenceView, bool AllowOverlay, bool Layered,
        bool IsolateShotOverlays, bool PlanarColors,
        IReadOnlyList<SceneCompositionMaskClip>? MaskClips,
        IReadOnlyDictionary<int, (int Start, int Count)>? UnderlayLayerRanges);
    private readonly record struct BlockTilePassKey(string? LayerId, int PlacementLayer, int FirstLayer, int ColorLayer);
    private readonly record struct BlockChunkKey(SceneBlockChunk Coordinate, BlockTilePassKey Pass);
    private readonly record struct BlockView(float X, float Y, float Scale);
    private readonly record struct BlockTile(int X, int Y, int Depth, PointF Offset, BitmapObjectData Data, bool Thin);
    private readonly record struct BlockPixel(int X, int Y, BitmapImageRasterKey Appearance, uint Atoms);
    private sealed record BlockChunk(ID2D1Bitmap Bitmap, float X, float Y, int[] CellCounts,
        long[] CellAtoms, int Count, long Atoms, BlockPixel[] Pixels);
    private sealed record BlockTileObjectLayer(int Layer, List<int> Objects);
    private readonly record struct ExactBlockFace(RectangleF Bounds, PointF ChunkOrigin, ID2D1Bitmap Bitmap, uint Atoms);
    private sealed record BlockTilePass(BlockTilePassKey Key)
    {
        public List<BlockChunk> Chunks { get; } = [];
        public List<ExactBlockFace> Faces { get; } = [];
    }

    private sealed class BlockTileCache(BlockTileKey key, float cellSize,
        Dictionary<string, BitmapImageRasterKey> sources) : IDisposable
    {
        public BlockTileKey Key { get; set; } = key;
        public ShotLayerState[]? ShotLayers { get; init; }
        public float CellSize { get; } = cellSize;
        public int FrontmostTileLayer { get; init; }
        public int OverlayLayerEnd { get; init; }
        public int TerrainLayerEnd { get; init; }
        public BlockTileObjectLayer[] PlanarObjectLayers { get; init; } = [];
        public List<int> VisiblePlanarObjects { get; } = [];
        public int[] ReferenceOverlayLayers { get; init; } = [];
        public int[] ReferenceBackdropLayers { get; init; } = [];
        // Layer -> first layer of its contiguous terrain run. -1 keeps the
        // layer on the normal artwork path, including its own parallax.
        public int[]? ShotTerrainRuns { get; init; }
        public Dictionary<string, BitmapImageRasterKey> Sources { get; } = sources;
        public Dictionary<BlockChunkKey, BlockChunk> Chunks { get; } = [];
        // Slabs of one footprint share a screen rect, so they must keep the
        // scene painter order instead of relying on dictionary order.
        public BlockTilePass[] Passes { get; init; } = [];
        public Dictionary<BitmapImageRasterKey, ID2D1Bitmap> FaceTextures { get; } = [];
        public BlockView LastView;
        public long LastSourceProbe;

        public void Dispose()
        {
            foreach (var chunk in Chunks.Values) chunk.Bitmap.Dispose();
            foreach (var bitmap in FaceTextures.Values) bitmap.Dispose();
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
        var grid = stage.BlockChunkGrid;
        var hasUnderlay = stage.UnderlayScene is { ObjectCount: > 0 };
        var layeredUnderlay = hasUnderlay && grid is not null && !reference && !shotPreview && !isolated
            && !stage.BlockChunkDragActive && scene.LayerOpacity.All(opacity => opacity == 1f)
            && stage.IsUnderlayHostScene(scene) && CanDrawPlanarColorGroups(stage);
        if (_target is not ID2D1DeviceContext || scene.ObjectCount < MinimumBatchedBlocks
            || stage.PlanarCanvasRotation != 0 || stage.PlaybackActive && !stage.CanPlayBlockSceneDirectly
                && stage.HeldBlockPlaybackFrame is null && !layeredUnderlay
            || hasUnderlay && !layeredUnderlay
            || stage.OnionSkinScene is not null
            || stage.DragPreviewScene is not null && (reference || shotPreview)
            || stage.InstanceMovePreviewObjects is not null
            || stage.CompositionMasksFor(scene) is not null
            || reference && (!stage.UsesSpatialFrontProjection || !stage.CanRetainReferenceNavigation)
            || Environment.GetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE") == "1") return null;

        // Both held pins expose one immutable scene: playback pins the playing
        // exposure, scrub dragging pins the exposure the playhead is sweeping.
        // Without the scrub pin the main viewport rebuilds every tile chunk on
        // each dragged frame even though the content cannot change.
        var heldCompositionFrame = stage.HeldBlockPlaybackFrame ?? stage.HeldBlockScrubFrame;
        var contentFrame = stage.Frame;
        if (heldCompositionFrame is { } heldFrame) contentFrame = heldFrame;
        else if (stage.PlaybackActive && !TryGetBlockPlaybackExposure(scene, stage.Frame, out contentFrame)) return null;
        var allowOverlay = (!reference || grid is not null)
            && (!stage.PlaybackActive || stage.HeldBlockPlaybackFrame is not null || layeredUnderlay
                || shotPreview && stage.RenderingPlanarShot && stage.SceneCompositionResult?.CompositeBitmaps.Count > 0)
            && !isolated
            && (!hasUnderlay || layeredUnderlay);
        var splitPlanarPasses = allowOverlay && !reference && !shotPreview && grid is not null;
        if (splitPlanarPasses)
        {
            if (stage.PreviewTouchesBlockTiles(scene)) return null;
        }
        else if (stage.SelectionDragPreviewActive || stage.RequiresObjectRendererForDragPreview(scene)
            || stage.SceneHasDistortionsForRendering(scene)
                && !((shotPreview ? stage.RenderingPlanarShot : stage.UsesSpatialFrontProjection)
                    && allowOverlay && CanDrawAffineShotBitmaps(stage))) return null;
        var backmostMovingLayer = -1;
        if (stage.SelectionMoveFeedbackActive)
        {
            if (!splitPlanarPasses) return null;
            // Terrain can keep its pixel sampling when it is behind every moving object.
            // Terrain in front needs the per-object occlusion feedback.
            foreach (var index in stage.SelectionMoveOrigins.Keys)
            {
                if ((uint)index >= (uint)scene.ObjectCount) return null;
                backmostMovingLayer = Math.Max(backmostMovingLayer, scene.ObjectLayer[index]);
            }
        }
        var maskClips = stage.HasSceneCompositionMaskClips(scene) ? stage.SceneCompositionMaskClips : null;
        if (maskClips is not null && (!shotPreview || !reference || !allowOverlay)) return null;
        var key = new BlockTileKey(stage, scene, scene.GeometryRevision, scene.ActiveContentRevision,
            scene.SummaryRevision, scene.LayerPresentationRevision, contentFrame,
            isolated ? isolationChunk : null, grid, grid?.PlacementRevision ?? 0,
            reference ? stage.CreateReferenceNavigationContentKey(heldCompositionFrame, blockTiles: true) : null,
            allowOverlay, layered, isolateShotOverlays, splitPlanarPasses && _drawPlanarColorGroups,
            maskClips, layeredUnderlay ? stage.UnderlayHostLayerRanges : null);
        var now = Stopwatch.GetTimestamp();
        var view = reference
            ? new BlockView(stage.ReferenceTargetX, stage.ReferenceTargetY, stage.ReferenceZoomScale)
            : new BlockView(stage.CameraX, stage.CameraY, stage.Zoom);
        if (rejectedKey == key) return null;
        // A different pose, tint or Cel on an artwork layer can replace the flattened
        // composition. Only its layer boundaries matter to the unchanged terrain passes.
        var rebind = currentCache is { ShotLayers: { } priorLayers } candidate && candidate.Key != key
            && candidate.Key.Stage == stage && candidate.Key.Grid == grid && candidate.Key.PlacementRevision == key.PlacementRevision
            && candidate.Key.Layered == layered && candidate.Key.IsolateShotOverlays == isolateShotOverlays
            && DescribeShotLayers(key, candidate.OverlayLayerEnd, candidate.TerrainLayerEnd, candidate.ShotTerrainRuns)
                is { } nextLayers && priorLayers.AsSpan().SequenceEqual(nextLayers);
        // An animation frame can replace the underlay and its flattened indices.
        // The terrain passes only depend on which host layers contain that underlay.
        if (currentCache is { } retained && (retained.Key == key || rebind
            || key.UnderlayLayerRanges is { } ranges && retained.Key.UnderlayLayerRanges is { } retainedRanges
                && retained.Key == (key with { UnderlayLayerRanges = retainedRanges })
                && ranges.Count == retainedRanges.Count && ranges.Keys.All(retainedRanges.ContainsKey)))
        {
            if (retained.FrontmostTileLayer <= backmostMovingLayer) return null;
            var cameraMoved = retained.LastView != view;
            retained.LastView = view;
            // A content or presentation change misses the key immediately.
            // While the pointer is captured or the view moves, bound filesystem probes and still check
            // on a stationary paint so external texture edits stay visible.
            if (!rebind && (cameraMoved || stage.PlaybackActive || stage.BlockChunkDragActive || stage.Capture)
                && now - retained.LastSourceProbe < BlockSourceProbeInterval)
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
                if (rebind)
                {
                    retained.Key = key;
                    BlockTileCompositionReuses++;
                }
                retained.LastSourceProbe = now;
                return retained;
            }
        }
        var previous = currentCache;
        // Derived camera frames can have different object indices. Only transfer
        // resources whose complete, ordered pixel descriptors still match below.
        if (previous is not null && (previous.Key.Stage != stage || previous.Key.Scene != scene
            && !(shotPreview && grid is not null && previous.Key.Grid == grid)))
        {
            previous.Dispose();
            currentCache = null;
            rejectedKey = null;
            previous = null;
        }
        var splitPlanarColors = splitPlanarPasses && _drawPlanarColorGroups && !scene.HasLayerOutline
            && scene.LayerKinds.All(kind => kind == DrawingLayerKind.Drawing) && scene.LayerOpacity.All(value => value == 1f);
        if ((scene.HasDisplayLayerEffects || scene.HasSymbolFilters) && !isolateShotOverlays && !splitPlanarColors)
        {
            return Reject();
        }

        var tiles = new Dictionary<int, BlockTile>();
        var isolatedHidden = new HashSet<int>();
        var untaggedSources = new HashSet<string>(StringComparer.Ordinal);
        var shotComposition = stage.SceneCompositionResult;
        // Observe Camera uses the same front projection as the planar shot, but draws
        // into the editor target. A detached copy of a block is ordinary artwork there
        // too. It must not disqualify the native grid just because it moved off-grid.
        var planarEditor = !shotPreview && reference && stage.UsesSpatialFrontProjection
            && shotComposition is { CompositeBitmaps.Count: > 0 } && CanDrawTerrainReferenceBlends(stage);
        var planarShotTerrain = reference && !isolated
            && (planarEditor || shotPreview && stage.RenderingPlanarShot) && grid is not null && maskClips is null
            && (isolateShotOverlays || CanDrawTerrainReferenceBlends(stage))
            && shotComposition is not null && scene.LayerOpacity.All(opacity => opacity == 1f)
            && !scene.HasLayerOutline && stage.TryProjectScenePosition(Vector3.Zero, out _, out _);
        var cellSize = 0f;
        var seeded = false;
        var admitted = 0;
        PointF origin = default;
        var activeObjects = scene.GetActiveObjectIndices(stage.Frame);
        int[]? shotTerrainRuns = null;
        var layerIds = layered ? new Dictionary<int, string>() : null;
        var hasLayerOffsets = grid is { HasLayerOffsets: true };
        var placementOffsets = new Dictionary<int, PointF>();
        var overlayLayerEnd = 0;
        var terrainLayerEnd = scene.LayerCount;
        var frontmostTileLayer = scene.LayerCount;
        var objectLayers = splitPlanarPasses ? new List<int>?[scene.LayerCount] : [];
        var planarColorLayers = new bool[objectLayers.Length];
        if (splitPlanarColors)
            for (var layer = 0; layer < planarColorLayers.Length; layer++)
                planarColorLayers[layer] = scene.GetLayerSymbolFilters(layer).ColorTransform.Enabled;
        if (layeredUnderlay)
        {
            for (var layer = 0; layer < scene.LayerCount; layer++)
                if (scene.ShouldRenderLayerContent(layer) && stage.TryGetUnderlayLayerRange(scene, layer, out _))
                    objectLayers[layer] = [];
        }
        if (allowOverlay)
        {
            var findNativeTerrainRange = (shotPreview || planarEditor) && reference && grid is not null
                && (isolateShotOverlays || maskClips is null && !scene.HasDisplayLayerEffects
                    && scene.LayerOpacity.All(opacity => opacity == 1f));
            var firstNativeTileLayer = scene.LayerCount;
            var lastNativeTileLayer = -1;
            var artworkLayers = findNativeTerrainRange ? new HashSet<int>() : null;
            var hasTintedTerrain = false;
            foreach (var index in activeObjects)
            {
                var layer = scene.ObjectLayer[index];
                if (!scene.ShouldRenderLayerContent(layer)) continue;
                if (splitPlanarPasses)
                {
                    if (objectLayers[layer] is null
                        && (scene.LayerBlendModes[layer] != LayerBlendMode.Normal
                            || !TryGetBlockTileData(index, out var bitmap) || bitmap.BlockGridKey is null))
                        objectLayers[layer] = [];
                    continue;
                }
                if (!findNativeTerrainRange && layer < overlayLayerEnd) continue;
                var isTile = TryGetBlockTileData(index, out var data);
                if (artworkLayers is not null)
                {
                    // Symbol layers can contain copies of the same block textures. Only
                    // native grid blocks can anchor a terrain pass above those layers.
                    if (isTile && data.BlockGridKey is >= 0
                        && stage.SceneCompositionResult?.TryGetOwner(index, out var owner) == true
                        && string.IsNullOrEmpty(owner.InstanceId) && !string.IsNullOrEmpty(owner.SceneLayerId)
                        && scene.LayerBlendModes[layer] == LayerBlendMode.Normal
                        && (!scene.GetLayerSymbolFilters(layer).HasEnabled || isolateShotOverlays && (stage.RenderingPlanarShot || planarEditor)))
                    {
                        hasTintedTerrain |= scene.HasSymbolFilters && scene.GetLayerSymbolFilters(layer).ColorTransform.Enabled;
                        firstNativeTileLayer = Math.Min(firstNativeTileLayer, layer);
                        lastNativeTileLayer = Math.Max(lastNativeTileLayer, layer);
                    }
                    else
                    {
                        artworkLayers.Add(layer);
                    }
                }
                if (layer >= overlayLayerEnd && !isTile) overlayLayerEnd = layer + 1;
            }
            if (artworkLayers is not null && (artworkLayers.Count > 0 || hasTintedTerrain)
                && lastNativeTileLayer >= firstNativeTileLayer)
            {
                // Keep the contiguous native slabs together even with separate artwork
                // above and below them. A mixed slab needs its original object ordering.
                if (!hasTintedTerrain && !artworkLayers.Any(layer => layer >= firstNativeTileLayer && layer <= lastNativeTileLayer))
                {
                    overlayLayerEnd = firstNativeTileLayer;
                    terrainLayerEnd = lastNativeTileLayer + 1;
                }
                else if ((stage.RenderingPlanarShot || planarEditor) && maskClips is null && shotComposition is not null
                    && CanDrawTerrainReferenceBlends(stage) && IsCoplanarShot(scene, shotComposition, activeObjects))
                {
                    // Split before and after every mixed layer. The layer compositor
                    // will insert each run back at its original position in the tree.
                    overlayLayerEnd = firstNativeTileLayer;
                    terrainLayerEnd = lastNativeTileLayer + 1;
                    shotTerrainRuns = BuildShotTerrainRuns(scene, artworkLayers, overlayLayerEnd, terrainLayerEnd);
                }
                else if (isolateShotOverlays) return Reject();
            }
        }
        // A normal object layer breaks the terrain pass, including during the
        // memory-budget fallback that merges depth slabs at the same footprint.
        var firstLayerInPass = new int[objectLayers.Length];
        var planarObjectLayers = new List<BlockTileObjectLayer>();
        var passStart = 0;
        for (var layer = 0; layer < objectLayers.Length; layer++)
        {
            if (objectLayers[layer] is { } layerObjects) planarObjectLayers.Add(new(layer, layerObjects));
            firstLayerInPass[layer] = planarColorLayers[layer] ? layer : passStart;
            if (objectLayers[layer] is not null || planarColorLayers[layer]) passStart = layer + 1;
        }
        // The ordinary reference pass applies the overlay masks after terrain.
        // A mask that touches a batched block must use the full object path.
        if (maskClips is not null && maskClips.Any(clip => ReferenceEquals(clip.TargetScene, scene)
            && clip.TargetObjectIndices.Any(index => (uint)index < scene.ObjectCount
                && scene.ObjectLayer[index] >= overlayLayerEnd && scene.ObjectLayer[index] < terrainLayerEnd))) return Reject();
        if (!splitPlanarColors && scene.RequiresIsolatedLayerCompositing && Enumerable.Range(overlayLayerEnd, terrainLayerEnd - overlayLayerEnd)
            .Any(layer => scene.LayerBlendModes[layer] != LayerBlendMode.Normal
                && shotTerrainRuns?[layer] is not -1
                && (terrainLayerEnd == scene.LayerCount || scene.ShouldRenderLayerContent(layer)))) return Reject();
        foreach (var index in activeObjects)
        {
            var layer = scene.ObjectLayer[index];
            if (layer < overlayLayerEnd || layer >= terrainLayerEnd || shotTerrainRuns?[layer] is -1
                || !scene.ShouldRenderLayerContent(layer)) continue;
            if (splitPlanarPasses && objectLayers[layer] is { } layerObjects)
            {
                layerObjects.Add(index);
                continue;
            }
            // A gesture can change without changing the cache key.
            if (layer <= backmostMovingLayer) return null;
            frontmostTileLayer = Math.Min(frontmostTileLayer, layer);
            if (!TryGetBlockTileData(index, out var data)) return Reject();
            if (shotTerrainRuns is not null && scene.HasGradient(index)) return Reject();
            if (planarShotTerrain && (data.BlockGridKey is not >= 0 || scene.HasGradient(index)
                || !shotComposition!.TryGetPose(index, out var terrainPose)
                || terrainPose != SceneCompositionObjectPose.Identity)) planarShotTerrain = false;
            var thin = scene.Height[index] != scene.Width[index];
            var cellY = scene.Y[index] - (thin ? VectorUnits.Quantize(
                SceneBlockGrid.FaceCenter(PointF.Empty, scene.Width[index], scene.Height[index]).Y) : 0);
            if (!seeded)
            {
                cellSize = scene.Width[index];
                if (!float.IsFinite(cellSize) || cellSize < 1) return Reject();
                origin = grid is not null && grid.CellSize == cellSize
                    ? new PointF(-grid.Columns * cellSize * .5f, -grid.Rows * cellSize * .5f)
                    : new PointF(scene.X[index] - cellSize * .5f, cellY - cellSize * .5f);
                seeded = true;
            }
            var offset = PointF.Empty;
            int x, y;
            if (grid is not null && (thin || hasLayerOffsets))
            {
                // Keyed thin faces sit at the bottom of their cell. Translated slabs
                // likewise keep their logical grid cells at a different artwork center.
                if (grid.CellSize != cellSize || data.BlockGridKey is not >= 0) return Reject();
                var cell = grid.Decode(data.BlockGridKey.Value);
                offset = grid.LayerOffset(cell.Depth);
                var expected = grid.ArtworkCenter(cell, scene.Height[index]);
                if (MathF.Abs(scene.X[index] - expected.X) > .01f || MathF.Abs(scene.Y[index] - expected.Y) > .01f
                    || placementOffsets.TryGetValue(layer, out var previousOffset) && previousOffset != offset) return Reject();
                placementOffsets[layer] = offset;
                x = cell.X;
                y = cell.Y;
            }
            else if (!TryGetBlockCell((scene.X[index] - cellSize * .5f - origin.X) / cellSize, out x)
                || !TryGetBlockCell((cellY - cellSize * .5f - origin.Y) / cellSize, out y))
                return Reject();
            if (scene.Width[index] != cellSize) return Reject();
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
            tiles.Add(index, new BlockTile(x, y, depth, offset, data, thin));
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
        if (shotTerrainRuns is not null || planarShotTerrain && HasOrderedPlanarShotTerrainPass(activeObjects))
        {
            // These opaque, coplanar bitmap quads have one front fill each. The isolated
            // compositor orders the surrounding artwork separately; projecting every block
            // to discover this pass's order duplicates work the tile draws already do.
            order = BlockPainterOrder();
        }
        else if (reference)
        {
            var wasRecording = stage.ReferenceNavigationRecording;
            Reference3DRenderItem[] items;
            stage.ReferenceNavigationRecording = true;
            try { items = stage.GetReference3DSceneRenderItems(); }
            finally { stage.ReferenceNavigationRecording = wasRecording; }
            var planned = new int[items.Length];
            var plannedCount = 0;
            var seen = new HashSet<int>();
            var reachedFrontOverlay = false;
            for (var i = 0; i < items.Length; i++)
            {
                var item = items[i];
                // A batch must stay contiguous in reference painter order, even
                // when ordinary content is behind it in the layer tree.
                if (item.LayerIndex < overlayLayerEnd || item.LayerIndex >= terrainLayerEnd)
                {
                    if (item.LayerIndex < overlayLayerEnd) reachedFrontOverlay = true;
                    else if (plannedCount != 0 || reachedFrontOverlay) return Reject();
                    // The isolated compositor projects its own overlay layers. Their
                    // instance transforms do not enter the baked terrain bitmaps.
                    if (item.FragmentClip is not null || item.SecondaryObjectIndex >= 0
                        || !isolateShotOverlays && !HasPlanarBlockPose(stage, item.ObjectIndex)) return Reject();
                    continue;
                }
                // The unculled plan still lists the sibling slabs that the opened chunk hides,
                // so they leave the order instead of rejecting the whole batched path.
                if (isolatedHidden.Contains(item.ObjectIndex)) continue;
                if (reachedFrontOverlay || item.Kind != Reference3DRenderKind.FrontFill || item.MaterialOpacity != 1
                    || item.FragmentClip is not null || item.SecondaryObjectIndex >= 0
                    || !tiles.ContainsKey(item.ObjectIndex) || !seen.Add(item.ObjectIndex)) return Reject();
                planned[plannedCount++] = item.ObjectIndex;
            }
            if (plannedCount != tiles.Count) return Reject();
            order = plannedCount == planned.Length ? planned : planned[..plannedCount];
        }
        else
        {
            order = BlockPainterOrder();
        }

        int[] BlockPainterOrder() => tiles.Keys.OrderByDescending(index => scene.ObjectLayer[index])
            .ThenBy(index => scene.ObjectOrder[index]).ThenBy(index => scene.ObjectSubOrder[index])
            .ThenBy(index => index).ToArray();

        bool HasOrderedPlanarShotTerrainPass(ReadOnlySpan<int> active)
        {
            var hasObjects = new bool[scene.LayerCount];
            var coplanar = new bool[scene.LayerCount];
            Array.Fill(coplanar, true);
            foreach (var index in active)
            {
                var layer = scene.ObjectLayer[index];
                hasObjects[layer] = true;
                if (layer >= overlayLayerEnd && layer < terrainLayerEnd || !coplanar[layer]) continue;
                coplanar[layer] = shotComposition!.TryGetPose(index, out var pose)
                    && pose.ExtrusionVector == Vector3.Zero && pose.FlatToScene.M13 == 0f
                    && pose.FlatToScene.M23 == 0f && pose.FlatToScene.M43 == 0f;
            }
            var reachedTerrain = false;
            var reachedForeground = false;
            foreach (var layers in LayerBlendCompositor.GetSpatialLayerBatches(scene,
                         layer => hasObjects[layer] && scene.ShouldRenderLayerContent(layer)))
            {
                var containsTerrain = layers.Any(layer => layer >= overlayLayerEnd && layer < terrainLayerEnd);
                if (containsTerrain)
                {
                    // The generic plan sorts each batch by depth, then by descending
                    // layer index. A mixed batch can use that layer order only at equal depth.
                    if (reachedForeground || layers.Any(layer => !coplanar[layer])
                        || reachedTerrain && layers.Any(layer => layer >= terrainLayerEnd)) return false;
                    reachedTerrain = true;
                    reachedForeground = layers.Any(layer => layer < overlayLayerEnd);
                }
                else if (layers.Any(layer => layer < overlayLayerEnd))
                {
                    reachedForeground = true;
                }
                else if (reachedTerrain || reachedForeground)
                {
                    return false;
                }
            }
            return reachedTerrain;
        }

        // Slabs of one footprint each keep their own bitmap, which is what makes
        // every 16-deep layer an independent chunk. If that exceeds the GPU
        // budget the cache falls back to merged footprint chunks instead of
        // dropping batching entirely for large sectioned terrain.
        BlockTilePassKey PassKey(int index)
        {
            var layer = scene.ObjectLayer[index];
            var firstLayer = splitPlanarPasses ? firstLayerInPass[layer] : shotTerrainRuns?[layer] ?? 0;
            return new(layerIds?[layer], hasLayerOffsets ? layer : -1, firstLayer,
                splitPlanarPasses && planarColorLayers[layer] ? layer : -1);
        }
        BlockChunkKey ChunkKey(int index, bool mergeDepth)
        {
            var tile = tiles[index];
            return new(SceneBlockChunk.FromCell(tile.X, tile.Y, mergeDepth ? 0 : tile.Depth), PassKey(index));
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
        // A thin face can only overlap its own cell and the cell immediately below it.
        // Draw every face in those cells in the original painter order. The other cells
        // retain their chunk bitmaps and cannot occlude these draws within the same pass.
        var exactCells = new HashSet<(BlockTilePassKey Pass, int X, int Y)>();
        foreach (var index in order)
        {
            var tile = tiles[index];
            if (!tile.Thin) continue;
            var pass = PassKey(index);
            exactCells.Add((pass, tile.X, tile.Y));
            exactCells.Add((pass, tile.X, tile.Y + 1));
        }
        var chunkOrder = order;
        var exactOrder = Array.Empty<int>();
        if (exactCells.Count > 0)
        {
            var chunks = new List<int>(order.Length);
            var faces = new List<int>();
            foreach (var index in order)
            {
                var tile = tiles[index];
                (exactCells.Contains((PassKey(index), tile.X, tile.Y)) ? faces : chunks).Add(index);
            }
            chunkOrder = chunks.ToArray();
            exactOrder = faces.ToArray();
        }
        var groups = chunkOrder.ToLookup(index => ChunkKey(index, mergeDepth: false));
        var width = BlockChunkCells * texelWidth;
        var height = BlockChunkCells * texelHeight;
        if ((long)groups.Count * width * height * 4 > MaxBlockChunkBytes)
        {
            var merged = chunkOrder.ToLookup(index => ChunkKey(index, mergeDepth: true));
            if ((long)merged.Count * width * height * 4 > MaxBlockChunkBytes) return null;
            groups = merged;
        }
        var passOrder = order.Select(PassKey).Distinct().Select(pass => new BlockTilePass(pass)).ToArray();
        var passes = passOrder.ToDictionary(pass => pass.Key);
        var cache = new BlockTileCache(key, cellSize, sources)
        {
            FrontmostTileLayer = frontmostTileLayer,
            OverlayLayerEnd = overlayLayerEnd,
            TerrainLayerEnd = terrainLayerEnd,
            ShotTerrainRuns = shotTerrainRuns,
            ShotLayers = shotPreview || planarEditor ? DescribeShotLayers(key, overlayLayerEnd, terrainLayerEnd, shotTerrainRuns) : null,
            PlanarObjectLayers = planarObjectLayers.ToArray(),
            ReferenceOverlayLayers = reference ? Enumerable.Range(0, overlayLayerEnd).Reverse().ToArray() : [],
            ReferenceBackdropLayers = reference && !isolateShotOverlays
                ? Enumerable.Range(terrainLayerEnd, scene.LayerCount - terrainLayerEnd).Reverse().ToArray() : [],
            Passes = passOrder,
            LastView = view, LastSourceProbe = now
        };
        var reused = new Dictionary<BlockChunkKey, BlockChunkKey>();
        ILookup<SceneBlockChunk, KeyValuePair<BlockChunkKey, BlockChunk>>? previousByCoordinate = null;
        var reusedFaces = new HashSet<BitmapImageRasterKey>();
        try
        {
            byte[]? pixels = null;
            var decoded = new Dictionary<string, BitmapImageRaster>(StringComparer.Ordinal);
            var appearances = new Dictionary<BitmapImageRasterKey, BitmapImageRaster>();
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
                if (TryReuseChunk(group.Key, entries, out var oldKey, out var unchanged))
                {
                    var moved = unchanged with { X = worldX, Y = worldY };
                    cache.Chunks.Add(group.Key, moved);
                    passes[group.Key.Pass].Chunks.Add(moved);
                    reused.Add(oldKey, group.Key);
                    continue;
                }

                if (pixels is null) pixels = new byte[width * height * 4];
                else Array.Clear(pixels);
                var cellCounts = new int[BlockChunkCells * BlockChunkCells];
                var cellAtoms = new long[cellCounts.Length];
                var count = 0;
                long atoms = 0;
                foreach (var index in group)
                {
                    var entry = entries[count];
                    if (!appearances.TryGetValue(entry.Appearance, out var raster))
                    {
                        var asset = tiles[index].Data.ImageAssetId;
                        if (!decoded.TryGetValue(asset, out var source))
                        {
                            if (!stage.TryDecodeBitmapImage(asset, out source) || source.Key != sources[asset]) return null;
                            decoded.Add(asset, source);
                        }
                        raster = BitmapImageRasterizer.ApplyObjectAppearance(source, entry.Appearance);
                        appearances.Add(entry.Appearance, raster);
                    }
                    var x = entry.X;
                    var y = entry.Y;
                    var cell = y * BlockChunkCells + x;
                    CompositeBlockTile(pixels, width * 4, x * texelWidth, y * texelHeight, texelWidth, texelHeight,
                        raster, cellCounts[cell] == 0);
                    cellCounts[cell]++;
                    cellAtoms[cell] += entry.Atoms;
                    count++;
                    atoms += entry.Atoms;
                }
                var chunk = new BlockChunk(UploadBlockChunk(pixels, width, height),
                    worldX, worldY, cellCounts, cellAtoms, count, atoms, entries);
                cache.Chunks.Add(group.Key, chunk);
                passes[group.Key.Pass].Chunks.Add(chunk);
                BlockTileBitmapUploads++;
            }
            var textureBytes = (long)groups.Count * width * height * 4;
            foreach (var index in exactOrder)
            {
                var tile = tiles[index];
                var asset = tile.Data.ImageAssetId;
                var appearance = BitmapImageRasterizer.ObjectAppearanceKey(sources[asset], tile.Data);
                if (!cache.FaceTextures.TryGetValue(appearance, out var texture))
                {
                    if (!decoded.TryGetValue(asset, out var raster))
                    {
                        if (!stage.TryDecodeBitmapImage(asset, out raster) || raster.Key != sources[asset]) return null;
                        decoded.Add(asset, raster);
                    }
                    raster = BitmapImageRasterizer.ApplyObjectAppearance(raster, appearance);
                    textureBytes += (long)raster.Stride * raster.PixelHeight;
                    if (textureBytes > MaxBlockChunkBytes) return Reject();
                    if (previous?.FaceTextures.TryGetValue(appearance, out texture) == true)
                        reusedFaces.Add(appearance);
                    else
                    {
                        texture = UploadBlockChunk(raster.Pixels, raster.PixelWidth, raster.PixelHeight, raster.Stride);
                        BlockTileBitmapUploads++;
                    }
                    cache.FaceTextures.Add(appearance, texture);
                }
                var chunk = SceneBlockChunk.FromCell(tile.X, tile.Y, tile.Depth);
                var chunkOrigin = new PointF(origin.X + chunk.X * BlockChunkCells * cellSize + tile.Offset.X,
                    origin.Y + chunk.Y * BlockChunkCells * cellSize + tile.Offset.Y);
                var bounds = new RectangleF(scene.X[index] - cellSize * .5f, scene.Y[index] - scene.Height[index] * .5f,
                    cellSize, scene.Height[index]);
                passes[PassKey(index)].Faces.Add(new(bounds, chunkOrigin, texture, scene.AtomCount[index]));
            }
            if (previous is not null)
            {
                foreach (var oldKey in reused.Keys) previous.Chunks.Remove(oldKey);
                foreach (var appearance in reusedFaces) previous.FaceTextures.Remove(appearance);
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
                foreach (var newKey in reused.Values) cache.Chunks.Remove(newKey);
                foreach (var appearance in reusedFaces) cache.FaceTextures.Remove(appearance);
                cache.Dispose();
            }
        }

        bool TryReuseChunk(BlockChunkKey newKey, BlockPixel[] entries, out BlockChunkKey oldKey, out BlockChunk chunk)
        {
            oldKey = newKey;
            chunk = null!;
            if (previous is null || previous.CellSize != cellSize) return false;
            if (previous.Chunks.TryGetValue(newKey, out var samePass) && Matches(newKey, samePass))
            {
                chunk = samePass;
                return true;
            }
            if (previous.Key.Scene == scene && previous.Key.Presentation == key.Presentation && previous.Key.Geometry == key.Geometry)
                return false;

            // Layer moves can renumber painter passes. Use the new pass and placement,
            // but retain its bitmap when the ordered pixels in the chunk are identical.
            previousByCoordinate ??= previous.Chunks.ToLookup(entry => entry.Key.Coordinate);
            foreach (var (candidateKey, candidate) in previousByCoordinate[newKey.Coordinate])
            {
                if (!Matches(candidateKey, candidate)) continue;
                oldKey = candidateKey;
                chunk = candidate;
                return true;
            }
            return false;

            bool Matches(BlockChunkKey candidateKey, BlockChunk candidate) =>
                !reused.ContainsKey(candidateKey)
                && candidate.Bitmap.PixelSize.Width == width && candidate.Bitmap.PixelSize.Height == height
                && candidate.Pixels.AsSpan().SequenceEqual(entries);
        }

        bool TryGetBlockTileData(int index, out BitmapObjectData data)
        {
            data = default!;
            return scene.ShapeKind[index] == ShapeKind.Bitmap && (uint)scene.Argb[index] >> 24 == 255
                && scene.Angle[index] == 0
                && (!scene.HasObjectDistortions || !scene.TryGetObjectDistortionsView(index, out _))
                && scene.TryGetBitmapObjectData(index, out data)
                && data.BlockGridKey is not < 0 && data.VisibleContours is null && !data.IsBrokenApart
                && (scene.Width[index] == scene.Height[index]
                    || data.BlockGridKey.HasValue && data.PlacedSize == SceneBlockGrid.FaceSize(scene.Width[index], flatGroundCover: true)
                    && scene.Height[index] == data.PlacedSize.Height)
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

    private static void CompositeBlockTile(byte[] pixels, int stride, int x, int y, int width, int height,
        BitmapImageRaster raster, bool empty)
    {
        if (empty && width == raster.PixelWidth && height == raster.PixelHeight)
        {
            var rowBytes = width * 4;
            for (var row = 0; row < height; row++)
                raster.Pixels.AsSpan(row * raster.Stride, rowBytes)
                    .CopyTo(pixels.AsSpan((y + row) * stride + x * 4, rowBytes));
            return;
        }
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

    private ID2D1Bitmap UploadBlockChunk(byte[] pixels, int width, int height, int stride = 0)
    {
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var format = new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied);
            return _target!.CreateBitmap(new SizeI(width, height), handle.AddrOfPinnedObject(), (uint)(stride == 0 ? width * 4 : stride),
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
        IReadOnlyDictionary<string, Matrix4x4>? layerTransforms, int? terrainRun = null)
    {
        // Adjacent chunks share exact edges. Aliased coverage keeps them joined without
        // rounding each rectangle and changing its texel scale as the camera moves.
        var target = _target!;
        var antialias = target.AntialiasMode;
        target.AntialiasMode = AntialiasMode.Aliased;
        try
        {
            return DrawBlockTiles(stage, cache, origin, scale, layerTransforms, shotPreview: true, terrainRun: terrainRun);
        }
        finally { target.AntialiasMode = antialias; }
    }

    private RenderStats DrawBlockTiles(StageControl stage, BlockTileCache cache, PointF origin, float scale,
        IReadOnlyDictionary<string, Matrix4x4>? layerTransforms = null, bool shotPreview = false, int? terrainRun = null)
    {
        var visible = 0;
        var draws = 0;
        long atoms = 0;
        var extent = BlockChunkCells * cache.CellSize;
        var objectLayers = cache.PlanarObjectLayers;
        var nextObjectLayer = objectLayers.Length - 1;
        var objectDrawn = 0;
        var scanned = 0;
        var worldBounds = nextObjectLayer >= 0 ? stage.VisibleWorldBounds() : RectangleF.Empty;
        foreach (var pass in cache.Passes)
        {
            if (terrainRun.HasValue && pass.Key.FirstLayer != terrainRun) continue;
            DrawPlanarObjectLayers(pass.Key.FirstLayer);
            if (pass.Key.ColorLayer >= 0) DrawColorPass(pass);
            else DrawPass(pass);
        }
        DrawPlanarObjectLayers(0);
        BlockTileCacheDraws++;
        DrewBlockTilesThisFrame = true;
        return new RenderStats(visible + objectDrawn, visible + objectDrawn, atoms, draws, scanned, false);

        void DrawColorPass(BlockTilePass pass)
        {
            var color = stage.Scene.GetLayerSymbolFilters(pass.Key.ColorLayer).ColorTransform;
            DrawPlanarColorGroup((ID2D1DeviceContext)_target!, color, 1f, null, () => DrawPass(pass));
        }

        void DrawPass(BlockTilePass pass)
        {
            var chunkOrigin = origin;
            var chunkScale = scale;
            if (pass.Key.LayerId is { } layerId && layerTransforms?.TryGetValue(layerId, out var transform) == true)
            {
                chunkOrigin = new PointF(origin.X + transform.M41 * scale, origin.Y + transform.M42 * scale);
                chunkScale *= transform.M11;
            }
            if (pass.Faces.Count == 0)
            {
                foreach (var chunk in pass.Chunks) DrawChunk(chunk, chunkOrigin, chunkScale);
                return;
            }

            // At a fractional scale two antialiased rectangles each cover only part
            // of a shared pixel. Blending them separately lets the background leak through.
            var target = _target!;
            var antialias = target.AntialiasMode;
            if (antialias != AntialiasMode.Aliased) target.AntialiasMode = AntialiasMode.Aliased;
            try
            {
                foreach (var chunk in pass.Chunks) DrawChunk(chunk, chunkOrigin, chunkScale, mixedFaces: true);
                foreach (var face in pass.Faces) DrawFace(face, chunkOrigin, chunkScale);
            }
            finally
            {
                if (antialias != AntialiasMode.Aliased) target.AntialiasMode = antialias;
            }
        }

        void DrawChunk(BlockChunk chunk, PointF chunkOrigin, float chunkScale, bool mixedFaces = false)
        {
            var cell = cache.CellSize * chunkScale;
            var x = chunkOrigin.X + chunk.X * chunkScale;
            var y = chunkOrigin.Y + chunk.Y * chunkScale;
            var left = Snap(x);
            var top = Snap(y);
            var right = Snap(chunkOrigin.X + (chunk.X + extent) * chunkScale);
            var bottom = Snap(chunkOrigin.Y + (chunk.Y + extent) * chunkScale);
            if (right <= 0 || bottom <= 0 || left >= stage.Width || top >= stage.Height) return;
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
                if (partialCount == 0) return;
                visible += partialCount;
                atoms += partialAtoms;
            }
            var bias = mixedFaces && !shotPreview ? BlockCellSampleBias : 0f;
            _target!.DrawBitmap(chunk.Bitmap, Rect(left + bias, top + bias, right - left, bottom - top), 1,
                BitmapInterpolationMode.NearestNeighbor, Rect(0, 0, chunk.Bitmap.PixelSize.Width, chunk.Bitmap.PixelSize.Height));
            draws++;
        }

        void DrawFace(ExactBlockFace face, PointF chunkOrigin, float chunkScale)
        {
            // Use the same projected chunk grid at each shared edge, including when
            // the viewport rounds a chunk's outer rectangle to device pixels.
            var x = Snap(chunkOrigin.X + face.ChunkOrigin.X * chunkScale);
            var y = Snap(chunkOrigin.Y + face.ChunkOrigin.Y * chunkScale);
            var scaleX = (Snap(chunkOrigin.X + (face.ChunkOrigin.X + extent) * chunkScale) - x) / extent;
            var scaleY = (Snap(chunkOrigin.Y + (face.ChunkOrigin.Y + extent) * chunkScale) - y) / extent;
            // After snapping the outside of a chunk, its interior cell boundaries
            // are multiples of 1/16 device pixel. Shift both paths by half that
            // interval so neither the texture sampler nor the rectangle rasterizer
            // has to decide who owns an exactly centered pixel.
            var bias = shotPreview ? 0f : BlockCellSampleBias;
            var left = x + (face.Bounds.X - face.ChunkOrigin.X) * scaleX + bias;
            var top = y + (face.Bounds.Y - face.ChunkOrigin.Y) * scaleY + bias;
            var width = face.Bounds.Width * scaleX;
            var height = face.Bounds.Height * scaleY;
            if (left + width <= 0 || top + height <= 0 || left >= stage.Width || top >= stage.Height) return;
            _target!.DrawBitmap(face.Bitmap, Rect(left, top, width, height), 1,
                BitmapInterpolationMode.NearestNeighbor, Rect(0, 0, face.Bitmap.PixelSize.Width, face.Bitmap.PixelSize.Height));
            visible++;
            atoms += face.Atoms;
            draws++;
        }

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
                    if ((bounds.Right < worldBounds.Left || bounds.Left > worldBounds.Right
                        || bounds.Bottom < worldBounds.Top || bounds.Top > worldBounds.Bottom)
                        && !(stage.HasDistortPreview && stage.TryGetObjectDistortionsForRendering(scene, index, out _))) continue;
                    visibleObjects.Add(index);
                    atoms += scene.AtomCount[index];
                }
                if (visibleObjects.Count == 0 && !stage.TryGetUnderlayLayerRange(scene, layer.Layer, out _)) continue;
                var color = scene.GetLayerSymbolFilters(layer.Layer).ColorTransform;
                var mode = scene.LayerBlendModes[layer.Layer];
                if (_drawPlanarColorGroups && (color.Enabled || mode != LayerBlendMode.Normal))
                    DrawPlanarColorGroup((ID2D1DeviceContext)_target!, color, scene.LayerOpacity[layer.Layer],
                        PlanarBlendMode(mode), () => DrawLayerObjects(stage, scene, layer.Layer, visibleObjects, 0), mode,
                        mode == LayerBlendMode.Dissolve ? LayerBlendCompositor.GetDissolveSeed(scene, layer.Layer) : 0);
                else DrawLayerObjects(stage, scene, layer.Layer, visibleObjects, 0);
                objectDrawn += visibleObjects.Count;
            }
        }

        float Snap(float coordinate) => shotPreview ? coordinate : MathF.Floor(coordinate + .5f);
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
