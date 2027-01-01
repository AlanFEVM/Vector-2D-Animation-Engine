using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal enum SceneRenderPass : byte
{
    Fill,
    Stroke
}

internal static class SceneRenderOrder
{
    internal interface IObjectPassSink
    {
        void Draw(int index, SceneRenderPass pass);
    }

    private readonly struct DelegateSink(Action<int> fill, Action<int> stroke) : IObjectPassSink
    {
        public void Draw(int index, SceneRenderPass pass)
        {
            if (pass == SceneRenderPass.Fill) fill(index);
            else stroke(index);
        }
    }

    internal const int DenseObjectLodMinimumVisibleObjects = 320;
    private const long DenseObjectLodMinimumVisibleAtoms = 1024;
    private const double DenseObjectLodCoverageMultiplier = 8d;

    public static bool HasFill(ShapeKind shape)
    {
        if (shape is ShapeKind.ImportedSvg or ShapeKind.Text or ShapeKind.Bitmap) return true;
        return shape is not ShapeKind.Line and not ShapeKind.Freeform;
    }

    public static bool HasStroke(ShapeKind shape, float stroke)
    {
        if (shape is ShapeKind.ImportedSvg or ShapeKind.Text or ShapeKind.Bitmap) return false;
        return stroke > 0 && shape is not ShapeKind.BrushStroke and not ShapeKind.MixingStroke;
    }

    public static bool RequiresObjectRenderer(VectorScene scene)
    {
        if (scene.HasLayerOutline) return true;
        for (var index = 0; index < scene.ObjectCount; index++)
        {
            // Raster payloads cannot be drawn by the packed/LOD tile path, so their
            // presence forces the full per-object renderer.
            if (scene.ShapeKind[index] is ShapeKind.ImportedSvg
                or ShapeKind.Text
                or ShapeKind.MixingStroke
                or ShapeKind.Bitmap)
            {
                return true;
            }
        }
        return false;
    }

    public static bool ShouldUseDenseObjectLod(
        VectorScene scene,
        float pixelZoom,
        RectangleF visibleBounds,
        SceneRenderOrderBuffer renderOrder)
    {
        if (scene.HasDisplayLayerEffects
            || !renderOrder.SummaryMatchesActiveContent
            || pixelZoom >= 0.18f
            || renderOrder.VisibleCount < DenseObjectLodMinimumVisibleObjects
            || renderOrder.VisibleAtoms < DenseObjectLodMinimumVisibleAtoms)
        {
            return false;
        }

        var viewportArea = Math.Max(1d, visibleBounds.Width * visibleBounds.Height);
        return renderOrder.VisibleBoundsArea >= viewportArea * DenseObjectLodCoverageMultiplier;
    }

    public static void DrawObjectPasses(
        VectorScene scene,
        IReadOnlyList<int> objects,
        int start,
        IReadOnlySet<int>? deferredFillObjects,
        Action<int> drawFill,
        Action<int> drawStroke)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(drawFill);
        ArgumentNullException.ThrowIfNull(drawStroke);
        DrawObjectPasses(scene, objects, start, deferredFillObjects, new DelegateSink(drawFill, drawStroke));
    }

    // Keep the three passes together so deferred front fills still include
    // objects before the draw limit. The regular sinks remain unboxed.
    internal static void DrawObjectPasses<TSink>(
        VectorScene scene, IReadOnlyList<int> objects, int start,
        IReadOnlySet<int>? deferredFillObjects, TSink sink) where TSink : IObjectPassSink
    {
        start = Math.Clamp(start, 0, objects.Count);
        for (var index = start; index < objects.Count; index++)
        {
            var objectIndex = objects[index];
            if (HasFill(scene.ShapeKind[objectIndex])
                && deferredFillObjects?.Contains(objectIndex) != true)
            {
                sink.Draw(objectIndex, SceneRenderPass.Fill);
            }
        }

        for (var index = start; index < objects.Count; index++)
        {
            var objectIndex = objects[index];
            if (HasStroke(scene.ShapeKind[objectIndex], scene.Stroke[objectIndex]))
                sink.Draw(objectIndex, SceneRenderPass.Stroke);
        }

        if (deferredFillObjects is null || deferredFillObjects.Count == 0) return;
        for (var index = 0; index < objects.Count; index++)
        {
            var objectIndex = objects[index];
            if (HasFill(scene.ShapeKind[objectIndex]) && deferredFillObjects.Contains(objectIndex))
            {
                sink.Draw(objectIndex, SceneRenderPass.Fill);
            }
        }
    }
}

