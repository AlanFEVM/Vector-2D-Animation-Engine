using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vector2D.RenderCore;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private sealed record FilteredRange(int Layer, int Count, SymbolFilters Filters, int[] Key, ID2D1Bitmap Image);
    private FilteredRange? _filteredRange;
    private int _filteredPreviewLayer = -1;
    internal long FilteredRangeUploads { get; private set; }
    internal long FilteredRangeReuses { get; private set; }

    private void ClearFilteredRange()
    {
        _filteredRange?.Image.Dispose();
        _filteredRange = null;
        _filteredPreviewLayer = -1;
    }

    // Decide before creating a device. Playback must still pass the full layer,
    // mask and filter checks below before it can leave the software compositor.
    private static bool CanPrepareFilteredRange(StageControl stage) =>
        stage.VectorTransformPreviewActive ||
        (stage.NavigationPreviewEnabled && !stage.RendersReferenceProjection
            && stage.UnderlayScene is { } nested
            && (!stage.PlaybackActive && HasLiveBlendGroup(nested) || nested.HasSymbolFilters
                && (stage.PlaybackActive || stage.CompositionMasksFor(nested) is not null || HasLocalEffect(nested))));

    // Imported scene masks may be separate drawings. A mask marker without
    // a local link has no clip of its own. External clips are checked on both
    // bindings for the current exposure before admitting a composed range.
    private static bool PlainDrawingHost(VectorScene host)
    {
        if (!host.HasDisplayLayerEffects) return true;
        if (host.HasLayerOutline || host.HasCompositeLayerEffects || host.HasNonNormalLayerBlendModes)
            return false;
        for (int layer = 0; layer < host.LayerCount; layer++)
            if (host.GetLayerKind(layer) is not (DrawingLayerKind.Drawing or DrawingLayerKind.Mask))
                return false;
        return true;
    }

    private static bool HasLiveBlendGroup(VectorScene scene) =>
        Array.IndexOf(scene.LayerBlendModes, LayerBlendMode.Darken, 0, scene.LayerCount) >= 0;

    private static bool IsLiveBlend(LayerBlendMode mode) =>
        mode is LayerBlendMode.LinearDodge or LayerBlendMode.Darken;

    private static bool HasLocalEffect(VectorScene scene) =>
        scene.HasLiveLayerEffect(LayerBlendCompositor.IsLocalEffect);

    // Only split a complete host range. A filter spanning other artwork, a
    // backdrop-dependent blend or a mask crossing this boundary needs the full compositor.
    private bool PrepareFilteredRange(StageControl stage, bool meshOnly = false, bool timeline = false)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var host = stage.Scene;
        if (_target is not ID2D1DeviceContext context || _gpuDevice is null || _capturingShotPreview
            || stage.RenderingCanvasOutput || stage.RenderingPlanarShot || stage.ShotWorkspacePreviewActive
            || stage.UsesReferenceProjection || stage.RendersReferenceProjection
            || stage.HasDistortPreview || stage.SelectionMoveFeedbackActive
            || stage.SelectionFillDragFrontActive || stage.SelectionDragPreviewActive || stage.BlockChunkDragActive
            || stage.InstanceMovePreviewObjects is not null || stage.BlockChunkGrid is not null
            || stage.DragPreviewScene is not null || stage.OnionSkinScene is not null
            || !stage.IsUnderlayHostScene(host) || !PlainDrawingHost(host) || host.HasSymbolFilters
            || host.LayerOpacity.Any(o => o != 1f) || stage.CompositionMasksFor(host) is not null
            || stage.HasSceneCompositionMaskClips(host) || stage.UnderlayHostLayerRanges is not { } ranges
            // Independent source-over tiles cannot read the light already on the host.
            || stage.UnderlayScene is not { } scene || scene.HasAdditiveGlow
            || !meshOnly && !timeline && !scene.HasSymbolFilters && !HasLiveBlendGroup(scene)
            || stage.HasSceneCompositionMaskClips(scene) || stage.SceneHasDistortionsForRendering(scene)
                && (scene.HasNonBitmapDistortions || !HasLiveBlendGroup(scene) || stage.PlaybackActive
                    || stage.Scene.HasObjectDistortions))
            return false;

        // Playback can use validated local rasters but never the single-range
        // transform preview below. Other filter chains still require a mesh.
        var maskPlan = stage.CompositionMasksFor(scene);
        if (maskPlan is null)
            for (int layer = 0; layer < scene.LayerCount; ++layer)
                if (scene.TryGetMaskLayerIndex(layer, out _)) return false;
        if (timeline)
        {
            if (stage.PlanarCanvasRotation != 0 || stage.VectorPreviewActive || HasLiveBlendGroup(scene)
                || stage.SceneHasDistortionsForRendering(host) || !VectorOnly(scene)) return false;
            return PrepareComposedVectors(stage, scene, ranges, maskPlan ?? SceneCompositionMaskPlan.Empty,
                timeline: true);
        }
        if (stage.PlaybackActive && HasLiveBlendGroup(scene)) return false;
        bool localEffects = !meshOnly && (HasLocalEffect(scene) || HasLiveBlendGroup(scene));
        if (!meshOnly && !localEffects && scene.ObjectCount < 512) return false;
        if (meshOnly || stage.PlaybackActive || maskPlan is not null || localEffects)
            return PrepareComposedVectors(stage, scene, ranges, maskPlan ?? SceneCompositionMaskPlan.Empty,
                meshOnly || (stage.PlaybackActive && !localEffects));

        if (stage.PlanarCanvasRotation != 0 || !stage.VectorTransformPreviewActive) return false;
        var folder = -1;
        for (var i = 0; i < scene.LayerCount; i++)
        {
            if (scene.LayerOpacity[i] != 1f) return false;
            if (!scene.GetLayerSymbolFilters(i).HasEnabled)
            {
                if (scene.LayerBlendModes[i] != LayerBlendMode.Normal) return false;
                continue;
            }
            if (folder >= 0 || scene.GetLayerKind(i) != DrawingLayerKind.Folder
                || scene.LayerBlendModes[i] is not (LayerBlendMode.Normal or LayerBlendMode.Isolate)
                || scene.GetLayerParentIndex(i) >= 0) return false;
            folder = i;
        }
        var child = folder + 1;
        if (folder < 0 || child >= scene.LayerCount || scene.GetLayerKind(child) != DrawingLayerKind.Drawing
            || scene.GetLayerParentIndex(child) != folder || !scene.IsLayerEffectivelyVisible(child)
            || !scene.ShouldRenderLayerContent(child) || !scene.GetEffectiveLayerOutlineColor(child).IsEmpty) return false;
        var found = false;
        foreach (var (start, count) in ranges.Values)
        {
            if (start > child || start + count <= folder) continue;
            if (found || start != folder || count != 2) return false;
            found = true;
        }
        if (!found) return false;
        var plan = stage.CompositionMasksFor(scene);
        for (var i = 0; i < scene.LayerCount; i++)
        {
            if (i != child && scene.GetLayerParentIndex(i) == folder) return false;
            if (i != child && i != folder) continue;
            if (scene.TryGetMaskLayerIndex(i, out _) || plan is not null &&
                (plan.ClipsByLayer.ContainsKey(i) || plan.ContentsByMaskLayer.ContainsKey(i)
                 || plan.ContainersByLayer.ContainsKey(i))) return false;
        }

        var padding = LayerFilterBounds.GetPadding(scene, stage.Zoom);
        if (LayerFilterBounds.ApplyCompositeBudget(stage.ClientSize, padding).FilterScaleFactor != 1f) return false;
        // The previous GDI frame may still have a pan margin. Collect only
        // the viewport and the contributors needed by the filter kernel.
        var topLeft = stage.ScreenToWorld(Point.Empty);
        var bottomRight = stage.ScreenToWorld(new Point(stage.Width, stage.Height));
        var bounds = RectangleF.FromLTRB(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
        bounds.Inflate(Math.Max(padding.Left, padding.Right) / stage.WorldLengthToScreen(1),
            Math.Max(padding.Top, padding.Bottom) / stage.WorldLengthToScreen(1));
        _underlayRenderOrder.Collect(scene, bounds, stage.Frame);
        var objects = _underlayRenderOrder.GetLayerObjects(child);
        var view = (stage, scene, stage.Frame, stage.ClientSize);
        if (_vectorView != view)
        {
            ClearVectorGroups(preserveMeshes: true);
            _vectorView = view;
        }
        _vectorKey.Clear();
        _vectorKey.Add(BitConverter.SingleToInt32Bits(stage.CameraX));
        _vectorKey.Add(BitConverter.SingleToInt32Bits(stage.CameraY));
        _vectorKey.Add(BitConverter.SingleToInt32Bits(stage.Zoom));
        var filters = scene.GetLayerSymbolFilters(folder);
        stage.Scene = scene;
        try
        {
            if (!DescribeVectorLayer(stage, scene, child, objects, plan)) return false;
            if (_filteredRange is { } cached && cached.Layer == folder && cached.Filters == filters
                && CollectionsMarshal.AsSpan(_vectorKey).SequenceEqual(cached.Key))
                FilteredRangeReuses++;
            else
            {
                using var surface = stage.RenderFilteredRange(folder, child, objects, padding, out var offset);
                var data = surface.LockBits(new Rectangle(offset, stage.ClientSize),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    ClearFilteredRange();
                    var image = context.CreateBitmap(_targetSize, data.Scan0, checked((uint)data.Stride),
                        new BitmapProperties(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm,
                            Vortice.DCommon.AlphaMode.Premultiplied), 96, 96));
                    _filteredRange = new(folder, objects.Count, filters, _vectorKey.ToArray(), image);
                    FilteredRangeUploads++;
                }
                finally { surface.UnlockBits(data); }
            }
            _filteredPreviewLayer = folder;
            return true;
        }
        finally { stage.Scene = host; }
    }
}

