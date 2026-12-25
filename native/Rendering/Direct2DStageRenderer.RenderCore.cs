using System.Runtime.InteropServices;
using Vector2D.RenderCore;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

// The stage owns document interpretation, culling and layer compositing. The core
// receives only ordered local paths, resolved paints, image transforms and a camera.
internal sealed partial class Direct2DStageRenderer
{
    private sealed record CoreLayer(int[] Key, Direct2DList List, ID2D1StrokeStyle?[] Styles);
    private readonly Dictionary<int, CoreLayer> _coreLayers = [];
    private readonly List<int> _coreKey = [];
    private int _coreKeyWords;
    private VectorScene? _coreScene;
    private readonly CoverageIndex _coreCoverage = new();
    private SpriteInstance[] _coreSprites = [];
    private OutlineList? _coreHighlight;
    private (VectorScene Scene, long Revision, long Geometry, long Content, long Presentation,
        long Summary, int Frame, long Visibility, PointF[][] Underlay, int Color) _coreHighlightKey;

    internal bool DisableRenderCoreForRegression { get; set; }
    internal long CoreLayerBuilds { get; private set; }
    internal long CoreLayerReuses { get; private set; }
    internal long CoreSpriteBatches { get; private set; }
    internal long CoreHighlightReuses { get; private set; }

    private void ClearCoreHighlight()
    {
        _coreHighlight?.Dispose();
        _coreHighlight = null;
        _coreHighlightKey = default;
    }

    private void ReleaseRenderCore()
    {
        ReleaseOutlineStream();
        ClearCoreHighlight();
        ClearCoreLayers();
        _coreSprites = [];
    }

    private void ClearCoreLayers()
    {
        foreach (var layer in _coreLayers.Values) layer.List.Dispose();
        _coreLayers.Clear();
        _coreKeyWords = 0;
        _coreScene = null;
    }

    private bool CanDrawCore(StageControl stage, VectorScene scene, bool planarUnderlay = false) =>
        !DisableRenderCoreForRegression && _gpuDevice is not null && _factory is not null
        && _target is ID2D1DeviceContext context && context.Transform.IsIdentity
        && !_capturingShotPreview && !_recordingPlanarColorGroup && !_drawPlanarColorGroups
        && !stage.RenderingCanvasOutput && !stage.RenderingPlanarShot
        && (!stage.RendersReferenceProjection || planarUnderlay && stage.UsesSpatialFrontProjection)
        && !stage.HasDistortPreview && !stage.SelectionMoveFeedbackActive
        && !stage.SelectionFillDragFrontActive && !stage.SelectionDragPreviewActive
        && stage.DragPreviewScene is null && !stage.BlockChunkDragActive
        && !scene.HasDisplayLayerEffects && !scene.RequiresIsolatedLayerCompositing
        && !stage.HasSceneCompositionMaskClips(scene) && !stage.SceneHasDistortionsForRendering(scene);

    private static Camera2D CoreCamera(StageControl stage) => new(
        new(stage.CameraX, stage.CameraY), new(stage.Width * .5f, stage.Height * .5f),
        VectorUnits.UnitsPerPixel, stage.Zoom, stage.PlanarCanvasRotation);

    private bool TryDrawCorePaths(StageControl stage, VectorScene scene, int layer, IReadOnlyList<int> objects, int start)
    {
        // The 2D underlay temporarily becomes stage.Scene, which can change
        // UsesSpatialFrontProjection even though the parent pass is planar.
        if (start != 0 || objects.Count == 0 || scene.ObjectCount < 256
            || !CanDrawCore(stage, scene, _underlayDrawingRange.HasValue)
            || scene.GetLayerKind(layer) != DrawingLayerKind.Drawing || scene.TryGetMaskLayerIndex(layer, out _)
            || _target!.AntialiasMode != AntialiasMode.PerPrimitive
            || _underlayDrawingRange is null && (objects.Count < 32 || stage.UnderlayScene != null)) return false;

        // Revalidate exact local controls and presentation in painter order. A
        // recomposition may reuse object numbers and change a single control.
        _coreKey.Clear();
        foreach (var i in objects)
        {
            if (scene.ShapeKind[i] is not (ShapeKind.Path or ShapeKind.Freeform)
                || stage.IsObjectHiddenForRendering(scene, i) || scene.HasGradient(i)
                || scene.GetHiddenBoundaryStrokeParts(i) is { Count: > 0 }
                || stage.GetSceneCompositionMaskClips(i).Count != 0) return false;
            _coreKey.Add(scene.IsPathOpen(i) ? 1 : 0);
            if (!VectorLayerCache.AppendObject(_coreKey, scene, i)) return false;
        }
        if (_coreScene != scene)
        {
            ClearCoreLayers();
            _coreScene = scene;
        }
        if (_coreLayers.TryGetValue(layer, out var entry) &&
            CollectionsMarshal.AsSpan(_coreKey).SequenceEqual(entry.Key))
            CoreLayerReuses++;
        else
        {
            if (entry != null)
            {
                _coreLayers.Remove(layer);
                _coreKeyWords -= entry.Key.Length;
                entry.List.Dispose();
            }
            if (_coreLayers.Count >= 2048 || _coreKeyWords + _coreKey.Count > 4 * 1024 * 1024) return false;
            entry = BuildCoreLayer(scene, objects);
            if (entry == null) return false;
            _coreLayers.Add(layer, entry);
            _coreKeyWords += entry.Key.Length;
            CoreLayerBuilds++;
        }
        entry.List.Draw((ID2D1DeviceContext)_target, CoreCamera(stage), entry.Styles);
        return true;
    }