internal sealed class SceneRenderOrderBuffer
{
    private const int ParallelCollectThreshold = 8192;
    private readonly CollectBatchBuffer _collection = new();
    private readonly List<SpatialSlice> _spatialSlices = [];
    private bool[] _renderableLayers = [];
    private int[] _activeKeyframes = [];
    private CollectBatchBuffer[] _collectBatches = [];
    private VectorScene? _summaryMatchScene;
    private int _summaryMatchFrame = int.MinValue;
    private long _summaryMatchGeometryRevision = -1;
    private long _summaryMatchSummaryRevision = -1;
    private int[] _summaryMatchKeyframes = [];
    private bool _summaryMatchValue;
    private float[] _worldBoundsLeft = [];
    private float[] _worldBoundsTop = [];
    private float[] _worldBoundsRight = [];
    private float[] _worldBoundsBottom = [];
    private VectorScene? _worldBoundsScene;
    private long _worldBoundsGeometryRevision = -1;
    private long _worldBoundsContentRevision = -1;
    private int _worldBoundsFrame = int.MinValue;
    private int _worldBoundsObjectCount = -1;
    private bool _allBoundsPopulated;
    private RectangleF _allObjectBounds;
    private (VectorScene? Scene, long Geometry, long Content, long Summary, long Presentation, int Frame, int Count) _completeCollectionKey;
    private bool _hasCompleteCollection;

    public int VisibleCount => _collection.VisibleCount;
    public int ScannedCount => _collection.ScannedCount;
    public long VisibleAtoms => _collection.VisibleAtoms;
    public double VisibleBoundsArea => _collection.VisibleBoundsArea;
    public bool SummaryMatchesActiveContent { get; private set; }
    public int LastCollectBatchCount { get; private set; } = 1;

    internal RectangleF CollectedWorldBounds(int index) => CachedWorldBounds(index);

    internal static double DiagnosticBoundsMs;
    internal static double DiagnosticCollectPhaseMs;
    internal static double DiagnosticSortPhaseMs;

    public void Collect(VectorScene scene, RectangleF bounds, int frame)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var phaseStarted = Stopwatch.GetTimestamp();
        _collection.EnsureLayerCapacity(scene.LayerCount);
        EnsureWorldBounds(scene, frame);
        DiagnosticBoundsMs = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        var collectionKey = (scene, scene.GeometryRevision, scene.ActiveContentRevision, scene.SummaryRevision,
            scene.LayerPresentationRevision, frame, scene.ObjectCount);
        if (_hasCompleteCollection && _completeCollectionKey == collectionKey
            && bounds.Contains(_allObjectBounds))
        {
            // Every world-space object still fits. Neither membership nor the
            // stable painter order can change just because the camera moved.
            _collection.ScannedCount = 0;
            DiagnosticCollectPhaseMs = DiagnosticSortPhaseMs = 0;
            return;
        }
        _hasCompleteCollection = false;
        phaseStarted = Stopwatch.GetTimestamp();
        _collection.Reset();
        if (_activeKeyframes.Length < scene.LayerCount) Array.Resize(ref _activeKeyframes, scene.LayerCount);
        scene.PopulateActiveKeyframeFrames(frame, _activeKeyframes);
        SummaryMatchesActiveContent = HasSummaryMatchingActiveContent(scene, frame);

