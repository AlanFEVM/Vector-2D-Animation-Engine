using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using GdiColor = System.Drawing.Color;
using GdiPointF = System.Drawing.PointF;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private const int MaxSelectionOutlines = 512;
    private float _selectionHighlightPulse = 0.5f;

    private bool _simpleSelectionHighlightEnabled;

    private void DrawSelection(StageControl stage)
    {
        if (stage.TryGetVectorSelectionBoxes(out var boxes))
        {
            if (stage.ShowSymbolPartStipple) DrawObjectArrowStipple(stage);
            var outline = BrushFor(Theme.Accent.ToArgb());
            var width = stage.SelectionArrows.OutlineWidth * stage.DeviceDpi / 96f;
            foreach (var box in boxes)
                _target!.DrawRectangle(Rect(box.X, box.Y, box.Width, box.Height), outline, width);
            if (stage.UsesObjectSelectionOverlay && boxes.Count > 0)
                DrawBoxDecorations(stage, boxes[^1], outline, width);
            if (stage.TransformMode || stage.DistortMode)
            {
                DrawTransformOverlay(stage);
                DrawDistortOverlay(stage);
            }
            else if (!stage.UsesObjectSelectionOverlay)
            {
                if (stage.PenPathHandlesVisible)
                {
                    foreach (var index in stage.SelectedPenHandleObjects().Take(MaxSelectionOutlines))
                        DrawBezierHandles(stage, index);
                }
                else if (stage.IsValidEditableBezierHit(stage.SelectedElement)) DrawBezierHandles(stage, stage.SelectedElement);
                if ((uint)stage.SelectedObject < stage.Scene.ObjectCount
                    && stage.Scene.ShapeKind[stage.SelectedObject] == ShapeKind.Text
                    && stage.TextAreaResizeHandlesVisible(stage.SelectedObject))
                    DrawTextAreaOverlay(stage, stage.SelectedObject, true);
                DrawHoveredLineControls(stage);
            }
            return;
        }
        if (stage.BlockChunkDragActive && !stage.SelectionFeedbackSuppressed)
        {
            if (stage.UsesObjectSelectionOverlay)
            {
                DrawObjectArrowSelection(stage);
                return;
            }
            _simpleSelectionHighlightEnabled = stage.SimpleSelectionHighlightEnabled;
            _selectionHighlightPulse = stage.SelectionHighlightPulse;
            foreach (var bounds in stage.BlockChunkSelectionBoxes()) DrawSelectionBoundsRect(stage, bounds);
            DrawDrawingObjectSelectionOverlay(stage);
            DrawTransformOverlay(stage);
            DrawDistortOverlay(stage);
            return;
        }
        if (TryDrawCachedSelection(stage))
        {
            if (stage.UsesObjectSelectionOverlay) DrawObjectArrowAdornments(stage);
            return;
        }
        DrawSelectionCore(stage);
    }

    private void DrawSelectionCore(StageControl stage)
    {
        if (stage.SelectionFeedbackSuppressed) return;
        if (stage.UsesObjectSelectionOverlay)
        {
            DrawObjectArrowSelection(stage);
            return;
        }
        if ((stage.SelectedObject < 0 || stage.SelectedObject >= stage.Scene.ObjectCount)
            && stage.SelectedObjects.Count == 0
            && !HasHoveredLine(stage)
            && !stage.DrawingObjectSelectionVisible)
        {
            ClearSelectionElementGeometry();
            _mergedSelectionActive = false;
            _mergedSelectionObjects.Clear();
            return;
        }

        _simpleSelectionHighlightEnabled = stage.SimpleSelectionHighlightEnabled;
        _selectionHighlightPulse = stage.SelectionHighlightPulse;
        PrepareSelectionElementGeometry(stage);
        if (stage.HasPotentialHighlightOccluder) stage.PrepareSelectedOutlineOccluders();
        else stage.Scene.ClearSelectionOccluderCandidates();
        _mergedSelectionObjects.Clear();
        if (stage.SelectedElements.Count >= MergedSelectionOutlineThreshold)
        {
            foreach (var hit in stage.SelectedElements)
            {
                if ((uint)hit.Key.ObjectIndex < stage.Scene.ObjectCount) _mergedSelectionObjects.Add(hit.Key.ObjectIndex);
            }
        }
        else if (stage.SelectedObjects.Count >= MergedSelectionOutlineThreshold)
        {
            foreach (var index in stage.SelectedObjects)
            {
                if ((uint)index < stage.Scene.ObjectCount) _mergedSelectionObjects.Add(index);
            }
        }

        _mergedSelectionActive = stage.SelectedObjects.Count >= MergedSelectionOutlineThreshold
            || _mergedSelectionObjects.Count >= MergedSelectionOutlineThreshold;
        ResetMergedSelectionBuilders();

        if (stage.SelectedElements.Count > 0)
        {
            var selectionTransform = _target!.Transform;
            try
            {
                if (stage.SelectionDragPreviewActive && !_recordingSelectionCommands)
                {
                    var offset = stage.WorldOffsetToScreen(stage.SelectionDragPreviewOffset);
                    _target.Transform = selectionTransform * Matrix3x2.CreateTranslation(
                        offset.X,
                        offset.Y);
                }
                foreach (var objectIndex in stage.SelectedElements
                             .Where(hit => (uint)hit.Key.ObjectIndex < stage.Scene.ObjectCount
                                 && hit.Key.Kind == DrawingElementKind.Stroke
                                 && stage.Scene.ShapeKind[hit.Key.ObjectIndex] == ShapeKind.Line
                                 && stage.Scene.IsObjectActive(hit.Key.ObjectIndex, stage.Frame))
                             .Select(hit => hit.Key.ObjectIndex)
                             .Distinct()
                             .Take(_mergedSelectionActive ? 8 : MaxSelectionOutlines))
                {
                    DrawBezierSelectionContext(stage, objectIndex);
                }

                var drawnElements = 0;
                foreach (var hit in stage.SelectedElements)
                {
                    if ((uint)hit.Key.ObjectIndex >= stage.Scene.ObjectCount
                        || hit.Key == stage.SelectedElement.Key
                        || stage.SuppressFillEdgeBezierSelectionOutline(hit.Key.ObjectIndex)
                        || stage.SelectionComponent(hit.Key.ObjectIndex) > 0
                        || !stage.Scene.IsObjectActive(hit.Key.ObjectIndex, stage.Frame))
                    {
                        continue;
                    }

                    if (_mergedSelectionActive)
                    {
                        if (TryAppendMergedElementOutline(stage, hit))
                        {
                            drawnElements++;
                            if (drawnElements >= MaxSelectionOutlines) break;
                            continue;
                        }

                        if (!TryConsumeMergedSelectionFallback())
                        {
                            // The merged overlay already represents the whole selection;
                            // stop paying per-element drawing once the fallback budget is
                            // exhausted instead of degrading the frame.
                            drawnElements++;
                            if (drawnElements >= MaxSelectionOutlines) break;
                            continue;
                        }
                    }

                    DrawElementSelectionOutline(stage, hit, primary: false);
                    drawnElements++;
                    if (drawnElements >= MaxSelectionOutlines) break;
                }

                if (_mergedSelectionActive) DrawMergedSelectionGeometry(stage);
                DrawImportedComponentSelectionBoxes(stage);

                var primaryElement = stage.SelectedElement;
                if (primaryElement.IsValid
                    && (uint)primaryElement.Key.ObjectIndex < stage.Scene.ObjectCount
                    && !stage.SuppressFillEdgeBezierSelectionOutline(primaryElement.Key.ObjectIndex)
                    && stage.SelectionComponent(primaryElement.Key.ObjectIndex) == 0
                    && stage.Scene.IsObjectActive(primaryElement.Key.ObjectIndex, stage.Frame))
                {
                    DrawElementSelectionOutline(stage, primaryElement, primary: true);
                    if (stage.PenPathHandlesVisible && !(stage.TransformMode || stage.DistortMode))
                    {
                        foreach (var objectIndex in stage.SelectedElements
                                     .Where(hit => hit.Key.Kind == DrawingElementKind.Stroke
                                         && (uint)hit.Key.ObjectIndex < stage.Scene.ObjectCount
                                         && stage.Scene.ShapeKind[hit.Key.ObjectIndex] == ShapeKind.Line
                                         && stage.Scene.IsObjectActive(hit.Key.ObjectIndex, stage.Frame))
                                     .Select(hit => hit.Key.ObjectIndex)
                                     .Distinct()
                                     .Take(MaxSelectionOutlines))
                        {
                            DrawBezierHandles(stage, objectIndex);
                        }
                    }
                    else if (stage.IsValidEditableBezierHit(primaryElement))
                    {
                        if (!(stage.TransformMode || stage.DistortMode)) DrawBezierHandles(stage, primaryElement);
                    }
                }
            }
            finally
            {
                _target.Transform = selectionTransform;
            }

            DrawDrawingObjectSelectionOverlay(stage);
            DrawTransformOverlay(stage);
            DrawDistortOverlay(stage);
            DrawHoveredLineControls(stage);
            return;
        }

        var drawn = 0;
        foreach (var index in stage.SelectedObjects)
        {
            if (index == stage.SelectedObject || index < 0 || index >= stage.Scene.ObjectCount) continue;
            if (stage.SelectionComponent(index) > 0 || stage.IsBlockChunkSelectionMember(index)) continue;
            if (stage.SuppressFillEdgeBezierSelectionOutline(index)) continue;
            if (HasSelectedBoundaryElementFor(stage, index)) continue;
            if (!stage.Scene.IsObjectActive(index, stage.Frame)) continue;
            if (_mergedSelectionActive)
            {
                var shape = stage.Scene.ShapeKind.Length > index ? stage.Scene.ShapeKind[index] : ShapeKind.Rectangle;
                if (TryAppendMergedObjectOutline(stage, index, shape))
                {
                    drawn++;
                    if (drawn >= MaxSelectionOutlines) break;
                    continue;
                }

                if (!TryConsumeMergedSelectionFallback())
                {
                    drawn++;
                    if (drawn >= MaxSelectionOutlines) break;
                    continue;
                }
            }

            DrawSelectionOutline(stage, index, primary: false);
            drawn++;
            if (drawn >= MaxSelectionOutlines) break;
        }

        if (_mergedSelectionActive) DrawMergedSelectionGeometry(stage);
        DrawImportedComponentSelectionBoxes(stage);

        var primary = stage.SelectedObject;
        if (primary >= 0
            && primary < stage.Scene.ObjectCount
            && !stage.SuppressFillEdgeBezierSelectionOutline(primary)
            && !HasSelectedBoundaryElementFor(stage, primary)
            && stage.SelectionComponent(primary) == 0
            && !stage.IsBlockChunkSelectionMember(primary)
            && stage.Scene.IsObjectActive(primary, stage.Frame))
        {
            DrawSelectionOutline(stage, primary, primary: true);
        }

        DrawDrawingObjectSelectionOverlay(stage);
        DrawTransformOverlay(stage);
        DrawDistortOverlay(stage);
        DrawHoveredLineControls(stage);
    }

    private void DrawSelectionOutline(StageControl stage, int i, bool primary)
    {
        DrawOccludedSelection(stage, i, () => DrawSelectionOutlineCore(stage, i, primary));
    }

    private void DrawOccludedSelection(StageControl stage, int objectIndex, Action draw)
    {
        var contours = stage.GetHighlightOcclusionContours(objectIndex,
            local: !stage.UsesReferenceProjection && !stage.RendersReferenceProjection
                && !stage.HasDistortPreview && !stage.Scene.HasNonBitmapDistortions);
        if (contours.Length == 0) { draw(); return; }
        using var mask = SelectionMoveMask(stage, contours, outside: true);
        DrawSelectionMoveOpacity(1, mask, draw);
    }

    private void DrawSelectionOutlineCore(StageControl stage, int i, bool primary)
    {
        var shape = stage.Scene.ShapeKind.Length > i ? stage.Scene.ShapeKind[i] : ShapeKind.Rectangle;
        // Imported component artwork is drawn once per component by the selection box pass,
        // so an individual part never contributes a contour of its own.
        if (stage.SelectionComponent(i) > 0) return;
        if (stage.Scene.TryGetBitmapObjectData(i, out var bitmap) && bitmap.IsBrokenApart)
        {
            foreach (var contour in stage.Scene.GetDistortedObjectBoundaryContours(i))
                DrawSelectionPolyline(CloseSelectionPolyline(contour.Select(point => WorldToVector(stage, point)).ToArray()),
                    primary, stage.SelectionHighlightForObject(i, SelectionHighlightKind.Fill));
            return;
        }
        if (stage.Scene.TryGetObjectDistortionsView(i, out _))
        {
            var highlightKind = stage.SelectionHighlightForObject(i, SelectionHighlightKind.Fill);
            foreach (var contour in stage.Scene.GetDistortedObjectBoundaryContours(i))
            {
                var points = contour.Select(point => WorldToVector(stage, point)).ToArray();
                if (points.Length == 1) DrawSelectionDot(points[0], primary, highlightKind);
                else if (points.Length > 1)
                {
                    DrawSelectionPolyline(
                        points.Length >= 3 ? CloseSelectionPolyline(points) : points,
                        primary,
                        highlightKind);
                }
            }
            return;
        }

        if (shape == ShapeKind.Text)
        {
            if (stage.TextAreaOverlayVisible(i))
            {
                DrawTextAreaOverlay(stage, i, primary && stage.TextAreaResizeHandlesVisible(i));
            }
            return;
        }
        if (shape == ShapeKind.Line)
        {
            if (primary && !(stage.TransformMode || stage.DistortMode)) DrawBezierGuides(stage, i);
            else DrawBezierOutline(stage, i, primary);
            return;
        }

        if (shape == ShapeKind.MixingStroke)
        {
            foreach (var vectors in GetMixingStrokeSelectionContours(stage, i))
            {
                if (vectors.Length == 1)
                {
                    DrawSelectionDot(vectors[0], primary, SelectionHighlightKind.Fill);
                }
                else if (vectors.Length > 1)
                {
                    DrawSelectionPolyline(vectors, primary, SelectionHighlightKind.Fill);
                }
            }
            return;
        }

        if (IsFreehandShape(shape))
        {
            var world = stage.Scene.GetShapeBoundary(i);
            var highlightKind = stage.SelectionHighlightForObject(i, StageControl.SelectionHighlightForShape(shape));
            if (world.Length == 1 && stage.Scene.IsSelectionPointExposed(i, world[0], stage.Frame, strokePass: true))
                DrawSelectionDot(WorldToVector(stage, world[0]), primary, highlightKind);
            foreach (var contour in stage.Scene.GetVisiblePathSelectionPolylines(i, stage.Frame, [world], closed: false))
                DrawSelectionPolyline(contour.Select(point => WorldToVector(stage, point)).ToArray(), primary, highlightKind);

            return;
        }

        if (shape == ShapeKind.Path)
        {
            if (stage.Scene.TryGetPathWorldContours(i, out var contours))
            {
                var highlightKind = stage.SelectionHighlightForObject(i, SelectionHighlightKind.Fill);
                foreach (var contour in stage.Scene.GetVisiblePathSelectionPolylines(i, stage.Frame, contours))
                {
                    var points = contour.Select(point => WorldToVector(stage, point)).ToArray();
                    if (points.Length >= 2)
                        DrawSelectionPolyline(points, primary, highlightKind);
                }
            }
            return;
        }

        // Fill-type objects: rectangular bounding box (consistent with instance & 3D views).
        DrawSelectionBoundsRect(stage, i);

        if (!primary || shape is ShapeKind.Path or ShapeKind.Text || stage.TransformMode || stage.DistortMode) return;
        foreach (var handle in BoundaryHandles()) DrawHandle(WorldToVector(stage, stage.GetBoundaryHandleWorldPoint(i, handle)), BrushFor(GdiColor.FromArgb(255, 255, 240, 168).ToArgb()), 9);
    }

    private static Vector2[][] GetMixingStrokeSelectionContours(StageControl stage, int objectIndex)
    {
        return stage.GetMixingStrokeScreenContours(stage.Scene, objectIndex)
            .Select(contour => contour.Select(ToVector).ToArray())
            .ToArray();
    }

    private static bool TryGetSelectionWorldContours(VectorScene scene, int objectIndex, ShapeKind shape, out GdiPointF[][] contours)
    {
        if (shape == ShapeKind.Text) return scene.TryGetTextWorldContours(objectIndex, out contours);
        contours = Array.Empty<GdiPointF[]>();
        return false;
    }

    private void DrawElementSelectionOutline(StageControl stage, DrawingElementHit hit, bool primary)
    {
        DrawOccludedSelection(stage, hit.Key.ObjectIndex, () => DrawElementSelectionOutlineCore(stage, hit, primary));
    }

    private void DrawElementSelectionOutlineCore(StageControl stage, DrawingElementHit hit, bool primary)
    {
        var objectIndex = hit.Key.ObjectIndex;
        var shape = stage.Scene.ShapeKind[objectIndex];
        // A part of imported component artwork highlights the component's shared box, which
        // the selection box pass draws once for the whole component.
        if (stage.SelectionComponent(objectIndex) > 0) return;
        if (TryDrawCachedElementSelection(stage, hit, primary)) return;
        if (hit.Key.Kind == DrawingElementKind.BoundaryStroke
            && DrawPresentedEditableBezierSelection(stage, hit, primary))
        {
            return;
        }

        if (stage.Scene.TryGetObjectDistortions(objectIndex, out _))
        {
            var highlightKind = stage.SelectionHighlightForObject(objectIndex, SelectionHighlightKind.Fill);
            foreach (var contour in stage.Scene.GetDistortedObjectBoundaryContours(objectIndex))
            {
                var points = contour.Select(point => WorldToVector(stage, point)).ToArray();
                if (points.Length == 1) DrawSelectionDot(points[0], primary, highlightKind);
                else if (points.Length > 1)
                {
                    DrawSelectionPolyline(
                        points.Length >= 3 ? CloseSelectionPolyline(points) : points,
                        primary,
                        highlightKind);
                }
            }
            return;
        }

        if (hit.Key.Kind == DrawingElementKind.Stroke)
        {
            if (shape == ShapeKind.Line)
            {
                DrawBezierGuides(stage, objectIndex, hit.StartT, hit.EndT, primary);
                return;
            }

            var world = stage.GetSelectedStrokePartPoints(hit);
            var highlightKind = stage.SelectionHighlightForObject(objectIndex, SelectionHighlightKind.Stroke);
            if (world.Length == 1 && stage.Scene.IsSelectionPointExposed(objectIndex, world[0], stage.Frame, strokePass: true))
                DrawSelectionDot(WorldToVector(stage, world[0]), primary, highlightKind);
            foreach (var contour in stage.Scene.GetVisiblePathSelectionPolylines(objectIndex, stage.Frame, [world], closed: false))
                DrawSelectionPolyline(contour.Select(point => WorldToVector(stage, point)).ToArray(), primary, highlightKind);
            if (world.Length == 0) TryDrawSelectionBoundsRect(stage, objectIndex);
        }

        if (hit.Key.Kind == DrawingElementKind.Fill)
        {
            // Primitive closed shapes use the same rectangular bounding box as whole-object
            // selection instead of a contour hugging the shape.
            if (TryDrawSelectionBoundsRect(stage, objectIndex)) return;
            foreach (var contour in shape == ShapeKind.Path
                ? stage.Scene.GetVisiblePathSelectionPolylines(objectIndex, stage.Frame, stage.GetSelectedFillPartContours(hit))
                : stage.GetSelectedFillPartContours(hit))
            {
                var points = contour.Select(point => WorldToVector(stage, point)).ToArray();
                if (points.Length >= 2) DrawSelectionPolyline(shape == ShapeKind.Path ? points : CloseSelectionPolyline(points), primary,
                    shape == ShapeKind.Path ? SelectionHighlightKind.Fill : SelectionHighlightKind.Fill);
            }

            return;
        }

        if (hit.Key.Kind == DrawingElementKind.BoundaryStroke)
        {
            var points = stage.GetSelectedBoundaryPartPoints(hit)
                .Select(point => WorldToVector(stage, point))
                .ToArray();
            if (points.Length > 1)
            {
                DrawSelectionPolyline(points, primary, SelectionHighlightKind.Stroke);
                DrawSelectionDot(points[0], primary, SelectionHighlightKind.Stroke);
                DrawSelectionDot(points[points.Length - 1], primary, SelectionHighlightKind.Stroke);
                return;
            }
            if (TryDrawSelectionBoundsRect(stage, objectIndex)) return;
        }
    }

    private static bool IsFullElementRange(DrawingElementHit hit) =>
        hit.StartT <= DrawingTopologyRules.UnitIntersectionTolerance
        && hit.EndT >= 1f - DrawingTopologyRules.UnitIntersectionTolerance;

    // When a boundary-stroke element is selected, the orange stroke-path outline replaces
    // the whole-object fill selection box for that object.
    private static bool HasSelectedBoundaryElementFor(StageControl stage, int objectIndex) =>
        stage.SelectedElements.Any(hit =>
            hit.Key.ObjectIndex == objectIndex
            && hit.Key.Kind == DrawingElementKind.BoundaryStroke);

    private bool DrawPresentedEditableBezierSelection(
        StageControl stage,
        DrawingElementHit hit,
        bool primary)
    {
        var segments = stage.GetPresentedEditableBezierWorldSegments(hit);
        if (segments.Length == 0) return false;

        using var path = _factory!.CreatePathGeometry();
        using (var sink = path.Open())
        {
            foreach (var segment in segments)
            {
                var start = WorldToVector(stage, segment.Start);
                var control1 = WorldToVector(stage, segment.Control1);
                var control2 = WorldToVector(stage, segment.Control2);
                var end = WorldToVector(stage, segment.End);
                sink.BeginFigure(start, FigureBegin.Hollow);
                sink.AddBezier(new BezierSegment(in control1, in control2, in end));
                sink.EndFigure(FigureEnd.Open);
            }
            sink.Close();
        }

        stage.Scene.TryGetLinePartEndpointStyles(
            hit.Key,
            stage.Frame,
            out var startStyle,
            out var endStyle);
        DrawSelectionGeometry(path, primary, startStyle, endStyle, stage.SelectionHighlightForObject(hit.Key.ObjectIndex));
        return true;
    }

    private void DrawBezierOutline(StageControl stage, int i, bool primary)
    {
        var startStyle = stage.Scene.GetLineEndpointStyle(i, startEndpoint: true);
        var endStyle = stage.Scene.GetLineEndpointStyle(i, startEndpoint: false);
        if (stage.Scene.IsLineStraight(i))
        {
            var points = GetBezierScreenPoints(stage, i);
            DrawSelectionLine(points.Start, points.End, primary, startStyle, endStyle, stage.SelectionHighlightForObject(i));
        }
        else
        {
            DrawCachedLineSelectionGeometry(stage, i, primary, startStyle, endStyle);
        }
    }

    private void DrawBezierGuides(StageControl stage, int i)
    {
        var startStyle = stage.Scene.GetLineEndpointStyle(i, startEndpoint: true);
        var endStyle = stage.Scene.GetLineEndpointStyle(i, startEndpoint: false);
        var hit = new DrawingElementHit(
            new DrawingElementKey(i, DrawingElementKind.Stroke, 0),
            0,
            0,
            1);
        var segments = stage.GetPresentedEditableBezierWorldSegments(hit);
        if (segments.Length == 0) return;
        using (var path = _factory!.CreatePathGeometry())
        using (var sink = path.Open())
        {
            foreach (var segment in segments)
            {
                var start = WorldToVector(stage, segment.Start);
                var control1 = WorldToVector(stage, segment.Control1);
                var control2 = WorldToVector(stage, segment.Control2);
                var end = WorldToVector(stage, segment.End);
                sink.BeginFigure(start, FigureBegin.Hollow);
                sink.AddBezier(new BezierSegment(in control1, in control2, in end));
                sink.EndFigure(FigureEnd.Open);
            }
            sink.Close();
            DrawSelectionGeometry(path, primary: true, startStyle, endStyle, stage.SelectionHighlightForObject(i));
        }

        if (stage.Scene.IsQuadraticLine(i))
        {
            DrawLineQuadraticHandles(stage, i);
            return;
        }
        foreach (var segment in segments)
        {
            DrawBezierHandles(
                WorldToVector(stage, segment.Start),
                WorldToVector(stage, segment.Control1),
                WorldToVector(stage, segment.Control2),
                WorldToVector(stage, segment.End));
        }
    }

    private void DrawBezierHandles(StageControl stage, int i)
    {
        if (stage.Scene.IsQuadraticLine(i))
        {
            DrawLineQuadraticHandles(stage, i);
            return;
        }

        var (start, control1, control2, end) = GetBezierScreenPoints(stage, i);
        DrawBezierHandles(start, control1, control2, end, stage.ShouldShowLineControlHandles(i));
    }

    private void DrawBezierHandles(StageControl stage, DrawingElementHit hit)
    {
        if (stage.Scene.IsQuadraticLine(hit.Key.ObjectIndex))
        {
            DrawLineQuadraticHandles(stage, hit.Key.ObjectIndex);
            return;
        }

        var segments = stage.GetPresentedEditableBezierWorldSegments(hit);
        if (segments.Length == 0) return;
        if ((uint)hit.PresentedBezierSegmentIndex < segments.Length)
        {
            var selected = segments[hit.PresentedBezierSegmentIndex];
            DrawBezierHandles(
                WorldToVector(stage, selected.Start),
                WorldToVector(stage, selected.Control1),
                WorldToVector(stage, selected.Control2),
                WorldToVector(stage, selected.End),
                stage.ShouldShowEditableSegmentControlHandles(hit, selected.Start, selected.Control1, selected.Control2, selected.End));
            return;
        }

        foreach (var segment in segments)
        {
            DrawBezierHandles(
                WorldToVector(stage, segment.Start),
                WorldToVector(stage, segment.Control1),
                WorldToVector(stage, segment.Control2),
                WorldToVector(stage, segment.End),
                stage.ShouldShowEditableSegmentControlHandles(hit, segment.Start, segment.Control1, segment.Control2, segment.End));
        }
    }

    private void DrawLineQuadraticHandles(StageControl stage, int i)
    {
        if (!stage.Scene.TryGetLineQuadraticControl(i, out var q)
            || !stage.Scene.TryGetLineEndpoint(i, startEndpoint: true, out var start)
            || !stage.Scene.TryGetLineEndpoint(i, startEndpoint: false, out var end))
        {
            return;
        }

        var s = WorldToVector(stage, start);
        var e = WorldToVector(stage, end);
        var c = WorldToVector(stage, q);
        var endpointBrush = BrushFor(GdiColor.FromArgb(255, 255, 240, 168).ToArgb());
        var guide = BrushFor(GdiColor.FromArgb(190, 112, 204, 255).ToArgb());
        if (stage.ShouldShowLineControlHandles(i))
        {
            _target!.DrawLine(s, c, guide, 1);
            _target.DrawLine(e, c, guide, 1);
            DrawHandle(c, BrushFor(GdiColor.FromArgb(255, 112, 204, 255).ToArgb()), 9);
        }

        DrawHandle(s, endpointBrush, 7);
        DrawHandle(e, endpointBrush, 7);
    }

    private void DrawHoveredLineControls(StageControl stage)
    {
        var hit = stage.HoveredLineElement;
        if (!stage.ShouldDrawHoveredLineControls()) return;

        if (stage.Scene.IsQuadraticLine(hit.Key.ObjectIndex))
        {
            DrawLineQuadraticHandles(stage, hit.Key.ObjectIndex);
            return;
        }

        if (!TryGetEditableBezierScreenPoints(stage, hit, out var start, out var control1, out var control2, out var end)) return;
        var guide = BrushFor(GdiColor.FromArgb(120, 112, 204, 255).ToArgb());
        DrawHandle(start, BrushFor(GdiColor.FromArgb(210, 255, 240, 168).ToArgb()), 7);
        DrawHandle(end, BrushFor(GdiColor.FromArgb(210, 255, 240, 168).ToArgb()), 7);
        if (!stage.ShouldShowLineControlHandles(hit.Key.ObjectIndex)) return;
        _target!.DrawLine(start, control1, guide, 1);
        _target.DrawLine(end, control2, guide, 1);
        DrawHandle(control1, BrushFor(GdiColor.FromArgb(210, 112, 204, 255).ToArgb()), 9);
        DrawHandle(control2, BrushFor(GdiColor.FromArgb(210, 112, 204, 255).ToArgb()), 9);
    }

    private static bool HasHoveredLine(StageControl stage)
    {
        return stage.IsValidEditableBezierHit(stage.HoveredLineElement);
    }

    private void DrawBezierHandles(Vector2 start, Vector2 control1, Vector2 control2, Vector2 end, bool showControls = true)
    {
        var guide = BrushFor(GdiColor.FromArgb(190, 112, 204, 255).ToArgb());
        if (showControls)
        {
            _target!.DrawLine(start, control1, guide, 1);
            _target.DrawLine(end, control2, guide, 1);
            DrawHandle(control1, BrushFor(GdiColor.FromArgb(255, 112, 204, 255).ToArgb()), 9);
            DrawHandle(control2, BrushFor(GdiColor.FromArgb(255, 112, 204, 255).ToArgb()), 9);
        }

        DrawHandle(start, BrushFor(GdiColor.FromArgb(255, 255, 240, 168).ToArgb()), 7);
        DrawHandle(end, BrushFor(GdiColor.FromArgb(255, 255, 240, 168).ToArgb()), 7);
    }

    private void DrawTransformOverlay(StageControl stage)
    {
        if (!stage.TransformBoundsVisible) return;
        var geometry = stage.GetTransformOverlayScreenGeometry();
        var topLeft = ToVector(geometry.TopLeft);
        var topRight = ToVector(geometry.TopRight);
        var bottomRight = ToVector(geometry.BottomRight);
        var bottomLeft = ToVector(geometry.BottomLeft);
        var accent = BrushFor(GdiColor.FromArgb(255, 62, 157, 224).ToArgb());
        var surface = BrushFor(GdiColor.FromArgb(255, 250, 253, 255).ToArgb());
        const float keylineWidth = StageControl.TransformKeylineWidth;
        const float outlineWidth = StageControl.TransformOutlineWidth;
        _target!.DrawLine(topLeft, topRight, surface, keylineWidth);
        _target.DrawLine(topRight, bottomRight, surface, keylineWidth);
        _target.DrawLine(bottomRight, bottomLeft, surface, keylineWidth);
        _target.DrawLine(bottomLeft, topLeft, surface, keylineWidth);
        _target.DrawLine(topLeft, topRight, accent, outlineWidth);
        _target.DrawLine(topRight, bottomRight, accent, outlineWidth);
        _target.DrawLine(bottomRight, bottomLeft, accent, outlineWidth);
        _target.DrawLine(bottomLeft, topLeft, accent, outlineWidth);

        const float handleSize = StageControl.TransformResizeHandleSize;
        const float halfHandle = handleSize * 0.5f;
        foreach (var (_, point, _) in geometry.ResizeHandles)
        {
            var rect = Rect(point.X - halfHandle, point.Y - halfHandle, handleSize, handleSize);
            _target.FillRectangle(in rect, surface);
            _target.DrawRectangle(in rect, accent, outlineWidth);
        }

        if (stage.IsTransformFocusVisible(geometry))
        {
            var focus = ToVector(stage.TransformOverlayPointToScreen(stage.TransformFocus));
            _target.FillEllipse(new Ellipse(focus, 4, 4), surface);
            _target.DrawEllipse(new Ellipse(focus, 4, 4), accent, 1);
            _target.DrawLine(new Vector2(focus.X - 6, focus.Y), new Vector2(focus.X + 6, focus.Y), accent, 1);
            _target.DrawLine(new Vector2(focus.X, focus.Y - 6), new Vector2(focus.X, focus.Y + 6), accent, 1);
        }
    }

    private void DrawDistortOverlay(StageControl stage)
    {
        if (!stage.DistortBoundsVisible) return;
        var geometry = stage.GetDistortOverlayScreenGuides();
        var boundary = BrushFor(GdiColor.FromArgb(245, 104, 255, 188).ToArgb());
        var grid = BrushFor(GdiColor.FromArgb(120, 104, 255, 188).ToArgb());
        var guide = BrushFor(GdiColor.FromArgb(165, 112, 204, 255).ToArgb());
        var dashedBoundary = PreviewBoundsStrokeStyle();
        using (var path = _factory!.CreatePathGeometry())
        {
            using (var sink = path.Open())
            {
                foreach (var segment in geometry.BezierSegments)
                {
                    var start = ToVector(segment.Start);
                    var control1 = ToVector(segment.Control1);
                    var control2 = ToVector(segment.Control2);
                    var end = ToVector(segment.End);
                    sink.BeginFigure(start, FigureBegin.Hollow);
                    sink.AddBezier(new BezierSegment(in control1, in control2, in end));
                    sink.EndFigure(FigureEnd.Open);
                }
                sink.Close();
            }

            _target!.DrawGeometry(path, boundary, 1.4f, dashedBoundary);
        }

        for (var index = 1; index < 3; index++)
        {
            var t = index / 3f;
            var left = ToVector(stage.TransformOverlayPointToScreen(
                stage.DistortFrame.BoundaryPoint(DistortSide.Left, t)));
            var right = ToVector(stage.TransformOverlayPointToScreen(
                stage.DistortFrame.BoundaryPoint(DistortSide.Right, t)));
            var top = ToVector(stage.TransformOverlayPointToScreen(
                stage.DistortFrame.BoundaryPoint(DistortSide.Top, t)));
            var bottom = ToVector(stage.TransformOverlayPointToScreen(
                stage.DistortFrame.BoundaryPoint(DistortSide.Bottom, t)));
            _target.DrawLine(left, right, grid, 1);
            _target.DrawLine(top, bottom, grid, 1);
        }

        foreach (var handle in geometry.VisualHandles)
        {
            if (handle.Reference.Kind == DistortHandleKind.Anchor) continue;
            _target.DrawLine(ToVector(handle.Anchor), ToVector(handle.Point), guide, 1, dashedBoundary);
        }

        var anchorFill = BrushFor(GdiColor.FromArgb(255, 255, 240, 168).ToArgb());
        var controlFill = BrushFor(GdiColor.FromArgb(255, 112, 204, 255).ToArgb());
        var border = BrushFor(GdiColor.FromArgb(255, 16, 18, 22).ToArgb());
        foreach (var visual in geometry.VisualHandles)
        {
            var handle = ToVector(visual.Point);
            if (visual.Reference.Kind == DistortHandleKind.Anchor)
            {
                var rect = Rect(handle.X - 4.5f, handle.Y - 4.5f, 9, 9);
                _target.FillRectangle(in rect, anchorFill);
                _target.DrawRectangle(in rect, border, 1);
            }
            else
            {
                _target.FillEllipse(new Ellipse(handle, 3.5f, 3.5f), controlFill);
                _target.DrawEllipse(new Ellipse(handle, 3.5f, 3.5f), border, 1);
            }
        }
    }

    private static bool IsPrimitiveFillShape(ShapeKind shape) =>
        shape is ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.Triangle
            or ShapeKind.Polygon or ShapeKind.Star;

    /// <summary>
    /// Draws one rectangular box per selected imported component, so converted import
    /// artwork is highlighted like a placed component instead of per converted path.
    /// </summary>
    private void DrawImportedComponentSelectionBoxes(StageControl stage)
    {
        foreach (var bounds in stage.BlockChunkSelectionBoxes()) DrawSelectionBoundsRect(stage, bounds);
        foreach (var box in stage.ImportedComponentSelectionBoxes())
            DrawSelectionBoundsRect(stage, box.Bounds);
    }

    private bool DrawSelectionBoundsRect(StageControl stage, int objectIndex) =>
        (uint)objectIndex < stage.Scene.ObjectCount
        && DrawSelectionBoundsRect(stage, stage.Scene.GetObjectWorldBounds(objectIndex));

    private bool DrawSelectionBoundsRect(StageControl stage, RectangleF bounds)
    {
        // 变换/旋转框激活时不再叠加未旋转的轴对齐包围盒，避免绿框干扰旋转操作。
        if (stage.TransformMode || stage.DistortMode) return true;
        var corners = new[] { WorldToVector(stage, new GdiPointF(bounds.Left, bounds.Top)),
            WorldToVector(stage, new GdiPointF(bounds.Right, bounds.Top)),
            WorldToVector(stage, new GdiPointF(bounds.Right, bounds.Bottom)),
            WorldToVector(stage, new GdiPointF(bounds.Left, bounds.Bottom)) };
        var left = corners.Min(p => p.X);
        var top = corners.Min(p => p.Y);
        var right = corners.Max(p => p.X);
        var bottom = corners.Max(p => p.Y);
        if (right - left <= 0.001f || bottom - top <= 0.001f) return false;

        var rect = Rect(left, top, right - left, bottom - top);
        if (!_simpleSelectionHighlightEnabled) _target!.DrawRectangle(in rect, BrushFor(GdiColor.FromArgb(95, 20, 150, 180).ToArgb()), 3.5f);
        if (!_simpleSelectionHighlightEnabled) _target.DrawRectangle(in rect, BrushFor(GdiColor.FromArgb(195, 32, 190, 224).ToArgb()), 3f);
        _target.DrawRectangle(in rect, BrushFor(GdiColor.FromArgb(255, 104, 244, 214).ToArgb()), 1.5f);
        return true;
    }

    private bool TryDrawSelectionBoundsRect(StageControl stage, int objectIndex) =>
        (uint)objectIndex < stage.Scene.ObjectCount
        && IsPrimitiveFillShape(stage.Scene.ShapeKind[objectIndex])
        && DrawSelectionBoundsRect(stage, objectIndex);

    private void DrawComponentSelectionContours(StageControl stage, PointF[][] contours, ID2D1Brush brush, float width)
    {
        foreach (var contour in contours)
        {
            if (contour.Length < 2) continue;
            using var path = BuildSelectionPolylinePath(contour.Select(point => WorldToVector(stage, point)).ToArray());
            _target!.DrawGeometry(path, brush, width);
        }
    }

    private void DrawDrawingObjectSelectionOverlay(StageControl stage)
    {
        if (!stage.DrawingObjectSelectionVisible) return;
        if (stage.DrawingObjectSelectionContours.Length > 0)
        {
            DrawComponentSelectionContours(stage, stage.DrawingObjectSelectionContours, BrushFor(Theme.Accent.ToArgb()),
                stage.SelectionArrows.OutlineWidth * stage.DeviceDpi / 96f);
            return;
        }
        var bounds = stage.DrawingObjectSelectionBounds;
        if (stage.TransformMode || stage.DistortMode) return;
        var corners = new[] { WorldToVector(stage, new GdiPointF(bounds.Left, bounds.Top)),
            WorldToVector(stage, new GdiPointF(bounds.Right, bounds.Top)),
            WorldToVector(stage, new GdiPointF(bounds.Right, bounds.Bottom)),
            WorldToVector(stage, new GdiPointF(bounds.Left, bounds.Bottom)) };
        var left = corners.Min(p => p.X);
        var top = corners.Min(p => p.Y);
        var right = corners.Max(p => p.X);
        var bottom = corners.Max(p => p.Y);
        if (right - left <= 0 || bottom - top <= 0) return;

        var rect = Rect(left, top, right - left, bottom - top);
        if (!_simpleSelectionHighlightEnabled) _target!.DrawRectangle(in rect, BrushFor(GdiColor.FromArgb(95, 20, 150, 180).ToArgb()), 3.5f);
        if (!_simpleSelectionHighlightEnabled) _target.DrawRectangle(in rect, BrushFor(GdiColor.FromArgb(195, 32, 190, 224).ToArgb()), 3f);
        _target.DrawRectangle(in rect, BrushFor(GdiColor.FromArgb(255, 104, 244, 214).ToArgb()), 1.5f);
        if (stage.DrawingObjectAnchorVisible)
        {
            var anchor = WorldToVector(stage, stage.DrawingObjectAnchor);
            var fill = BrushFor(GdiColor.FromArgb(255, 255, 240, 168).ToArgb());
            var border = BrushFor(GdiColor.FromArgb(255, 16, 18, 22).ToArgb());
            var cross = BrushFor(GdiColor.FromArgb(255, 104, 244, 214).ToArgb());
            _target.FillEllipse(new Ellipse(anchor, 4, 4), fill);
            _target.DrawEllipse(new Ellipse(anchor, 4, 4), border, 1);
            _target.DrawLine(new Vector2(anchor.X - 9, anchor.Y), new Vector2(anchor.X + 9, anchor.Y), cross, 2.2f);
            _target.DrawLine(new Vector2(anchor.X, anchor.Y - 9), new Vector2(anchor.X, anchor.Y + 9), cross, 2.2f);
        }
    }

    private void DrawBezierGuides(StageControl stage, int i, float startT, float endT, bool primary)
    {
        var (start, control1, control2, end) = GetBezierScreenPoints(stage, i);
        using var partialPath = BuildBezierSamplePath(start, control1, control2, end, startT, endT);
        DrawSelectionGeometry(
            partialPath,
            primary,
            startT <= DrawingTopologyRules.UnitIntersectionTolerance
                ? stage.Scene.GetLineEndpointStyle(i, startEndpoint: true)
                : LineEndpointStyle.Round,
            endT >= 1f - DrawingTopologyRules.UnitIntersectionTolerance
                ? stage.Scene.GetLineEndpointStyle(i, startEndpoint: false)
                : LineEndpointStyle.Round,
            stage.SelectionHighlightForObject(i));
    }

    private void DrawBezierSelectionContext(StageControl stage, int i)
    {
        if (stage.Scene.IsLineStraight(i))
        {
            var points = GetBezierScreenPoints(stage, i);
            _target!.DrawLine(points.Start, points.End, BrushFor(GdiColor.FromArgb(80, 255, 235, 120).ToArgb()), 1.2f);
        }
        else
        {
            DrawCachedLineGeometry(
                stage,
                i,
                BrushFor(GdiColor.FromArgb(80, 255, 235, 120).ToArgb()),
                stage.ScreenLengthToWorld(1.2f));
        }
    }

    private void DrawCachedLineSelectionGeometry(
        StageControl stage,
        int objectIndex,
        bool primary,
        LineEndpointStyle startStyle,
        LineEndpointStyle endStyle)
    {
        var old = _target!.Transform;
        try
        {
            _target.Transform = ObjectLocalToScreenTransform(stage, stage.Scene, objectIndex) * old;
            DrawSelectionGeometry(
                LineGeometry(stage.Scene, objectIndex),
                primary,
                startStyle,
                endStyle,
                stage.SelectionHighlightForObject(objectIndex),
                strokeWidthScale: stage.ScreenLengthToWorld(1));
        }
        finally
        {
            _target.Transform = old;
        }
    }

    private ID2D1PathGeometry BuildBezierSamplePath(
        Vector2 start,
        Vector2 control1,
        Vector2 control2,
        Vector2 end,
        float startT,
        float endT)
    {
        startT = Math.Clamp(startT, 0, 1);
        endT = Math.Clamp(endT, startT, 1);
        var path = _factory!.CreatePathGeometry();
        using (var sink = path.Open())
        {
            sink.BeginFigure(CubicPoint(start, control1, control2, end, startT), FigureBegin.Hollow);
            const int samples = 20;
            for (var i = 1; i <= samples; i++)
            {
                var t = startT + (endT - startT) * i / samples;
                sink.AddLine(CubicPoint(start, control1, control2, end, t));
            }

            sink.EndFigure(FigureEnd.Open);
            sink.Close();
        }

        return path;
    }

    private void DrawBoundaryPartialOutline(Vector2[] points, float startT, float endT)
    {
        using var fullPath = BuildPolylineSamplePath(points, 0, 1);
        using var partialPath = BuildPolylineSamplePath(points, startT, endT);
        _target!.DrawGeometry(fullPath, BrushFor(GdiColor.FromArgb(80, 255, 217, 107).ToArgb()), 1.2f);
        DrawSelectionGeometry(partialPath, primary: true);
    }

    private void DrawSelectionGeometry(
        ID2D1PathGeometry path,
        bool primary,
        LineEndpointStyle startStyle = LineEndpointStyle.Round,
        LineEndpointStyle endStyle = LineEndpointStyle.Round,
        SelectionHighlightKind highlightKind = SelectionHighlightKind.Stroke,
        float strokeWidthScale = 1)
    {
        var strokeStyle = LineStrokeStyle(
            LineCapForEndpoint(startStyle),
            LineCapForEndpoint(endStyle),
            startStyle == LineEndpointStyle.Sharp || endStyle == LineEndpointStyle.Sharp);
        if (!_simpleSelectionHighlightEnabled) _target!.DrawGeometry(path, BrushFor(SelectionOuterGlowColor(highlightKind, primary).ToArgb()), SelectionOuterGlowWidth(highlightKind, primary) * strokeWidthScale, strokeStyle);
        if (!_simpleSelectionHighlightEnabled) _target.DrawGeometry(path, BrushFor(SelectionGlowColor(highlightKind, primary).ToArgb()), SelectionGlowWidth(highlightKind, primary) * strokeWidthScale, strokeStyle);
        _target!.DrawGeometry(path, BrushFor(SelectionLineColor(highlightKind, primary).ToArgb()), SelectionLineWidth(highlightKind, primary) * strokeWidthScale, strokeStyle);
    }

    private void DrawSelectionLine(
        Vector2 start,
        Vector2 end,
        bool primary,
        LineEndpointStyle startStyle,
        LineEndpointStyle endStyle,
        SelectionHighlightKind highlightKind)
    {
        var strokeStyle = LineStrokeStyle(
            LineCapForEndpoint(startStyle),
            LineCapForEndpoint(endStyle),
            startStyle == LineEndpointStyle.Sharp || endStyle == LineEndpointStyle.Sharp);
        if (!_simpleSelectionHighlightEnabled) _target!.DrawLine(start, end, BrushFor(SelectionOuterGlowColor(highlightKind, primary).ToArgb()), SelectionOuterGlowWidth(highlightKind, primary), strokeStyle);
        if (!_simpleSelectionHighlightEnabled) _target.DrawLine(start, end, BrushFor(SelectionGlowColor(highlightKind, primary).ToArgb()), SelectionGlowWidth(highlightKind, primary), strokeStyle);
        _target.DrawLine(start, end, BrushFor(SelectionLineColor(highlightKind, primary).ToArgb()), SelectionLineWidth(highlightKind, primary), strokeStyle);
    }

    private void DrawSelectionPolyline(Vector2[] points, bool primary, SelectionHighlightKind highlightKind)
    {
        if (points.Length < 2) return;
        using var path = BuildSelectionPolylinePath(points);
        DrawSelectionGeometry(path, primary, highlightKind: highlightKind);
    }

    private ID2D1PathGeometry BuildSelectionPolylinePath(Vector2[] points)
    {
        var path = _factory!.CreatePathGeometry();
        using (var sink = path.Open())
        {
            sink.BeginFigure(points[0], FigureBegin.Hollow);
            for (var i = 1; i < points.Length; i++) sink.AddLine(points[i]);
            sink.EndFigure(FigureEnd.Open);
            sink.Close();
        }

        return path;
    }

    private static Vector2[] CloseSelectionPolyline(Vector2[] points)
    {
        if (points.Length == 0 || points[0] == points[^1]) return points;
        var result = new Vector2[points.Length + 1];
        Array.Copy(points, result, points.Length);
        result[^1] = points[0];
        return result;
    }

    private void DrawSelectionDot(Vector2 point, bool primary, SelectionHighlightKind highlightKind)
    {
        var pulseScale = 0.92f + 0.16f * _selectionHighlightPulse;
        var outer = (primary ? 12f : 8f) * pulseScale;
        var glow = (primary ? 7f : 5f) * pulseScale;
        var line = _simpleSelectionHighlightEnabled ? (primary ? 3f : 2f) : (primary ? 2.5f : 1.5f) * pulseScale;
        if (!_simpleSelectionHighlightEnabled) _target!.FillEllipse(new Ellipse(point, outer * 0.5f, outer * 0.5f), BrushFor(SelectionOuterGlowColor(highlightKind, primary).ToArgb()));
        if (!_simpleSelectionHighlightEnabled) _target.FillEllipse(new Ellipse(point, glow * 0.5f, glow * 0.5f), BrushFor(SelectionGlowColor(highlightKind, primary).ToArgb()));
        _target.FillEllipse(new Ellipse(point, line * 0.5f, line * 0.5f), BrushFor(SelectionLineColor(highlightKind, primary).ToArgb()));
    }

    private GdiColor SelectionOuterGlowColor(SelectionHighlightKind highlightKind, bool primary) =>
        StageControl.SelectionOuterGlowColor(highlightKind, primary, _selectionHighlightPulse);

    private GdiColor SelectionGlowColor(SelectionHighlightKind highlightKind, bool primary) =>
        StageControl.SelectionGlowColor(highlightKind, primary, _selectionHighlightPulse);

    private GdiColor SelectionLineColor(SelectionHighlightKind highlightKind, bool primary) =>
        StageControl.SelectionLineColor(highlightKind, primary, simple: _simpleSelectionHighlightEnabled);

    private float SelectionOuterGlowWidth(SelectionHighlightKind highlightKind, bool primary) =>
        StageControl.SelectionOuterGlowWidth(highlightKind, primary, _selectionHighlightPulse);

    private float SelectionGlowWidth(SelectionHighlightKind highlightKind, bool primary) =>
        StageControl.SelectionGlowWidth(highlightKind, primary, _selectionHighlightPulse);

    private float SelectionLineWidth(SelectionHighlightKind highlightKind, bool primary) =>
        _simpleSelectionHighlightEnabled ? (primary ? 1.25f : 1f) : StageControl.SelectionLineWidth(highlightKind, primary, _selectionHighlightPulse);

    private ID2D1PathGeometry BuildPolylineSamplePath(Vector2[] points, float startT, float endT)
    {
        startT = Math.Clamp(startT, 0, 1);
        endT = Math.Clamp(endT, startT, 1);
        var path = _factory!.CreatePathGeometry();
        using (var sink = path.Open())
        {
            sink.BeginFigure(PolylinePointAt(points, startT), FigureBegin.Hollow);
            var segments = Math.Max(1, points.Length - 1);
            var samples = Math.Max(2, (int)Math.Ceiling((endT - startT) * segments * 4));
            for (var i = 1; i <= samples; i++)
            {
                var t = startT + (endT - startT) * i / samples;
                sink.AddLine(PolylinePointAt(points, t));
            }

            sink.EndFigure(FigureEnd.Open);
            sink.Close();
        }

        return path;
    }

    private static Vector2 PolylinePointAt(Vector2[] points, float t)
    {
        if (points.Length == 0) return default;
        if (points.Length == 1) return points[0];
        t = Math.Clamp(t, 0, 1);
        var segments = points.Length - 1;
        var scaled = t * segments;
        var index = Math.Min(segments - 1, (int)MathF.Floor(scaled));
        return Vector2.Lerp(points[index], points[index + 1], scaled - index);
    }

    private static Vector2 CubicPoint(Vector2 start, Vector2 control1, Vector2 control2, Vector2 end, float t)
    {
        var inv = 1 - t;
        return start * (inv * inv * inv)
            + control1 * (3 * inv * inv * t)
            + control2 * (3 * inv * t * t)
            + end * (t * t * t);
    }

    private bool TryGetEditableBezierScreenPoints(
        StageControl stage,
        DrawingElementHit hit,
        out Vector2 start,
        out Vector2 control1,
        out Vector2 control2,
        out Vector2 end)
    {
        start = default;
        control1 = default;
        control2 = default;
        end = default;
        if (stage.TryGetEditableBezierWorldPoints(
                hit,
                out var worldStart,
                out var worldControl1,
                out var worldControl2,
                out var worldEnd))
        {
            start = WorldToVector(stage, worldStart);
            control1 = WorldToVector(stage, worldControl1);
            control2 = WorldToVector(stage, worldControl2);
            end = WorldToVector(stage, worldEnd);
            return true;
        }

        return false;
    }

    private void DrawTextAreaOverlay(StageControl stage, int objectIndex, bool drawHandles)
    {
        var corners = stage.GetTextAreaWorldCorners(objectIndex)
            .Select(point => WorldToVector(stage, point))
            .ToArray();
        if (corners.Length != 4) return;

        var glow = BrushFor(StageControl.TextAreaGlowColor.ToArgb());
        var border = BrushFor(StageControl.TextAreaBorderColor.ToArgb());
        for (var index = 0; index < corners.Length; index++)
        {
            var start = corners[index];
            var end = corners[(index + 1) % corners.Length];
            _target!.DrawLine(start, end, glow, 4f);
            _target.DrawLine(start, end, border, 1.6f);
        }
        if (!drawHandles) return;

        foreach (var handle in StageControl.TextAreaResizeHandles())
        {
            DrawHandle(
                WorldToVector(stage, stage.GetTextAreaHandleWorldPoint(objectIndex, handle)),
                border,
                9);
        }
    }
}