    private static Vertex CoreNode(PathBezierNode node) =>
        new(ToVector(node.Anchor), ToVector(node.IncomingControl), ToVector(node.OutgoingControl));

    private static Vertex CorePoint(PointF point) => new(ToVector(point), default, default);

    private CoreLayer? BuildCoreLayer(VectorScene scene, IReadOnlyList<int> objects)
    {
        var list = new DisplayList();
        var styles = new List<ID2D1StrokeStyle?>();
        var paths = new Dictionary<int, int>();
        foreach (var i in objects)
        {
            if (scene.ShapeKind[i] == ShapeKind.Path)
            {
                var open = scene.IsPathOpen(i);
                if (!scene.TryGetPathBezierLocalContours(i, out var curves) || curves.Length == 0
                    || curves.Any(c => c.Length < (open ? 2 : 3))) return null;
                paths[i] = list.Define(Array.ConvertAll(curves,
                    c => new Figure(Array.ConvertAll(c, CoreNode), !open, true)));
            }
            else
            {
                if (!scene.TryGetFreehandLocalPoints(i, out var points) || points.Length < 2) return null;
                if (scene.GetSvgStrokeStyle(i) != null && scene.TryGetFreehandBezierLocalNodes(i, out var nodes))
                {
                    if (nodes.Length < 2 || points[0] != nodes[0].Anchor) return null;
                    paths[i] = list.Define(new Figure(Array.ConvertAll(nodes, CoreNode), false, true, true));
                }
                else paths[i] = list.Define(new Figure(Array.ConvertAll(points, CorePoint), false, false, true));
            }
        }
        SceneRenderOrder.DrawObjectPasses(scene, objects, 0, null,
            i => list.Add(paths[i], Instance(i), PaintPass.Fill, scene.Argb[i]),
            i =>
            {
                var style = -1;
                if (scene.ShapeKind[i] == ShapeKind.Freeform || scene.GetSvgStrokeStyle(i) != null)
                {
                    style = styles.Count;
                    styles.Add(SvgStrokeStyle(scene, i));
                }
                list.Add(paths[i], Instance(i), PaintPass.Stroke, scene.StrokeArgb[i], style);
            });
        return new(_coreKey.ToArray(), new Direct2DList(_factory!, (ID2D1DeviceContext)_target!,
            list, FillEdgeCoverageWidthPixels), styles.ToArray());

        PathInstance Instance(int i) => new(new(scene.X[i], scene.Y[i]), scene.Angle[i], scene.Stroke[i]);
    }

