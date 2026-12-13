namespace VectorAnimationEngine;

// A retained layer in painter order. These are source placements, never sampled pixels.
// Geometry for the editable scene and for software rendering remains independently addressable.
internal sealed class CompositeBitmap
{
    internal const int MinimumCount = 64;
    private readonly record struct Placement(PointF Center, float Angle, int Argb, BitmapObjectData Data);
    private readonly Placement[] _placements;
    internal string LayerId { get; }
    internal int Count => _placements.Length;

    private CompositeBitmap(string layerId, Placement[] placements)
    {
        LayerId = layerId;
        _placements = placements;
    }

    internal static CompositeBitmap? Capture(VectorScene source, string layerId, int[] indices, CompositeBitmap? previous)
    {
        if (previous?.LayerId != layerId || previous.Count != indices.Length) previous = null;
        Placement[]? changed = previous is null ? new Placement[indices.Length] : null;
        for (var i = 0; i < indices.Length; i++)
        {
            var index = indices[i];
            if (!source.TryGetBitmapObjectData(index, out var data) || data.VisibleContours is not null
                || data.IsBrokenApart || source.TryGetObjectDistortionsView(index, out _)) return null;
            var size = new SizeF(source.Width[index], source.Height[index]);
            var placement = new Placement(new(source.X[index], source.Y[index]), source.Angle[index],
                source.Argb[index], data.WithPlacedSize(size));
            if (changed is null)
            {
                if (previous!._placements[i] == placement) continue;
                changed = new Placement[indices.Length];
                previous._placements.AsSpan(0, i).CopyTo(changed);
            }
            changed[i] = placement;
        }
        return changed is null ? previous : new CompositeBitmap(layerId, changed);
    }

    internal void AppendTo(VectorScene destination, int layer)
    {
        // The enclosing deferred build constructs the spatial index and summaries once.
        foreach (var placement in _placements)
        {
            var index = destination.AppendPackedObject(layer, placement.Center, placement.Data.PlacedSize,
                placement.Angle, 0, Color.White.ToArgb(), Color.Transparent.ToArgb(), VectorScene.BitmapObjectAtomCount,
                ShapeKind.Bitmap, placement.Center, bitmapObjectData: placement.Data);
            destination.Argb[index] = placement.Argb;
            destination.FillAutoMergeProtected[index] = false;
        }
    }
}

internal static partial class SceneCompositionBuilder
{
    // Owner, pose and material are constant within a composition layer. Share the object-to-layer
    // map across all three views, independently of subsequent edits to the destination scene.
    private sealed class LayerValues<T>(ushort[] objectLayers, T[] values) : IReadOnlyList<T>
    {
        public int Count => objectLayers.Length;
        public T this[int index] => values[objectLayers[index]];
        public IEnumerator<T> GetEnumerator()
        {
            foreach (var layer in objectLayers) yield return values[layer];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static SceneCompositionResult? TryAppendCompositeBitmaps(VectorScene destination,
        IReadOnlyList<CompositionLayer> layers, IReadOnlyDictionary<SourceFrameKey, int[][]> buckets)
    {
        var bitmaps = new Dictionary<int, CompositeBitmap>();
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            var indices = SourceObjects(layer, buckets);
            if (indices.Length == 0 || string.IsNullOrEmpty(layer.Owner.SceneLayerId) || !string.IsNullOrEmpty(layer.Owner.InstanceId)
                || !layer.Transform.IsIdentity || layer.Distortions is { Length: > 0 }
                || layer.Alpha != 1 || layer.TintArgb != Color.White.ToArgb()
                || layer.Source.ShapeKind[indices[0]] != ShapeKind.Bitmap) continue;
            // The UI and playback can allocate a fresh destination for each frame.
            // Anchor unchanged layers to their source, independent of destination order.
            var cache = ActiveObjectBucketCaches.GetOrCreateValue(layer.Source);
            var bitmap = CompositeBitmap.Capture(layer.Source, layer.Owner.SceneLayerId, indices,
                cache.Bitmaps[layer.SourceLayer]);
            cache.Bitmaps[layer.SourceLayer] = bitmap;
            if (bitmap is not null) bitmaps.Add(i, bitmap);
        }
        if (bitmaps.Values.Sum(bitmap => bitmap.Count) < CompositeBitmap.MinimumCount) return null;

        var ranges = new List<(int, int, int)>(layers.Count);
        var owners = new SceneCompositionObjectOwner[layers.Count];
        var poses = new SceneCompositionObjectPose[layers.Count];
        var materials = new SpatialOpticalMaterial[layers.Count];
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            var first = destination.ObjectCount;
            owners[i] = layer.Owner;
            poses[i] = CreateObjectPose(layer.Transform, layer.SpatialTransform, layer.SpatialIsPlanar, layer.ExtrusionVector);
            materials[i] = layer.OpticalMaterial;
            if (bitmaps.TryGetValue(i, out var bitmap)) bitmap.AppendTo(destination, i);
            else
            {
                foreach (var index in SourceObjects(layer, buckets))
                {
                    var item = new CompositionWorkItem(layer.Source, index, i, layer.Transform, poses[i],
                        layer.Alpha, layer.TintArgb, layer.OpticalMaterial, layer.Owner, layer.Distortions);
                    AppendPreparedObject(destination, PrepareObject(item));
                }
            }
            if (destination.ObjectCount > first) ranges.Add((i, first, destination.ObjectCount - first));
        }
        var objectLayers = destination.ObjectLayer.AsSpan(0, destination.ObjectCount).ToArray();
        return new SceneCompositionResult(new LayerValues<SceneCompositionObjectOwner>(objectLayers, owners),
            new LayerValues<SceneCompositionObjectPose>(objectLayers, poses),
            new LayerValues<SpatialOpticalMaterial>(objectLayers, materials))
        {
            LayerObjectRanges = ranges,
            CompositeBitmaps = bitmaps,
            CompositeScene = destination
        };
    }
}