        // Fetch mutable scene caches once on the owner thread. Collection tasks
        // only read borrowed indices, disjoint slices and the prepared bounds.
        var active = scene.GetActiveObjectMemory(frame);
        var count = active.Length;
        if (!ShouldUseActiveObjectIndex(scene, count))
        {
            active = default;
            count = PrepareSpatialSlices(scene, bounds);
        }
        var workers = ParallelBatch.WorkerCount(count, ParallelCollectThreshold, ParallelBatch.MaximumWorkerCountFor(12));
        LastCollectBatchCount = workers;
        if (count > 0)
        {
            if (_renderableLayers.Length != scene.LayerCount) Array.Resize(ref _renderableLayers, scene.LayerCount);
            for (var layer = 0; layer < scene.LayerCount; layer++)
                _renderableLayers[layer] = scene.ShouldRenderLayerContent(layer);

            if (workers == 1) CollectRange(scene, bounds, active, 0, count, _collection);
            else CollectParallel(scene, bounds, active, count, workers);
        }

        DiagnosticCollectPhaseMs = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        phaseStarted = Stopwatch.GetTimestamp();
        if (VisibleCount != 0) SortLayers(scene, workers);
        DiagnosticSortPhaseMs = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        // A visible-only union says nothing about hidden objects or other
        // Cels. Retain the whole-scene fast path only for a complete union.
        if (_allBoundsPopulated && scene.ObjectCount > 0 && bounds.Contains(_allObjectBounds))
        {
            _completeCollectionKey = collectionKey;
            _hasCompleteCollection = true;
        }
    }

    private void CollectParallel(VectorScene scene, RectangleF bounds, ReadOnlyMemory<int> active, int count, int workers)
    {
        if (_collectBatches.Length < workers) Array.Resize(ref _collectBatches, workers);
        Parallel.For(0, workers, worker =>
        {
            var batch = _collectBatches[worker] ??= new CollectBatchBuffer();
            batch.EnsureLayerCapacity(scene.LayerCount);
            batch.Reset();
            var start = (int)((long)count * worker / workers);
            var end = (int)((long)count * (worker + 1) / workers);
            CollectRange(scene, bounds, active, start, end, batch);
        });

        for (var worker = 0; worker < workers; worker++)
        {
            var batch = _collectBatches[worker];
            _collection.ScannedCount += batch.ScannedCount;
            _collection.VisibleCount += batch.VisibleCount;
            _collection.VisibleAtoms += batch.VisibleAtoms;
            _collection.VisibleBoundsArea += batch.VisibleBoundsArea;
        }
    }

    private void EnsureWorldBounds(VectorScene scene, int frame)
    {
        using var navigationTrace = NavigationTrace.Measure();
        // A complete set also covers any other exposure of unchanged
        // geometry. Collect still evaluates membership for the target frame.
        if (ReferenceEquals(_worldBoundsScene, scene)
            && _worldBoundsGeometryRevision == scene.GeometryRevision
            && _worldBoundsContentRevision == scene.ActiveContentRevision
            && (_worldBoundsFrame == frame || _allBoundsPopulated)
            && _worldBoundsObjectCount == scene.ObjectCount)
        {
            _worldBoundsFrame = frame;
            return;
        }

        var count = scene.ObjectCount;
        if (_worldBoundsLeft.Length < count)
        {
            Array.Resize(ref _worldBoundsLeft, count);
            Array.Resize(ref _worldBoundsTop, count);
            Array.Resize(ref _worldBoundsRight, count);
            Array.Resize(ref _worldBoundsBottom, count);
        }

        var composed = scene.CompositionBounds;
        var changed = _allBoundsPopulated && ReferenceEquals(_worldBoundsScene, scene) && _worldBoundsFrame == frame
            && _worldBoundsObjectCount == count && _worldBoundsContentRevision == scene.ActiveContentRevision
            ? scene.PreviewBoundsChangesSince(_worldBoundsGeometryRevision) : default;
        _allObjectBounds = RectangleF.Empty;
        if (changed.IsEmpty)
        {
            // Both the packed and spatial collectors discard inactive Cels
            // before reading a box. A long FLA can have millions of curve
            // segments on other frames. Only resolve this exposure's boxes.
            var active = scene.GetActiveObjectMemory(frame);
            _allBoundsPopulated = active.Length == count;
            var workers = composed is null && scene.VirtualAtomCount >= 65536 && !scene.HasObjectDistortions
                ? ParallelBatch.WorkerCount(active.Length, 256, ParallelBatch.MaximumWorkerCountFor(6))
                : 1;
            if (workers > 1)
            {
                // Warps populate a mutable cache and stay on the owner thread.
                // Ordinary path bounds read packed geometry only. Dynamically
                // partition uneven paths, then reduce in a stable order.
                Parallel.For(0, (active.Length + 63) / 64, new ParallelOptions { MaxDegreeOfParallelism = workers }, block =>
                {
                    int end = Math.Min(active.Length, (block + 1) * 64);
                    for (int i = block * 64; i < end; i++) UpdateBounds(active.Span[i]);
                });
            }
            for (var i = 0; i < active.Length; i++)
            {
                var index = _allBoundsPopulated ? i : active.Span[i];
                var bounds = workers == 1 ? UpdateBounds(index) : CachedWorldBounds(index);
                _allObjectBounds = i == 0 ? bounds : RectangleF.Union(_allObjectBounds, bounds);
            }
        }
        else
        {
            foreach (var index in changed) UpdateBounds(index);
            // Recompute the aggregate too, including a previous extreme moving inward.
            _allObjectBounds = CachedWorldBounds(0);
            for (var index = 1; index < count; index++)
                _allObjectBounds = RectangleF.Union(_allObjectBounds, CachedWorldBounds(index));
        }

        RectangleF UpdateBounds(int index)
        {
            var bounds = composed is null ? scene.GetObjectWorldBounds(index) : composed[index];
            _worldBoundsLeft[index] = bounds.Left;
            _worldBoundsTop[index] = bounds.Top;
            _worldBoundsRight[index] = bounds.Right;
            _worldBoundsBottom[index] = bounds.Bottom;
            return bounds;
        }

        _worldBoundsScene = scene;
        _worldBoundsGeometryRevision = scene.GeometryRevision;
        _worldBoundsContentRevision = scene.ActiveContentRevision;
        _worldBoundsFrame = frame;
        _worldBoundsObjectCount = count;
    }

    private RectangleF CachedWorldBounds(int index)
    {
        return RectangleF.FromLTRB(
            _worldBoundsLeft[index],
            _worldBoundsTop[index],
            _worldBoundsRight[index],
            _worldBoundsBottom[index]);
    }

    private static bool ShouldUseActiveObjectIndex(VectorScene scene, int activeObjectCount)
    {
        if (activeObjectCount <= 4_096) return true;
        return activeObjectCount * 4L <= Math.Max(1, scene.ObjectCount) * 3L;
    }

    private readonly record struct SpatialSlice(int Start, int Length, int PendingCell = -1);

    // A row of cells is one contiguous range in the packed index. Split it
    // only where appended objects have to follow their owning cell. Slots
    // removed by compaction are excluded from ScannedCount during collection.
    private int PrepareSpatialSlices(VectorScene scene, RectangleF bounds)
    {
        _spatialSlices.Clear();
        scene.GetIndexRange(bounds, out var minX, out var maxX, out var minY, out var maxY);
        if (maxX < minX || maxY < minY) return 0;
        var starts = scene.CellStart;
        var hasPending = scene.HasPendingSpatialCells;
        var count = 0;
        for (var y = minY; y <= maxY; y++)
        {
            var first = scene.CellIndex(minX, y);
            var last = scene.CellIndex(maxX, y);
            var start = starts[first];
            count += starts[last + 1] - start;
            if (hasPending)
            {
                for (var cell = first; cell <= last; cell++)
                {
                    var pending = scene.GetPendingSpatialCellObjects(cell).Length;
                    if (pending == 0) continue;
                    var end = starts[cell + 1];
                    if (end > start) _spatialSlices.Add(new(start, end - start));
                    _spatialSlices.Add(new(0, pending, cell));
                    count += pending;
                    start = end;
                }
            }

            var remaining = starts[last + 1] - start;
            if (remaining > 0) _spatialSlices.Add(new(start, remaining));
        }
        return count;
    }

    private void CollectRange(VectorScene scene, RectangleF bounds, ReadOnlyMemory<int> active,
        int start, int end, CollectBatchBuffer batch)
    {
        if (!active.IsEmpty)
        {
            CollectIndices(scene, bounds, active.Span[start..end], batch, activeOnly: true);
            return;
        }

        // Divide by object slots, including inside a single dense cell.
        var packed = scene.CellObjects;
        foreach (var slice in _spatialSlices)
        {
            if (start < slice.Length)
            {
                ReadOnlySpan<int> indices = slice.PendingCell < 0
                    ? packed.AsSpan(slice.Start, slice.Length)
                    : scene.GetPendingSpatialCellObjects(slice.PendingCell);
                CollectIndices(scene, bounds, indices[start..Math.Min(end, slice.Length)], batch, activeOnly: false);
            }
            end -= slice.Length;
            if (end <= 0) break;
            start = Math.Max(0, start - slice.Length);
        }
    }

    private void CollectIndices(VectorScene scene, RectangleF bounds, ReadOnlySpan<int> indices,
        CollectBatchBuffer batch, bool activeOnly)
    {
        var left = bounds.Left;
        var right = bounds.Right;
        var top = bounds.Top;
        var bottom = bounds.Bottom;
        var scanned = indices.Length;
        foreach (var index in indices)
        {
            if ((uint)index >= scene.ObjectCount)
            {
                scanned--;
                continue;
            }

            var layer = scene.ObjectLayer[index];
            if (layer >= _renderableLayers.Length || !_renderableLayers[layer]) continue;
            if (!activeOnly && (scene.ObjectHidden[index] || scene.ObjectKeyframeFrame[index] != _activeKeyframes[layer]))
                continue;

            var objectBounds = CachedWorldBounds(index);
            if (objectBounds.Right < left || objectBounds.Left > right
                || objectBounds.Bottom < top || objectBounds.Top > bottom) continue;

            batch.Add(layer, index, scene.AtomCount[index], VisibleArea(objectBounds, left, right, top, bottom));
        }
        batch.ScannedCount += scanned;
    }

    private static double VisibleArea(RectangleF bounds, float left, float right, float top, float bottom)
    {
        var width = Math.Max(0f, Math.Min(bounds.Right, right) - Math.Max(bounds.Left, left));
        var height = Math.Max(0f, Math.Min(bounds.Bottom, bottom) - Math.Max(bounds.Top, top));
        return width * (double)height;
    }

    private bool HasSummaryMatchingActiveContent(VectorScene scene, int frame)
    {
        if (ReferenceEquals(_summaryMatchScene, scene)
            && _summaryMatchFrame == frame
            && _summaryMatchGeometryRevision == scene.GeometryRevision
            && _summaryMatchSummaryRevision == scene.SummaryRevision
            && ActiveKeyframesMatch())
        {
            return _summaryMatchValue;
        }

        var matches = ComputeSummaryMatchingActiveContent(scene);
        _summaryMatchScene = scene;
        _summaryMatchFrame = frame;
        _summaryMatchGeometryRevision = scene.GeometryRevision;
        _summaryMatchSummaryRevision = scene.SummaryRevision;
        if (_summaryMatchKeyframes.Length != _activeKeyframes.Length) Array.Resize(ref _summaryMatchKeyframes, _activeKeyframes.Length);
        Array.Copy(_activeKeyframes, _summaryMatchKeyframes, _activeKeyframes.Length);
        _summaryMatchValue = matches;
        return matches;
    }

    private bool ActiveKeyframesMatch()
    {
        if (_summaryMatchKeyframes.Length != _activeKeyframes.Length) return false;
        for (var layer = 0; layer < _activeKeyframes.Length; layer++)
        {
            if (_summaryMatchKeyframes[layer] != _activeKeyframes[layer]) return false;
        }

        return true;
    }

    private bool ComputeSummaryMatchingActiveContent(VectorScene scene)
    {
        if (scene.HasDisplayLayerEffects) return false;
        for (var layer = 0; layer < scene.LayerCount; layer++)
        {
            if (!scene.IsLayerEffectivelyVisible(layer)) return false;
        }

        for (var objectIndex = 0; objectIndex < scene.ObjectCount; objectIndex++)
        {
            var layer = scene.ObjectLayer[objectIndex];
            if (!scene.ShouldRenderLayerContent(layer)) continue;
            if ((uint)layer >= _activeKeyframes.Length
                || scene.ObjectHidden[objectIndex]
                || scene.ObjectKeyframeFrame[objectIndex] != _activeKeyframes[layer])
            {
                return false;
            }
        }

        return true;
    }

    private void SortLayers(VectorScene scene, int workers)
    {
        if (workers == 1 || scene.LayerCount <= 1 || VisibleCount < 1024)
        {
            for (var layer = 0; layer < scene.LayerCount; layer++)
                SortLayerInPlace(scene, workers == 1 ? _collection.Layers[layer] : MergeCollectBatches(layer, workers));
            return;
        }

        Parallel.For(0, scene.LayerCount, new ParallelOptions { MaxDegreeOfParallelism = workers }, layer =>
            SortLayerInPlace(scene, MergeCollectBatches(layer, workers)));
    }

    private List<int>? MergeCollectBatches(int layer, int workers)
    {
        var count = 0;
        for (var worker = 0; worker < workers; worker++)
            count += _collectBatches[worker].Layers[layer]?.Count ?? 0;
        if (count == 0) return null;

        var target = _collection.Layers[layer] ??= new List<int>(count);
        target.EnsureCapacity(count);
        for (var worker = 0; worker < workers; worker++)
        {
            var source = _collectBatches[worker].Layers[layer];
            if (source is { Count: > 0 }) target.AddRange(source);
        }
        return target;
    }

    private readonly struct ObjectComparer(VectorScene scene) : IComparer<int>
    {
        public int Compare(int x, int y) => CompareObjects(scene, x, y);
    }

    private static void SortLayerInPlace(VectorScene scene, List<int>? layer)
    {
        if (layer is not { Count: > 1 } || IsOrderedForRendering(scene, layer)) return;
        var objects = CollectionsMarshal.AsSpan(layer);
        var orders = scene.ObjectOrder;
        if (objects.Length <= 256)
        {
            Span<long> keys = stackalloc long[objects.Length];
            for (var i = 0; i < objects.Length; i++) keys[i] = orders[objects[i]];
            keys.Sort(objects);
        }
        else
        {
            RadixSortLayerKeys(orders, objects);
        }

        // Resolve just the tied runs, including their stable index tie-break.
        var start = 0;
        for (var i = 1; i <= objects.Length; i++)
        {
            if (i < objects.Length && orders[objects[i]] == orders[objects[start]]) continue;
            if (i - start == 2)
            {
                if (CompareObjects(scene, objects[start], objects[start + 1]) > 0)
                    (objects[start], objects[start + 1]) = (objects[start + 1], objects[start]);
            }
            else if (i - start > 2) objects[start..i].Sort(new ObjectComparer(scene));
            start = i;
        }
    }

    // Stable byte passes over the varying part of signed ObjectOrder. Every
    // worker rents just one scratch index per object for its current layer.
    private static void RadixSortLayerKeys(long[] orders, Span<int> objects)
    {
        var first = orders[objects[0]];
        long different = 0;
        foreach (var item in objects) different |= first ^ orders[item];
        if (different == 0) return;

        var scratch = ArrayPool<int>.Shared.Rent(objects.Length);
        try
        {
            Span<int> counts = stackalloc int[256];
            var source = objects;
            var target = scratch.AsSpan(0, objects.Length);
            for (int shift = 0; different != 0; different >>>= 8, shift += 8)
            {
                if ((different & 255) == 0) continue;
                counts.Clear();
                foreach (var item in source)
                    counts[(int)(((orders[item] ^ long.MinValue) >>> shift) & 255)]++;

                var total = 0;
                for (var i = 0; i < counts.Length; i++)
                {
                    var count = counts[i];
                    counts[i] = total;
                    total += count;
                }

                foreach (var item in source)
                {
                    var bucket = (int)(((orders[item] ^ long.MinValue) >>> shift) & 255);
                    target[counts[bucket]++] = item;
                }

                var previous = source;
                source = target;
                target = previous;
            }
            if (source != objects) source.CopyTo(objects);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(scratch);
        }
    }

    private static bool IsOrderedForRendering(VectorScene scene, List<int> layer)
    {
        var objects = CollectionsMarshal.AsSpan(layer);
        var orders = scene.ObjectOrder;
        var subOrders = scene.ObjectSubOrder;
        var previous = objects[0];
        for (var index = 1; index < objects.Length; index++)
        {
            var current = objects[index];
            var comparison = orders[previous].CompareTo(orders[current]);
            if (comparison == 0) comparison = subOrders[previous].CompareTo(subOrders[current]);
            if (comparison == 0) comparison = previous.CompareTo(current);
            if (comparison > 0) return false;
            previous = current;
        }

        return true;
    }

    internal static int CompareObjects(VectorScene scene, int a, int b)
    {
        var comparison = scene.ObjectOrder[a].CompareTo(scene.ObjectOrder[b]);
        if (comparison != 0) return comparison;
        comparison = scene.ObjectSubOrder[a].CompareTo(scene.ObjectSubOrder[b]);
        return comparison != 0 ? comparison : a.CompareTo(b);
    }

    public int Draw(VectorScene scene, int drawLimit, Action<int> drawFill, Action<int> drawStroke)
    {
        ArgumentNullException.ThrowIfNull(drawFill);
        ArgumentNullException.ThrowIfNull(drawStroke);
        return DrawLayers(scene, drawLimit, (_, objects, start) =>
        {
            SceneRenderOrder.DrawObjectPasses(
                scene,
                objects,
                start,
                deferredFillObjects: null,
                drawFill,
                drawStroke);
        });
    }

    public IReadOnlyList<int> GetLayerObjects(int layer)
    {
        return (uint)layer < _collection.Layers.Length && _collection.Layers[layer] is { } objects
            ? objects
            : Array.Empty<int>();
    }

    public int DrawLayers(VectorScene scene, int drawLimit, Action<int, IReadOnlyList<int>, int> drawLayer,
        bool includeEmptyLayers = false, int firstLayer = 0, int endLayer = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(drawLayer);
        if (!includeEmptyLayers && (VisibleCount == 0 || drawLimit <= 0)) return 0;

        var skip = Math.Max(0, VisibleCount - drawLimit);
        var drawn = 0;
        for (var layerIndex = scene.LayerCount - 1; layerIndex >= 0; layerIndex--)
        {
            var layer = GetLayerObjects(layerIndex);
            if (!includeEmptyLayers && layer.Count == 0) continue;

            var start = 0;
            if (skip > 0)
            {
                start = Math.Min(skip, layer.Count);
                skip -= start;
            }

            if (layerIndex < firstLayer || layerIndex >= endLayer) continue;
            drawLayer(layerIndex, layer, start);

            drawn += layer.Count - start;
        }

        return drawn;
    }

    private sealed class CollectBatchBuffer
    {
        public List<int>?[] Layers = [];
        public int ScannedCount;
        public int VisibleCount;
        public long VisibleAtoms;
        public double VisibleBoundsArea;

        public void EnsureLayerCapacity(int layerCount)
        {
            if (Layers.Length != layerCount) Array.Resize(ref Layers, layerCount);
        }

        public void Reset()
        {
            foreach (var layer in Layers) layer?.Clear();
            ScannedCount = 0;
            VisibleCount = 0;
            VisibleAtoms = 0;
            VisibleBoundsArea = 0;
        }

        public void Add(int layer, int objectIndex, uint atoms, double visibleBoundsArea)
        {
            // Sparse documents may touch many layers in each worker.
            (Layers[layer] ??= new List<int>(16)).Add(objectIndex);
            VisibleCount++;
            VisibleAtoms += atoms;
            VisibleBoundsArea += visibleBoundsArea;
        }
    }
}
