using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private bool _recordingPlanarColorGroup;
    private bool _drawPlanarColorGroups;
    private ID2D1Bitmap1? _planarGroupTarget;
    private (VectorScene? Scene, IReadOnlyList<int>[]? Children) _planarUnderlayTree;
    private const long MaxRetainedPlanarSurfaceBytes = 128L * 1024 * 1024;
    private readonly Stack<ID2D1Bitmap1> _planarSurfacePool = new();
    private readonly Stack<ID2D1Bitmap1> _planarFrameSurfaces = new();

    internal static bool CanDrawPlanarColorGroups(StageControl stage)
    {
        if (stage.UsesReferenceProjection || stage.RendersReferenceProjection || stage.ShotWorkspacePreviewActive
            || stage.RenderingCanvasOutput
            || stage.RenderingPlanarShot || stage.OnionSkinScene is not null
            || stage.DragPreviewScene?.RequiresIsolatedLayerCompositing == true
            || stage.InstanceMovePreviewObjects is not null) return false;

        var host = stage.Scene;
        // A loose bitmap in front of the terrain uses the normal planar origin
        // and overlay passes. Preserve the GPU compositing of the artwork below it.
        if (stage.SelectionMoveFeedbackActive && !CanDrawForegroundBitmapMove(stage, host)) return false;
        return SupportsScene(host) && (stage.UnderlayScene is not { } underlay || SupportsScene(underlay));

        bool SupportsScene(VectorScene scene)
        {
            if (stage.CompositionMasksFor(scene) is not null || stage.HasSceneCompositionMaskClips(scene)
                || stage.RequiresObjectRendererForDragPreview(scene)) return false;
            if (Array.IndexOf(scene.LayerKinds, DrawingLayerKind.Mask) >= 0
                && (!ReferenceEquals(scene, host) || !PlainDrawingHost(host))) return false;
            return !scene.HasLiveLayerEffect(static filters => filters.HasEffectsBeyondColorTransform);
        }

    }

    private static bool CanDrawForegroundBitmapMove(StageControl stage, VectorScene scene)
    {
        if (stage.BlockChunkGrid is null || stage.SelectionMoveOrigins.Count != 1) return false;
        var index = stage.SelectionMoveOrigins.Keys.First();
        return (uint)index < (uint)scene.ObjectCount && scene.ObjectLayer[index] == 0
            && scene.GetLayerParentIndex(0) < 0
            && scene.LayerOpacity[0] == 1f && scene.LayerBlendModes[0] == LayerBlendMode.Normal
            && !scene.GetLayerSymbolFilters(0).HasEnabled
            && scene.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey is null
            && !scene.TryGetObjectDistortionsView(index, out _);
    }

    private static BlendMode? PlanarBlendMode(LayerBlendMode mode) => mode switch
    {
        LayerBlendMode.Multiply => BlendMode.Multiply,
        LayerBlendMode.Screen => BlendMode.Screen,
        LayerBlendMode.Darken => BlendMode.Darken,
        LayerBlendMode.Lighten => BlendMode.Lighten,
        LayerBlendMode.LinearBurn => BlendMode.LinearBurn,
        LayerBlendMode.LinearDodge => BlendMode.LinearDodge,
        LayerBlendMode.Overlay => BlendMode.Overlay,
        LayerBlendMode.HardLight => BlendMode.HardLight,
        LayerBlendMode.Difference => BlendMode.Difference,
        LayerBlendMode.Exclusion => BlendMode.Exclusion,
        LayerBlendMode.Subtract => BlendMode.Subtract,
        _ => null
    };

    private int DrawPlanarColorLayers(StageControl stage, VectorScene scene, int drawLimit, ID2D1DeviceContext context)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var range = _underlayDrawingRange ?? (Start: 0, Count: scene.LayerCount);
        if (_underlayDrawingRange is not null && !HasVisibleUnderlay()) return 0;

        // All host ranges of a layered underlay use the same tree during this
        // synchronous draw. Discard it before another frame can edit the scene.
        var children = _underlayDrawingRange.HasValue && ReferenceEquals(_planarUnderlayTree.Scene, scene)
            ? _planarUnderlayTree.Children!
            : LayerBlendCompositor.BuildLayerTree(scene);
        if (_underlayDrawingRange.HasValue && _drawPlanarColorGroups && _recordingPlanarColorGroup)
            _planarUnderlayTree = (scene, children);
        var reference = ReferenceEquals(stage, _compositedSymbolReference);
        var maskPlan = reference ? stage.CompositionMasksFor(scene) : null;
        // All ranges of a scene share this frame's mask geometry. A nested
        // underlay uses its own geometry while the host is still drawing.
        var masks = GetSymbolReferenceMasks(stage, scene, maskPlan);
        int[]? starts = null;
        if (drawLimit < _renderOrder.VisibleCount)
        {
            starts = new int[scene.LayerCount];
            _renderOrder.DrawLayers(scene, drawLimit, (layer, _, start) => starts[layer] = start, includeEmptyLayers: true);
        }
        var drawn = 0;
        // A colour effect elsewhere in the scene must not force every ordinary
        // sibling to rebuild on a transform. Stay inside the current parent
        // target, and never cross an isolation, opacity or blend boundary.
        var preview = _underlayDrawingRange.HasValue && starts is null && scene.ObjectCount >= 512
            && stage.VectorTransformPreviewActive && _gpuDevice is not null && !_capturingShotPreview
            && !stage.RenderingCanvasOutput && !stage.RenderingPlanarShot && !stage.PlaybackActive
            && stage.PlanarCanvasRotation == 0 && !stage.HasDistortPreview && !stage.SelectionMoveFeedbackActive
            && !stage.SelectionFillDragFrontActive && !stage.SelectionDragPreviewActive && !stage.BlockChunkDragActive
            && stage.DragPreviewScene is null && !stage.SceneHasDistortionsForRendering(scene);
        if (preview)
        {
            var view = (stage, scene, stage.Frame, stage.ClientSize);
            if (_timelineGroups || _vectorView != view)
            {
                ClearVectorGroups(preserveMeshes: true);
                _vectorView = view;
            }
            StopVectorWarmup();
        }
        DrawChildren(scene.LayerCount, null);
        return drawn;

        bool HasVisibleUnderlay()
        {
            for (var layer = range.Start; layer < range.Start + range.Count; layer++)
                if (_renderOrder.GetLayerObjects(layer).Count > 0) return true;
            return false;
        }

        void DrawChildren(int folder, HashSet<int>? inherited)
        {
            for (var position = children[folder].Count - 1; position >= 0; position--)
            {
                var layer = children[folder][position];
                if (layer < range.Start || layer >= range.Start + range.Count || !scene.LayerVisible[layer]) continue;
                // An isolated folder can otherwise allocate and blend a whole
                // viewport even when every descendant is in the copied area.
                if (!_planarPanOverlap.IsEmpty && _underlayDrawingRange.HasValue && starts is null
                    && CanReuseSubtree(layer, out var reused))
                {
                    drawn += reused;
                    LastPlanarPanReusedObjects += reused;
                    continue;
                }
                if (preview && IsPlain(layer))
                {
                    var first = position;
                    while (position - first < 15 && first > 0 && children[folder][first] > range.Start
                        && children[folder][first - 1] == children[folder][first] - 1 && IsPlain(children[folder][first - 1]))
                        first--;
                    DrawPlainRange(layer, children[folder][first]);
                    position = first;
                    continue;
                }
                if (reference && !HasArtwork(layer)) continue;
                var filters = scene.GetLayerSymbolFilters(layer);
                var color = filters.ColorTransform;
                var mode = scene.LayerBlendModes[layer];
                var opacity = scene.LayerOpacity[layer];
                using var clip = masks?.CreateLayerClip(layer, inherited);
                var deferred = inherited;
                if (maskPlan is not null && maskPlan.ClipsByLayer.TryGetValue(layer, out var layerMasks))
                {
                    deferred = inherited is null ? [] : new(inherited);
                    deferred.UnionWith(layerMasks);
                }
                if (filters.HasEnabled || mode != LayerBlendMode.Normal || opacity != 1f
                    || scene.GetLayerKind(layer) == DrawingLayerKind.Folder
                    || clip is not null && stage.TryGetUnderlayLayerRange(scene, layer, out _))
                    DrawPlanarColorGroup(context, color, opacity, PlanarBlendMode(mode), () => DrawLayer(layer, deferred),
                        mode, mode == LayerBlendMode.Dissolve ? LayerBlendCompositor.GetDissolveSeed(scene, layer) : 0,
                        clip, reference ? filters.FlashFilters : null);
                else if (clip is not null) DrawSelectionMoveOpacity(1f, clip, () => DrawLayer(layer));
                else DrawLayer(layer);
            }
        }

        void DrawPlainRange(int high, int low)
        {
            var eligible = DescribeVectorGroup(stage, scene, high, low, null, out var count);
            if (count == 0) return;
            // One gradient or an oversized path need not evict ordinary
            // siblings. Split only at layer boundaries, in painter order.
            if (!eligible && high > low)
            {
                var middle = (high + low) / 2;
                DrawPlainRange(high, middle + 1);
                DrawPlainRange(middle, low);
            }
            else if (eligible && DrawVectorGroup(stage, scene, context, stage.WorldToScreen(0, 0), high, low))
                drawn += count;
            else
                for (var index = high; index >= low; index--) DrawLayer(index);
        }

        bool CanReuseSubtree(int layer, out int count)
        {
            count = 0;
            if (scene.GetLayerKind(layer) == DrawingLayerKind.Folder)
            {
                foreach (var child in children[layer])
                {
                    if (child < range.Start || child >= range.Start + range.Count || !scene.LayerVisible[child]) continue;
                    if (!CanReuseSubtree(child, out var childCount)) return false;
                    count += childCount;
                }
                return true;
            }
            if (!scene.ShouldRenderLayerContent(layer)) return true;
            var objects = _renderOrder.GetLayerObjects(layer);
            for (var i = 0; i < objects.Count; i++)
                if (!CanReusePanObject(scene, objects[i])) return false;
            count = objects.Count;
            return true;
        }

        bool IsPlain(int layer) => scene.LayerVisible[layer] && scene.GetLayerKind(layer) == DrawingLayerKind.Drawing
            && scene.LayerOpacity[layer] == 1 && scene.LayerBlendModes[layer] == LayerBlendMode.Normal
            && !scene.GetLayerSymbolFilters(layer).HasEnabled;

        bool HasArtwork(int layer) => scene.LayerVisible[layer] &&
            (scene.GetLayerKind(layer) == DrawingLayerKind.Folder
                ? children[layer].Any(HasArtwork)
                : scene.ShouldRenderLayerContent(layer)
                    && (maskPlan is null || !StageControl.IsCompositionMaskArtworkHidden(scene, maskPlan, layer))
                    && (_renderOrder.GetLayerObjects(layer).Count != 0 || stage.TryGetUnderlayLayerRange(scene, layer, out _)));

        void DrawLayer(int layer, HashSet<int>? inherited = null)
        {
            if (scene.GetLayerKind(layer) == DrawingLayerKind.Folder)
            {
                DrawChildren(layer, inherited);
                return;
            }
            if (!scene.ShouldRenderLayerContent(layer)) return;
            var objects = _renderOrder.GetLayerObjects(layer);
            var start = starts?[layer] ?? 0;
            DrawLayerContents(stage, scene, layer, objects, start);
            drawn += objects.Count - start;
        }
    }

    private ID2D1Bitmap1 RentPlanarSurface(ID2D1DeviceContext context) =>
        _planarSurfacePool.TryPop(out var surface) ? surface : context.CreateBitmap(_targetSize, IntPtr.Zero, 0,
            new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));

    private void ReturnPlanarSurface(ID2D1Bitmap1 surface)
    {
        var count = _planarSurfacePool.Count + _planarFrameSurfaces.Count + (_planarPanSurface is null ? 1 : 2);
        if (4L * _targetSize.Width * _targetSize.Height * count <= MaxRetainedPlanarSurfaceBytes)
            _planarFrameSurfaces.Push(surface);
        else surface.Dispose();
    }

    private void RecyclePlanarFrameSurfaces()
    {
        // Keep the bitmaps immutable while this frame's effects can still read them.
        while (_planarFrameSurfaces.TryPop(out var surface)) _planarSurfacePool.Push(surface);
    }

    private void ClearPlanarSurfaces()
    {
        ClearPlanarPan();
        RecyclePlanarFrameSurfaces();
        while (_planarSurfacePool.TryPop(out var surface)) surface.Dispose();
        ClearPlanarBlendReadback();
    }

    private void DrawPlanarColorGroup(ID2D1DeviceContext context, SymbolFlashColorTransform color, float opacity,
        BlendMode? mode, Action draw, LayerBlendMode layerMode = LayerBlendMode.Normal, uint dissolveSeed = 0,
        ID2D1Geometry? clip = null, SymbolFlashFilterStack? adjustments = null, bool retainForPan = false)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var parent = _planarGroupTarget;
        using var previousTarget = context.Target;
        var previousTransform = context.Transform;
        _planarGroupTarget = RentPlanarSurface(context);
        ID2D1Bitmap1 surface;
        try
        {
            context.Target = _planarGroupTarget;
            _recordingPlanarColorGroup = true;
            context.Clear(new Color4(0, 0, 0, 0));
            draw();
            if (retainForPan && !_planarPanOverlap.IsEmpty) CopyPlanarPanOverlap(context);
        }
        catch
        {
            ReturnPlanarSurface(_planarGroupTarget!);
            throw;
        }
        finally
        {
            surface = _planarGroupTarget!;
            _planarGroupTarget = parent;
            _recordingPlanarColorGroup = parent is not null;
            context.Target = previousTarget;
            context.Transform = previousTransform;
        }
        try
        {
            if (mode is null && layerMode is not (LayerBlendMode.Normal or LayerBlendMode.Isolate))
                CompositePlanarBlendPixels(context, surface, color, opacity, layerMode, dissolveSeed);
            else if (clip is not null)
                DrawSelectionMoveOpacity(1f, clip, () => CompositePlanarColorGroup(context, surface, color, opacity, mode, adjustments));
            else CompositePlanarColorGroup(context, surface, color, opacity, mode, adjustments);
            // Nested blends may have replaced the root target during draw().
            if (retainForPan) RetainPlanarPanSurface(surface);
        }
        finally
        {
            if (!ReferenceEquals(surface, _planarPanSurface)) ReturnPlanarSurface(surface);
        }
    }

    private void CompositePlanarColorGroup(ID2D1DeviceContext context, ID2D1Bitmap1 surface,
        SymbolFlashColorTransform color, float opacity, BlendMode? mode, SymbolFlashFilterStack? adjustments)
    {
        using var adjusted = ApplyFlashColorAdjustments(context, surface, color, adjustments);
        if (adjusted is not null)
        {
            using var fade = opacity == 1f ? null : CreatePlanarColorMatrix(context, adjusted, default, opacity);
            using var faded = fade?.Output;
            CompositePlanarGroup(context, faded ?? adjusted, mode);
            return;
        }
        if (!color.Enabled && opacity == 1f)
        {
            CompositePlanarGroup(context, surface, mode);
            return;
        }

        using var effect = CreatePlanarColorMatrix(context, surface, color, opacity);
        using var output = effect.Output;
        CompositePlanarGroup(context, output, mode);
    }

    private static ID2D1Image? ApplyFlashColorAdjustments(ID2D1DeviceContext context, ID2D1Image surface,
        SymbolFlashColorTransform color, SymbolFlashFilterStack? adjustments)
    {
        if (adjustments?.HasEnabled != true) return null;
        using var transform = color.Enabled ? CreatePlanarColorMatrix(context, surface, color, 1f) : null;
        var image = transform?.Output;
        try
        {
            for (var i = 0; i < adjustments.Count; i++)
            {
                var item = adjustments[i];
                if (!item.Enabled) continue;
                var (blue, green, red) = SymbolFilterRasterizer.FlashAdjustmentRows(item);
                using var effect = new Vortice.Direct2D1.Effects.ColorMatrix(context)
                {
                    Matrix = new Matrix5x4(red.Z, green.Z, blue.Z, 0, red.Y, green.Y, blue.Y, 0,
                        red.X, green.X, blue.X, 0, 0, 0, 0, 1, red.W, green.W, blue.W, 0),
                    AlphaMode = ColorMatrixAlphaMode.Premultiplied
                };
                effect.SetValue((uint)ColorMatrixProperties.ClampOutput, true);
                effect.SetInput(0, image ?? surface, true);
                var output = effect.Output;
                image?.Dispose();
                image = output;
            }
            var result = image;
            image = null;
            return result;
        }
        finally { image?.Dispose(); }
    }

    private static Vortice.Direct2D1.Effects.ColorMatrix CreatePlanarColorMatrix(
        ID2D1DeviceContext context, ID2D1Image input, SymbolFlashColorTransform color, float opacity)
    {
        var matrix = color.Enabled
            ? new Matrix5x4(color.RedMultiplier, 0, 0, 0, 0, color.GreenMultiplier, 0, 0,
                0, 0, color.BlueMultiplier, 0, 0, 0, 0, (color.AlphaMultiplier ?? 1) * opacity,
                color.RedOffset, color.GreenOffset, color.BlueOffset, 0)
            : new Matrix5x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, opacity, 0, 0, 0, 0);

        // Direct2D unpremultiplies for the matrix, then premultiplies the result.
        // This applies additive color and alpha to the blended group as a whole.
        var effect = new Vortice.Direct2D1.Effects.ColorMatrix(context)
        {
            Matrix = matrix,
            AlphaMode = ColorMatrixAlphaMode.Premultiplied
        };
        try
        {
            effect.SetValue((uint)ColorMatrixProperties.ClampOutput, true);
            effect.SetInput(0, input, true);
            return effect;
        }
        catch { effect.Dispose(); throw; }
    }

    private void CompositePlanarGroup(ID2D1DeviceContext context, ID2D1Image foreground, BlendMode? mode)
    {
        if (mode is null)
        {
            context.DrawImage(foreground, InterpolationMode.NearestNeighbor);
            return;
        }

        // Use the isolated parent's current surface as the backdrop. A separate
        // output surface lets Direct2D schedule both passes without a target copy.
        var backdrop = _planarGroupTarget ?? throw new InvalidOperationException("Planar blend requires an isolated parent.");
        var result = RentPlanarSurface(context);
        try
        {
            context.Target = result;
            context.Clear(new Color4(0, 0, 0, 0));
            using var blend = new Vortice.Direct2D1.Effects.Blend(context) { Mode = mode.Value };
            blend.SetInput(0, backdrop, true);
            blend.SetInput(1, foreground, true);
            using var output = blend.Output;
            context.DrawImage(output, null, null, InterpolationMode.NearestNeighbor, CompositeMode.BoundedSourceCopy);
            _planarGroupTarget = result;
        }
        catch
        {
            context.Target = backdrop;
            ReturnPlanarSurface(result);
            throw;
        }
        ReturnPlanarSurface(backdrop);
    }
}
