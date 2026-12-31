using System.Numerics;
using Vortice.Direct2D1;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private StageGpuGlow? _planarGlow;
    private bool _drawingGlowSource;
    private bool _recordingFrontGlow;
    private ReferenceColorNode? _frontGlowRoot;
    private object? _frontGlowKey;
    private long _frontActiveRevision, _frontLayersRevision, _frontMoveEpoch;
    private PointF _frontGlowOrigin;
    private float _frontGlowZoom;
    private float _frontGlowMinZoom, _frontGlowMaxZoom;
    private ID2D1StrokeStyle1? _frontGlowHairline;
    private Matrix3x2 _frontGlowView;
    private readonly Dictionary<(float Width, float Height, float Stroke), ID2D1GeometryRealization> _glowEllipses = [];
    private float _ellipseZoom;

    private void ClearFrontGlow()
    {
        _frontGlowRoot?.Dispose();
        _frontGlowRoot = null;
        _frontGlowKey = null;
        _frontGlowHairline?.Dispose();
        _frontGlowHairline = null;
    }

    private void ClearPlanarGlow()
    {
        ClearFrontGlow();
        ClearGlowEllipses();
        _planarGlow?.Dispose();
        _planarGlow = null;
    }

    private void ClearGlowEllipses()
    {
        foreach (var item in _glowEllipses.Values) item.Dispose();
        _glowEllipses.Clear();
    }

    // Translated and rotated copies of a symbol share the same screen-space
    // ellipse. Tessellate each fill, AA edge and stroke just once at this zoom.
    private bool TryDrawGlowEllipse(float w, float h, float angle, PointF center, float stroke, float screenStroke,
        ID2D1SolidColorBrush fill, ID2D1SolidColorBrush outline, SceneRenderPass pass)
    {
        if (_deviceContext2 is null) return false;
        if (pass == SceneRenderPass.Stroke && (stroke <= 0 || w <= 4 || h <= 4)) return true;
        float width = pass == SceneRenderPass.Fill ? FillEdgeCoverageWidthPixels : Math.Max(1.5f, screenStroke);
        var edge = Get(width);
        var body = pass == SceneRenderPass.Fill ? Get(0) : null;
        if (edge is null || pass == SceneRenderPass.Fill && body is null) return false;
        _target!.Transform = Matrix3x2.CreateRotation(angle) * Matrix3x2.CreateTranslation(center.X, center.Y);
        _deviceContext2.DrawGeometryRealization(edge, pass == SceneRenderPass.Fill ? fill : outline);
        if (body is not null) _deviceContext2.DrawGeometryRealization(body, fill);
        return true;

        ID2D1GeometryRealization? Get(float thickness)
        {
            var key = (w, h, thickness);
            if (_glowEllipses.TryGetValue(key, out var item)) return item;
            if (_glowEllipses.Count >= 48) return null;
            using var geometry = _factory!.CreateEllipseGeometry(new Ellipse(Vector2.Zero, w * 0.5f, h * 0.5f));
            const float tolerance = 0.05f;
            item = thickness == 0 ? _deviceContext2.CreateFilledGeometryRealization(geometry, tolerance)
                : _deviceContext2.CreateStrokedGeometryRealization(geometry, tolerance, thickness, null);
            _glowEllipses.Add(key, item);
            return item;
        }
    }

    private bool CanPreparePlanarGlow(StageControl stage) =>
        (HasNativeGlow(stage.Scene) || stage.UnderlayScene is { } underlay && HasNativeGlow(underlay, composed: true))
        && !_capturingShotPreview && !stage.RenderingCanvasOutput && !stage.RenderingPlanarShot
        && (!stage.RendersReferenceProjection || stage.UsesSpatialFrontProjection && stage.CanRetainReferenceNavigation
            && stage.UnderlayScene is null && !stage.PlaybackActive && stage.ReferenceProjectionBlend == 0)
        && !stage.ShotWorkspacePreviewActive
        && stage.CanvasRotation == 0 && stage.PlanarCanvasRotation == 0 && stage.SymbolEditingReference is null
        && stage.OnionSkinScene is null && stage.DragPreviewScene is null && stage.BlockChunkGrid is null
        && !stage.HasDistortPreview && !stage.SelectionMoveFeedbackActive && !stage.SelectionDragPreviewActive
        && !stage.SelectionFillDragFrontActive && stage.InstanceMovePreviewObjects is null
        && (stage.UnderlayScene is null || stage.IsUnderlayHostScene(stage.Scene))
        && Environment.GetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS") != "1";

    private static bool HasNativeGlow(VectorScene scene, bool composed = false)
    {
        if (!scene.MayHaveNativeGlow) return false;
        // A single source-over symbol already has an independent cached tile.
        // Preserve it when other artwork moves. Mixed light needs the actual
        // backdrop, and multiple emitters benefit from a single GPU batch.
        bool found = false;
        for (int layer = 0; layer < scene.LayerCount; ++layer)
        {
            var glow = scene.GetLayerSymbolFilters(layer).Glow;
            if (!glow.Enabled || glow.QuantizedBlur) continue;
            if (!composed || glow.Additive || found) return true;
            found = true;
        }
        return false;
    }

    // Walk the same back-to-front layer tree as the software compositor. A symbol
    // folder is one emitter, even when it contains multiple overlapping drawings.
    // Never collapse a nested light, a host isolation boundary or a mask into it.
    private bool PreparePlanarGlow(StageControl stage)
    {
        using var trace = NavigationTrace.Measure();
        if (_gpuDevice is null || _gpuDevice.Device.FeatureLevel < FeatureLevel.Level_11_0
            || _target is not ID2D1DeviceContext) return false;
        var host = stage.Scene;
        var nested = stage.UnderlayScene;
        if (!Supports(host) || nested is not null && !Supports(nested)) return false;
        var batch = _planarGlow ??= new StageGpuGlow(_gpuDevice);
        if (!Collect(host, _renderOrder) || nested is not null && !Collect(nested, _underlayRenderOrder))
            return false;
        if (stage.RendersReferenceProjection)
            return PrepareFrontGlow(stage, batch, _gpuDevice.Context) && batch.Prepare(stage.ClientSize);
        var children = batch.HostTree.Get(host);
        var nestedChildren = nested is null ? null : batch.UnderlayTree.Get(nested);
        return Append(host, children, _renderOrder, 0, host.LayerCount) && batch.Prepare(stage.ClientSize);

        bool Supports(VectorScene scene) => !scene.HasLayerOutline && !scene.HasCompositeLayerEffects
            && !stage.SceneHasDistortionsForRendering(scene) && stage.CompositionMasksFor(scene) is null
            && !stage.HasSceneCompositionMaskClips(scene);

        bool Collect(VectorScene scene, SceneRenderOrderBuffer order)
        {
            var margin = 0;
            for (int layer = 0; layer < scene.LayerCount; ++layer)
            {
                if (scene.GetLayerKind(layer) == DrawingLayerKind.Mask) return false;
                var filters = scene.GetLayerSymbolFilters(layer);
                if (!filters.HasEnabled) continue;
                if (!filters.IsValid || filters.Glow is not { Enabled: true, QuantizedBlur: false }
                    || (filters with { Glow = default }).HasEnabled) return false;
                var pad = SymbolFilterRasterizer.GetPadding(filters, stage.ActiveViewZoom);
                margin = Math.Max(margin, Math.Max(pad.Left, pad.Top));
                if (margin > StageGpuGlow.MaximumSupport) return false;
            }
            if (!stage.RendersReferenceProjection)
                order.Collect(scene, stage.VisibleWorldBounds(margin + 4), stage.Frame);
            return true;
        }

        bool Append(VectorScene scene, IReadOnlyList<int>[] tree, SceneRenderOrderBuffer order, int start, int count)
        {
            var roots = tree[scene.LayerCount];
            for (int i = roots.Count - 1; i >= 0; --i)
            {
                int root = roots[i];
                if (root < start || root >= start + count || !scene.LayerVisible[root]) continue;
                var filters = scene.GetLayerSymbolFilters(root);
                var first = batch.Draws.Count;
                var bounds = RectangleF.Empty;
                if (!Gather(root)) return false;
                if (!bounds.IsEmpty && !batch.Add(first, bounds, filters, scene.LayerOpacity[root], stage))
                    return false;
                if (stage.TryGetUnderlayLayerRange(scene, root, out var range))
                {
                    if (filters.HasEnabled || scene.LayerOpacity[root] != 1
                        || scene.LayerBlendModes[root] != LayerBlendMode.Normal
                        || scene.GetLayerKind(root) == DrawingLayerKind.Folder
                        || !Append(nested!, nestedChildren!, _underlayRenderOrder, range.Start, range.Count))
                        return false;
                }

                bool Gather(int layer)
                {
                    if (layer < start || layer >= start + count) return false;
                    if (!scene.LayerVisible[layer]) return true;
                    if (layer != root && (scene.GetLayerSymbolFilters(layer).HasEnabled
                        || scene.LayerOpacity[layer] != 1 || stage.TryGetUnderlayLayerRange(scene, layer, out _)))
                        return false;
                    if (scene.GetLayerKind(layer) == DrawingLayerKind.Folder)
                    {
                        var items = tree[layer];
                        for (int j = items.Count - 1; j >= 0; --j)
                            if (!Gather(items[j])) return false;
                        return true;
                    }
                    var objects = order.GetLayerObjects(layer);
                    if (objects.Count == 0 || !scene.ShouldRenderLayerContent(layer)) return true;
                    for (int j = 0; j < objects.Count; j++)
                        if (!stage.IncludeFilterSource(scene, order, objects[j], ref bounds)) return false;
                    batch.Draws.Add((scene, objects, null));
                    return true;
                }
            }
            return true;
        }
    }

    // Scene Building with no drawing host uses the front camera. Keep its own
    // projected geometry and depth order. Only the vector commands survive a
    // zoom; both the silhouettes and the light kernels run at the current scale.
    private bool PrepareFrontGlow(StageControl stage, StageGpuGlow batch, ID2D1DeviceContext context)
    {
        var scene = stage.Scene;
        if (stage.SceneCompositionResult is not { } composition
            || !stage.TryProjectScenePosition(Vector3.Zero, out var origin, out _)) return false;
        var key = stage.CreateReferenceNavigationContentKey();
        if (!Equals(_frontGlowKey, key) || _frontActiveRevision != scene.ActiveContentRevision
            || _frontLayersRevision != scene.LayerPresentationRevision || _frontMoveEpoch != stage.InstanceMovePreviewEpoch
            || stage.ActiveViewZoom < _frontGlowMinZoom
            || stage.ActiveViewZoom > _frontGlowMaxZoom)
        {
            ClearFrontGlow();
            if (composition.ObjectPoses.Any(p => p.FlatToScene != Matrix4x4.Identity
                || p.ExtrusionVector.X != 0 || p.ExtrusionVector.Y != 0)) return false;
            for (int layer = 0; layer < scene.LayerCount; ++layer)
                if (scene.LayerOpacity[layer] != 1) return false;
            for (int i = 0; i < scene.ObjectCount; ++i)
                if (scene.ShapeKind[i] is ShapeKind.ImportedSvg or ShapeKind.Bitmap or ShapeKind.MixingStroke
                    || scene.HasGradient(i)) return false;
            using var previous = context.Target;
            var transform = context.Transform;
            try
            {
                _recordingFrontGlow = true;
                _frontGlowZoom = stage.ReferenceZoomScale;
                _frontGlowMinZoom = 0;
                _frontGlowMaxZoom = float.PositiveInfinity;
                _frontGlowRoot = RecordReferenceColorGroups(stage, context);
                _frontGlowOrigin = origin;
                _frontGlowKey = key;
                _frontActiveRevision = scene.ActiveContentRevision;
                _frontLayersRevision = scene.LayerPresentationRevision;
                _frontMoveEpoch = stage.InstanceMovePreviewEpoch;
            }
            catch (InvalidOperationException) { return false; }
            finally
            {
                _recordingFrontGlow = false;
                context.Target = previous;
                context.Transform = transform;
            }
        }
        float scale = stage.ReferenceZoomScale / _frontGlowZoom;
        _frontGlowView = new Matrix3x2(scale, 0, 0, scale,
            origin.X - _frontGlowOrigin.X * scale, origin.Y - _frontGlowOrigin.Y * scale);
        foreach (var group in _frontGlowRoot!.Children)
        {
            int first = batch.Draws.Count;
            var area = RectangleF.Empty;
            if (!Gather(group)) return false;
            if (!area.IsEmpty && !batch.Add(first, area, group.RasterFilters, 1, stage)) return false;

            bool Gather(ReferenceColorNode node)
            {
                if (node != group && node.RasterFilters.HasEnabled || node.Raster is not null) return false;
                if (node.Commands is { } commands)
                {
                    var box = node.ContentBounds;
                    if (box.IsEmpty) return false;
                    var rect = new RectangleF(box.X * scale + _frontGlowView.M31, box.Y * scale + _frontGlowView.M32,
                        box.Width * scale, box.Height * scale);
                    rect.Inflate(2, 2);
                    area = area.IsEmpty ? rect : RectangleF.Union(area, rect);
                    batch.Draws.Add((scene, node.ObjectIndices, commands));
                }
                foreach (var child in node.Children)
                    if (!Gather(child)) return false;
                return true;
            }
        }
        return true;
    }

    // Reference strokes have a pixel floor. Keep the hairline fixed when
    // replaying vectors, and record again only when a stroke crosses it.
    private bool RecordFrontGlowHairline(StageControl stage, int index, ID2D1Geometry geometry,
        ID2D1Brush brush, float width)
    {
        float source = stage.GetReference3DSourceStrokeWidth(index, stage.Scene.Stroke[index]);
        float threshold = 0.75f / (source * VectorUnits.PixelsPerUnit);
        if (stage.ActiveViewZoom >= threshold)
        {
            _frontGlowMinZoom = Math.Max(_frontGlowMinZoom, threshold);
            return false;
        }
        _frontGlowMaxZoom = Math.Min(_frontGlowMaxZoom, threshold);
        if (stage.Scene.ShapeKind[index] == ShapeKind.Line)
        {
            // Line joins have their own endpoint geometry and cap styles.
            _frontGlowMinZoom = _frontGlowMaxZoom = stage.ActiveViewZoom;
            return false;
        }
        _frontGlowHairline ??= _factory!.CreateStrokeStyle(new StrokeStyleProperties1
        {
            TransformType = StrokeTransformType.Fixed, StartCap = CapStyle.Round, EndCap = CapStyle.Round,
            DashCap = CapStyle.Round, LineJoin = LineJoin.Round, MiterLimit = 1
        });
        _target!.DrawGeometry(geometry, brush, width, _frontGlowHairline);
        return true;
    }

    private RenderStats DrawPlanarGlow(StageControl stage, out RenderStats editableStats)
    {
        using var trace = NavigationTrace.Measure();
        var batch = _planarGlow!;
        var context = _gpuDevice!.Context;
        var host = stage.Scene;
        if (stage.UnderlayScene is not null) stage.RecordUnderlayScenePass();
        stage.RecordEditableScenePass();
        var local = 0;
        var nested = 0;
        long projectedAtoms = 0;
        using var previous = context.Target;
        try
        {
            context.Target = batch.Backdrop;
            var background = ToD2D(stage.BackColor);
            context.Clear(in background);
            DrawGrid(stage);
            if (stage.RendersReferenceProjection) Draw3DReferenceGrid(stage);
            DrawCanvasBackground(stage);

            context.Target = batch.Atlas;
            context.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 0));
            if (_ellipseZoom != stage.ActiveViewZoom)
            {
                ClearGlowEllipses();
                _ellipseZoom = stage.ActiveViewZoom;
            }
            _drawingGlowSource = true;
            foreach (var group in batch.Groups)
            {
                var clip = group.Clip;
                stage.FilterRasterOffset = group.Offset;
                if (!clip.IsEmpty)
                    context.PushAxisAlignedClip(Rect(clip.X, clip.Y, clip.Width, clip.Height), AntialiasMode.Aliased);
                try
                {
                    for (int i = group.Start; i < group.End; i++)
                    {
                        var (scene, objects, vectors) = batch.Draws[i];
                        stage.Scene = scene;
                        if (vectors is not null)
                        {
                            var offset = stage.FilterRasterOffset;
                            context.Transform = _frontGlowView * Matrix3x2.CreateTranslation(offset.X, offset.Y);
                            context.DrawImage(vectors);
                            context.Transform = Matrix3x2.Identity;
                            for (int j = 0; j < objects.Count; j++) projectedAtoms += scene.AtomCount[objects[j]];
                        }
                        else SceneRenderOrder.DrawObjectPasses(scene, objects, 0, null, new DirectObjectPass(this, stage, true));
                        if (scene == host) local += objects.Count;
                        else nested += objects.Count;
                    }
                }
                finally { if (!clip.IsEmpty) context.PopAxisAlignedClip(); }
            }
        }
        finally
        {
            _drawingGlowSource = false;
            stage.Scene = host;
            stage.FilterRasterOffset = default;
            context.Target = previous;
            context.Transform = Matrix3x2.Identity;
        }
        context.Flush(out _, out _);
        var output = batch.Composite();
        context.DrawBitmap(output, 1, BitmapInterpolationMode.NearestNeighbor);
        LastSceneDrawPath = "gpu-glow";
        editableStats = stage.RendersReferenceProjection
            ? new RenderStats(local, local, projectedAtoms, 0, host.ObjectCount, false)
            : Stats(_renderOrder, local);
        return stage.UnderlayScene is null ? editableStats :
            RenderStats.Combine(editableStats, Stats(_underlayRenderOrder, nested));

        static RenderStats Stats(SceneRenderOrderBuffer order, int drawn) =>
            new(order.VisibleCount, drawn, order.VisibleAtoms, 0, order.ScannedCount, false);
    }
}
