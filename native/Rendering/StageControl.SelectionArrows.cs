using System.Drawing.Drawing2D;
using Clipper2Lib;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    internal SelectionArrowSettings SelectionArrows { get; private set; } = new();
    internal bool ObjectSelectionMode { get; private set; }
    internal bool SelectionFeedbackSuppressed { get; private set; }
    internal bool UsesObjectSelectionOverlay => ObjectSelectionMode && !UsesReferenceProjection;
    internal static BitmapImageRaster ObjectSelectionPattern { get; } = CreateObjectSelectionPattern();
    private readonly Dictionary<DrawingElementKey, ObjectArrowSelectionRegion> _objectArrowFillContours = new();
    private readonly Dictionary<int, DrawingElementHit[]> _objectArrowParts = new();
    private (VectorScene Scene, long Geometry, long Summary, long Content, long Selection, int Frame, ulong Layers, long Occlusion) _objectArrowFillKey;
    private ObjectArrowStippleMask? _objectArrowStippleMask;
    private float _objectArrowStippleMaskZoom;
    private bool _objectArrowStippleMaskHasStrokes;
    private readonly Dictionary<int, RectangleF> _importedSelectionMemberBounds = new();
    private (VectorScene Scene, long Geometry, long Summary, long Content, long Selection, int Frame) _importedSelectionBoundsKey;

    private RectangleF GetImportedSelectionMemberBounds(int objectIndex)
    {
        // 缩放和平移只改变屏幕投影，组件成员的精确曲线包围盒仍可复用。
        var key = (Scene, Scene.GeometryRevision, Scene.SummaryRevision, Scene.ActiveContentRevision,
            SelectionRenderRevision, Frame);
        if (_importedSelectionBoundsKey != key)
        {
            _importedSelectionBoundsKey = key;
            _importedSelectionMemberBounds.Clear();
        }
        if (!_importedSelectionMemberBounds.TryGetValue(objectIndex, out var bounds))
            _importedSelectionMemberBounds[objectIndex] = bounds = Scene.GetObjectWorldBounds(objectIndex);
        return bounds;
    }

    internal readonly record struct ObjectArrowSelectionRegion(int ObjectIndex, PointF[][] Contours, PointF PatternOrigin);
    internal readonly record struct ObjectArrowStippleMask(PointF[][] Contours, PointF PatternOrigin);

    private static PointF ObjectArrowPatternOrigin(PointF[][] contours)
    {
        var left = float.PositiveInfinity;
        var top = float.PositiveInfinity;
        foreach (var contour in contours)
            foreach (var point in contour)
            {
                left = Math.Min(left, point.X);
                top = Math.Min(top, point.Y);
            }
        return float.IsFinite(left) && float.IsFinite(top) ? new PointF(left, top) : PointF.Empty;
    }

    private static BitmapImageRaster CreateObjectSelectionPattern()
    {
        var raster = new BitmapImageRaster(new BitmapImageRasterKey("selection-stipple", 4, 4));
        for (var row = 0; row < 4; row++)
            for (var column = 0; column < 4; column++)
            {
                if (((row + column) & 1) != 0) continue;
                var dark = ((row - column) & 3) == 0 || ((row + column) & 3) == 0;
                var offset = row * raster.Stride + column * 4;
                var channel = (byte)(dark ? 0 : 110);
                raster.Pixels[offset] = channel;
                raster.Pixels[offset + 1] = channel;
                raster.Pixels[offset + 2] = channel;
                raster.Pixels[offset + 3] = (byte)(dark ? 190 : 110);
            }
        return raster;
    }

    internal bool ObjectArrowUsesBounds(int objectIndex) => Scene.ShapeKind[objectIndex]
        is ShapeKind.ImportedSvg or ShapeKind.Text
        || IsBlockChunkSelectionMember(objectIndex)
        || Scene.ShapeKind[objectIndex] == ShapeKind.Bitmap
            && (!Scene.TryGetBitmapObjectData(objectIndex, out var bitmap) || !bitmap.IsBrokenApart)
        || Scene.ShapeKind[objectIndex] == ShapeKind.MixingStroke && !Scene.TryGetMixingBrushLocalRegion(objectIndex, out _)
        || SelectionComponent(objectIndex) > 0;

    private static PointF[][] BoundsSelectionContour(RectangleF bounds) =>
        bounds.Width > 0.001f && bounds.Height > 0.001f
            ? [[new PointF(bounds.Left, bounds.Top), new PointF(bounds.Right, bounds.Top),
                new PointF(bounds.Right, bounds.Bottom), new PointF(bounds.Left, bounds.Bottom),
                new PointF(bounds.Left, bounds.Top)]]
            : [];

    /// <summary>
    /// One selection box per imported component touched by the current selection. Converted
    /// import artwork is presented like a placed component, so every selected part of the
    /// same component shares a single rectangular box instead of one contour per part.
    /// </summary>
    internal IReadOnlyList<ImportedComponentSelectionBox> ImportedComponentSelectionBoxes()
    {
        if (SelectedObjects.Count == 0) return [];
        List<ImportedComponentSelectionBox>? boxes = null;
        foreach (var index in SelectedObjects)
        {
            if ((uint)index >= Scene.ObjectCount) continue;
            var component = SelectionComponent(index);
            if (component == 0 || !Scene.IsObjectActive(index, Frame)) continue;
            var bounds = GetImportedSelectionMemberBounds(index);
            if (bounds.Width <= 0.001f && bounds.Height <= 0.001f) continue;
            boxes ??= [];
            var slot = boxes.FindIndex(box => box.Component == component);
            if (slot < 0)
            {
                boxes.Add(new ImportedComponentSelectionBox(component, index, bounds));
                continue;
            }

            var existing = boxes[slot];
            boxes[slot] = existing with { Bounds = RectangleF.Union(existing.Bounds, bounds) };
        }

        return boxes ?? [];
    }

    /// <summary>True when the object is the first selected object of its imported component.</summary>
    internal bool IsImportedComponentSelectionRepresentative(int objectIndex)
    {
        var component = SelectionComponent(objectIndex);
        if (component == 0) return false;
        foreach (var index in SelectedObjects)
        {
            if ((uint)index >= Scene.ObjectCount) continue;
            if (SelectionComponent(index) != component) continue;
            return index == objectIndex;
        }

        return false;
    }

    internal readonly record struct ImportedComponentSelectionBox(int Component, int Representative, RectangleF Bounds);

    internal bool UsesOnlyImportedComponentBoxes => _selectedElements.Length == 0 && _selectedObjects.Length > 0
        && _selectedObjects.All(index => SelectionComponent(index) > 0);

    internal void PrepareSelectedOutlineOccluders()
    {
        // A selection made entirely of imported component boxes never clips individual paths.
        // Avoid scanning their geometry to prepare an occluder batch that no outline will use.
        if (UsesOnlyImportedComponentBoxes || UsesOnlyBlockChunkBoxes)
        {
            Scene.ClearSelectionOccluderCandidates();
            return;
        }

        Scene.PrepareSelectionOutlineBatch(SelectedObjects, Frame);
    }

    private void PrepareObjectArrowSelection()
    {
        // The small-scene coverage sweep is in world coordinates. Large scenes
        // query nearby occluders with a zoom-dependent padding instead.
        var occlusion = Scene.ObjectCount <= LocalHighlightOcclusionThreshold
            ? SelectionOcclusionState : HighlightOcclusionState;
        var key = (Scene, Scene.GeometryRevision, Scene.SummaryRevision, Scene.ActiveContentRevision,
            SelectionRenderRevision, Frame, GetReference3DWorkspaceFrameLayerRenderState(Scene, Frame), occlusion);
        if (_objectArrowFillKey != key || HasDistortPreview)
        {
            _objectArrowFillContours.Clear();
            _objectArrowParts.Clear();
            _objectArrowStippleMask = null;
            foreach (var group in SelectedElements.GroupBy(hit => hit.Key.ObjectIndex))
                _objectArrowParts[group.Key] = group.ToArray();
            _objectArrowFillKey = key;
        }
    }

    internal IEnumerable<ObjectArrowSelectionRegion> ObjectArrowSelectedFills()
    {
        PrepareObjectArrowSelection();
        foreach (var objectIndex in SelectedObjects)
        {
            if ((uint)objectIndex >= Scene.ObjectCount || !Scene.IsObjectActive(objectIndex, Frame)
                || ObjectArrowUsesBounds(objectIndex)) continue;
            var parts = _objectArrowParts.GetValueOrDefault(objectIndex, []);
            if (parts.Length == 0)
            {
                if (Scene.HasFill(objectIndex))
                    yield return ObjectArrowFillContours(objectIndex, null);
            }
            else foreach (var hit in parts)
                if (hit.Key.Kind == DrawingElementKind.Fill)
                    yield return ObjectArrowFillContours(objectIndex, hit);
        }
    }

    private ObjectArrowSelectionRegion ObjectArrowFillContours(int objectIndex, DrawingElementHit? hit)
    {
        var key = hit?.Key ?? new DrawingElementKey(objectIndex, DrawingElementKind.Fill, -1);
        if (_objectArrowFillContours.TryGetValue(key, out var cached)) return cached;
        var contours = hit is { } part ? GetSelectedFillPartContours(part)
            .Select(contour => contour.Select(point => MapObjectPointForRendering(Scene, objectIndex, point)).ToArray()).ToArray()
            : GetObjectBoundaryContoursForRendering(Scene, objectIndex);
        var visible = ClipHighlightFill(objectIndex, Scene.GetVisibleSelectionFillContours(objectIndex, Frame, contours));
        var region = new ObjectArrowSelectionRegion(objectIndex, visible, ObjectArrowPatternOrigin(contours));
        _objectArrowFillContours[key] = region;
        return region;
    }

    internal IEnumerable<ObjectArrowSelectionRegion> ObjectArrowSelectedStrokes()
    {
        PrepareObjectArrowSelection();
        foreach (var objectIndex in SelectedObjects)
        {
            if ((uint)objectIndex >= Scene.ObjectCount || !Scene.IsObjectActive(objectIndex, Frame)
                || ObjectArrowUsesBounds(objectIndex)) continue;
            var parts = _objectArrowParts.GetValueOrDefault(objectIndex, []);
            if (parts.Length == 0)
            {
                if (Scene.HasStroke(objectIndex))
                {
                    var contours = Scene.ShapeKind[objectIndex] == ShapeKind.Line
                        ? ObjectArrowStrokeCurves(new DrawingElementHit(
                            new DrawingElementKey(objectIndex, DrawingElementKind.Stroke, 0), 0, 0, 1))
                        : GetObjectBoundaryContoursForRendering(Scene, objectIndex);
                    yield return ObjectArrowStrokeRegion(objectIndex, contours,
                        closed: Scene.ShapeKind[objectIndex] is not (ShapeKind.Line or ShapeKind.Freeform));
                }
                continue;
            }
            foreach (var hit in parts)
            {
                if (hit.Key.Kind == DrawingElementKind.Fill) continue;
                var curves = ObjectArrowStrokeCurves(hit);
                if (curves.Length > 0)
                {
                    yield return ObjectArrowStrokeRegion(objectIndex, curves, closed: false);
                    continue;
                }
                var points = hit.Key.Kind == DrawingElementKind.Stroke
                    ? GetSelectedStrokePartPoints(hit) : GetSelectedBoundaryPartPoints(hit);
                points = points.Select(point => MapObjectPointForRendering(Scene, objectIndex, point)).ToArray();
                yield return ObjectArrowStrokeRegion(objectIndex, [points], closed: false);
            }
        }
    }

    private PointF[][] ObjectArrowStrokeCurves(DrawingElementHit hit) =>
        GetPresentedEditableBezierWorldSegments(hit).Select(segment =>
        {
            var length = Distance(segment.Start, segment.Control1) + Distance(segment.Control1, segment.Control2)
                + Distance(segment.Control2, segment.End);
            var steps = Math.Clamp((int)Math.Ceiling(WorldLengthToScreen(length) / 2), 8, 1024);
            return Enumerable.Range(0, steps + 1).Select(step => CubicPoint(segment.Start,
                segment.Control1, segment.Control2, segment.End, step / (float)steps)).ToArray();
        }).ToArray();

    private ObjectArrowSelectionRegion ObjectArrowStrokeRegion(int objectIndex, PointF[][] contours, bool closed) =>
        new(objectIndex, ClipHighlightPolylines(objectIndex, Scene.GetVisiblePathSelectionPolylines(objectIndex, Frame, contours, closed), false),
            ObjectArrowPatternOrigin(contours));

    internal ObjectArrowStippleMask GetObjectArrowStippleMask()
    {
        if (SelectedObjects.Count == 0 || UsesOnlyImportedComponentBoxes || UsesOnlyBlockChunkBoxes)
            return new([], PointF.Empty);
        PrepareObjectArrowSelection();
        if (_objectArrowStippleMask is { } cached
            && (!_objectArrowStippleMaskHasStrokes || _objectArrowStippleMaskZoom == Zoom)) return cached;
        _objectArrowStippleMaskHasStrokes = false;
        const int precision = 4;
        var coverage = new PathsD();
        var left = float.PositiveInfinity;
        var top = float.PositiveInfinity;
        foreach (var fill in ObjectArrowSelectedFills())
        {
            var contours = new PathsD(fill.Contours.Where(contour => contour.Length >= 3)
                .Select(contour => new PathD(contour.Select(point => new PointD(point.X, point.Y)))));
            if (contours.Count == 0) continue;
            coverage.AddRange(Clipper.Union(contours, new PathsD(), FillRule.EvenOdd, precision));
            left = Math.Min(left, fill.PatternOrigin.X);
            top = Math.Min(top, fill.PatternOrigin.Y);
        }
        foreach (var stroke in ObjectArrowSelectedStrokes())
        {
            _objectArrowStippleMaskHasStrokes = true;
            var contours = new PathsD(stroke.Contours.Where(contour => contour.Length > 0)
                .Select(contour => new PathD(contour.Select(point => new PointD(point.X, point.Y)))));
            if (contours.Count == 0) continue;
            var radius = Math.Max(ScreenLengthToWorld(1), Scene.Stroke[stroke.ObjectIndex]) * 0.5d;
            coverage.AddRange(Clipper.InflatePaths(contours, radius, JoinType.Round, EndType.Round,
                precision: precision, arcTolerance: Math.Max(0.0001, ScreenLengthToWorld(0.1f))));
            left = Math.Min(left, stroke.PatternOrigin.X);
            top = Math.Min(top, stroke.PatternOrigin.Y);
        }
        var union = coverage.Count == 0 ? coverage
            : Clipper.Union(coverage, new PathsD(), FillRule.NonZero, precision);
        var mask = new ObjectArrowStippleMask(
            union.Select(contour => contour.Select(point => new PointF((float)point.x, (float)point.y)).ToArray()).ToArray(),
            float.IsFinite(left) && float.IsFinite(top) ? new PointF(left, top) : PointF.Empty);
        _objectArrowStippleMask = mask;
        _objectArrowStippleMaskZoom = Zoom;
        return mask;
    }

    internal void ConfigureSelectionArrows(SelectionArrowSettings settings, bool objectSelection,
        bool suppressGeometryFeedback = false)
    {
        settings = settings.Normalized();
        var suppress = objectSelection && suppressGeometryFeedback;
        if (SelectionArrows == settings && ObjectSelectionMode == objectSelection
            && SelectionFeedbackSuppressed == suppress) return;
        var clearsMoveFeedback = ObjectSelectionMode != objectSelection && SelectionMoveFeedbackActive;
        if (ObjectSelectionMode != objectSelection) ClearSelectionFillDragFront(invalidate: false);
        SelectionArrows = settings;
        ObjectSelectionMode = objectSelection;
        SelectionFeedbackSuppressed = suppress;
        if (clearsMoveFeedback) Invalidate();
        else InvalidateOverlay();
    }

    internal PointF[][] GetObjectArrowSelectionContours(int objectIndex)
    {
        if (TryGetBlockChunkSelectionGroup(objectIndex, out var group))
        {
            EnsureBlockChunkSelectionBoxes();
            return _blockChunkSelectionBoxes.TryGetValue(group, out var box) && box.Representative == objectIndex
                ? BoundsSelectionContour(box.Bounds) : [];
        }
        if (TryGetTranslatedBitmapMoveOutline(objectIndex, out var translated)) return translated;
        if (SelectionComponent(objectIndex) > 0)
        {
            // The component is one selectable unit: only its first selected object draws the
            // shared box, so the whole component keeps a single rectangular outline.
            if (!IsImportedComponentSelectionRepresentative(objectIndex)) return [];
            var component = SelectionComponent(objectIndex);
            var componentBounds = GetImportedSelectionMemberBounds(objectIndex);
            foreach (var index in SelectedObjects)
                if ((uint)index < Scene.ObjectCount && index != objectIndex
                    && SelectionComponent(index) == component
                    && Scene.IsObjectActive(index, Frame))
                    componentBounds = RectangleF.Union(componentBounds, GetImportedSelectionMemberBounds(index));
            return BoundsSelectionContour(componentBounds);
        }

        var contours = GetObjectBoundaryContoursForRendering(Scene, objectIndex);
        var shape = Scene.ShapeKind[objectIndex];
        return ClipHighlightPolylines(objectIndex, contours,
            closed: shape is not (ShapeKind.Line or ShapeKind.Freeform));
    }

    internal bool TryGetObjectArrowSelectionBounds(out RectangleF bounds)
    {
        bounds = DrawingObjectSelectionVisible ? DrawingObjectSelectionBounds : RectangleF.Empty;
        var initialized = DrawingObjectSelectionVisible;
        if (UsesOnlyBlockChunkBoxes)
        {
            foreach (var chunk in BlockChunkSelectionBoxes())
            {
                bounds = initialized ? RectangleF.Union(bounds, chunk) : chunk;
                initialized = true;
            }
            return initialized;
        }
        foreach (var objectIndex in SelectedObjects)
        {
            if ((uint)objectIndex >= Scene.ObjectCount || !Scene.IsObjectActive(objectIndex, Frame)) continue;
            var decorateVector = Scene.ShapeKind[objectIndex] != ShapeKind.Bitmap
                && (SelectionArrows.ShowCornerMarks || SelectionArrows.ShowSelectionLabel);
            if (!decorateVector && !ObjectArrowUsesBounds(objectIndex)) continue;
            var objectBounds = SelectionComponent(objectIndex) > 0
                ? GetImportedSelectionMemberBounds(objectIndex)
                : Scene.GetObjectWorldBounds(objectIndex);
            if (!float.IsFinite(objectBounds.X) || !float.IsFinite(objectBounds.Y)
                || !float.IsFinite(objectBounds.Width) || !float.IsFinite(objectBounds.Height)) continue;
            bounds = initialized ? RectangleF.Union(bounds, objectBounds) : objectBounds;
            initialized = true;
        }
        return initialized;
    }

    internal string ObjectArrowSelectionLabel => GetBlockChunkSelectionLabel() ?? (DrawingObjectSelectionVisible
        ? UiLocalization.T("Symbol selection")
        : SelectedObjects.Count == 1 ? UiLocalization.T("Object selection")
        : string.Format(UiLocalization.T("{0} selected objects"), SelectedObjects.Count));

    internal static (PointF Start, PointF Corner, PointF End)[] ObjectArrowCornerMarks(RectangleF bounds, float dpiScale)
    {
        bounds.Inflate(5f * dpiScale, 5f * dpiScale);
        var length = Math.Min(12f * dpiScale, Math.Min(bounds.Width, bounds.Height) * 0.35f);
        return
        [
            (new(bounds.Left + length, bounds.Top), new(bounds.Left, bounds.Top), new(bounds.Left, bounds.Top + length)),
            (new(bounds.Right - length, bounds.Top), new(bounds.Right, bounds.Top), new(bounds.Right, bounds.Top + length)),
            (new(bounds.Left + length, bounds.Bottom), new(bounds.Left, bounds.Bottom), new(bounds.Left, bounds.Bottom - length)),
            (new(bounds.Right - length, bounds.Bottom), new(bounds.Right, bounds.Bottom), new(bounds.Right, bounds.Bottom - length))
        ];
    }

    private void DrawObjectArrowStipple(Graphics graphics)
    {
        PrepareSelectedOutlineOccluders();
        var mask = GetObjectArrowStippleMask();
        if (mask.Contours.Length == 0) return;
        using var tile = ObjectSelectionPattern.AcquireBitmap();
        using var stipple = new TextureBrush(tile.Bitmap, WrapMode.Tile);
        var preview = graphics.Save();
        try
        {
            var offset = SelectionDragPreviewOffset;
            graphics.TranslateTransform(WorldLengthToScreen(1) * offset.X, WorldLengthToScreen(1) * offset.Y);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            var origin = WorldToScreen(mask.PatternOrigin);
            using var patternTransform = new Matrix(1, 0, 0, 1, origin.X, origin.Y);
            stipple.Transform = patternTransform;
            using var path = new GraphicsPath(FillMode.Alternate);
            foreach (var contour in mask.Contours)
                if (contour.Length >= 3) path.AddPolygon(contour.Select(WorldToScreen).ToArray());
            graphics.FillPath(stipple, path);
        }
        finally { graphics.Restore(preview); }
    }

    private void DrawObjectArrowSelection(Graphics graphics)
    {
        if (SelectionFeedbackSuppressed || (SelectedObjects.Count == 0 && !DrawingObjectSelectionVisible)) return;
        var previousMode = graphics.SmoothingMode;
        var previousInterpolation = graphics.InterpolationMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        try
        {
            using var outline = new Pen(Theme.Accent, SelectionArrows.OutlineWidth * DeviceDpi / 96f);
            if (UsesOnlyBlockChunkBoxes)
            {
                foreach (var chunk in BlockChunkSelectionBoxes())
                {
                    var (topLeft, topRight, bottomRight, bottomLeft) = BlockChunkScreenCorners(chunk);
                    graphics.DrawLines(outline, [topLeft, topRight, bottomRight, bottomLeft, topLeft]);
                }
                DrawAdornments(outline);
                return;
            }
            DrawObjectArrowStipple(graphics);
            foreach (var objectIndex in SelectedObjects)
            {
                if ((uint)objectIndex >= Scene.ObjectCount || !Scene.IsObjectActive(objectIndex, Frame)) continue;
                if (!ObjectArrowUsesBounds(objectIndex)) continue;
                foreach (var contour in GetObjectArrowSelectionContours(objectIndex))
                {
                    if (contour.Length > 1) graphics.DrawLines(outline, contour.Select(WorldToScreen).ToArray());
                    else if (contour.Length == 1)
                    {
                        var point = WorldToScreen(contour[0]);
                        using var dot = new SolidBrush(outline.Color);
                        graphics.FillEllipse(dot, point.X - 2, point.Y - 2, 4, 4);
                    }
                }
            }
            DrawAdornments(outline);
        }
        finally
        {
            graphics.SmoothingMode = previousMode;
            graphics.InterpolationMode = previousInterpolation;
        }

        void DrawAdornments(Pen outline)
        {
            if (!DrawingObjectSelectionVisible && !SelectionArrows.ShowCornerMarks
                && !SelectionArrows.ShowSelectionLabel) return;
            if (!TryGetObjectArrowSelectionBounds(out var bounds)) return;
            var screen = WorldToScreenBounds(bounds);
            if (DrawingObjectSelectionVisible)
            {
                if (DrawingObjectSelectionContours.Length > 0)
                    DrawComponentSelectionContours(graphics, DrawingObjectSelectionContours, outline);
                else
                    foreach (var frame in InstanceSelectionFrames)
                    {
                        var box = WorldToScreenBounds(frame);
                        graphics.DrawRectangle(outline, box.X, box.Y, box.Width, box.Height);
                    }
            }
            DrawBoxDecorations(graphics, screen, outline);
        }
    }

    private void DrawBoxDecorations(Graphics graphics, RectangleF screen, Pen outline)
    {
        if (SelectionArrows.ShowCornerMarks)
        {
            foreach (var mark in ObjectArrowCornerMarks(screen, DeviceDpi / 96f))
                graphics.DrawLines(outline, [mark.Start, mark.Corner, mark.End]);
        }
        if (SelectionArrows.ShowSelectionLabel)
        {
            var text = ObjectArrowSelectionLabel;
            var size = TextRenderer.MeasureText(text, Font, new Size(Math.Max(1, Width - 20), Font.Height + 8),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            var label = new Rectangle((int)Math.Clamp(screen.Left, 2, Math.Max(2, Width - size.Width - 12)),
                (int)Math.Max(2, screen.Top - size.Height - 13), size.Width + 10, size.Height + 4);
            using var background = new SolidBrush(Theme.Panel);
            graphics.FillRectangle(background, label);
            TextRenderer.DrawText(graphics, text, Font, Rectangle.Inflate(label, -5, -2), Theme.Accent,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }
}
