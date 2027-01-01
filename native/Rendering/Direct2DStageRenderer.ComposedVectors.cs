using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private readonly Dictionary<int, (int Index, BitmapObjectData Data, BitmapDistortRaster Image)> _meshWarpLayers = new();
    private IReadOnlyList<int>[]? _vectorTree;
    private SymbolFilterPadding _vectorPadding;
    private int _vectorMargin;
    private (Reference3DBaseFrameRenderState Render, SceneCompositionMaskPlan Plan, long Content,
        long Presentation, int Margin) _collectedVectorState;
    private readonly HashSet<int> _verifiedVectorGroups = [];
    private PointF _collectedOrigin;
    private float _collectedZoom;

    private bool CanReplayComposed(StageControl stage, float zoom, PointF origin, PointF next)
    {
        if (stage.Zoom == zoom && next == origin) return true;
        if (_timelineGroups) return false;
        if (stage.PlaybackActive || !stage.VectorPreviewActive || stage.VectorTransformPreviewActive) return false;
        var ratio = stage.Zoom / zoom;
        // Like the stage's raster navigation preview, require full source coverage.
        // A settled view or an object transform always requires the exact camera.
        // A filtered/masked group is expensive to regenerate. Permit a longer
        // gesture than plain vector groups, but never stretch one tile indefinitely.
        if (!(ratio > 0 && ratio <= 1.8f)) return false;
        var x = next.X - origin.X * ratio;
        var y = next.Y - origin.Y * ratio;
        return x <= _vectorMargin * ratio && y <= _vectorMargin * ratio
            && x + (stage.Width + _vectorMargin) * ratio >= stage.Width
            && y + (stage.Height + _vectorMargin) * ratio >= stage.Height;
    }

    private static bool AlphaOnly(SymbolFilters filters) => !filters.HasEnabled || !SpatialFilter(filters)
        && filters.ColorTransform is { RedMultiplier: 1, GreenMultiplier: 1, BlueMultiplier: 1,
            RedOffset: 0, GreenOffset: 0, BlueOffset: 0 };
    internal long ComposedVectorPasses { get; private set; }
    internal long FilterRasterBuilds { get; private set; }
    internal long FilterRasterReuses { get; private set; }
    private const long FilterTileBudget = 32L * 1024 * 1024;
    private abstract record FilterTile(Rectangle Area, ID2D1Bitmap? Pixels, long Bytes, float Zoom);
    private sealed record ComposedTile(int Folder, int[] Key, SymbolFilters Filters, SymbolFilters[] Nested,
        Rectangle Area, ID2D1Bitmap? Pixels, long Bytes, float Zoom, PointF Origin, long Binding, SymbolFilterPadding Padding)
        : FilterTile(Area, Pixels, Bytes, Zoom);
    private sealed record MeshTile(MeshRun Run, long Pose, Matrix3x2 Local,
        Rectangle Area, ID2D1Bitmap Pixels, long Bytes, float Zoom)
        : FilterTile(Area, Pixels, Bytes, Zoom);
    private readonly HashSet<int> _isolatedEffectRoots = [];
    private readonly LinkedList<FilterTile> _filterTiles = new();
    private long _filterBinding;
    private long _filterTileBytes;
    private LayerBlendCompositor? _tileCompositor;

    private void StoreFilterTile(FilterTile tile)
    {
        while (_filterTiles.Last is { } last && (_filterTiles.Count >= 128 || _filterTileBytes + tile.Bytes > FilterTileBudget))
        {
            _filterTiles.RemoveLast();
            _filterTileBytes -= last.Value.Bytes;
            last.Value.Pixels?.Dispose();
        }
        _filterTiles.AddFirst(tile);
        _filterTileBytes += tile.Bytes;
    }

    private void TouchFilterTile(LinkedListNode<FilterTile> node)
    {
        _filterTiles.Remove(node);
        _filterTiles.AddFirst(node);
        FilterRasterReuses++;
    }

    private void ClearComposedFilters(bool preserveRasters)
    {
        _collectedVectorState = default;
        _verifiedVectorGroups.Clear();
        _filterBinding++;
        if (preserveRasters) return;
        foreach (var tile in _filterTiles) tile.Pixels?.Dispose();
        _filterTiles.Clear();
        _tileCompositor?.Dispose();
        _tileCompositor = null;
        _filterTileBytes = 0;
    }

    private static bool SpatialFilter(in SymbolFilters filters) => filters.HasEffectsBeyondColorTransform;

    // Validate the entire stack before BeginDraw. Never split a mask, blend or
    // filtered subtree across independent host ranges or change its painter order.
    private bool PrepareComposedVectors(StageControl stage, VectorScene scene,
        IReadOnlyDictionary<int, (int Start, int Count)> ranges, SceneCompositionMaskPlan plan, bool meshOnly = false, bool timeline = false)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var liveBlend = HasLiveBlendGroup(scene);
        bool hasBitmap = false;
        for (var i = 0; i < scene.ObjectCount; i++)
        {
            if (scene.ShapeKind[i] is ShapeKind.Path or ShapeKind.Freeform) continue;
            if (scene.ShapeKind[i] != ShapeKind.Bitmap || !scene.TryGetBitmapObjectData(i, out var data)
                || data.UsesAlignedTileEdges || data.BlockGridKey is not null) return false;
            hasBitmap = true;
            var layer = scene.ObjectLayer[i];
            if (scene.GetLayerParentIndex(layer) >= 0
                || scene.GetLayerKind(layer) != DrawingLayerKind.Drawing || scene.GetLayerSymbolFilters(layer).HasEnabled
                || plan.ContentsByMaskLayer.Values.Any(layers => layers.Contains(layer)))
                return false;
            // A live root is drawn at its actual place in the mesh stream. Only
            // accept a standalone warped image, never a mixed layer or mask source.
            if (scene.TryGetObjectDistortionsView(i, out var warps))
            {
                if (!liveBlend || !scene.GetEffectiveLayerOutlineColor(layer).IsEmpty
                    || !stage.TryGetCommittedBitmapDistortion(scene, i, warps, out var image, out _)
                    || !_meshWarpLayers.TryAdd(layer, (i, data, image))) return false;
            }
        }
        if (_meshWarpLayers.Count != 0)
            for (int i = 0; i < scene.ObjectCount; ++i)
                if (_meshWarpLayers.TryGetValue(scene.ObjectLayer[i], out var warp) && warp.Index != i)
                    return false;
        var tree = LayerBlendCompositor.BuildLayerTree(scene);
        var meshEligible = !timeline;
        var owners = new int[scene.LayerCount];
        var owner = 0;
        foreach (var (start, count) in ranges.Values)
        {
            if (start < 0 || count < 0 || start > scene.LayerCount - count) return false;
            owner++;
            for (var i = start; i < start + count; i++)
            {
                if (owners[i] != 0) return false;
                owners[i] = owner;
            }
        }
        var inTile = new bool[scene.LayerCount];
        _isolatedEffectRoots.Clear();
        foreach (var root in tree[scene.LayerCount])
        {
            // Only a completed normal/isolate group is independent of the
            // surrounding artwork. A blend inside it reads the group's own pixels.
            if (scene.LayerBlendModes[root] is not (LayerBlendMode.Normal or LayerBlendMode.Isolate)) return false;
            if (scene.GetLayerKind(root) == DrawingLayerKind.Folder
                && (HasNestedEffect(root) || (LayerBlendCompositor.IsLocalEffect(scene.GetLayerSymbolFilters(root))
                    && (tree[root].Count != 1 || tree[root][0] != root + 1
                        || scene.GetLayerKind(root + 1) != DrawingLayerKind.Drawing))))
            {
                if (!SupportsTile(root)) return false;
                _isolatedEffectRoots.Add(root);
                if (!timeline) meshEligible &= liveBlend || CanDrawIsolatedMesh(scene, tree, plan, root);
            }
        }
        if (plan.ContainersByLayer.Count != 0 && _isolatedEffectRoots.Count == 0) return false;
        for (var i = 0; i < scene.LayerCount; i++)
        {
            foreach (var child in tree[i]) if (owners[i] != owners[child]) return false;
            // Switching the D2D target inside a pushed folder clip would lose the clip.
            // Leave those stacks and nested isolation to the software compositor.
            if (liveBlend && scene.LayerOpacity[i] != 1) return false;
            if (liveBlend && inTile[i] && (plan.ClipsByLayer.ContainsKey(i) && tree[i].Count > 0
                || scene.LayerBlendModes[i] == LayerBlendMode.Isolate && !_isolatedEffectRoots.Contains(i))) return false;
            if (inTile[i]) continue;
            if (scene.LayerOpacity[i] != 1 || scene.LayerBlendModes[i] is not (LayerBlendMode.Normal or LayerBlendMode.Isolate)) return false;
            var filters = scene.GetLayerSymbolFilters(i);
            if (!filters.HasEnabled) continue;
            if (scene.GetLayerKind(i) != DrawingLayerKind.Folder || scene.GetLayerParentIndex(i) >= 0) return false;
            // Spatial kernels use the same padded, ordered filter chain as export.
            if (!SpatialFilter(filters)) continue;
            if (tree[i].Count != 1 || tree[i][0] != i + 1
                || scene.GetLayerKind(i + 1) != DrawingLayerKind.Drawing) return false;
            // A mesh clips source triangles. An inherited mask must clip the
            // finished halo, so use the isolated tile for this composition.
            if (!CanDrawMeshFilter(filters) || plan.ClipsByLayer.ContainsKey(i)) meshEligible = false;
        }
        bool isolatedEffects = meshEligible && !liveBlend && _isolatedEffectRoots.Count != 0;
        var padding = isolatedEffects ? IsolatedMeshPadding(scene, stage.Zoom)
            : LayerFilterBounds.GetPadding(scene, stage.Zoom);
        _vectorMargin = stage.ComputeGdiBaseFrameOverscan();
        var expanded = new SymbolFilterPadding(padding.Left + _vectorMargin, padding.Top + _vectorMargin,
            padding.Right + _vectorMargin, padding.Bottom + _vectorMargin);
        var budget = LayerFilterBounds.ApplyCompositeBudget(stage.ClientSize, expanded);
        if (!budget.FiltersEnabled || budget.FilterScaleFactor != 1) return false;
        var view = (stage, scene, stage.Frame, stage.ClientSize);
        if (_vectorView != view || _timelineGroups != timeline)
        {
            ClearVectorGroups(preserveMeshes: true, keepTimelineGroups: timeline);
            _timelineGroups = timeline;
            _vectorView = view;
        }
        StopVectorWarmup();
        if (liveBlend && stage.PlanarCanvasRotation != 0) return false;
        if (!timeline && meshEligible && PrepareMesh(stage, scene, tree, ranges, plan, padding, isolatedEffects)) return true;
        if (meshOnly || liveBlend || hasBitmap) return false;
        if (stage.PlanarCanvasRotation != 0) return false;
        // Reuse the same expanded collection throughout an in-bounds camera gesture.
        // Recollecting a shrinking viewport otherwise changes group membership on every tick.
        var content = stage.CreateReference3DBaseFrameRenderState() with { PresentationRevision = stage.PlanarContentRevision };
        var state = (content, plan, scene.ActiveContentRevision, scene.LayerPresentationRevision, _vectorMargin);
        var origin = stage.WorldToScreen(0, 0);
        if (stage.PlaybackActive || !stage.VectorPreviewActive || stage.VectorTransformPreviewActive || _collectedVectorState != state
            || !CanReplayComposed(stage, _collectedZoom, _collectedOrigin, origin))
        {
            var bounds = stage.VisibleWorldBounds(_vectorMargin);
            bounds.Inflate(Math.Max(padding.Left, padding.Right) / stage.WorldLengthToScreen(1),
                Math.Max(padding.Top, padding.Bottom) / stage.WorldLengthToScreen(1));
            _verifiedVectorGroups.Clear();
            _underlayRenderOrder.Collect(scene, bounds, stage.Frame);
            _collectedVectorState = state;
            _collectedOrigin = origin;
            _collectedZoom = stage.Zoom;
        }
        _vectorPadding = expanded;
        _vectorTree = tree;
        return true;

        bool HasNestedEffect(int node)
        {
            foreach (var child in tree[node])
                if ((liveBlend && IsLiveBlend(scene.LayerBlendModes[child]))
                    || LayerBlendCompositor.IsLocalEffect(scene.GetLayerSymbolFilters(child)) || HasNestedEffect(child)) return true;
            return false;
        }

        bool SupportsTile(int node)
        {
            var effects = scene.GetLayerSymbolFilters(node);
            if (liveBlend && effects.HasEnabled) return false;
            if (liveBlend && IsLiveBlend(scene.LayerBlendModes[node]))
            {
                var parent = scene.GetLayerParentIndex(node);
                if (parent < 0 || scene.GetLayerParentIndex(parent) >= 0
                    || scene.LayerBlendModes[parent] != LayerBlendMode.Isolate) return false;
            }
            if (scene.LayerBlendModes[node] is not (LayerBlendMode.Normal or LayerBlendMode.Isolate or LayerBlendMode.LinearDodge or LayerBlendMode.Darken)
                || SpatialFilter(effects) && !LayerBlendCompositor.IsLocalEffect(effects)) return false;
            inTile[node] = true;
            foreach (var child in tree[node]) if (!SupportsTile(child)) return false;
            return true;
        }
    }

    // Host paths are painted before the embedded range. Keep their keys in a
    // separate namespace so host and child layer zero can never alias.
    private bool TryDrawComposedHost(StageControl stage, VectorScene scene, int layer,
        IReadOnlyList<int> objects, int start)
    {
        if (objects.Count == 0 || start != 0 || !stage.IsUnderlayHostScene(scene)
            || stage.SceneHasDistortionsForRendering(scene)) return false;
        _vectorKey.Clear();
        _vectorKey.Add(_vectorMargin);
        return DescribeVectorObjects(stage, scene, objects)
            && DrawVectorGroup(stage, scene, (ID2D1DeviceContext)_target!, stage.WorldToScreen(0, 0), ~layer, ~layer,
                record: () => DrawLayerObjectsUnmasked(stage, scene, layer, objects, start));
    }

    private bool DescribeVectorObjects(StageControl stage, VectorScene scene, IReadOnlyList<int> objects)
    {
        _vectorKey.Add(objects.Count);
        foreach (var index in objects)
        {
            if (stage.IsObjectHiddenForRendering(scene, index) || scene.GetHiddenBoundaryStrokeParts(index) is not null
                || !VectorLayerCache.AppendPaint(_vectorKey, scene, index)) return false;
            _vectorKey.Add(scene.IsPathOpen(index) ? 1 : 0);
            if (!VectorLayerCache.AppendObject(_vectorKey, scene, index, 1024 * 1024, true)) return false;
        }
        return true;
    }

    private int DrawComposedVectors(StageControl stage, VectorScene scene, (int Start, int Count) range,
        CompositionMaskGeometries? masks, SceneCompositionMaskPlan? plan, int singleRoot = -1)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var tree = _vectorTree!;
        var context = (ID2D1DeviceContext)_target!;
        var roots = tree[scene.LayerCount];
        var origin = stage.WorldToScreen(0, 0);
        var end = range.Start + range.Count;
        var drawn = 0;
        for (var i = range.Start; i < end; i++) drawn += _renderOrder.GetLayerObjects(i).Count;
        ComposedVectorPasses++;
        var drawingLiveRoot = singleRoot >= 0;
        var seenMasks = new HashSet<int>();
        var nestedFilters = new List<SymbolFilters>();
        bool nested = false;
        if (drawingLiveRoot)
        {
            if (_isolatedEffectRoots.Contains(singleRoot))
                DrawBlendRoot(singleRoot);
            else DrawNode(singleRoot, null);
            return drawn;
        }
        for (var pos = roots.Count - 1; pos >= 0; pos--)
        {
            var high = roots[pos];
            if (high < range.Start) break;
            if (high >= end || !scene.LayerVisible[high]) continue;
            var filters = scene.GetLayerSymbolFilters(high);
            nested = _isolatedEffectRoots.Contains(high);
            nestedFilters.Clear();
            var first = pos;
            if (!nested && AlphaOnly(filters))
                while (first > 0 && pos - first < 15 && roots[first - 1] >= range.Start
                    && !_isolatedEffectRoots.Contains(roots[first - 1])
                    && AlphaOnly(scene.GetLayerSymbolFilters(roots[first - 1]))) first--;
            // Only blocks verified against this exact expanded collection can bypass
            // geometry serialization during a camera gesture. Edits always recollect.
            if (!_timelineGroups && !nested && AlphaOnly(filters) && _verifiedVectorGroups.Contains(high)
                && _vectorGroups.TryGetValue(high, out var group) && CanReplayComposed(stage, group.Zoom, group.Origin, origin))
            {
                ReplayVectorGroup(context, group, origin, stage.Zoom / group.Zoom);
                pos = first;
                continue;
            }
            _vectorKey.Clear();
            _vectorKey.Add(-1); // Separate from the unfiltered layer descriptor.
            _vectorKey.Add(_vectorMargin);
            _vectorKey.Add(nested ? 1 : 0);
            if (_timelineGroups || nested || SpatialFilter(filters))
            {
                _vectorKey.Add(stage.Width);
                _vectorKey.Add(stage.Height);
            }
            seenMasks.Clear();
            var retain = true;
            for (var j = pos; j >= first && retain; j--) retain = Describe(roots[j]);
            if (nested)
            {
                DrawFilterTile(context, stage, high, [], filters, plan, retain, nestedFilters);
                continue;
            }
            if (SpatialFilter(filters))
            {
                var child = high + 1;
                var objects = _renderOrder.GetLayerObjects(child);
                if (objects.Count > 0 && scene.LayerVisible[child] && CanDrawLeaf(child))
                    DrawFilterTile(context, stage, high, objects, filters, plan, retain);
                continue;
            }
            // An isolated color transform acts once on the blended children.
            // Keep the unmodified source in the GPU cache, including its masks.
            void Record()
            {
                for (var j = pos; j >= first; j--) DrawNode(roots[j], null);
            }
            void DrawSource()
            {
                if (!retain || !DrawVectorGroup(stage, scene, context, origin, high, roots[first], record: Record)) Record();
                else if (!_timelineGroups && AlphaOnly(filters) && _vectorGroups.ContainsKey(high)) _verifiedVectorGroups.Add(high);
            }
            if (filters.ColorTransform.Enabled && !AlphaOnly(filters))
            {
                if (!_timelineGroups || !retain || !TryReplayTimelineColor(context, origin, stage.Zoom, filters.ColorTransform))
                    DrawPlanarColorGroup(context, filters.ColorTransform, 1, null, DrawSource);
            }
            else DrawSource();
            pos = first;
        }
        return drawn;

        bool CanDrawLeaf(int layer) => scene.ShouldRenderLayerContent(layer)
            && (plan is null || !StageControl.IsCompositionMaskArtworkHidden(scene, plan, layer));

        bool Describe(int layer)
        {
            // An insertion above this host range renumbers every later layer.
            // The subtree and draw order below describe its local structure.
            if (!_timelineGroups || nested) _vectorKey.Add(layer);
            _vectorKey.Add((int)scene.GetLayerKind(layer));
            _vectorKey.Add(scene.LayerVisible[layer] ? 1 : 0);
            if (!scene.LayerVisible[layer]) return true;
            if (nested)
            {
                _vectorKey.Add((int)scene.LayerBlendModes[layer]);
                _vectorKey.Add(BitConverter.SingleToInt32Bits(scene.LayerOpacity[layer]));
                var effect = scene.GetLayerSymbolFilters(layer);
                _vectorKey.Add(effect.HasEnabled ? 1 : 0);
                if (effect.HasEnabled) nestedFilters.Add(effect);
            }
            if (!DescribeMasks(layer)) return false;
            if (scene.GetLayerKind(layer) != DrawingLayerKind.Folder)
            {
                _vectorKey.Add(CanDrawLeaf(layer) ? 1 : 0);
                var outline = scene.GetEffectiveLayerOutlineColor(layer);
                _vectorKey.Add(outline.IsEmpty ? 0 : 1);
                _vectorKey.Add(outline.ToArgb());
                return DescribeVectorObjects(stage, scene, _renderOrder.GetLayerObjects(layer));
            }
            _vectorKey.Add(BitConverter.SingleToInt32Bits(Opacity(layer)));
            _vectorKey.Add(tree[layer].Count);
            foreach (var child in tree[layer]) if (!Describe(child)) return false;
            return true;
        }

        bool DescribeMasks(int layer)
        {
            if (plan is null || !plan.ClipsByLayer.TryGetValue(layer, out var clips))
            {
                _vectorKey.Add(0);
                return true;
            }
            _vectorKey.Add(clips.Count);
            foreach (var mask in clips)
            {
                _vectorKey.Add(mask);
                if (!seenMasks.Add(mask)) continue;
                if (!plan.ContentsByMaskLayer.TryGetValue(mask, out var sources)) return false;
                _vectorKey.Add(sources.Count);
                foreach (var source in sources)
                {
                    _vectorKey.Add(source);
                    // A mask outside the viewport can still affect a visible group.
                    if (!DescribeVectorObjects(stage, scene, masks!.ActiveObjects(source)) || !DescribeMasks(source)) return false;
                }
            }
            return true;
        }

        float Opacity(int layer)
        {
            var effects = scene.GetLayerSymbolFilters(layer);
            return AlphaOnly(effects) && effects.ColorTransform.Enabled ? effects.ColorTransform.AlphaMultiplier ?? 1 : 1;
        }

        // Only direct children of a validated isolated root may read the
        // backdrop. Record each span in stage coordinates at the current zoom.
        // D2D can then restrict the effect to the covered command bounds.
        void DrawBlendRoot(int root)
        {
            var recorder = VectorRecorder(context);
            var children = tree[root];
            ID2D1Image? result = null;
            try
            {
                for (int j = children.Count - 1; j >= 0;)
                {
                    if (!scene.LayerVisible[children[j]]) { j--; continue; }
                    int last = j--;
                    var mode = scene.LayerBlendModes[children[last]];
                    bool blend = IsLiveBlend(mode);
                    if (!blend)
                        while (j >= 0 && !IsLiveBlend(scene.LayerBlendModes[children[j]])) j--;
                    using var commands = recorder.CreateCommandList();
                    try
                    {
                        recorder.Target = commands;
                        _target = recorder;
                        _recordingPlanarColorGroup = true;
                        recorder.BeginDraw();
                        try
                        {
                            if (!blend && result is not null) recorder.DrawImage(result, InterpolationMode.NearestNeighbor);
                            for (int i = last; i > j; i--) DrawNode(children[i], null);
                        }
                        finally { recorder.EndDraw().CheckError(); }
                        commands.Close().CheckError();
                    }
                    finally
                    {
                        _recordingPlanarColorGroup = false;
                        _target = context;
                        recorder.Target = null;
                    }
                    ID2D1Image next;
                    if (blend && result is not null)
                    {
                        using var effect = new Vortice.Direct2D1.Effects.Blend(context) {
                            Mode = mode == LayerBlendMode.Darken ? BlendMode.Darken : BlendMode.LinearDodge
                        };
                        effect.SetInput(0, result, true);
                        effect.SetInput(1, commands, true);
                        next = effect.Output;
                    }
                    else next = commands.QueryInterface<ID2D1Image>();
                    result?.Dispose();
                    result = next;
                }
                if (result is not null) context.DrawImage(result, InterpolationMode.NearestNeighbor);
            }
            finally { result?.Dispose(); }
        }

        void DrawNode(int layer, HashSet<int>? inherited)
        {
            if (!scene.LayerVisible[layer]) return;
            var folder = scene.GetLayerKind(layer) == DrawingLayerKind.Folder;
            if (!folder && (!CanDrawLeaf(layer) || _renderOrder.GetLayerObjects(layer).Count == 0)) return;
            using var clip = masks?.CreateLayerClip(layer, inherited);
            using var surface = clip is null && (!folder || drawingLiveRoot) ? null : _target!.CreateLayer();
            if (surface is not null) _target!.PushLayer(new LayerParameters
            {
                ContentBounds = Rect(-_vectorMargin, -_vectorMargin, _targetSize.Width + 2 * _vectorMargin,
                    _targetSize.Height + 2 * _vectorMargin), GeometricMask = clip,
                MaskAntialiasMode = AntialiasMode.PerPrimitive, MaskTransform = Matrix3x2.Identity, Opacity = Opacity(layer)
            }, surface);
            try
            {
                if (!folder && _meshWarpLayers.TryGetValue(layer, out var warp))
                {
                    if (stage.IsObjectHiddenForRendering(scene, warp.Index)) return;
                    var bounds = warp.Image.WorldBounds;
                    var a = stage.WorldToScreen(bounds.Left, bounds.Top);
                    var b = stage.WorldToScreen(bounds.Right, bounds.Top);
                    var c = stage.WorldToScreen(bounds.Left, bounds.Bottom);
                    DrawAffineBitmap(stage, scene, warp.Index, warp.Data, warp.Image.Raster,
                        new TransformOverlayFrame(a, new PointF(b.X - a.X, b.Y - a.Y), new PointF(c.X - a.X, c.Y - a.Y)));
                }
                else if (!folder) DrawLayerObjectsUnmasked(stage, scene, layer, _renderOrder.GetLayerObjects(layer), 0);
                else
                {
                    if (plan is not null && plan.ClipsByLayer.TryGetValue(layer, out var deferred))
                    {
                        inherited = inherited is null ? [] : new(inherited);
                        inherited.UnionWith(deferred);
                    }
                    var children = tree[layer];
                    for (var j = children.Count - 1; j >= 0; j--) DrawNode(children[j], inherited);
                }
            }
            finally { if (surface is not null) _target!.PopLayer(); }
        }
    }

    private void DrawFilterTile(ID2D1DeviceContext context, StageControl stage, int folder, IReadOnlyList<int> objects,
        SymbolFilters filters, SceneCompositionMaskPlan? plan, bool retain, List<SymbolFilters>? nested = null)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var origin = stage.WorldToScreen(0, 0);
        for (var node = retain ? _filterTiles.First : null; node is not null; node = node.Next)
        {
            if (node.Value is not ComposedTile cached || cached.Folder != folder || cached.Filters != filters) continue;
            // Approximate navigation previews never cross a frame or scene binding.
            if (cached.Binding != _filterBinding && (cached.Zoom != stage.Zoom || cached.Origin != origin)) continue;
            // Kernel padding is in source pixels. During an in-bounds zoom we
            // scale the complete halo with its source. Exact draws still need
            // matching padding, including support for any surrounding filters.
            if (cached.Zoom == stage.Zoom && cached.Padding != _vectorPadding) continue;
            if (!CanReplayComposed(stage, cached.Zoom, cached.Origin, origin)
                || !CollectionsMarshal.AsSpan(nested).SequenceEqual(cached.Nested)
                || !CollectionsMarshal.AsSpan(_vectorKey).SequenceEqual(cached.Key)) continue;
            Draw(cached.Area, cached.Pixels, cached.Origin, stage.Zoom / cached.Zoom);
            TouchFilterTile(node);
            FilteredRangeReuses++;
            return;
        }
        FilterRasterBuilds++;
        // Tile misses in one view share the same kernels, textures and exact
        // source cache. Reconfigure scale and support before drawing a new view.
        if (_tileCompositor is null || _tileCompositor.Size != stage.ClientSize)
        {
            _tileCompositor?.Dispose();
            _tileCompositor = new LayerBlendCompositor(stage.ClientSize, _vectorPadding, stage.Zoom);
        }
        else if (_tileCompositor.Padding != _vectorPadding)
            _tileCompositor.ConfigureSurfaces(_vectorPadding, stage.Zoom, true);
        else _tileCompositor.UpdateFilterPixelScale(stage.Zoom);
        using var surface = nested is null
            ? stage.RenderFilteredRange(folder, folder + 1, objects, _vectorPadding, out var offset,
                plan, _vectorMargin, _renderOrder, _tileCompositor)
            : stage.RenderNestedEffect(folder, _vectorTree!, plan, _renderOrder, _tileCompositor, out offset);
        var scan = Rectangle.Inflate(new Rectangle(offset, stage.ClientSize), _vectorMargin, _vectorMargin);
        scan.Intersect(new Rectangle(Point.Empty, surface.Size));
        var area = scan.Width > 0 && scan.Height > 0 ? SymbolFilterRasterizer.FindAlphaBounds(surface, scan) : Rectangle.Empty;
        ID2D1Bitmap? pixels = null;
        try
        {
            if (!area.IsEmpty)
            {
                var data = surface.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    pixels = context.CreateBitmap(new Vortice.Mathematics.SizeI(area.Width, area.Height), data.Scan0,
                        checked((uint)data.Stride), new BitmapProperties(new Vortice.DCommon.PixelFormat(
                            Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96));
                }
                finally { surface.UnlockBits(data); }
                FilteredRangeUploads++;
                area.Offset(-offset.X, -offset.Y);
                Draw(area, pixels, origin, 1);
            }
            var bytes = 4L * ((long)area.Width * area.Height + _vectorKey.Count)
                + System.Runtime.CompilerServices.Unsafe.SizeOf<SymbolFilterPadding>()
                + (nested?.Count ?? 0) * (long)System.Runtime.CompilerServices.Unsafe.SizeOf<SymbolFilters>();
            if (retain && bytes <= FilterTileBudget)
            {
                StoreFilterTile(new ComposedTile(folder, _vectorKey.ToArray(), filters, nested?.ToArray() ?? [],
                    area, pixels, bytes, stage.Zoom, origin, _filterBinding, _vectorPadding));
                pixels = null;
            }
        }
        finally { pixels?.Dispose(); }

        void Draw(Rectangle rect, ID2D1Bitmap? image, PointF source, float scale)
        {
            if (image is null) return;
            var x = origin.X + (rect.X - source.X) * scale;
            var y = origin.Y + (rect.Y - source.Y) * scale;
            DrawNavigationPixels(context, image, x, y, rect.Width, rect.Height, scale, snap: scale == 1);
        }
    }
}