    private bool TryDrawCoreSprites(StageControl stage, VectorScene scene)
    {
        var count = _affineBitmapLayer.Count;
        if (count is < 128 or > 65536 || DisableBitmapSpritesForRegression || stage.Capture
            || !CanDrawCore(stage, scene) || _affineBitmapLayer[0].Data is not { } first
            || stage.BitmapImageSampling(first.ImageAssetId) != BitmapSampling.Linear
            || !stage.TryGetBitmapImageKey(first, out var source)) return false;
        if (_coreSprites.Length < count) _coreSprites = new SpriteInstance[count];
        _coreCoverage.Reset();
        var level = -1;
        var slot = 0;
        foreach (var (index, frame, warps, snapped, data) in _affineBitmapLayer)
        {
            if (data == null || snapped || warps != null || data.UsesAlignedTileEdges || data.IsBrokenApart
                || data.VisibleContours != null || (uint)scene.Argb[index] >> 24 != 255
                || data.ImageAssetId != first.ImageAssetId || !stage.TryGetBitmapImageKey(data, out var key)
                || key != source || frame.AxisX == default || frame.AxisY == default) return false;
            var x = ToVector(frame.AxisX);
            var y = ToVector(frame.AxisY);
            var mip = MinificationLevel(source.PixelWidth, source.PixelHeight, x.Length(), y.Length());
            if (level >= 0 && level != mip) return false;
            level = mip;
            var bounds = frame.Bounds;
            _coreCoverage.Add(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            _coreSprites[slot++] = new(ToVector(frame.Origin), x, y);
        }
        if (!_coreCoverage.AreSeparated(0) || !stage.TryDecodeBitmapImage(first, out var raster)) return false;
        var sampled = SampleAffineBitmap(stage, first, raster, _affineBitmapLayer[0].Frame, out level);
        SpriteStream.Draw((ID2D1DeviceContext)_target!, BitmapObjectBitmap(sampled, level), sampled.PixelWidth,
            sampled.PixelHeight, _coreSprites.AsSpan(0, count));
        CoreSpriteBatches++;
        BitmapDrawCalls += count;
        return true;
    }

    private bool TryDrawCoreHighlight(StageControl stage)
    {
        var scene = stage.Scene;
        var objects = stage.LayerContentHighlightObjects;
        var underlay = stage.LayerHighlightUnderlayContours;
        if (objects.Count + underlay.Length < 128 || !CanDrawCore(stage, scene)
            || stage.LayerHighlightChunkBounds.Any() || stage.CompositionMasksFor(scene) is not null
            || Environment.GetEnvironmentVariable("VECTOR_DISABLE_BITMAP_HIGHLIGHT_CACHE") == "1") return false;

        // Test every potential occluder, including unselected images. Underlay
        // contours already arrive in final world order and have no scene mask.
        if (objects.Count > 0)
        {
            _coreCoverage.Reset();
            for (var i = 0; i < scene.ObjectCount; i++)
            {
                if (scene.ShapeKind[i] != ShapeKind.Bitmap || !scene.TryGetBitmapObjectData(i, out var data)
                    || data.UsesAlignedTileEdges || data.IsBrokenApart || data.VisibleContours != null) return false;
                var bounds = scene.GetObjectWorldBounds(i);
                _coreCoverage.Add(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            }
            if (!_coreCoverage.AreSeparated(stage.ScreenLengthToWorld(3.5f))) return false;
        }
        var key = (scene, stage.LayerContentHighlightRevision, scene.GeometryRevision, scene.ActiveContentRevision,
            scene.LayerPresentationRevision, scene.SummaryRevision, stage.Frame, ComputeLayerContentHighlightVisibilityHash(stage),
            underlay, stage.LayerContentHighlightColor.ToArgb());
        var camera = CoreCamera(stage);
        if (_coreHighlight == null || _coreHighlightKey != key || !_coreHighlight.CanTranslate(camera))
        {
            ClearLayerContentHighlightCommands();
            var list = new DisplayList();
            var color = stage.LayerContentHighlightColor.ToArgb();
            foreach (var i in objects)
            {
                if ((uint)i >= scene.ObjectCount || !stage.IsLayerContentHighlightObject(i)
                    || !scene.IsObjectActive(i, stage.Frame) || !scene.ShouldRenderLayerContent(scene.ObjectLayer[i])) continue;
                foreach (var contour in stage.GetLayerContentHighlightWorldContours(i))
                    if (!Append(contour, true)) return false;
            }
            foreach (var contour in underlay)
                if (!Append(contour, contour.Length > 2)) return false;
            _coreHighlight = new OutlineList(_factory!, (ID2D1DeviceContext)_target!, list, camera);
            _coreHighlightKey = key;
            LayerContentHighlightCommandBuilds++;

            bool Append(PointF[] contour, bool closed)
            {
                if (contour.Length < 2) return false;
                var vertices = Array.ConvertAll(contour, p => new Vertex(camera.Project(ToVector(p)), default, default));
                var path = list.Define(new Figure(vertices, closed, false, true));
                list.Add(path, default, PaintPass.Outline, color, 0);
                return true;
            }
        }
        else
        {
            CoreHighlightReuses++;
            LayerContentHighlightCommandReuses++;
        }
        _coreHighlight.Draw((ID2D1DeviceContext)_target!, camera,
            [LineStrokeStyle(CapStyle.Round, CapStyle.Round, false)]);
        return true;
    }
}