internal sealed partial class StageControl
{
    internal Bitmap RenderNestedEffect(int root, IReadOnlyList<int>[] tree, SceneCompositionMaskPlan? plan,
        SceneRenderOrderBuffer order, LayerBlendCompositor compositor, out Point offset)
    {
        var scene = Scene;
        var full = new Rectangle(-compositor.Padding.Left, -compositor.Padding.Top,
            compositor.SurfaceSize.Width, compositor.SurfaceSize.Height);
        var area = Bounds(root);
        offset = new Point(-area.Left, -area.Top);
        if (area.IsEmpty) return new Bitmap(1, 1, PixelFormat.Format32bppPArgb);
        using var masks = plan is null ? null : new SceneCompositionMaskRegions(
            scene, plan, Frame, i => CreateCompositionMaskObjectPaths(scene, i));
        return compositor.RenderIsolatedGroup(scene, tree, root, area,
            (g, layer) => DrawLayerObjectsUnmasked(g, scene, layer, order.GetLayerObjects(layer), 0),
            masks is null ? null : masks.CreateLayerBoundaryClip, HasContent);

        bool HasContent(int layer) => scene.ShouldRenderLayerContent(layer)
            && (plan is null || !IsCompositionMaskArtworkHidden(scene, plan, layer))
            && order.GetLayerObjects(layer).Count > 0;

        // Expand each node before taking its parent's union. Sibling halos
        // overlap, while successive filters along one branch accumulate.
        Rectangle Bounds(int node)
        {
            if (!scene.LayerVisible[node]) return Rectangle.Empty;
            var box = Rectangle.Empty;
            if (scene.GetLayerKind(node) == DrawingLayerKind.Folder)
            {
                foreach (var child in tree[node])
                {
                    var part = Bounds(child);
                    if (!part.IsEmpty) box = box.IsEmpty ? part : Rectangle.Union(box, part);
                }
            }
            else if (HasContent(node))
                box = FilterSourceBounds(scene, order, order.GetLayerObjects(node), 0, compositor) ?? full;
            if (box.IsEmpty || box == full) return box;
            var support = SymbolFilterRasterizer.GetPadding(scene.GetLayerSymbolFilters(node), Zoom);
            return IsolatedPass.Plan(box, full, null, support.Left, support.Top, support.Right, support.Bottom).Scratch;
        }
    }

