using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Clipper2Lib;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    internal const float SelectionMoveOriginOpacity = 0.25f;
    internal const float SelectionMoveOccluderOpacity = 0.35f;

    private VectorScene? _selectionMoveScene;
    private int _selectionMoveFrame;
    internal readonly record struct SelectionMoveOrigin(VectorScene Scene, int ObjectIndex, bool SharedBitmapScene);
    private readonly Dictionary<int, SelectionMoveOrigin> _selectionMoveOrigins = [];
    private readonly Dictionary<int, PointF[][][]> _selectionMoveOriginClips = [];
    private readonly Dictionary<(int ObjectIndex, SceneRenderPass Pass), PathsD> _selectionMoveCoverage = [];
    private readonly Dictionary<(int ObjectIndex, SceneRenderPass Pass), PointF[][]> _selectionMoveOcclusion = [];
    private (int Index, RectangleF Bounds)[] _selectionMoveBounds = [];
    private float[] _selectionMovePrefixRight = [];
    private long _blockMoveCoverageRevision = -1;
    private int _blockMoveCoverageLayer = -1;
    private PointF[][] _blockMoveCoverage = [];
    private long _selectionMoveCoverageRevision = -1;
    private float _selectionMoveCoverageZoom;
    private long _selectionMoveCurrentCoverageRevision = -1;
    private PointF[][] _selectionMoveCurrentCoverage = [];
    private Dictionary<int, PointF[][]>? _bitmapMoveOutlineContours;
    private long _bitmapMoveOutlineGeometry;
    private long _bitmapMoveOutlineSummary;
    private long _bitmapMoveOutlineContent;
    private long _bitmapMoveOutlineCheckedRevision = -1;
    private bool _bitmapMoveOutlineTranslationValid;
    private PointF _bitmapMoveOutlineOffset;
    internal long BitmapMoveSelectionRevision { get; private set; }

    internal bool SelectionMoveFeedbackActive => ReferenceEquals(_selectionMoveScene, Scene)
        && _selectionMoveFrame == Frame && _selectionMoveOrigins.Count > 0
        && !UsesReferenceProjection;

    internal IReadOnlyDictionary<int, SelectionMoveOrigin> SelectionMoveOrigins => _selectionMoveOrigins;
    internal PointF[][][] SelectionMoveOriginClips(int objectIndex) => _selectionMoveOriginClips[objectIndex];

    internal void BeginSelectionMoveFeedback(IEnumerable<int> objectIndices)
    {
        ClearSelectionFillDragFront(invalidate: false);
        BitmapMoveSelectionRevision++;
        if (UsesReferenceProjection) return;
        if (objectIndices.TryGetNonEnumeratedCount(out var count) && count == 1)
        {
            var index = objectIndices.First();
            if ((uint)index >= Scene.ObjectCount || !Scene.IsObjectActive(index, Frame)) return;
            CaptureSelectionMoveOrigin(index);
        }
        else CaptureSelectionMoveGroup(objectIndices);
        _selectionMoveScene = Scene;
        _selectionMoveFrame = Frame;
        RequestStageFrame(basePresentationChanged: true, preserveSelectionRenderCache: true);
    }

    private void CaptureSelectionMoveOrigin(int index, VectorScene? shared = null, int bitmapIndex = 0)
    {
        var preview = shared ?? VectorScene.CreateObjectPreviewScene(Scene, index);
        if (preview is null) return;
        if (shared is null) preview.LayerOpacity[0] = Scene.LayerOpacity[Scene.ObjectLayer[index]];
        _selectionMoveOrigins.Add(index, new(preview, bitmapIndex, shared is not null));
        var hasClip = Scene.TryGetMaskLayerIndex(Scene.ObjectLayer[index], out _) || HasSceneCompositionMaskClips(Scene);
        _selectionMoveOriginClips.Add(index, hasClip ? SelectionMoveClipContours(index)
            .Select(contours => contours.Select(contour => contour.ToArray()).ToArray()).ToArray() : []);
    }

    private void CaptureSelectionMoveGroup(IEnumerable<int> objectIndices)
    {
        var active = objectIndices.Where(index => (uint)index < Scene.ObjectCount && Scene.IsObjectActive(index, Frame));
        var ordered = active.Distinct().OrderByDescending(index => Scene.ObjectLayer[index])
            .ThenBy(index => Scene.ObjectOrder[index]).ThenBy(index => Scene.ObjectSubOrder[index]).ToArray();
        // One immutable snapshot for ordinary bitmaps avoids allocating a full
        // spatial index and LOD grid for every selected image on pointer down.
        // Keep source-to-snapshot indices explicit; clips and ordering still
        // belong to each original object, including across interleaved shapes.
        var bitmaps = ordered.Length <= 1 ? [] : ordered.Where(index => Scene.ShapeKind[index] == ShapeKind.Bitmap
            && !Scene.TryGetObjectDistortionsView(index, out _)
            && Scene.LayerOpacity[Scene.ObjectLayer[index]] == 1f
            && Scene.IsLayerEffectivelyVisible(Scene.ObjectLayer[index])
            && !Scene.IsLayerEffectivelyOutlined(Scene.ObjectLayer[index])
            && !Scene.GetLayerSymbolFilters(Scene.ObjectLayer[index]).HasEnabled).ToArray();
        var bitmapScene = bitmaps.Length > 1 ? Scene.CreateClipboardScene(bitmaps) : null;
        var bitmapIndices = bitmapScene is null ? null : bitmaps.Select((source, index) => (source, index))
            .ToDictionary(item => item.source, item => item.index);
        foreach (var objectIndex in ordered)
        {
            if (bitmapScene is not null && bitmapIndices!.TryGetValue(objectIndex, out var bitmapIndex))
                CaptureSelectionMoveOrigin(objectIndex, bitmapScene, bitmapIndex);
            else CaptureSelectionMoveOrigin(objectIndex);
        }
        if (bitmapScene is not null && bitmaps.Length == Scene.ObjectCount
            && Scene.LayerCount == 1 && !Scene.HasDisplayLayerEffects
            && !HasSceneCompositionMaskClips(Scene)
            && bitmaps.All(index => !Scene.ObjectHidden[index] && ObjectArrowUsesBounds(index)))
        {
            Scene.PrepareSelectionOutlineBatch(ordered, Frame);
            _bitmapMoveOutlineContours = ordered.ToDictionary(index => index,
                index => GetObjectArrowSelectionContours(index));
            _bitmapMoveOutlineGeometry = Scene.GeometryRevision;
            _bitmapMoveOutlineSummary = Scene.SummaryRevision;
            _bitmapMoveOutlineContent = Scene.ActiveContentRevision;
        }
    }

    private bool ClearSelectionMoveFeedbackCore()
    {
        var active = _selectionMoveScene is not null;
        _selectionMoveScene = null;
        _selectionMoveOrigins.Clear();
        _selectionMoveOriginClips.Clear();
        _selectionMoveCoverage.Clear();
        _selectionMoveOcclusion.Clear();
        _selectionMoveBounds = [];
        _selectionMovePrefixRight = [];
        _blockMoveCoverageRevision = -1;
        _blockMoveCoverageLayer = -1;
        _blockMoveCoverage = [];
        _selectionMoveCoverageRevision = -1;
        _selectionMoveCurrentCoverageRevision = -1;
        _selectionMoveCurrentCoverage = [];
        _bitmapMoveOutlineContours = null;
        _bitmapMoveOutlineCheckedRevision = -1;
        _bitmapMoveOutlineTranslationValid = false;
        return active;
    }

    internal bool TryGetBitmapMoveSelectionTranslation(out PointF translation)
    {
        translation = PointF.Empty;
        if (!SelectionMoveFeedbackActive || _bitmapMoveOutlineContours is null
            || _bitmapMoveOutlineGeometry != Scene.GeometryRevision
            || _bitmapMoveOutlineSummary != Scene.SummaryRevision
            || _bitmapMoveOutlineContent != Scene.ActiveContentRevision
            || _selectionMoveOrigins.Count != Scene.ObjectCount
            || HasDistortPreview || HasSceneCompositionMaskClips(Scene)) return false;
        if (_bitmapMoveOutlineCheckedRevision != SelectionGeometryRevision)
        {
            _bitmapMoveOutlineCheckedRevision = SelectionGeometryRevision;
            _bitmapMoveOutlineTranslationValid = true;
            PointF? offset = null;
            foreach (var (source, origin) in _selectionMoveOrigins)
            {
                var next = new PointF(Scene.X[source] - origin.Scene.X[origin.ObjectIndex],
                    Scene.Y[source] - origin.Scene.Y[origin.ObjectIndex]);
                if (offset is { } previous && previous != next)
                {
                    _bitmapMoveOutlineTranslationValid = false;
                    break;
                }
                offset = next;
            }
            _bitmapMoveOutlineOffset = offset ?? PointF.Empty;
        }
        if (!_bitmapMoveOutlineTranslationValid) return false;
        translation = _bitmapMoveOutlineOffset;
        return true;
    }

    private bool TryGetTranslatedBitmapMoveOutline(int objectIndex, out PointF[][] contours)
    {
        contours = [];
        if (!TryGetBitmapMoveSelectionTranslation(out var translation)
            || !_bitmapMoveOutlineContours!.TryGetValue(objectIndex, out var original)) return false;
        contours = original.Select(contour => contour.Select(point =>
            new PointF(point.X + translation.X, point.Y + translation.Y)).ToArray()).ToArray();
        return true;
    }

    private void EnsureSelectionMoveCoverageCurrent()
    {
        if (_selectionMoveCoverageRevision != SelectionGeometryRevision || _selectionMoveCoverageZoom != Zoom)
        {
            _selectionMoveCoverage.Clear();
            _selectionMoveOcclusion.Clear();
            _selectionMoveBounds = [];
            _selectionMoveCurrentCoverageRevision = -1;
            _selectionMoveCoverageRevision = SelectionGeometryRevision;
            _selectionMoveCoverageZoom = Zoom;
        }
    }

    internal PointF[][] GetSelectionMoveOcclusionContours(int objectIndex, SceneRenderPass pass)
    {
        if (!SelectionMoveFeedbackActive || _selectionMoveOrigins.ContainsKey(objectIndex)
            || (uint)objectIndex >= Scene.ObjectCount) return [];
        EnsureSelectionMoveCoverageCurrent();
        if (_selectionMoveBounds.Length == 0)
        {
            // Preview transforms can defer rebuilding the scene spatial index.
            // Index the live selected bounds once for this pointer frame instead.
            _selectionMoveBounds = _selectionMoveOrigins.Keys
                .Where(index => (uint)index < Scene.ObjectCount && Scene.IsObjectActive(index, Frame))
                .Select(index => (Index: index, Bounds: Scene.GetObjectWorldBounds(index)))
                .OrderBy(item => item.Bounds.Left).ToArray();
            _selectionMovePrefixRight = new float[_selectionMoveBounds.Length];
            var rightmost = float.NegativeInfinity;
            for (var i = 0; i < _selectionMoveBounds.Length; i++)
            {
                rightmost = Math.Max(rightmost, _selectionMoveBounds[i].Bounds.Right);
                _selectionMovePrefixRight[i] = rightmost;
            }
        }
        var key = (objectIndex, pass);
        if (_selectionMoveOcclusion.TryGetValue(key, out var cached)) return cached;
        var coverage = new PathsD();
        var bounds = Scene.GetObjectWorldBounds(objectIndex);
        // Skip the prefix whose rightmost edge cannot intersect the query.
        // The remaining bounds are sorted by their left edge.
        var low = 0;
        var high = _selectionMoveBounds.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (_selectionMovePrefixRight[middle] <= bounds.Left) low = middle + 1;
            else high = middle;
        }
        for (var candidate = low; candidate < _selectionMoveBounds.Length; candidate++)
        {
            var (selected, selectedBounds) = _selectionMoveBounds[candidate];
            if (selectedBounds.Left >= bounds.Right) break;
            var layerComparison = Scene.ObjectLayer[selected].CompareTo(Scene.ObjectLayer[objectIndex]);
            if (layerComparison < 0 || !bounds.IntersectsWith(selectedBounds)) continue;
            var laterInLayer = SceneRenderOrderBuffer.CompareObjects(Scene, objectIndex, selected) > 0;
            if (Scene.HasFill(selected) && (layerComparison > 0 || pass == SceneRenderPass.Stroke || laterInLayer))
                coverage.AddRange(SelectionMoveObjectCoverage(selected, SceneRenderPass.Fill));
            if (Scene.HasStroke(selected)
                && (layerComparison > 0 || pass == SceneRenderPass.Stroke && laterInLayer))
                coverage.AddRange(SelectionMoveObjectCoverage(selected, SceneRenderPass.Stroke));
        }
        var union = coverage.Count == 0 ? coverage : Clipper.Union(coverage, new PathsD(), FillRule.NonZero, 4);
        var contours = union.Select(contour => contour.Select(point =>
            new PointF((float)point.x, (float)point.y)).ToArray()).ToArray();
        _selectionMoveOcclusion.Add(key, contours);
        return contours;
    }

    /// <summary>
    /// 移动中实体当前所占的世界覆盖范围（填色与描边）。原位置辅助残影必须先排除这些区域，
    /// 否则残影会透过移动中的实体显示，看起来像是没有遮挡。
    /// </summary>
    internal PointF[][] SelectionMoveCurrentCoverage()
    {
        if (!SelectionMoveFeedbackActive) return [];
        // Origins can draw before the first occluding object in a new frame.
        EnsureSelectionMoveCoverageCurrent();
        if (_selectionMoveCurrentCoverageRevision == SelectionGeometryRevision)
            return _selectionMoveCurrentCoverage;
        _selectionMoveCurrentCoverageRevision = SelectionGeometryRevision;
        if (_selectionMoveOrigins.Count == 1)
        {
            var index = _selectionMoveOrigins.Keys.First();
            // An unclipped bitmap already has one simple, closed boundary. Neither
            // the per-fill even-odd union nor the multi-object union changes it.
            if ((uint)index < Scene.ObjectCount && Scene.IsObjectActive(index, Frame)
                && Scene.HasFill(index) && !Scene.HasStroke(index)
                && Scene.TryGetBitmapObjectData(index, out var bitmap) && bitmap.VisibleContours is null
                && !bitmap.IsBrokenApart && !TryGetObjectDistortionsForRendering(Scene, index, out _)
                && !Scene.TryGetMaskLayerIndex(Scene.ObjectLayer[index], out _)
                && !HasSceneCompositionMaskClips(Scene))
            {
                _selectionMoveCurrentCoverage = Scene.GetObjectBoundaryContours(index);
                return _selectionMoveCurrentCoverage;
            }
        }
        var coverage = new PathsD();
        foreach (var index in _selectionMoveOrigins.Keys)
        {
            if ((uint)index >= Scene.ObjectCount || !Scene.IsObjectActive(index, Frame)) continue;
            if (Scene.HasFill(index)) coverage.AddRange(SelectionMoveObjectCoverage(index, SceneRenderPass.Fill));
            if (Scene.HasStroke(index)) coverage.AddRange(SelectionMoveObjectCoverage(index, SceneRenderPass.Stroke));
        }
        if (coverage.Count == 0)
        {
            _selectionMoveCurrentCoverage = [];
            return _selectionMoveCurrentCoverage;
        }
        var union = Clipper.Union(coverage, new PathsD(), FillRule.NonZero, 4);
        _selectionMoveCurrentCoverage = union
            .Select(contour => contour.Select(point => new PointF((float)point.x, (float)point.y)).ToArray())
            .ToArray();
        return _selectionMoveCurrentCoverage;
    }

    internal bool TryGetBlockMoveLayerCoverage(int layer, out PointF[][] contours)
    {
        contours = [];
        if (!SelectionMoveFeedbackActive || _blockChunkSelectionGrid is null || Scene.HasDisplayLayerEffects
            || HasSceneCompositionMaskClips(Scene) || HasDistortPreview || PlanarCanvasRotation != 0) return false;
        if (_blockMoveCoverageRevision != SelectionGeometryRevision)
        {
            _blockMoveCoverageRevision = SelectionGeometryRevision;
            _blockMoveCoverageLayer = -1;
            _blockMoveCoverage = [];
            var first = _selectionMoveOrigins.Keys.First();
            var selectedLayer = Scene.ObjectLayer[first];
            if (_selectionMoveOrigins.Keys.All(index => Scene.ObjectLayer[index] == selectedLayer
                && Scene.ShapeKind[index] == ShapeKind.Bitmap && IsBlockChunkSelectionMember(index)
                && Scene.Angle[index] == 0 && !Scene.TryGetObjectDistortionsView(index, out _)
                && Scene.TryGetBitmapObjectData(index, out var bitmap) && !bitmap.IsBrokenApart
                && bitmap.VisibleContours is null))
            {
                var coverage = new PathsD();
                foreach (var index in _selectionMoveOrigins.Keys)
                    if (Scene.HasFill(index))
                    {
                        // A plain bitmap has one consistently oriented rectangle.
                        // There is no need to union each rectangle individually.
                        foreach (var contour in GetObjectBoundaryContoursForRendering(Scene, index))
                            coverage.Add(new PathD(contour.Select(point => new PointD(point.X, point.Y))));
                    }
                _blockMoveCoverage = Clipper.Union(coverage, new PathsD(), FillRule.NonZero, 4)
                    .Select(contour => contour.Select(point => new PointF((float)point.x, (float)point.y)).ToArray()).ToArray();
                _blockMoveCoverageLayer = selectedLayer;
            }
        }
        if (_blockMoveCoverageLayer < 0 || layer == _blockMoveCoverageLayer) return false;
        if (layer < _blockMoveCoverageLayer) contours = _blockMoveCoverage;
        return true;
    }

    private PathsD SelectionMoveObjectCoverage(int objectIndex, SceneRenderPass pass)
    {
        var key = (objectIndex, pass);
        if (_selectionMoveCoverage.TryGetValue(key, out var cached)) return cached;
        var shape = Scene.ShapeKind[objectIndex];
        var contours = shape == ShapeKind.Line
            ? ObjectArrowStrokeCurves(new DrawingElementHit(
                new DrawingElementKey(objectIndex, DrawingElementKind.Stroke, 0), 0, 0, 1))
            : GetObjectBoundaryContoursForRendering(Scene, objectIndex);
        var paths = new PathsD(contours.Where(contour => contour.Length > 0)
            .Select(contour => new PathD(contour.Select(point => new PointD(point.X, point.Y)))));
        var coverage = pass == SceneRenderPass.Fill
            ? Clipper.Union(paths, new PathsD(), FillRule.EvenOdd, 4)
            : Clipper.InflatePaths(paths, Math.Max(ScreenLengthToWorld(1), Scene.Stroke[objectIndex]) * 0.5d,
                JoinType.Round, shape is ShapeKind.Line or ShapeKind.Freeform ? EndType.Round : EndType.Polygon,
                precision: 4, arcTolerance: Math.Max(0.0001, ScreenLengthToWorld(0.1f)));
        foreach (var clip in SelectionMoveClipContours(objectIndex))
        {
            var mask = new PathsD(clip.Where(contour => contour.Length >= 3)
                .Select(contour => new PathD(contour.Select(point => new PointD(point.X, point.Y)))));
            coverage = Clipper.Intersect(coverage, mask, FillRule.EvenOdd, 4);
        }
        _selectionMoveCoverage.Add(key, coverage);
        return coverage;
    }

    private IEnumerable<PointF[][]> SelectionMoveClipContours(int objectIndex)
    {
        if (Scene.TryGetMaskLayerIndex(Scene.ObjectLayer[objectIndex], out var maskLayer))
        {
            yield return Scene.IsLayerEffectivelyVisible(maskLayer)
                ? Scene.GetActiveObjectIndices(Frame).ToArray().Where(index => Scene.ObjectLayer[index] == maskLayer
                    && SceneRenderOrder.HasFill(Scene.ShapeKind[index]))
                    .SelectMany(index => GetObjectBoundaryContoursForRendering(Scene, index)).ToArray()
                : [];
        }
        foreach (var clip in GetSceneCompositionMaskClips(objectIndex))
            yield return GetSceneCompositionMaskWorldContours(clip);
    }

    private GraphicsPath SelectionMoveScreenPath(PointF[][] contours)
    {
        var path = new GraphicsPath(FillMode.Alternate);
        foreach (var contour in contours)
            if (contour.Length >= 3)
                path.AddPolygon(contour.Select(point => WorldToScreen(point.X, point.Y)).ToArray());
        return path;
    }

    private void DrawSelectionMoveObject(Graphics graphics, int objectIndex, SceneRenderPass pass)
    {
        var contours = GetSelectionMoveOcclusionContours(objectIndex, pass);
        if (contours.Length == 0)
        {
            DrawObjectUnclipped(graphics, objectIndex, pass);
            return;
        }
        using var path = SelectionMoveScreenPath(contours);
        var state = graphics.Save();
        try
        {
            graphics.SetClip(path, CombineMode.Exclude);
            DrawObjectUnclipped(graphics, objectIndex, pass);
        }
        finally { graphics.Restore(state); }
        state = graphics.Save();
        try
        {
            graphics.SetClip(path, CombineMode.Intersect);
            DrawSelectionMoveOpacity(graphics, path.GetBounds(), SelectionMoveOccluderOpacity,
                surface => DrawObjectUnclipped(surface, objectIndex, pass));
        }
        finally { graphics.Restore(state); }
    }

    private void DrawSelectionMoveOrigins(Graphics graphics)
    {
        if (!SelectionMoveFeedbackActive) return;
        var source = Scene;
        var bounds = RectangleF.Empty;
        foreach (var origin in _selectionMoveOrigins.Values)
        {
            var world = origin.Scene.GetObjectWorldBounds(origin.ObjectIndex);
            var topLeft = WorldToScreen(world.Left, world.Top);
            var bottomRight = WorldToScreen(world.Right, world.Bottom);
            var screen = RectangleF.FromLTRB(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
            bounds = bounds.IsEmpty ? screen : RectangleF.Union(bounds, screen);
        }
        // 移动中的实体必须完全遮挡原位置残影：先把实体当前覆盖范围从残影中排除。
        var clip = graphics.Save();
        try
        {
            var moving = SelectionMoveCurrentCoverage();
            if (moving.Length > 0)
            {
                using var occluder = SelectionMoveScreenPath(moving);
                graphics.SetClip(occluder, CombineMode.Exclude);
            }
            DrawSelectionMoveOpacity(graphics, bounds, SelectionMoveOriginOpacity, surface =>
            {
                try
                {
                    foreach (var entry in _selectionMoveOrigins)
                    {
                        var state = surface.Save();
                        try
                        {
                            foreach (var entryClip in SelectionMoveOriginClips(entry.Key))
                            {
                                using var path = SelectionMoveScreenPath(entryClip);
                                surface.SetClip(path, CombineMode.Intersect);
                            }
                            Scene = entry.Value.Scene;
                            if (entry.Value.SharedBitmapScene)
                                DrawObjectUnclipped(surface, entry.Value.ObjectIndex, SceneRenderPass.Fill);
                            else
                                DrawSceneGdi(surface, entry.Value.Scene, int.MaxValue, forceObjectRenderer: true);
                        }
                        finally
                        {
                            Scene = source;
                            surface.Restore(state);
                        }
                    }
                }
                finally { Scene = source; }
            });
        }
        finally { graphics.Restore(clip); }
    }

    private void DrawSelectionMoveOpacity(Graphics graphics, RectangleF bounds, float opacity, Action<Graphics> draw)
    {
        bounds.Inflate(2, 2);
        var pixels = Rectangle.Ceiling(RectangleF.Intersect(bounds, graphics.VisibleClipBounds));
        if (pixels.Width <= 0 || pixels.Height <= 0) return;
        using var bitmap = new Bitmap(pixels.Width, pixels.Height, PixelFormat.Format32bppPArgb);
        using (var surface = Graphics.FromImage(bitmap))
        {
            surface.SmoothingMode = graphics.SmoothingMode;
            surface.PixelOffsetMode = graphics.PixelOffsetMode;
            surface.InterpolationMode = graphics.InterpolationMode;
            surface.TranslateTransform(-pixels.X, -pixels.Y);
            draw(surface);
        }
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
        graphics.DrawImage(bitmap, pixels, 0, 0, pixels.Width, pixels.Height, GraphicsUnit.Pixel, attributes);
    }
}
