using System.Diagnostics;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private enum BlockTileChange { ViewOnly, Underlay, Artwork, Rebuild }

    private static BlockTileChange ClassifyBlockTileChange(BlockTileCache cache, in BlockTileKey next)
    {
        var prior = cache.Key;
        if (prior == next) return BlockTileChange.ViewOnly;

        // Underlay object indices may change. Pass boundaries depend only on the host layers.
        if (next.UnderlayLayerRanges is { } ranges && prior.UnderlayLayerRanges is { } oldRanges
            && prior == (next with { UnderlayLayerRanges = oldRanges })
            && ranges.Count == oldRanges.Count && ranges.Keys.All(oldRanges.ContainsKey))
            return BlockTileChange.Underlay;

        // Only these fields can be replaced by flattening a new camera frame. New key fields
        // participate in structural equality by default, including grid placement and isolation.
        if (cache.ShotLayers is not { } previousLayers || prior != (next with
            {
                Scene = prior.Scene, Geometry = prior.Geometry, ActiveContent = prior.ActiveContent,
                Summary = prior.Summary, Presentation = prior.Presentation, Frame = prior.Frame,
                ReferenceView = prior.ReferenceView
            })) return BlockTileChange.Rebuild;

        var layers = DescribeShotLayers(next, cache.OverlayLayerEnd, cache.TerrainLayerEnd, cache.ShotTerrainRuns);
        return layers is not null && previousLayers.AsSpan().SequenceEqual(layers)
            ? BlockTileChange.Artwork : BlockTileChange.Rebuild;
    }

    private bool CanReuseBlockTiles(BlockTileCache cache, in BlockTileKey key, BlockView view, long now)
    {
        var change = ClassifyBlockTileChange(cache, key);
        if (change == BlockTileChange.Rebuild) return false;

        var stage = key.Stage;
        var navigating = view != cache.LastView || stage.PlaybackActive || stage.BlockChunkDragActive || stage.Capture;
        // Always probe on a stationary paint or a new composition. Navigation alone can
        // reuse a recent filesystem probe, even when thousands of placements share an asset.
        if (change == BlockTileChange.Artwork || !navigating || now - cache.LastSourceProbe >= BlockSourceProbeInterval)
        {
            var started = Stopwatch.GetTimestamp();
            var sourcesMatch = true;
            foreach (var (asset, source) in cache.Sources)
            {
                if (stage.BitmapImageSampling(asset) == BitmapSampling.Point
                    && TryResolveBlockSourceKey(stage, asset, out var current) && source == current) continue;
                sourcesMatch = false;
                break;
            }
            BlockTileSourceProbeMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (!sourcesMatch) return false;
            cache.LastSourceProbe = now;
        }
        if (change == BlockTileChange.Artwork) BlockTileCompositionReuses++;
        if (change != BlockTileChange.ViewOnly) cache.Key = key;
        cache.LastView = view;
        return true;
    }
}