    internal Bitmap RenderFilteredRange(int folder, int child, IReadOnlyList<int> objects,
        SymbolFilterPadding padding, out Point offset, SceneCompositionMaskPlan? plan = null, int margin = 0,
        SceneRenderOrderBuffer? order = null, LayerBlendCompositor? tileCompositor = null)
    {
        // Reuse the host's filter device and exact source/result cache when the
        // existing padded surfaces can hold the isolated artwork at full scale.
        var existing = tileCompositor ?? _layerBlendCompositor;
        using var temporary = existing is { FiltersEnabled: true } && existing.Size == ClientSize
            && existing.FilterPixelScale == Zoom && existing.Padding.Left >= padding.Left
            && existing.Padding.Right >= padding.Right && existing.Padding.Top >= padding.Top
            && existing.Padding.Bottom >= padding.Bottom ? null : new LayerBlendCompositor(ClientSize, padding, Zoom);
        var compositor = temporary ?? existing!;
        offset = new Point(compositor.Padding.Left, compositor.Padding.Top);
        using var masks = plan is null ? null : new SceneCompositionMaskRegions(
            Scene, plan, Frame, i => CreateCompositionMaskObjectPaths(Scene, i));
        var filters = Scene.GetLayerSymbolFilters(folder);
        var output = Rectangle.Inflate(ClientRectangle, margin, margin);
        if (order is not null && PlanarCanvasRotation == 0 && CanvasRotation == 0
            && LayerBlendCompositor.IsLocalEffect(filters)
            && FilterSourceBounds(Scene, order, objects, 0, compositor) is { } bounds)
        {
            var support = SymbolFilterRasterizer.GetPadding(filters, Zoom);
            var pass = IsolatedPass.Plan(bounds, new Rectangle(new Point(-offset.X, -offset.Y), compositor.SurfaceSize),
                output, support.Left, support.Top, support.Right, support.Bottom);
            if (pass.Output.Width <= 0 || pass.Output.Height <= 0)
            {
                offset = Point.Empty;
                return new Bitmap(1, 1, PixelFormat.Format32bppPArgb);
            }
            offset = new Point(-pass.Scratch.X, -pass.Scratch.Y);
            using var inputMask = masks?.CreateLayerBoundaryClip(child);
            using var groupMask = masks?.CreateLayerBoundaryClip(folder);
            return compositor.RenderLocalEffect(pass, filters,
                g => DrawLayerObjectsUnmasked(g, Scene, child, objects, 0), inputMask, groupMask, null);
        }
        var surface = new Bitmap(compositor.SurfaceSize.Width, compositor.SurfaceSize.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var clip = new Region();
            compositor.CompositeRangeOnto(surface, Scene, folder, 2, clip,
                (g, layer) => DrawLayerObjectsUnmasked(g, Scene, layer, objects, 0),
                masks is null ? null : masks.CreateLayerBoundaryClip,
                layer => layer == child && objects.Count > 0, output);
            return surface;
        }
        catch { surface.Dispose(); throw; }
    }
}
