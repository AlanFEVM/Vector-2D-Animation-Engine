using Clipper2Lib;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private const int LocalHighlightOcclusionThreshold = 2048;
    private bool _highlightOcclusionPrepared;
    private bool _hasPotentialHighlightOccluder;
    private (VectorScene Scene, long Geometry, long Summary, long Content, int Frame, ulong Layers,
        StageViewState View, Size Size, int Paint) _highlightOcclusionKey;
    private long _highlightOcclusionState;
    private long _selectionOcclusionState;
    private int? _bitmapHighlightWorldState;
    private int? _resizeHighlightState;
    private float _resizeHighlightMargin;
    private int _resizeHighlightPointCount;
    private readonly Dictionary<int, PointF[][]> _resizeHighlightClips = new();
    internal long HighlightCoverageBuilds { get; private set; }

    internal long SelectionOcclusionState
    {
        get
        {
            var viewState = HighlightOcclusionState;
            return UsesReferenceProjection || HasDistortPreview ? viewState : _selectionOcclusionState;
        }
    }
    private readonly Dictionary<int, PointF[][]> _highlightOcclusionContours = new();
    private readonly Dictionary<int, PointF[][]> _localHighlightOcclusionContours = new();
    private readonly Dictionary<int, PointF[][]> _opaqueHighlightContours = new();
    private readonly Dictionary<int, PathsD> _normalizedHighlightFills = new();
    private readonly Dictionary<string, (BitmapImageRasterKey Key, bool Opaque)?> _highlightBitmapSources = new(StringComparer.Ordinal);

    internal bool HasPotentialHighlightOccluder
    {
        get
        {
            _ = HighlightOcclusionState;
            return _hasPotentialHighlightOccluder;
        }
    }

    // Include presentation and raster identity: an image can become transparent after
    // relinking/import-setting changes without changing its placement geometry.
    internal long HighlightOcclusionState
    {
        get
        {
            if (_paintInProgress && _highlightOcclusionPrepared) return _highlightOcclusionState;
            var paint = new System.HashCode();
            for (var index = 0; index < Scene.ObjectCount; index++) paint.Add(Scene.Argb[index]);
            var layers = GetReference3DWorkspaceFrameLayerRenderState(Scene, Frame);
            var state = (Scene, Scene.GeometryRevision, Scene.SummaryRevision, Scene.ActiveContentRevision,
                Frame, layers, CaptureViewState(), Size, paint.ToHashCode());
            if (_highlightOcclusionPrepared && _highlightOcclusionKey == state) return _highlightOcclusionState;
            var hash = new System.HashCode();
            hash.Add(Scene); hash.Add(Scene.GeometryRevision); hash.Add(Scene.SummaryRevision);
            hash.Add(Scene.ActiveContentRevision); hash.Add(Frame);
            hash.Add(layers);
            // Full bitmap coverage and padded vector layer clips have different
            // view dependencies. Neither can be shared with a projected view.
            var simpleView = !UsesReferenceProjection && !HasDistortPreview
                && !Scene.HasDisplayLayerEffects && !HasSceneCompositionMaskClips(Scene);
            var reusable = simpleView && Scene.ObjectCount <= LocalHighlightOcclusionThreshold;
            var resizeVectors = simpleView && _heightResizeView.HasValue && !Scene.HasObjectDistortions;
            // Cursor hit testing can prepare the highlight outside OnPaint. Resolve
            // each shared bitmap source once for this occlusion calculation as well.
            _highlightOcclusionPrepared = false;
            _hasPotentialHighlightOccluder = false;
            _highlightBitmapSources.Clear();
            for (var index = 0; index < Scene.ObjectCount; index++)
            {
                reusable &= Scene.ShapeKind[index] == ShapeKind.Bitmap
                    && !Scene.TryGetObjectDistortionsView(index, out _);
                hash.Add(Scene.X[index]); hash.Add(Scene.Y[index]);
                hash.Add(Scene.Width[index]); hash.Add(Scene.Height[index]); hash.Add(Scene.Angle[index]);
                hash.Add(Scene.ObjectHidden[index]);
                hash.Add(Scene.Argb[index]);
                if (resizeVectors)
                {
                    resizeVectors = Scene.ShapeKind[index] != ShapeKind.Bitmap;
                    hash.Add(Scene.ObjectOrder[index]);
                    hash.Add(Scene.ObjectSubOrder[index]);
                    hash.Add(Scene.ObjectLayer[index]);
                    hash.Add(IsObjectHiddenForRendering(Scene, index));
                }
                if (Scene.ShapeKind[index] != ShapeKind.Bitmap)
                {
                    _hasPotentialHighlightOccluder |= Scene.IsOpaqueSelectionFill(index);
                    continue;
                }
                if (!Scene.TryGetBitmapObjectData(index, out var bitmap)) continue;
                if (!_highlightBitmapSources.TryGetValue(bitmap.ImageAssetId, out var source))
                {
                    source = TryGetBitmapImageKey(bitmap.ImageAssetId, out var key)
                        ? (key, IsBitmapImageKnownOpaque(bitmap.ImageAssetId, key))
                        : null;
                    _highlightBitmapSources.Add(bitmap.ImageAssetId, source);
                }
                hash.Add(source);
                _hasPotentialHighlightOccluder |= source is { Opaque: true } && (uint)Scene.Argb[index] >> 24 == 255;
            }
            var worldState = hash.ToHashCode();
            if (resizeVectors && (_resizeHighlightState != worldState || _resizeHighlightMargin < ScreenLengthToWorld(5)))
            {
                ClearResizeHighlightClips();
                _resizeHighlightState = worldState;
                // World-space clips stay exact as long as they cover the whole
                // screen-width stroke. Requery before zooming out past that halo.
                _resizeHighlightMargin = ScreenLengthToWorld(8);
            }
            else if (!resizeVectors && _resizeHighlightState.HasValue) ClearResizeHighlightClips();
            if (!reusable || _bitmapHighlightWorldState != worldState)
            {
                _highlightOcclusionContours.Clear();
                _opaqueHighlightContours.Clear();
                _normalizedHighlightFills.Clear();
            }
            _localHighlightOcclusionContours.Clear();
            _bitmapHighlightWorldState = reusable ? worldState : null;
            // Selection command lists project the complete world-space outlines on replay.
            // The command key tracks the zoom used to record the outlines separately.
            var view = state.Item7;
            var selectionHash = hash;
            selectionHash.Add(view with { CameraX = 0, CameraY = 0, Zoom = 0 });
            selectionHash.Add(Size);
            _selectionOcclusionState = selectionHash.ToHashCode();
            // Screen command lists still need fresh stroke widths and clipping.
            hash.Add(view); hash.Add(Size);
            _highlightOcclusionState = hash.ToHashCode();
            _highlightOcclusionKey = state;
            _highlightOcclusionPrepared = true;
            return _highlightOcclusionState;
        }
    }

    internal PointF[][] GetHighlightOcclusionContours(int objectIndex, bool local = false)
    {
        _ = HighlightOcclusionState;
        if (!_hasPotentialHighlightOccluder || (uint)objectIndex >= Scene.ObjectCount) return [];
        // Sparse large scenes use local queries, avoiding quadratic prefix storage.
        if (local || Scene.ObjectCount > LocalHighlightOcclusionThreshold)
        {
            if (_localHighlightOcclusionContours.TryGetValue(objectIndex, out var nearby)) return nearby;
            nearby = LocalHighlightCoverage(objectIndex, Scene.GetObjectWorldBounds(objectIndex));
            _localHighlightOcclusionContours[objectIndex] = nearby;
            return nearby;
        }
        if (_highlightOcclusionContours.TryGetValue(objectIndex, out var cached)) return cached;
        // Build the union above every object in one front-to-back sweep. Adjacent
        // selections share the same prefix instead of repeating spatial queries,
        // source lookups and polygon unions for each of hundreds of objects.
        HighlightCoverageBuilds++;
        var coverage = new PathsD();
        PointF[][] visibleCoverage = [];
        foreach (var candidate in Scene.GetActiveObjectIndices(Frame).ToArray()
            .OrderBy(index => Scene.ObjectLayer[index]).ThenByDescending(index => Scene.ObjectOrder[index])
            .ThenByDescending(index => Scene.ObjectSubOrder[index]).ThenByDescending(index => index))
        {
            _highlightOcclusionContours[candidate] = visibleCoverage;
            var fill = HighlightFillPaths(OpaqueHighlightContours(candidate));
            if (fill.Count == 0) continue;
            coverage = Clipper.Union(coverage, fill, FillRule.NonZero, 4);
            visibleCoverage = HighlightPoints(coverage);
        }
        return _highlightOcclusionContours.GetValueOrDefault(objectIndex, []);
    }

    private void ClearResizeHighlightClips()
    {
        _resizeHighlightState = null;
        _resizeHighlightPointCount = 0;
        _resizeHighlightClips.Clear();
    }

    // Layer outlines can span a whole symbol, beyond the representative object's bounds.
    // Keep these queries separate from the per-object selection clip cache.
    internal PointF[][] LayerHighlightOcclusion(int objectIndex, out RectangleF? box)
    {
        box = null;
        if (Scene.ShapeKind[objectIndex] == ShapeKind.Bitmap || Scene.HasNonBitmapDistortions
            || HasDistortPreview || UsesReferenceProjection || !_layerVectorBoxes.TryGetValue(objectIndex, out var bounds))
            return GetHighlightOcclusionContours(objectIndex);

        box = bounds;
        if (!HasPotentialHighlightOccluder) return [];
        if (_resizeHighlightState is null) return LocalHighlightCoverage(objectIndex, bounds);
        if (_resizeHighlightClips.TryGetValue(objectIndex, out var clips)) return clips;
        clips = LocalHighlightCoverage(objectIndex, bounds, _resizeHighlightMargin);
        // Bound retained geometry even when many overlapping contours share
        // the same area. Uncached objects still take the full clipping path.
        const int maxPoints = 1_000_000;
        if (_resizeHighlightClips.Count < 16_384)
        {
            var points = 0;
            foreach (var contour in clips)
            {
                if (contour.Length > maxPoints - _resizeHighlightPointCount - points) return clips;
                points += contour.Length;
            }
            _resizeHighlightPointCount += points;
            _resizeHighlightClips.Add(objectIndex, clips);
        }
        return clips;
    }

    private PointF[][] LocalHighlightCoverage(int objectIndex, RectangleF bounds, float? margin = null)
    {
        var coverage = CollectLocalHighlightFills(objectIndex, bounds, margin);
        if (coverage.Count > 1 && !TryDecomposeHighlightRectangles(coverage, out coverage))
            coverage = Clipper.Union(coverage, new PathsD(), FillRule.NonZero, 4);
        return HighlightPoints(coverage);
    }

    private PathsD CollectLocalHighlightFills(int objectIndex, RectangleF bounds, float? margin)
    {
        var coverage = new PathsD();
        var tiles = new List<(float Top, float Bottom, float Left, float Right)>();
        if (!_hasPotentialHighlightOccluder || (uint)objectIndex >= Scene.ObjectCount) return coverage;
        foreach (var candidate in QueryLocalHighlightOccluders(objectIndex, bounds, margin))
        {
            if (Scene.ShapeKind[candidate] == ShapeKind.Bitmap
                && Scene.Angle[candidate] == 0
                && Scene.TryGetBitmapObjectData(candidate, out var tile)
                && tile is { UsesAlignedTileEdges: true, VisibleContours: null, IsBrokenApart: false }
                && !TryGetObjectDistortionsForRendering(Scene, candidate, out _))
            {
                if (IsOpaqueHighlightBitmap(candidate, tile))
                {
                    var x = Scene.X[candidate];
                    var y = Scene.Y[candidate];
                    var halfWidth = Scene.Width[candidate] * .5f;
                    var halfHeight = Scene.Height[candidate] * .5f;
                    tiles.Add((y - halfHeight, y + halfHeight, x - halfWidth, x + halfWidth));
                }
            }
            else
                coverage.AddRange(NormalizedHighlightFill(candidate));
        }

        // Join matching spans across columns and rows. Exact endpoints preserve
        // holes, translated slabs and thin block faces.
        tiles.Sort();
        var runs = new List<(float Left, float Right, float Top, float Bottom)>();
        for (var index = 0; index < tiles.Count; index++)
        {
            var (top, bottom, left, right) = tiles[index];
            while (index + 1 < tiles.Count && tiles[index + 1] is var next
                && next.Top == top && next.Bottom == bottom && next.Left <= right)
            {
                right = Math.Max(right, next.Right);
                index++;
            }
            runs.Add((left, right, top, bottom));
        }
        runs.Sort();
        for (var index = 0; index < runs.Count; index++)
        {
            var (left, right, top, bottom) = runs[index];
            while (index + 1 < runs.Count && runs[index + 1] is var next
                && next.Left == left && next.Right == right && next.Top <= bottom)
            {
                bottom = Math.Max(bottom, next.Bottom);
                index++;
            }
            coverage.Add(new() { new(left, top), new(right, top), new(right, bottom), new(left, bottom) });
        }
        return coverage;
    }

    private static bool TryDecomposeHighlightRectangles(PathsD paths, out PathsD coverage)
    {
        coverage = paths;
        if (paths.Count > 16) return false;
        Span<(double Left, double Right, double Top, double Bottom)> rectangles = stackalloc (double, double, double, double)[paths.Count];
        Span<double> rows = stackalloc double[paths.Count * 2];
        for (var index = 0; index < paths.Count; index++)
        {
            var path = paths[index];
            if (path.Count != 4 || Clipper.Area(path) <= 0) return false;
            for (var vertex = 0; vertex < 4; vertex++)
            {
                var start = path[vertex];
                var end = path[(vertex + 1) % 4];
                var next = path[(vertex + 2) % 4];
                if ((start.x == end.x) == (start.y == end.y)
                    || (start.x == end.x) == (end.x == next.x)) return false;
            }
            var first = path[0];
            var opposite = path[2];
            var top = Math.Min(first.y, opposite.y);
            var bottom = Math.Max(first.y, opposite.y);
            rectangles[index] = (Math.Min(first.x, opposite.x), Math.Max(first.x, opposite.x), top, bottom);
            rows[index * 2] = top;
            rows[index * 2 + 1] = bottom;
        }

        // Form disjoint rectangles from the union of each horizontal band's spans.
        // Direct2D and GDI can fill these together with their existing alternate mask.
        rectangles.Sort();
        rows.Sort();
        coverage = new PathsD();
        for (var row = 1; row < rows.Length; row++)
        {
            var top = rows[row - 1];
            var bottom = rows[row];
            if (top == bottom) continue;
            var left = double.PositiveInfinity;
            var right = double.NegativeInfinity;
            foreach (var rectangle in rectangles)
            {
                if (rectangle.Top > top || rectangle.Bottom < bottom) continue;
                if (rectangle.Left > right)
                {
                    if (left < right) coverage.Add(new() { new(left, top), new(right, top), new(right, bottom), new(left, bottom) });
                    left = rectangle.Left;
                }
                right = Math.Max(right, rectangle.Right);
            }
            if (left < right) coverage.Add(new() { new(left, top), new(right, top), new(right, bottom), new(left, bottom) });
        }
        return true;
    }

    private IEnumerable<int> QueryLocalHighlightOccluders(int objectIndex, RectangleF bounds, float? padding = null)
    {
        var margin = padding ?? ScreenLengthToWorld(5);
        bounds.Inflate(margin, margin);
        foreach (var candidate in Scene.QueryObjects(bounds, Frame, int.MaxValue))
        {
            if (candidate == objectIndex || Scene.ObjectLayer[candidate] > Scene.ObjectLayer[objectIndex]
                || Scene.ObjectLayer[candidate] == Scene.ObjectLayer[objectIndex]
                    && SceneRenderOrderBuffer.CompareObjects(Scene, candidate, objectIndex) <= 0) continue;
            yield return candidate;
        }
    }

    private PathsD NormalizedHighlightFill(int candidate)
    {
        if (_normalizedHighlightFills.TryGetValue(candidate, out var fill)) return fill;
        fill = HighlightFillPaths(OpaqueHighlightContours(candidate));
        _normalizedHighlightFills.Add(candidate, fill);
        return fill;
    }

    internal bool TryClipMergedHighlightPolylines(int objectIndex, ShapeKind shape, out PointF[][] contours)
    {
        contours = [];
        _ = HighlightOcclusionState;
        if (!_hasPotentialHighlightOccluder || (uint)objectIndex >= Scene.ObjectCount) return false;
        var closed = shape is not (ShapeKind.Line or ShapeKind.Freeform or ShapeKind.MixingStroke);
        if (UsesReferenceProjection || RendersReferenceProjection || HasDistortPreview || Scene.HasNonBitmapDistortions)
        {
            var prefix = GetHighlightOcclusionContours(objectIndex);
            if (prefix.Length == 0) return false;
            contours = DifferenceHighlightPolylines(GetObjectBoundaryContoursForRendering(Scene, objectIndex),
                closed, clipToView: false, ToHighlightClipPaths(prefix));
            return true;
        }

        var candidates = QueryLocalHighlightOccluders(objectIndex, Scene.GetObjectWorldBounds(objectIndex))
            .Select(index => (Index: index, Fill: NormalizedHighlightFill(index)))
            .Where(candidate => candidate.Fill.Count > 0)
            .OrderBy(candidate => CenterDistanceSquared(candidate.Index))
            .ToArray();
        if (candidates.Length == 0) return false;
        var outline = GetObjectBoundaryContoursForRendering(Scene, objectIndex);
        var visible = BuildHighlightSubjects(outline, closed);
        const int clipBatchSize = 12;
        var coverage = new PathsD();
        for (var start = 0; start < candidates.Length && visible.Count > 0; start += clipBatchSize)
        {
            // Clip the remaining linework against small sets of opaque fills. This
            // avoids finding intersections among hundreds of overlapping occluders.
            coverage.Clear();
            var end = Math.Min(candidates.Length, start + clipBatchSize);
            for (var index = start; index < end; index++) coverage.AddRange(candidates[index].Fill);
            visible = DifferenceHighlightPaths(visible, coverage);
        }
        contours = HighlightPoints(visible);
        return true;

        float CenterDistanceSquared(int candidate)
        {
            var x = Scene.X[candidate] - Scene.X[objectIndex];
            var y = Scene.Y[candidate] - Scene.Y[objectIndex];
            return x * x + y * y;
        }
    }

    private PointF[][] OpaqueHighlightContours(int candidate)
    {
        if (_opaqueHighlightContours.TryGetValue(candidate, out var cached)) return cached;
        if (!Scene.IsObjectActive(candidate, Frame) || IsObjectHiddenForRendering(Scene, candidate)) return [];
        var opaque = Scene.IsOpaqueSelectionFill(candidate);
        if (Scene.ShapeKind[candidate] == ShapeKind.Bitmap)
        {
            opaque = Scene.TryGetBitmapObjectData(candidate, out var bitmap) && IsOpaqueHighlightBitmap(candidate, bitmap);
        }
        if (!opaque || HasSceneCompositionMaskClips(Scene)) return [];
        var worldContours = Scene.ShapeKind[candidate] == ShapeKind.Bitmap
            ? GetObjectBoundaryContoursForRendering(Scene, candidate)
            : Scene.ShapeKind[candidate] == ShapeKind.Text && Scene.TryGetTextWorldContours(candidate, out var glyphs)
                ? glyphs.Select(contour => contour.Select(point => MapObjectPointForRendering(Scene, candidate, point)).ToArray()).ToArray()
                : Scene.SelectionOccluderContours(candidate);
        _opaqueHighlightContours[candidate] = worldContours;
        return worldContours;
    }

    private bool IsOpaqueHighlightBitmap(int candidate, BitmapObjectData bitmap)
    {
        if ((uint)Scene.Argb[candidate] >> 24 != 255 || !Scene.IsObjectActive(candidate, Frame)
            || IsObjectHiddenForRendering(Scene, candidate) || HasSceneCompositionMaskClips(Scene)
            || !_highlightBitmapSources.TryGetValue(bitmap.ImageAssetId, out var source)
            || source is not { Opaque: true } image || BitmapImageRasterizer.ObjectClipKey(image.Key, bitmap) != image.Key)
            return false;
        for (var layer = (int)Scene.ObjectLayer[candidate]; layer >= 0; layer = Scene.GetLayerParentIndex(layer))
            if (!Scene.ShouldRenderLayerContent(layer) || Scene.IsLayerEffectivelyOutlined(layer)
                || Scene.LayerOpacity[layer] != 1 || Scene.LayerBlendModes[layer] != LayerBlendMode.Normal
                || Scene.GetLayerSymbolFilters(layer).HasEnabled || Scene.TryGetMaskLayerIndex(layer, out _)) return false;
        return true;
    }

    private static PathsD HighlightFillPaths(PointF[][] contours) => Clipper.Union(new PathsD(contours
        .Where(contour => contour.Length >= 3).Select(contour =>
            new PathD(contour.Select(point => new PointD(point.X, point.Y))))), new PathsD(), FillRule.EvenOdd, 4);

    private static PointF[][] HighlightPoints(PathsD contours) => contours.Select(contour =>
        contour.Select(point => new PointF((float)point.x, (float)point.y)).ToArray()).ToArray();

    internal PointF[][] ClipHighlightPolylines(int objectIndex, PointF[][] contours, bool closed, bool clipToView = false)
    {
        var occlusion = GetHighlightOcclusionContours(objectIndex);
        if (occlusion.Length == 0) return closed
            ? contours.Select(contour => contour.Length > 1 && contour[0] != contour[^1] ? contour.Append(contour[0]).ToArray() : contour).ToArray()
            : contours;
        return DifferenceHighlightPolylines(contours, closed, clipToView, ToHighlightClipPaths(occlusion));
    }

    internal bool HasVisibleLayerHighlightOutline(int objectIndex, PointF[][] occlusion)
    {
        var outline = GetLayerContentHighlightWorldContours(objectIndex);
        if (outline is [var rectangle] && occlusion.Length <= 16
            && TryGetHighlightRectangle(rectangle, out _))
        {
            Span<RectangleF> covers = stackalloc RectangleF[occlusion.Length];
            var rectangular = true;
            for (var index = 0; index < covers.Length; index++)
                if (!TryGetHighlightRectangle(occlusion[index], out covers[index]))
                {
                    rectangular = false;
                    break;
                }
            var view = VisibleWorldBounds();
            view.Inflate(ScreenLengthToWorld(8), ScreenLengthToWorld(8));
            const float clipPrecision = 0.0001f;
            var needsPolygonCheck = false;
            for (var index = 0; rectangular && index < 4; index++)
            {
                var start = rectangle[index];
                var end = rectangle[(index + 1) % 4];
                var edge = RectangleF.Intersect(RectangleF.FromLTRB(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
                    Math.Max(start.X, end.X), Math.Max(start.Y, end.Y)), view);
                // Leave edges that coincide with the occluder to the polygon clipper.
                if (edge.Width == 0 && edge.Height == 0) continue;
                var covered = false;
                var couldCover = false;
                foreach (var cover in covers)
                {
                    covered |= edge.Left > cover.Left + clipPrecision && edge.Right < cover.Right - clipPrecision
                        && edge.Top > cover.Top + clipPrecision && edge.Bottom < cover.Bottom - clipPrecision;
                    couldCover |= edge.Left <= cover.Right + clipPrecision && edge.Right >= cover.Left - clipPrecision
                        && edge.Top <= cover.Bottom + clipPrecision && edge.Bottom >= cover.Top - clipPrecision;
                }
                if (!couldCover && Math.Max(edge.Width, edge.Height) > clipPrecision) return true;
                // Multiple contours may represent holes, so retain the polygon
                // check when the edge overlaps any of them.
                needsPolygonCheck |= !covered || covers.Length > 1;
            }
            if (rectangular && !needsPolygonCheck) return false;
        }

        const bool closed = true;
        return DifferenceHighlightPolylines(outline, closed, clipToView: true, ToHighlightClipPaths(occlusion)).Length != 0;
    }

    private static bool TryGetHighlightRectangle(PointF[] points, out RectangleF bounds)
    {
        bounds = RectangleF.Empty;
        if (points.Length != 4 && (points.Length != 5 || points[0] != points[4])) return false;
        for (var index = 0; index < 4; index++)
        {
            var start = points[index];
            var end = points[(index + 1) % 4];
            if ((start.X == end.X) == (start.Y == end.Y)) return false;
            var next = points[(index + 2) % 4];
            if ((start.X == end.X) == (end.X == next.X)) return false;
        }
        var first = points[0];
        var opposite = points[2];
        bounds = RectangleF.FromLTRB(Math.Min(first.X, opposite.X), Math.Min(first.Y, opposite.Y),
            Math.Max(first.X, opposite.X), Math.Max(first.Y, opposite.Y));
        return bounds.Width > 0 && bounds.Height > 0;
    }

    private static PathsD ToHighlightClipPaths(PointF[][] contours) => new(contours.Select(contour =>
        new PathD(contour.Select(point => new PointD(point.X, point.Y)))));

    private static PathsD BuildHighlightSubjects(PointF[][] contours, bool closed)
    {
        var subjects = new PathsD();
        foreach (var contour in contours)
        {
            if (contour.Length < 2) continue;
            var points = closed && contour[0] != contour[^1] ? contour.Append(contour[0]) : contour;
            subjects.Add(new(points.Select(point => new PointD(point.X, point.Y))));
        }
        return subjects;
    }

    private PointF[][] DifferenceHighlightPolylines(PointF[][] contours, bool closed, bool clipToView, PathsD coverage)
    {
        var subjects = BuildHighlightSubjects(contours, closed);
        if (clipToView)
        {
            var viewport = VisibleWorldBounds();
            viewport.Inflate(ScreenLengthToWorld(8), ScreenLengthToWorld(8));
            var viewportClip = new ClipperD(4);
            viewportClip.AddOpenSubject(subjects);
            viewportClip.AddClip(new PathsD { new() { new(viewport.Left, viewport.Top), new(viewport.Right, viewport.Top),
                new(viewport.Right, viewport.Bottom), new(viewport.Left, viewport.Bottom) } });
            var onScreen = new PathsD();
            if (!viewportClip.Execute(ClipType.Intersection, FillRule.NonZero, new PathsD(), onScreen))
                throw new InvalidOperationException("Highlight viewport clipping failed.");
            subjects = onScreen;
            if (subjects.Count == 0) return [];
        }
        return HighlightPoints(DifferenceHighlightPaths(subjects, coverage));
    }

    private static PathsD DifferenceHighlightPaths(PathsD subjects, PathsD coverage)
    {
        var clipper = new ClipperD(4);
        clipper.AddOpenSubject(subjects);
        clipper.AddClip(coverage);
        var visible = new PathsD();
        if (!clipper.Execute(ClipType.Difference, FillRule.NonZero, new PathsD(), visible))
            throw new InvalidOperationException("Highlight outline clipping failed.");
        return visible;
    }

    private PointF[][] ClipHighlightFill(int objectIndex, PointF[][] contours)
    {
        var occlusion = GetHighlightOcclusionContours(objectIndex);
        if (occlusion.Length == 0) return contours;
        var visible = Clipper.Difference(
            new PathsD(contours.Select(contour => new PathD(contour.Select(point => new PointD(point.X, point.Y))))),
            new PathsD(occlusion.Select(contour => new PathD(contour.Select(point => new PointD(point.X, point.Y))))),
            FillRule.EvenOdd, 4);
        return visible.Select(contour => contour.Select(point => new PointF((float)point.x, (float)point.y)).ToArray()).ToArray();
    }
}
