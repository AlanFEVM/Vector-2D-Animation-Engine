using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private const int DenseBitmapLayerHighlightThreshold = 24;

    private readonly record struct LayerContentHighlightCacheKey(
        VectorScene Scene,
        int Frame,
        long GeometryRevision,
        long SummaryRevision,
        long ActiveContentRevision,
        string? BlockCellLayerId,
        int Layer,
        int ObjectCount,
        int LayerCount);

    private readonly List<int> _layerContentHighlightObjects = [];
    private LayerContentHighlightCacheKey _layerContentHighlightCacheKey;
    private bool _layerContentHighlightCacheValid;
    private bool _layerContentHighlightUsesObjectSnapshot;
    private int _layerContentHighlightLayer = -1;
    private int[] _layerContentHighlightObjectSnapshot = [];
    private VectorScene? _layerContentHighlightScene;
    private SceneBlockGrid? _layerHighlightBlockGrid;
    private readonly Dictionary<SceneBlockChunk, (RectangleF Bounds, List<int> Objects)> _layerHighlightChunks = [];
    private readonly Dictionary<int, (RectangleF Bounds, List<int> Objects)> _layerHighlightTerrainComponents = [];
    private RectangleF[] _layerHighlightInstanceTerrainBounds = [];
    private (VectorScene Scene, SceneCompositionResult? Composition, int Frame, long Geometry, long Content, long Presentation)? _layerHighlightUnderlayKey;
    private int[] _layerHighlightUnderlayObjects = [];
    private RectangleF[] _layerHighlightUnderlayTerrainBounds = [];
    internal PointF[][] LayerHighlightUnderlayContours { get; private set; } = [];
    private Color _layerContentHighlightColor = Color.Empty;
    private long _layerContentHighlightRevision;

    internal long LayerContentHighlightRevision => _layerContentHighlightRevision;
    internal Color LayerContentHighlightColor => _layerContentHighlightColor;

    internal bool LayerContentHighlightVisible =>
        (_layerHighlightBlockGrid is null || SelectedObjects.Count == 0 && !DrawingObjectSelectionVisible)
        && LayerContentHighlightAvailable;

    private bool LayerContentHighlightAvailable =>
        _layerContentHighlightScene is not null
        && ReferenceEquals(_layerContentHighlightScene, Scene)
        && _layerContentHighlightColor.A > 0
        && !PlaybackActive
        && !RendersReferenceProjection
        && DragPreviewScene is null
        && !SelectionDragPreviewActive
        && !HasDistortPreview
        && (!TransformMode && !DistortMode || _layerHighlightBlockGrid is not null && !SelectionMoveFeedbackActive)
        && HasLayerContentHighlightForView();

    private bool HasLayerContentHighlightForView()
    {
        var objects = LayerContentHighlightObjects;
        if (objects.Count == 0 && LayerHighlightUnderlayContours.Length == 0
            && !LayerHighlightChunkBounds.Any()) return false;
        return !NavigationPreviewEnabled || !PlanarNavigationHighlightPreviewActive || !HasDenseLayerHighlight();
    }

    private bool HasDenseLayerHighlight()
    {
        // Outlines of nested instances are projected and stroked separately
        // from the cached artwork, even on a pure camera translation.
        if (LayerHighlightUnderlayContours.Length >= 512
            && !_direct2DRenderer.HasResidentOutlines(LayerHighlightUnderlayContours)) return true;
        var objects = LayerContentHighlightObjects;
        if (objects.Count < DenseBitmapLayerHighlightThreshold) return false;
        // Bitmap highlight masks are screen-aligned. The idle paint restores
        // the exact overlay after the camera stops moving.
        foreach (var index in objects)
            if ((uint)index < Scene.ObjectCount && Scene.ShapeKind[index] == ShapeKind.Bitmap) return true;
        return false;
    }

    internal IReadOnlyList<int> LayerContentHighlightObjects
    {
        get
        {
            if (_layerContentHighlightUsesObjectSnapshot) return _layerContentHighlightObjectSnapshot;
            EnsureLayerContentHighlightObjects();
            return _layerContentHighlightObjects;
        }
    }

    /// <summary>
    /// Highlights every visible object on a drawing layer (including the descendants of a folder)
    /// without changing the stage selection. The list is rebuilt lazily from the scene revisions so
    /// drawing, layer visibility and frame changes stay in sync.
    /// </summary>
    internal void SetLayerContentHighlightLayer(int layer, Color color,
        IReadOnlyList<int>? underlayObjects = null, SceneBlockGrid? blockGrid = null)
    {
        if ((uint)layer >= Scene.LayerCount)
        {
            ClearLayerContentHighlight();
            return;
        }

        var nextColor = Color.FromArgb(255, color);
        var underlayChanged = UpdateLayerHighlightUnderlay(underlayObjects);
        if (!_layerContentHighlightUsesObjectSnapshot
            && !underlayChanged
            && ReferenceEquals(_layerHighlightBlockGrid, blockGrid)
            && _layerContentHighlightLayer == layer
            && _layerContentHighlightColor.ToArgb() == nextColor.ToArgb()
            && ReferenceEquals(_layerContentHighlightScene, Scene))
        {
            return;
        }

        _layerContentHighlightUsesObjectSnapshot = false;
        _layerHighlightBlockGrid = blockGrid;
        _layerContentHighlightLayer = layer;
        _layerContentHighlightObjectSnapshot = [];
        _layerHighlightInstanceTerrainBounds = [];
        _layerContentHighlightScene = Scene;
        _layerContentHighlightColor = nextColor;
        BumpLayerContentHighlightRevision();
    }

    /// <summary>
    /// Highlights an explicit set of composition objects. Scene layers own flattened composition
    /// objects rather than a drawing layer index, so the host supplies their indices.
    /// </summary>
    internal void SetLayerContentHighlightObjects(IReadOnlyList<int> objectIndices, Color color)
    {
        ArgumentNullException.ThrowIfNull(objectIndices);

        var nextObjects = new List<int>();
        var terrain = new Dictionary<string, RectangleF>(StringComparer.Ordinal);
        var composition = ReferenceEquals(SceneCompositionResultScene, Scene) ? SceneCompositionResult : null;
        foreach (var index in objectIndices.Where(index => (uint)index < Scene.ObjectCount).Distinct())
        {
            if (composition is not null && Scene.IsObjectActive(index, Frame)
                && Scene.ShouldRenderLayerContent(Scene.ObjectLayer[index])
                && TryAccumulateTerrainInstanceHighlight(Scene, composition, index, terrain)) continue;
            nextObjects.Add(index);
        }
        var next = nextObjects.ToArray();
        var terrainBounds = terrain.Values.ToArray();

        var nextColor = Color.FromArgb(255, color);
        var underlayChanged = UpdateLayerHighlightUnderlay(null);
        if (_layerContentHighlightUsesObjectSnapshot
            && !underlayChanged
            && _layerContentHighlightColor.ToArgb() == nextColor.ToArgb()
            && ReferenceEquals(_layerContentHighlightScene, Scene)
            && _layerContentHighlightObjectSnapshot.AsSpan().SequenceEqual(next)
            && _layerHighlightInstanceTerrainBounds.AsSpan().SequenceEqual(terrainBounds))
        {
            return;
        }

        _layerContentHighlightUsesObjectSnapshot = true;
        _layerHighlightBlockGrid = null;
        _layerHighlightChunks.Clear();
        _layerHighlightTerrainComponents.Clear();
        _layerContentHighlightLayer = -1;
        _layerContentHighlightObjectSnapshot = next;
        _layerHighlightInstanceTerrainBounds = terrainBounds;
        _layerContentHighlightScene = Scene;
        _layerContentHighlightColor = nextColor;
        BumpLayerContentHighlightRevision();
    }

    internal void ClearLayerContentHighlight()
    {
        ClearBlockLayerHighlight();
        ClearLayerContentOutline();
    }

    private void ClearLayerContentOutline()
    {
        if (_layerContentHighlightScene is null && _layerContentHighlightColor.IsEmpty) return;

        _layerContentHighlightUsesObjectSnapshot = false;
        _layerHighlightBlockGrid = null;
        _layerHighlightChunks.Clear();
        _layerHighlightTerrainComponents.Clear();
        _layerContentHighlightLayer = -1;
        _layerContentHighlightObjectSnapshot = [];
        _layerHighlightInstanceTerrainBounds = [];
        _layerContentHighlightScene = null;
        _layerContentHighlightColor = Color.Empty;
        UpdateLayerHighlightUnderlay(null);
        _layerContentHighlightObjects.Clear();
        _layerContentHighlightCacheValid = false;
        BumpLayerContentHighlightRevision();
    }

    internal IEnumerable<RectangleF> LayerHighlightChunkBounds =>
        DrawingObjectSelectionVisible ? [] : _layerHighlightChunks.Values.Select(chunk => chunk.Bounds)
            .Concat(_layerHighlightTerrainComponents.Values.Select(component => component.Bounds))
            .Concat(_layerHighlightInstanceTerrainBounds)
            .Concat(_layerHighlightUnderlayTerrainBounds);

    internal bool HasClickableTerrainHighlight => LayerContentHighlightAvailable
        && _layerHighlightTerrainComponents.Count > 0;

    internal IReadOnlyList<int> HitTestLayerHighlightChunk(PointF world, int objectIndex, bool includeNativeChunks = true)
    {
        // A concrete selection hides the layer outlines, but the other chunks
        // must still be available to click and Shift-select.
        if (!LayerContentHighlightAvailable
            || Scene.IsLayerEffectivelyLocked(_layerContentHighlightLayer)) return [];
        var hasObjectHit = (uint)objectIndex < Scene.ObjectCount;
        if (hasObjectHit && IsLayerContentHighlightObject(objectIndex)
            && _layerHighlightTerrainComponents.TryGetValue(Scene.GetImportedComponent(objectIndex), out var componentHit))
            return componentHit.Objects;
        if (!hasObjectHit && _layerHighlightTerrainComponents.Count > 0)
        {
            // Later pasted components take precedence when only the boxes overlap.
            foreach (var component in _layerHighlightTerrainComponents.Values.Reverse())
                if (component.Bounds.Contains(world)) return component.Objects;
        }

        if (!includeNativeChunks || _layerHighlightBlockGrid is not { } grid) return [];
        if ((uint)objectIndex < Scene.ObjectCount && IsLayerContentHighlightObject(objectIndex))
        {
            return SceneBlockChunk.TryFromArtwork(grid, Scene, objectIndex, out var chunk)
                && _layerHighlightChunks.TryGetValue(chunk, out var hit) ? hit.Objects : [];
        }

        // A chunk's bounding box is pickable through empty cells. An artwork hit
        // on another layer must continue through normal object selection.
        if (hasObjectHit) return [];
        foreach (var chunk in _layerHighlightChunks.Values)
            if (chunk.Bounds.Contains(world)) return chunk.Objects;
        return [];
    }

    internal PointF[] LayerHighlightChunkScreenCorners(RectangleF bounds) =>
    [
        WorldToScreen(bounds.Left, bounds.Top), WorldToScreen(bounds.Right, bounds.Top),
        WorldToScreen(bounds.Right, bounds.Bottom), WorldToScreen(bounds.Left, bounds.Bottom)
    ];

    private bool UpdateLayerHighlightUnderlay(IReadOnlyList<int>? objects)
    {
        if (UnderlayScene is not { } underlay || objects is not { Count: > 0 })
        {
            if (_layerHighlightUnderlayKey is null) return false;
            _layerHighlightUnderlayKey = null;
            _layerHighlightUnderlayObjects = [];
            LayerHighlightUnderlayContours = [];
            _layerHighlightUnderlayTerrainBounds = [];
            return true;
        }

        var composition = _underlayCompositionResult
            ?? (ReferenceEquals(SceneCompositionResultScene, underlay) ? SceneCompositionResult : null);
        var key = (underlay, composition, Frame, underlay.GeometryRevision,
            underlay.ActiveContentRevision, underlay.LayerPresentationRevision);
        if (_layerHighlightUnderlayKey == key && objects.SequenceEqual(_layerHighlightUnderlayObjects)) return false;
        _layerHighlightUnderlayKey = key;
        _layerHighlightUnderlayObjects = objects.ToArray();
        LayerHighlightUnderlayContours = GetCompositionHighlightContours(underlay, composition,
            _layerHighlightUnderlayObjects, out _layerHighlightUnderlayTerrainBounds);
        return true;
    }

    internal PointF[][] GetCompositionHighlightContours(VectorScene scene, SceneCompositionResult? composition,
        IReadOnlyList<int> objects)
    {
        var contours = GetCompositionHighlightContours(scene, composition, objects, out var terrainBounds);
        return [..contours, ..terrainBounds.SelectMany(BoundsSelectionContour)];
    }

    private PointF[][] GetCompositionHighlightContours(VectorScene scene, SceneCompositionResult? composition,
        IReadOnlyList<int> objects, out RectangleF[] terrainBounds)
    {
        var contours = new List<PointF[]>();
        var terrain = new Dictionary<string, RectangleF>(StringComparer.Ordinal);
        foreach (var index in objects)
        {
            if (!scene.IsObjectActive(index, Frame) || !scene.ShouldRenderLayerContent(scene.ObjectLayer[index])) continue;
            if (composition is not null && TryAccumulateTerrainInstanceHighlight(scene, composition, index, terrain)) continue;
            contours.AddRange(GetObjectBoundaryContoursForRendering(scene, index));
        }
        terrainBounds = terrain.Values.ToArray();
        return contours.ToArray();
    }

    private static bool TryAccumulateTerrainInstanceHighlight(VectorScene scene, SceneCompositionResult composition,
        int index, Dictionary<string, RectangleF> terrain)
    {
        if (scene.ShapeKind[index] != ShapeKind.Bitmap || !scene.TryGetBitmapObjectData(index, out var tile)
            || tile is not { UsesAlignedTileEdges: true, VisibleContours: null, IsBrokenApart: false }
            || !composition.TryGetOwner(index, out var owner) || string.IsNullOrEmpty(owner.InstanceId)) return false;
        var rootId = string.IsNullOrEmpty(owner.RootInstanceId) ? owner.InstanceId : owner.RootInstanceId;
        var bounds = scene.GetObjectWorldBounds(index);
        terrain[rootId] = terrain.TryGetValue(rootId, out var existing) ? RectangleF.Union(bounds, existing) : bounds;
        return true;
    }

    internal PointF[][] GetLayerContentHighlightWorldContours(int objectIndex)
    {
        if ((uint)objectIndex < Scene.ObjectCount && Scene.ShapeKind[objectIndex] == ShapeKind.MixingStroke)
        {
            if (Scene.TryGetMixingBrushLocalRegion(objectIndex, out var region))
                return MixingBrushRegionRasterizer.ExtractBoundaryEdges(region.TriangleIndices)
                    .Where(edge => (uint)edge.StartVertex < region.Vertices.Length && (uint)edge.EndVertex < region.Vertices.Length)
                    .Select(edge => new[] { ObjectLocalToWorld(Scene, objectIndex, region.Vertices[edge.StartVertex].Point),
                        ObjectLocalToWorld(Scene, objectIndex, region.Vertices[edge.EndVertex].Point) }).ToArray();
            if (!Scene.TryGetMixingStrokeLocalSamples(objectIndex, out var samples)) return [];
            return [samples.Where(sample => IsFiniteMixingPoint(sample.Point))
                .Select(sample => ObjectLocalToWorld(Scene, objectIndex, sample.Point)).ToArray()];
        }
        return (uint)objectIndex < Scene.ObjectCount
            ? GetObjectBoundaryContoursForRendering(Scene, objectIndex)
            : [];
    }

    internal bool IsLayerContentHighlightObject(int objectIndex)
    {
        if ((uint)objectIndex >= Scene.ObjectCount) return false;
        if (_layerContentHighlightUsesObjectSnapshot) return true;
        var layer = (int)Scene.ObjectLayer[objectIndex];
        return layer == _layerContentHighlightLayer
            || Scene.IsLayerDescendantOf(layer, _layerContentHighlightLayer);
    }

    private void BumpLayerContentHighlightRevision()
    {
        unchecked
        {
            _layerContentHighlightRevision++;
        }
        _layerContentHighlightCacheValid = false;
        _direct2DRenderer.InvalidateLayerContentHighlightCommands();
        InvalidateOverlay();
    }

    private void EnsureLayerContentHighlightObjects()
    {
        if (!ReferenceEquals(_layerContentHighlightScene, Scene)
            || (uint)_layerContentHighlightLayer >= Scene.LayerCount)
        {
            _layerContentHighlightObjects.Clear();
            _layerHighlightChunks.Clear();
            _layerHighlightTerrainComponents.Clear();
            _layerContentHighlightCacheValid = false;
            return;
        }

        var key = new LayerContentHighlightCacheKey(
            Scene,
            Frame,
            Scene.GeometryRevision,
            Scene.SummaryRevision,
            Scene.ActiveContentRevision,
            _blockLayerHighlight?.LayerId,
            _layerContentHighlightLayer,
            Scene.ObjectCount,
            Scene.LayerCount);
        if (_layerContentHighlightCacheValid && key == _layerContentHighlightCacheKey) return;

        _layerContentHighlightObjects.Clear();
        _layerHighlightChunks.Clear();
        _layerHighlightTerrainComponents.Clear();
        var activeObjects = Scene.GetActiveObjectIndices(Frame);
        foreach (var objectIndex in activeObjects)
        {
            if ((uint)objectIndex >= Scene.ObjectCount) continue;
            var layer = (int)Scene.ObjectLayer[objectIndex];
            if (layer != _layerContentHighlightLayer
                && !Scene.IsLayerDescendantOf(layer, _layerContentHighlightLayer))
            {
                continue;
            }

            if (_blockLayerHighlight is { } blockCells && Scene.LayerIds[layer] == blockCells.LayerId
                && SceneBlockChunk.TryFromArtwork(blockCells.Grid, Scene, objectIndex, out _))
            {
                continue;
            }

            if (_layerHighlightBlockGrid is { } grid && SceneBlockChunk.TryFromArtwork(grid, Scene, objectIndex, out var chunk))
            {
                var bounds = Scene.GetObjectWorldBounds(objectIndex);
                if (!_layerHighlightChunks.TryGetValue(chunk, out var artwork)) artwork = (bounds, []);
                else artwork.Bounds = RectangleF.Union(artwork.Bounds, bounds);
                artwork.Objects.Add(objectIndex);
                _layerHighlightChunks[chunk] = artwork;
                continue;
            }

            var component = Scene.GetImportedComponent(objectIndex);
            if (component > 0 && Scene.TryGetBitmapObjectData(objectIndex, out var tile) && tile.UsesAlignedTileEdges)
            {
                var bounds = Scene.GetObjectWorldBounds(objectIndex);
                if (!_layerHighlightTerrainComponents.TryGetValue(component, out var artwork)) artwork = (bounds, []);
                else artwork.Bounds = RectangleF.Union(artwork.Bounds, bounds);
                artwork.Objects.Add(objectIndex);
                _layerHighlightTerrainComponents[component] = artwork;
                continue;
            }

            _layerContentHighlightObjects.Add(objectIndex);
        }

        _layerContentHighlightCacheKey = key;
        _layerContentHighlightCacheValid = true;
    }

    private void DrawLayerContentHighlight(Graphics g)
    {
        if (!LayerContentHighlightVisible) return;

        var color = LayerContentHighlightColor;
        using var glowPen = new Pen(Color.FromArgb(48, color), 5f)
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        using var linePen = new Pen(Color.FromArgb(220, color), 1.4f)
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        var previousSmoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        try
        {
            foreach (var objectIndex in LayerContentHighlightObjects)
            {
                if ((uint)objectIndex >= Scene.ObjectCount
                    || !IsLayerContentHighlightObject(objectIndex)
                    || !Scene.IsObjectActive(objectIndex, Frame)
                    || !Scene.ShouldRenderLayerContent(Scene.ObjectLayer[objectIndex]))
                {
                    continue;
                }

                DrawLayerContentHighlightObject(g, objectIndex, glowPen, linePen);
            }
            foreach (var contour in LayerHighlightUnderlayContours)
                DrawLayerContentHighlightPolyline(g, contour.Select(WorldToScreen).ToArray(), contour.Length > 2, glowPen, linePen);
            foreach (var bounds in LayerHighlightChunkBounds)
                DrawLayerContentHighlightPolyline(g, LayerHighlightChunkScreenCorners(bounds), true, glowPen, linePen);
        }
        finally
        {
            g.SmoothingMode = previousSmoothing;
        }
    }

    private void DrawLayerContentHighlightObject(
        Graphics graphics,
        int objectIndex,
        Pen glowPen,
        Pen linePen)
    {
        var shape = Scene.ShapeKind[objectIndex];
        var occlusion = GetHighlightOcclusionContours(objectIndex);
        if (occlusion.Length > 0)
        {
            if (!HasVisibleLayerHighlightOutline(objectIndex, shape, occlusion)) return;
            var state = graphics.Save();
            try
            {
                using var path = new GraphicsPath(FillMode.Alternate);
                foreach (var contour in occlusion)
                    if (contour.Length >= 3) path.AddPolygon(contour.Select(WorldToScreen).ToArray());
                graphics.SetClip(path, CombineMode.Exclude);
                DrawLayerContentHighlightObjectCore(graphics, objectIndex, glowPen, linePen);
            }
            finally { graphics.Restore(state); }
            return;
        }
        DrawLayerContentHighlightObjectCore(graphics, objectIndex, glowPen, linePen);
    }

    private void DrawLayerContentHighlightObjectCore(Graphics graphics, int objectIndex, Pen glowPen, Pen linePen)
    {
        var shape = Scene.ShapeKind[objectIndex];
        if (shape == ShapeKind.Line)
        {
            if (!Scene.TryGetLineCubic(
                    objectIndex,
                    out var start,
                    out var control1,
                    out var control2,
                    out var end))
            {
                return;
            }

            using var linePath = new GraphicsPath();
            linePath.AddBezier(
                WorldToScreen(start),
                WorldToScreen(control1),
                WorldToScreen(control2),
                WorldToScreen(end));
            graphics.DrawPath(glowPen, linePath);
            graphics.DrawPath(linePen, linePath);
            return;
        }

        if (shape == ShapeKind.MixingStroke)
        {
            foreach (var contour in GetMixingStrokeScreenContours(Scene, objectIndex))
            {
                DrawLayerContentHighlightPolyline(graphics, contour, closed: false, glowPen, linePen);
            }
            return;
        }

        if (shape == ShapeKind.Path
            && !Scene.HasFill(objectIndex)
            && Scene.TryGetPathWorldContours(objectIndex, out var pathContours))
        {
            foreach (var contour in pathContours)
            {
                if (contour.Length == 0) continue;
                var screenContour = new PointF[contour.Length];
                for (var index = 0; index < contour.Length; index++)
                {
                    screenContour[index] = WorldToScreen(contour[index]);
                }
                DrawLayerContentHighlightPolyline(graphics, screenContour, closed: false, glowPen, linePen);
            }
            return;
        }

        var closed = !IsFreehandShape(shape);
        foreach (var contour in GetObjectBoundaryContoursForRendering(Scene, objectIndex))
        {
            if (contour.Length == 0) continue;
            var screenContour = new PointF[contour.Length];
            for (var index = 0; index < contour.Length; index++)
            {
                screenContour[index] = WorldToScreen(contour[index]);
            }
            DrawLayerContentHighlightPolyline(graphics, screenContour, closed, glowPen, linePen);
        }
    }

    private static void DrawLayerContentHighlightPolyline(
        Graphics graphics,
        PointF[] points,
        bool closed,
        Pen glowPen,
        Pen linePen)
    {
        if (points.Length == 0) return;
        if (points.Length == 1)
        {
            const float radius = 2.5f;
            var bounds = new RectangleF(
                points[0].X - radius,
                points[0].Y - radius,
                radius * 2,
                radius * 2);
            graphics.DrawEllipse(glowPen, bounds);
            graphics.DrawEllipse(linePen, bounds);
            return;
        }

        using var path = new GraphicsPath();
        if (closed && points.Length >= 3) path.AddPolygon(points);
        else path.AddLines(points);
        graphics.DrawPath(glowPen, path);
        graphics.DrawPath(linePen, path);
    }
}
