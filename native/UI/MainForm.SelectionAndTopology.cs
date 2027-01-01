using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Clipper2Lib;

namespace VectorAnimationEngine;

internal sealed partial class MainForm : Form
{
    private bool MergeSelectedFillsAfterGeometryEdit(
        bool connectNearby,
        IReadOnlyCollection<DrawingStackKey>? additionalFillKeys = null,
        long? checkedSelectionRevision = null)
    {
        var selected = _selectedObjects.Where(index => (uint)index < _scene.ObjectCount).Distinct().ToArray();
        if (selected.Length == 0) return false;
        var retainedKeys = selected
            .Where(index => !IsFillShape(_scene.ShapeKind[index]))
            .Select(index => new DrawingStackKey(_scene.ObjectOrder[index], _scene.ObjectSubOrder[index]))
            .ToHashSet();
        var fillKeys = selected
            .Where(index => IsFillShape(_scene.ShapeKind[index]))
            .Select(index => new DrawingStackKey(_scene.ObjectOrder[index], _scene.ObjectSubOrder[index]))
            .Concat(additionalFillKeys ?? Array.Empty<DrawingStackKey>())
            .Distinct()
            .ToArray();
        if (fillKeys.Length == 0) return false;
        // The preceding overwrite pass already checked every selected path. A
        // merge can compact the object table, so reuse only until the first
        // mutation and only for the exact selected indices (not linked fills).
        var checkedSelection = checkedSelectionRevision == _scene.GeometryRevision
            ? selected.ToHashSet() : null;
        var changed = false;
        var mergeIndex = _scene.CreateStackKeyIndex();
        foreach (var key in fillKeys)
        {
            if (_scene.ObjectCount == 0) break;
            var source = mergeIndex.Find(key.Order, key.SubOrder);
            if (source < 0 || !IsFillShape(_scene.ShapeKind[source])) continue;
            // Only edited owners are seeds; the existing merge/overwrite operations
            // discover neighbours through spatial queries in the same layer and Cel.
            var alreadyChecked = checkedSelectionRevision == _scene.GeometryRevision
                && checkedSelection?.Contains(source) == true;
            if (!alreadyChecked && _scene.ShapeKind[source] == ShapeKind.Path && _scene.HasFill(source))
            {
                changed |= _scene.NormalizeFillBoundaryOverlaps(
                    source, _scene.GetObjectBoundaryContours(source));
            }
            var beforeCount = _scene.ObjectCount;
            var merged = _scene.MergeSameColorFillsAround(source, connectNearby, frame: _frame);
            if ((uint)merged >= _scene.ObjectCount) continue;
            retainedKeys.Add(new DrawingStackKey(_scene.ObjectOrder[merged], _scene.ObjectSubOrder[merged]));
            changed |= _scene.ObjectCount != beforeCount || merged != source;
        }

        if (!changed) return false;
        var mergedSelection = Enumerable.Range(0, _scene.ObjectCount)
            .Where(index => retainedKeys.Contains(new DrawingStackKey(_scene.ObjectOrder[index], _scene.ObjectSubOrder[index])))
            .ToArray();
        SetSelection(mergedSelection);
        return changed;
    }

    private bool ApplySelectedFillOverwriteAfterGeometryEdit()
    {
        if (!IsEditableDrawingContext()) return false;
        var selectedFills = _selectedObjects
            .Where(index => (uint)index < _scene.ObjectCount && IsFillShape(_scene.ShapeKind[index]))
            .Distinct()
            .ToArray();
        if (selectedFills.Length == 0) return false;

        var retainedKeys = _selectedObjects
            .Where(index => (uint)index < _scene.ObjectCount && !IsFillShape(_scene.ShapeKind[index]))
            .Select(index => new DrawingStackKey(_scene.ObjectOrder[index], _scene.ObjectSubOrder[index]))
            .ToHashSet();
        var geometryRevision = _scene.GeometryRevision;
        foreach (var source in selectedFills)
        {
            if (_scene.ShapeKind[source] == ShapeKind.Path && _scene.HasFill(source))
            {
                _scene.NormalizeFillBoundaryOverlaps(source, _scene.GetObjectBoundaryContours(source));
            }
        }
        var overwritten = _scene.ApplyFillOverwriteToNewObjects(selectedFills, _frame,
            overwriteStrokes: true, protectedObjects: _selectedObjects);
        if (_scene.GeometryRevision == geometryRevision) return false;

        var retainedSelection = Enumerable.Range(0, _scene.ObjectCount)
            .Where(index => retainedKeys.Contains(new DrawingStackKey(_scene.ObjectOrder[index], _scene.ObjectSubOrder[index])))
            .Concat(overwritten.Where(index => (uint)index < _scene.ObjectCount))
            .Distinct()
            .ToArray();
        SetSelection(retainedSelection);
        return true;
    }

    private bool MergeCompatibleLinesAfterDrawingOperation(IReadOnlyCollection<int>? objectScope = null)
    {
        if (!IsEditableDrawingContext()) return false;

        var selectedBefore = _selectedObjects
            .Where(index => (uint)index < _scene.ObjectCount)
            .Distinct()
            .ToArray();
        var primaryBefore = (uint)_selectedObject < _scene.ObjectCount ? _selectedObject : -1;
        var result = _scene.MergeCompatibleLineSegments(_frame, objectScope);
        if (!result.Changed) return false;

        int Remap(int index)
        {
            return (uint)index < result.OldToNewObjectIndex.Length
                ? result.OldToNewObjectIndex[index]
                : -1;
        }

        var primaryAfter = Remap(primaryBefore);
        var selectedAfter = selectedBefore
            .Select(Remap)
            .Where(index => index >= 0 && index != primaryAfter)
            .Distinct()
            .ToList();
        if (primaryAfter >= 0) selectedAfter.Add(primaryAfter);
        SetSelection(selectedAfter);
        return true;
    }

    private bool FinalizeNewTopologyStrokeDrawingOperation(int newObject)
    {
        if ((uint)newObject >= _scene.ObjectCount
            || _scene.ShapeKind[newObject] is not (ShapeKind.Line or ShapeKind.Freeform))
        {
            return false;
        }
        if (_drawSettings.OverwriteStrokes)
        {
            var select = _selectedObject == newObject;
            newObject = _scene.OverwriteCoincidentStrokes(newObject, _frame);
            if (select) SetSelection(newObject);
        }
        var shape = _scene.ShapeKind[newObject];
        var changed = shape == ShapeKind.Line
            && MergeCompatibleLinesAfterDrawingOperation(LocalLineMergeScope([newObject]));
        var topologySeed = changed
            && (uint)_selectedObject < _scene.ObjectCount
            && _scene.ShapeKind[_selectedObject] == ShapeKind.Line
                ? _selectedObject
                : newObject;
        if ((uint)topologySeed >= _scene.ObjectCount) return changed;

        return MaterializeEditedStrokeIntersections([topologySeed]) || changed;
    }

    private bool MaterializeEditedStrokeIntersections(IReadOnlyCollection<int> seeds)
    {
        var selectedBefore = _selectedObjects
            .Where(index => (uint)index < _scene.ObjectCount)
            .Distinct()
            .ToArray();
        var primaryBefore = (uint)_selectedObject < _scene.ObjectCount ? _selectedObject : -1;
        var materialized = _scene.MaterializeLineIntersections(seeds, _frame);
        if (!materialized.Success || !materialized.Changed) return false;

        IEnumerable<int> Remap(int source)
        {
            var splitResults = materialized.Parts
                .Where(part => part.Source.ObjectIndex == source)
                .Select(part => part.Result.ObjectIndex)
                .Distinct()
                .ToArray();
            if (splitResults.Length > 0) return splitResults;
            if ((uint)source < materialized.OldToNewObjectIndex.Length
                && materialized.OldToNewObjectIndex[source] >= 0)
            {
                return [materialized.OldToNewObjectIndex[source]];
            }
            return [];
        }

        if (selectedBefore.Length > 0)
        {
            var remapped = selectedBefore
                .Where(index => index != primaryBefore)
                .SelectMany(Remap)
                .Concat(primaryBefore >= 0 ? Remap(primaryBefore) : [])
                .Distinct()
                .ToArray();
            SetSelection(remapped);
        }
        return true;
    }

    private int[] NormalizeNewPaintObjects(
        IReadOnlyList<int> objectIndices,
        bool enforceComplexityBudget = false)
    {
        return _scene.NormalizePaintForInteractiveCommit(
            objectIndices,
            connectNearby: true,
            frame: _frame,
            enforceComplexityBudget: enforceComplexityBudget,
            overwriteFills: _drawSettings.OverwriteFills,
            overwriteStrokes: _drawSettings.OverwriteStrokes && _tool != ToolMode.Fill);
    }

    private int[] LocalLineMergeScope(IReadOnlyCollection<int> seedObjects)
    {
        var seeds = seedObjects
            .Where(index => (uint)index < _scene.ObjectCount
                && _scene.ShapeKind[index] == ShapeKind.Line
                && _scene.IsObjectActive(index, _frame))
            .Distinct()
            .ToArray();
        if (seeds.Length == 0) return [];
        if (_scene.ObjectCount > MaxInteractiveLineMergeSceneObjects) return seeds;

        var candidates = new HashSet<int>(seeds);
        foreach (var seed in seeds)
        {
            var bounds = _scene.GetObjectWorldBounds(seed);
            bounds.Inflate(6, 6);
            foreach (var candidate in _scene.QueryObjects(bounds, _frame))
            {
                if (_scene.ShapeKind[candidate] != ShapeKind.Line
                    || !_scene.IsObjectSelectable(candidate, _frame)
                    || _scene.ObjectLayer[candidate] != _scene.ObjectLayer[seed]
                    || _scene.ObjectKeyframeFrame[candidate] != _scene.ObjectKeyframeFrame[seed])
                {
                    continue;
                }

                candidates.Add(candidate);
                if (candidates.Count > MaxInteractiveLineMergeCandidates) return seeds;
            }
        }

        return candidates.OrderBy(index => index).ToArray();
    }

    private bool MergeCompatibleLinesAfterMaterialChange()
    {
        if (_materialEditSession is not null)
        {
            _lineMergePendingAfterMaterialEdit = true;
            return false;
        }

        var changed = MergeCompatibleLinesAfterDrawingOperation(LocalLineMergeScope(_selectedObjects));
        return MaterializeEditedStrokeIntersections(_selectedObjects.ToArray()) || changed;
    }

    private bool MergeSelectedFillsAfterMaterialChange()
    {
        if (_materialEditSession is not null)
        {
            _fillMergePendingAfterMaterialEdit = true;
            return false;
        }

        return MergeSelectedFillsAfterGeometryEdit(connectNearby: true);
    }

    private int FindObjectByStackKey(DrawingStackKey key)
    {
        for (var index = 0; index < _scene.ObjectCount; index++)
        {
            if (_scene.ObjectOrder[index] == key.Order && _scene.ObjectSubOrder[index].Equals(key.SubOrder)) return index;
        }

        return -1;
    }

    private int FindActiveObjectByStackKey(DrawingStackKey key)
    {
        for (var index = 0; index < _scene.ObjectCount; index++)
        {
            if (_scene.ObjectOrder[index] == key.Order
                && _scene.ObjectSubOrder[index].Equals(key.SubOrder)
                && _scene.IsObjectActive(index, _frame))
            {
                return index;
            }
        }

        return -1;
    }

    private void CompleteMarqueeSelection(Point endScreen)
    {
        _selectionArrowGeometryFeedback = false;
        RefreshSelectionArrowFeedback();
        var originalScene = _scene;
        var originalGeometry = originalScene.GeometryRevision;
        void RefreshMarqueeResult()
        {
            // A selection-only edit leaves both the host and the composed mesh intact.
            // Materializing a partial fill, or restoring a split, still changes the base.
            if (ReferenceEquals(originalScene, _scene) && originalGeometry == _scene.GeometryRevision
                && !_stage.UsesReferenceProjection && !_geometryDirty)
                _stage.InvalidateOverlay();
            else _stage.Invalidate();
        }
        var sceneCompositionContext = IsSceneCompositionContext() && !IsSceneDrawingContext();
        var startScreen = _marqueeStart ?? endScreen;
        var dx = endScreen.X - startScreen.X;
        var dy = endScreen.Y - startScreen.Y;
        if (_marqueeSelectionCancellationPending && !_subtractMarquee && Math.Abs(dx) + Math.Abs(dy) <= 6)
        {
            _marqueeSelectionCancellationPending = false;
            _marqueeSelecting = false;
            _marqueeStart = null;
            _stage.ClearMarquee();
            ClearStageAndTimelineSelectionFromEmptyClick();
            UpdateInspector();
            RefreshMarqueeResult();
            return;
        }
        if (sceneCompositionContext) _marqueeSelectionCancellationPending = false;
        else FinalizePendingMarqueeSelectionCancellation(deferPresentation: true);
        var projectedInstances = sceneCompositionContext && _stage.UsesReferenceProjection;
        if (_stage.CanvasRotation != 0 && Math.Abs(dx) + Math.Abs(dy) > 6
            && (!sceneCompositionContext || !projectedInstances && !_subtractMarquee && UsesStageObjectPicking(_tool)))
        {
            CompleteRotatedStageMarquee(startScreen, endScreen);
            return;
        }
        if (projectedInstances)
        {
            CompleteProjectedStageInstanceMarquee(startScreen, endScreen);
            _marqueeSelecting = false;
            _marqueeStart = null;
            _stage.ClearMarquee();
            UpdateInspector();
            RefreshMarqueeResult();
            return;
        }
        if (_subtractMarquee)
        {
            if (Math.Abs(dx) + Math.Abs(dy) > 6)
            {
                var a = _stage.ScreenToWorld(startScreen);
                var b = _stage.ScreenToWorld(endScreen);
                var bounds = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
                var hits = sceneCompositionContext ? [] : _scene.QueryDrawingElementsInsideBounds(bounds, _frame)
                    .Select(hit => hit.Key.ObjectIndex).ToArray();
                var hitSet = hits.ToHashSet();
                var objects = _marqueeSelectionBase.Where(i => _intersectMarquee == hitSet.Contains(i));
                var hitInstances = FindCompositionInstancesInsideBounds(ActiveInstanceCompositionScene(),
                    ActiveInstanceCompositionResult(), ActiveEditableInstances(), bounds,
                    UsesFlatSceneMaskSelectionClipping(ActiveInstanceCompositionScene()) ? _stage.SceneCompositionMaskClips : null)
                    .Select(instance => instance.Id).ToHashSet(StringComparer.Ordinal);
                var baseIds = _marqueeInstanceSelectionBase.ToHashSet(StringComparer.Ordinal);
                var instances = ActiveEditableInstances().Where(instance => baseIds.Contains(instance.Id)
                    && _intersectMarquee == hitInstances.Contains(instance.Id)).ToArray();
                SetMixedSelection(objects, instances, instances.LastOrDefault());
            }
            else RestoreMarqueeBaseSelection();
            _marqueeSelecting = false;
            _marqueeStart = null;
            _stage.ClearMarquee();
            UpdateInspector();
            RefreshMarqueeResult();
            return;
        }
        if (sceneCompositionContext)
        {
            if (Math.Abs(dx) + Math.Abs(dy) > 6)
            {
                var a = _stage.ScreenToWorld(startScreen);
                var b = _stage.ScreenToWorld(endScreen);
                var bounds = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
                if (!TrySetNestedInstanceMarqueeSelection(bounds)) RestoreMarqueeBaseSelection();
            }
            else
            {
                RestoreMarqueeBaseSelection();
            }

            _marqueeSelecting = false;
            _marqueeStart = null;
            _stage.ClearMarquee();
            QueueDeferredPresentationRefresh(DeferredPresentationRefresh.Inspector);
            RefreshMarqueeResult();
            return;
        }

        if (Math.Abs(dx) + Math.Abs(dy) > 6)
        {
            var a = _stage.ScreenToWorld(startScreen);
            var b = _stage.ScreenToWorld(endScreen);
            var bounds = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            var baseSelectionKeys = _additiveSelection
                ? _marqueeSelectionBase
                    .Where(index => (uint)index < _scene.ObjectCount)
                    .Select(index => (
                        Layer: _scene.ObjectLayer[index],
                        Keyframe: _scene.ObjectKeyframeFrame[index],
                        Order: _scene.ObjectOrder[index]))
                    .Distinct()
                    .ToArray()
                : [];
            var materialized = _scene.MaterializeMarqueeSelectionParts(
                bounds, _frame, selectWholeObjectsOnContact: UsesStageObjectPicking(_tool));
            var objects = _scene.QuerySelectableDrawingObjects(bounds, _frame);
            var selectedObjects = objects
                .Where(index => !IsSceneBlockFace(index) && _scene.IsObjectGeometryInsideBounds(index, bounds))
                .Concat(materialized.SelectedObjects)
                .Distinct()
                .ToArray();
            selectedObjects = OrderMarqueeSelectionForCurveEditing(
                _scene,
                selectedObjects,
                materialized.SelectedObjects);
            if (materialized.BeforeChange is { } snapshot)
            {
                PushUndoSnapshot(snapshot);
                var independentStrokes = materialized.SelectedObjects
                    .Where(index => (uint)index < _scene.ObjectCount
                        && _scene.ShapeKind[index] is ShapeKind.Line or ShapeKind.Freeform)
                    .Distinct()
                    .ToArray();
                _marqueeMaterializationSession = new MarqueeMaterializationSession(
                    _scene,
                    snapshot,
                    independentStrokes);
                _hierarchyPanel.RefreshScene();
            }

            var remappedBaseSelection = _marqueeSelectionBase
                .Select(index => (uint)index < materialized.OldToNewObjectIndex.Length
                    ? materialized.OldToNewObjectIndex[index]
                    : -1)
                .Where(index => index >= 0)
                .Concat(baseSelectionKeys.SelectMany(key => Enumerable.Range(0, _scene.ObjectCount)
                    .Where(index => _scene.ObjectLayer[index] == key.Layer
                        && _scene.ObjectKeyframeFrame[index] == key.Keyframe
                        && _scene.ObjectOrder[index] == key.Order)))
                .Distinct()
                .ToArray();

            if (selectedObjects.Length > 0)
            {
                SetMixedSelection(
                    _additiveSelection
                        ? remappedBaseSelection.Concat(selectedObjects)
                        : selectedObjects,
                    ResolveMarqueeInstanceSelection(bounds),
                    deferPresentation: true);
            }
            else if (!TrySetTopologyMarqueeSelection(bounds)
                && !TrySetNestedInstanceMarqueeSelection(bounds))
            {
                RestoreMarqueeBaseSelection();
            }
        }
        else
        {
            RestoreMarqueeBaseSelection();
        }

        _marqueeSelecting = false;
        _marqueeStart = null;
        _stage.ClearMarquee();
        QueueDeferredPresentationRefresh(DeferredPresentationRefresh.Inspector);
        RefreshMarqueeResult();
    }

    internal static int[] OrderMarqueeSelectionForCurveEditing(
        VectorScene scene,
        IEnumerable<int> selectedObjects,
        IEnumerable<int> materializedSelectedObjects)
    {
        var ordered = selectedObjects
            .Where(index => (uint)index < scene.ObjectCount)
            .Distinct()
            .ToArray();
        var selectedSet = ordered.ToHashSet();
        var editableCurves = materializedSelectedObjects
            .Where(index => selectedSet.Contains(index)
                && scene.ShapeKind[index] == ShapeKind.Line)
            .Distinct()
            .ToArray();
        var selectedFillOwners = ordered
            .Where(index => scene.ShapeKind[index] == ShapeKind.Path)
            .Select(index => (
                scene.ObjectLayer[index],
                scene.ObjectKeyframeFrame[index],
                scene.ObjectOrder[index]))
            .ToHashSet();
        var editableCurve = editableCurves
            .Where(index => selectedFillOwners.Contains((
                scene.ObjectLayer[index],
                scene.ObjectKeyframeFrame[index],
                scene.ObjectOrder[index])))
            .LastOrDefault(-1);
        if (editableCurve < 0) editableCurve = editableCurves.LastOrDefault(-1);
        return editableCurve >= 0
            ? ordered.Where(index => index != editableCurve).Append(editableCurve).ToArray()
            : ordered;
    }

    private bool TrySetTopologyMarqueeSelection(RectangleF bounds)
    {
        if (bounds.Width <= 0.001f || bounds.Height <= 0.001f) return false;
        var selected = _scene.QuerySelectableDrawingElementsInsideBounds(bounds, _frame);
        if (selected.Length == 0) return false;
        var primary = selected
            .OrderBy(hit => _scene.ObjectLayer[hit.Key.ObjectIndex])
            .ThenByDescending(hit => hit.Key.Kind is DrawingElementKind.Stroke or DrawingElementKind.BoundaryStroke ? 1 : 0)
            .ThenByDescending(hit => _scene.ObjectOrder[hit.Key.ObjectIndex])
            .ThenByDescending(hit => _scene.ObjectSubOrder[hit.Key.ObjectIndex])
            .First();
        if (_additiveSelection)
        {
            SetMixedSelection(
                _marqueeSelectionBase.Concat(selected.Select(hit => hit.Key.ObjectIndex)),
                ResolveMarqueeInstanceSelection(bounds));
        }
        else
        {
            SetMixedSelection(selected, primary, ResolveMarqueeInstanceSelection(bounds));
        }
        return true;
    }

    private void SetTopologyMarqueeSelection(IEnumerable<DrawingElementHit> hits, DrawingElementHit primary)
    {
        var selected = hits.Where(hit => hit.IsValid).ToArray();
        if (selected.Length == 0)
        {
            ClearSelection();
            return;
        }

        SetSelection(selected, primary);
    }

    private bool TryDeleteSelectedDrawingGeometry(int[] targets, out bool mergeRemainingLines)
    {
        mergeRemainingLines = false;
        if (_selectedElements.Count > 0)
        {
            var keys = _selectedElements.Select(hit => hit.Key).ToArray();
            // Detaching a whole compound outline just to delete one edge turns
            // every other contour into independent lines. Keep the surviving
            // boundaries on their fill, just like a point-eraser gesture.
            if (keys.Any(key => key.Kind == DrawingElementKind.BoundaryStroke)
                && keys.All(key => (key.Kind is DrawingElementKind.BoundaryStroke or DrawingElementKind.Stroke)
                    && !_scene.TryGetObjectDistortionsView(key.ObjectIndex, out _)))
                return _scene.EraseDrawingParts(keys, _frame);

            var materialized = _scene.MaterializeSelectedParts(keys, _frame);
            if (!materialized.Success || materialized.Parts.Length == 0) return false;
            targets = materialized.Parts.Select(part => part.Result.ObjectIndex).Distinct().ToArray();
        }

        if (targets.Length == 0) return true;
        if (_scene.RemoveObjects(targets) != targets.Length) return false;
        mergeRemainingLines = true;
        return true;
    }

    private bool DeleteSelectedObject()
    {
        if (IsShotDirectorContext()) return false;
        if (IsSceneDrawingContext()) return DeleteSceneDrawingSelection();
        if (IsSceneCompositionContext()) return DeleteSelectedSceneInstances();

        var container = ActiveDrawingObject();
        var selectedInstances = SelectedSceneInstances().ToArray();
        var targets = _selectedObjects.Where(index => index >= 0 && index < _scene.ObjectCount).ToArray();
        if (targets.Length == 0 && _selectedObject >= 0 && _selectedObject < _scene.ObjectCount) targets = new[] { _selectedObject };
        if (targets.Length == 0 && selectedInstances.Length == 0) return false;
        var snapshot = CreateCanvasMutationSnapshot(targets);
        var instanceSnapshot = selectedInstances.Length > 0 ? container?.CreateInstanceSnapshot() : null;

        if (!TryDeleteSelectedDrawingGeometry(targets, out var mergeRemainingLines))
        {
            RestoreCanvasMutationSnapshot(snapshot);
            return false;
        }

        var removedInstances = 0;
        if (container is not null)
        {
            foreach (var selectedInstance in selectedInstances)
            {
                if (_project.TryRemoveDrawingObjectInstance(container.Id, selectedInstance.Id, out _))
                {
                    removedInstances++;
                }
            }
        }

        if (removedInstances != selectedInstances.Length)
        {
            if (container is not null && instanceSnapshot is not null)
            {
                container.RestoreInstanceSnapshot(instanceSnapshot);
            }
            RestoreCanvasMutationSnapshot(snapshot);
            return false;
        }

        ClearSelection();
        if (mergeRemainingLines) MergeCompatibleLinesAfterDrawingOperation();
        if (targets.Length > 0) _scene.RefreshTimelineTweenMaterializationsAtEndpointFrame(_frame);
        PushUndoSnapshot(snapshot, container, instanceSnapshot);
        if (removedInstances > 0 || IsSceneMaskEditing()) RebuildDrawingObjectUnderlay();

        _geometryDirty = false;
        _stage.ClearDrawingPreview();
        _stage.ClearMarquee();
        _timeline.RefreshTimeline();
        _hierarchyPanel.RefreshScene();
        if (removedInstances > 0) RefreshDrawingObjectAssetPresentation();
        UpdateInspector();
        _stage.Invalidate();
        return true;
    }

    private bool DeleteSelectedSceneInstances()
    {
        if (IsShotDirectorContext()) return false;
        var scene = ActiveScene();
        var selected = SelectedSceneInstances().ToArray();
        if (scene is null || selected.Length == 0) return false;

        var timelineSnapshot = scene.Timeline.CreateSnapshot();
        var instanceSnapshot = scene.CreateInstanceSnapshot();
        var timelineSelection = _timeline.CaptureSelectionSnapshot();
        var removed = 0;
        foreach (var instance in selected)
        {
            if (_project.TryRemoveSceneInstance(scene.Id, instance.Id, out _)) removed++;
        }
        if (removed != selected.Length)
        {
            scene.RestoreInstanceSnapshot(instanceSnapshot);
            scene.Timeline.RestoreSnapshot(timelineSnapshot);
            scene.SynchronizeTimelineTracks();
            return false;
        }

        PushSceneTimelineUndo(
            scene,
            timelineSnapshot,
            instanceSnapshot: instanceSnapshot,
            playheadFrame: _frame,
            timelineSelection: timelineSelection);
        ClearSelection();
        _timeline.RefreshTimeline();
        RebuildSceneComposition();
        _hierarchyPanel.RefreshScene();
        _sceneEditorPanel.BindProject(_scenes, _activeSceneIndex, _drawingObjects);
        UpdateInspector();
        _stage.Invalidate();
        AppLog.Info($"Deleted {removed} Scene symbol instance(s)");
        return true;
    }

    private void BeginGlobalViewDrag(MouseEventArgs e, bool referencePan = false)
    {
        CancelLassoPointerForLifecycle();
        var isReferenceView = IsSceneReferenceView();
        var controlPressed = IsControlPressed();
        _viewZooming = !isReferenceView && controlPressed;
        ClearCanvasNavigationFeedback(_viewZooming ? e.Location : null);
        _stage.SetSpatialTransformHover(SpatialTransformHandleHit.None);
        _stage.Capture = true;
        _lastMouse = e.Location;
        _startScreen = null;
        _startWorld = null;
        _selectedStart = null;
        _curveControlStart = null;
        _curveControl2Start = null;
        _resizeStartCenter = null;
        _resizeStartSize = null;
        _textAreaResizeStartData = null;
        _activeHandle = EditHandleKind.None;
        _marqueeSelecting = false;
        _marqueeStart = null;
        _pointerHitWasAlreadySelected = false;
        var isScene3DView = IsScene3DView();
        var shiftPressed = IsShiftPressed();
        _viewReferenceZooming = isReferenceView && !referencePan && !shiftPressed && controlPressed;
        _viewReferencePanning = isReferenceView
            && !_viewReferenceZooming
            && (referencePan || shiftPressed || !isScene3DView);
        _viewOrbiting = isScene3DView && !_viewReferencePanning && !_viewReferenceZooming;
        if (isScene3DView && !_viewReferenceZooming) _stage.BeginReference3DOpticalInteractionPreview();
        _viewPanning = !isReferenceView && !_viewZooming;
        _firstCanvasPanMove = _viewPanning;
        CancelTraditionalPenPath();
        CancelPenCurve();
        CancelFreehandStroke();
        _stage.ClearMarquee();
        _stage.Cursor = _viewZooming || _viewReferenceZooming
            ? EngineCursor(StageControl.SelectionArrowCursorFeedback.ScaleVertical)
            : _viewPanning || _viewReferencePanning
                ? EngineCursor(StageControl.SelectionArrowCursorFeedback.PanHand)
                : EngineCursor(StageControl.SelectionArrowCursorFeedback.Move);
        _panHandCursorActive = _viewPanning || _viewReferencePanning;
        _panHandGrabbing = false;
    }

    private void EndGlobalViewDrag()
    {
        _lastMouse = null;
        _viewPanning = false;
        _viewZooming = false;
        _viewOrbiting = false;
        _viewReferencePanning = false;
        _viewReferenceZooming = false;
        _firstCanvasPanMove = false;
        _panHandCursorActive = false;
        _panHandGrabbing = false;
        _stage.EndReference3DOpticalInteractionPreview();
        _stage.Capture = false;
        RefreshInteractionCursorAtPointer();
        // 拖动期间的缩放文本是节流更新的，停下后补一次精确值。
        if (!IsDisposed && !Disposing) UpdateStatusBar();
    }

    private bool TryHoldTemporaryCanvasPan()
    {
        if (_spacePanKeyDown) return _spacePanHeld;
        _spacePanKeyDown = true;
        var pointer = _stage.PointToClient(Cursor.Position);
        var pointerOverStage = _stage.ClientRectangle.Contains(pointer);
        var pointerInteractionActive = _lassoPointerActive
            || _lastMouse is not null
            || _freehandDrawing
            || _marqueeSelecting
            || _traditionalPenPointerDown
            || _penSegmentDragging
            || _gradientEditSnapshot is not null
            || _spatialTransformPointerSession is not null
            || _viewPanning
            || _viewZooming
            || _viewOrbiting
            || _viewReferencePanning
            || _viewReferenceZooming;
        if (!CanStartTemporaryCanvasPan(
                ContainsFocusedEditor(this),
                _stage.ContainsFocus,
                pointerOverStage,
                pointerInteractionActive)
            || _materialEditSession is not null)
        {
            return false;
        }

        _spacePanHeld = true;
        HideBrushColorPalette();
        ApplyTemporaryCanvasPanCursor();
        return true;
    }

    private bool ConvertSelectedDrawingObjectsToSymbol() => ConvertSelectedDrawingObjectsToContainer(asGroup: false);

    private bool ConvertSelectedDrawingObjectsToContainer(bool asGroup)
    {
        if (!asGroup && !IsSceneBuildingContext() && IsOpenDrawingScope) return AddOpenCanvasSelectionToSymbol();
        EnsureSceneDrawingSurface();
        if (!IsDrawingWorkspaceContext && !IsSceneDrawingContext()
            || DrawingToolsBlocked()
            || !IsEditableDrawingContext()
            || SelectedSceneInstances().Count > 0)
        {
            return false;
        }

        FinishPointerInteractionForFrameChange();
        var initialTargets = SelectedActiveDrawingObjectIndices();
        var sceneContainer = IsSceneDrawingContext() ? ActiveScene() : null;
        var container = sceneContainer is null ? ActiveDrawingObject() : null;
        if (container is null && sceneContainer is null || initialTargets.Length == 0) return false;

        var layers = initialTargets.Select(index => (int)_scene.ObjectLayer[index]).Distinct().ToArray();
        if (layers.Length != 1
            || _scene.GetLayerKind(layers[0]) != DrawingLayerKind.Drawing
            || _scene.IsLayerEffectivelyLocked(layers[0]))
        {
            return false;
        }

        var wasProjectDirty = _projectDirty;
        var name = UiLocalization.T("Group");
        if (!asGroup && !TryAskNewSymbolName(out name)) return false;
        var sceneLayers = sceneContainer?.CreateLayerSnapshot();
        var sceneSnapshot = CreateCanvasMutationSnapshot(initialTargets, layers);
        var instanceSnapshot = container?.CreateInstanceSnapshot() ?? sceneContainer!.CreateInstanceSnapshot();
        if (!TryPrepareSelectedDrawingObjectsForCommand(sceneSnapshot, out var targets)
            || !_project.TryConvertDrawingObjectsToSymbol(
                container?.Id ?? sceneContainer!.Id,
                targets,
                _frame,
                out var symbol,
                out var instance, asGroup: asGroup)
            || symbol is null
            || instance is null)
        {
            if (container is not null) container.RestoreInstanceSnapshot(instanceSnapshot);
            else sceneContainer!.RestoreInstanceSnapshot(instanceSnapshot);
            RestoreCanvasMutationSnapshot(sceneSnapshot);
            SetProjectDirty(wasProjectDirty);
            return false;
        }

        _project.TryRenameDrawingObject(symbol.Id, name);
        instance.Name = asGroup ? name : $"{name} Instance {container?.Instances.Count ?? sceneContainer!.Instances.Count:000}";
        if (sceneContainer is not null)
            PushSceneTimelineUndo(sceneContainer, sceneSnapshot.Timeline!, sceneLayers, instanceSnapshot,
                createdDrawingObjectId: symbol.Id);
        else PushUndoSnapshot(
            sceneSnapshot,
            container,
            instanceSnapshot,
            createdDrawingObjectId: symbol.Id);
        SetSceneInstanceSelection(instance);
        _timeline.RefreshTimeline();
        _timeline.SelectModelActiveTrack();
        _hierarchyPanel.RefreshScene();
        RefreshDrawingObjectAssetPresentation();
        AppLog.Info($"Converted {targets.Length} drawing object(s) to nested symbol: {symbol.Name}");
        return true;
    }

    internal static bool CanStartTemporaryCanvasPan(
        bool editorFocused,
        bool stageFocused,
        bool pointerOverStage,
        bool pointerInteractionActive)
    {
        return !editorFocused
            && !pointerInteractionActive
            && (stageFocused || pointerOverStage);
    }

    private bool BeginTemporaryCanvasPanPointer(Point location)
    {
        if (!_spacePanHeld || _spacePanPointerActive) return false;
        ClearCanvasNavigationFeedback();
        _spacePanPointerActive = true;
        _stage.Capture = true;
        _lastMouse = location;
        _viewReferencePanning = IsSceneReferenceView();
        _viewPanning = !_viewReferencePanning;
        _firstCanvasPanMove = _viewPanning;
        _panHandCursorActive = false;
        _panHandGrabbing = false;
        _stage.ClearBrushTipCursor();
        _stage.ClearFillToolCursor();
        ClearFillHoverPreview();
        _stage.Cursor = EngineCursor(StageControl.SelectionArrowCursorFeedback.Move);
        return true;
    }

    private bool CanvasViewDragActive =>
        _viewPanning || _viewZooming || _viewOrbiting || _viewReferencePanning || _viewReferenceZooming;

    private readonly System.Windows.Forms.Timer _viewNavigationIdleTimer = new() { Interval = 250 };
    private bool _transientViewNavigationActive;
    private long _lastViewNavigationInput;
    private long _lastNavigationStatusUpdate;
    private bool _firstCanvasPanMove;
    // 只有中键画布平移会使用手形光标：按住张开、拖动握紧；空格临时平移保持原有箭头。
    private bool _panHandCursorActive;
    private bool _panHandGrabbing;
    private bool CanvasNavigationFeedbackSuspended =>
        CanvasViewDragActive || _transientViewNavigationActive || _spacePanHeld;

    private void BeginTransientViewNavigation(Point? zoomPointer = null)
    {
        // Preserve live drawing/edit sessions; only suppress idle tool feedback.
        if (_lastMouse is not null || _tabletPressurePointerId is not null) return;
        var enteringNavigation = !_transientViewNavigationActive;
        _transientViewNavigationActive = true;
        _lastViewNavigationInput = Stopwatch.GetTimestamp();
        if (enteringNavigation) ClearCanvasNavigationFeedback(zoomPointer);
        else if (zoomPointer is { } screen) UpdateZoomBrushTip(screen);
        // The tick checks the last input timestamp. Recreating the native timer
        // and clearing every overlay on every wheel event stalls navigation.
        if (!_viewNavigationIdleTimer.Enabled) _viewNavigationIdleTimer.Start();
    }

    private void EndTransientViewNavigation(bool restoreFeedback)
    {
        _viewNavigationIdleTimer.Stop();
        if (!_transientViewNavigationActive) return;
        _transientViewNavigationActive = false;
        if (!restoreFeedback)
        {
            _stage.CancelSmoothZoom();
            _stage.ClearBrushTipCursor();
        }
        if (!IsDisposed && !Disposing) UpdateStatusBar();
        if (restoreFeedback) PostDeferredPresentationRefresh();
        if (!restoreFeedback || IsDisposed || Disposing || CanvasViewDragActive || _lastMouse is not null) return;
        var screen = _stage.PointToClient(Cursor.Position);
        if (_stage.ClientRectangle.Contains(screen))
            StageMouseMove(_stage, new MouseEventArgs(MouseButtons.None, 0, screen.X, screen.Y, 0));
    }

    private void TickViewNavigationIdle()
    {
        if (_transientViewNavigationActive
            && (_stage.SmoothZoomActive
                || Stopwatch.GetElapsedTime(_lastViewNavigationInput).TotalMilliseconds < _viewNavigationIdleTimer.Interval)) return;
        EndTransientViewNavigation(restoreFeedback: true);
    }

    private void StageMouseWheel(object? sender, MouseEventArgs e)
    {
        if (e.Delta == 0 || ReferenceCameraRightLookSessionActive || _lassoPointerActive) return;
        BeginTransientViewNavigation(e.Location);
        if (IsSceneReferenceView()) _stage.ScrollReferenceCamera(e.Delta, zoomOnly: IsControlPressed());
        else _stage.ZoomAtSmooth(e.Location, MathF.Pow(StageControl.WheelZoomStepBase, e.Delta / 120f));
        UpdateNavigationStatusThrottled();
    }

    // StatusStrip 文本变化会触发额外 GDI 重排；连续导航时合并更新，停下后再补齐精确值。
    private void UpdateNavigationStatusThrottled()
    {
        var now = Stopwatch.GetTimestamp();
        if (Stopwatch.GetElapsedTime(_lastNavigationStatusUpdate, now).TotalMilliseconds < 100) return;
        _lastNavigationStatusUpdate = now;
        SetToolStripText(_zoomStatus, $"Zoom {_stage.ActiveViewZoom * 100:0}%");
    }

    // The tip follows pointer input and the stage scales it on each zoom frame.
    // Keep scene hit testing and deferred hover callbacks suspended.
    private void UpdateZoomBrushTip(Point screen)
    {
        if ((IsBrushTool(_tool) || _tool == ToolMode.Eraser && !_drawSettings.PointEraser)
            && !_spacePanHeld && !_brushColorPaletteActive
            && _stage.ClientRectangle.Contains(screen) && !IsSceneReferenceView() && !IsShotDirectorContext())
            _stage.SetBrushTipCursor(screen, ActiveBrushShape(), ActiveStrokeUnits(), _tool == ToolMode.Eraser);
        else
            _stage.ClearBrushTipCursor();
    }

    private void ClearCanvasNavigationFeedback(Point? zoomPointer = null)
    {
        _pendingHoverScreen = null;
        if (zoomPointer is { } screen) UpdateZoomBrushTip(screen);
        else _stage.ClearBrushTipCursor();
        _stage.ClearFillToolCursor();
        ClearFillHoverPreview();
        _stage.ClearHoveredLineElement();
        _stage.ClearPenAnchorGuides();
        _stage.SetMotionTrackHover(-1);
        ClearMotionTrackHoverHint();
        ClearShotFramingFeedback();
        _stage.SetSceneLightGizmoHover(SceneLightGizmoHandleHit.None);
        _stage.SetSpatialTransformHover(SpatialTransformHandleHit.None);
        ClearSnapPointPresentation();
    }

    private bool UpdateCanvasViewDrag(MouseEventArgs e)
    {
        if (!CanvasViewDragActive || _lastMouse is not { } previous) return false;
        var dx = e.X - previous.X;
        var dy = e.Y - previous.Y;
        _lastMouse = e.Location;
        // Navigation owns this move before tool hover, snapping or geometry queries.
        if (_viewReferencePanning)
        {
            _stage.PanReferenceCamera(dx, dy);
            if (_panHandCursorActive && !_panHandGrabbing)
            {
                _panHandGrabbing = true;
                _stage.Cursor = EngineCursor(StageControl.SelectionArrowCursorFeedback.PanHandGrab);
            }
        }
        else if (_viewReferenceZooming) _stage.DollyReferenceCameraByPixels(dy);
        else if (_viewPanning && (dx != 0 || dy != 0))
        {
            _stage.Pan(dx, dy);
            if (_firstCanvasPanMove)
            {
                _firstCanvasPanMove = false;
                _stage.PresentPendingInteractiveFrame(force: true);
            }
            if (_panHandCursorActive && !_panHandGrabbing)
            {
                _panHandGrabbing = true;
                _stage.Cursor = EngineCursor(StageControl.SelectionArrowCursorFeedback.PanHandGrab);
            }
        }
        else if (_viewZooming)
        {
            UpdateZoomBrushTip(e.Location);
            var factor = Math.Clamp(Math.Exp(-dy * 0.01), 0.2, 5.0);
            _stage.ZoomAt(e.Location, (float)factor, interactivePreview: true);
            UpdateNavigationStatusThrottled();
        }
        else if (_viewOrbiting) _stage.RotateReferenceCamera(dx, dy);
        return true;
    }

    private void EndTemporaryCanvasPanPointer()
    {
        if (!_spacePanPointerActive) return;
        _spacePanPointerActive = false;
        _lastMouse = null;
        _viewPanning = false;
        _viewReferencePanning = false;
        _firstCanvasPanMove = false;
        if (_stage.Capture) _stage.Capture = false;
        RefreshInteractionCursorAtPointer();
    }

    private void ReleaseTemporaryCanvasPan()
    {
        if (!_spacePanHeld && !_spacePanPointerActive) return;
        _spacePanHeld = false;
        EndTemporaryCanvasPanPointer();
        RefreshInteractionCursorAtPointer();
    }

    private void CancelTemporaryCanvasPan()
    {
        _spacePanKeyDown = false;
        ReleaseTemporaryCanvasPan();
    }

    internal static bool IsAltEyedropperTool(ToolMode tool)
    {
        return tool == ToolMode.Fill;
    }

    // Holding Alt over the Fill tool must not steal the button from a gesture that already owns
    // the pointer, nor start while a text editor has the keyboard.
    internal static bool CanStartTemporaryEyedropper(
        ToolMode tool,
        bool altKeyDown,
        bool editorFocused,
        bool windowVisible,
        bool pointerInteractionActive)
    {
        return altKeyDown
            && windowVisible
            && !editorFocused
            && !pointerInteractionActive
            && IsAltEyedropperTool(tool);
    }

    internal static ToolMode EffectiveToolForAltEyedropper(ToolMode tool, bool eyedropperHeld)
    {
        return eyedropperHeld && IsAltEyedropperTool(tool) ? ToolMode.Eyedropper : tool;
    }

    private bool IsTemporaryEyedropperActive()
    {
        return _altEyedropperHeld && IsAltEyedropperTool(_tool);
    }

    private ToolMode EffectiveStageTool()
    {
        return EffectiveToolForAltEyedropper(_tool, _altEyedropperHeld);
    }

    private bool TryHoldTemporaryEyedropper()
    {
        if (_altKeyDown) return _altEyedropperHeld;
        _altKeyDown = true;
        if (IsTemporaryEyedropperActive()) return true;
        // A pointer gesture that is already running (pan, lasso, gradient handle, spatial drag)
        // owns the button; the eyedropper must not interrupt it.
        var pointerInteractionActive = _spacePanKeyDown
            || _spacePanPointerActive
            || _lassoPointerActive
            || _lastMouse is not null
            || _freehandDrawing
            || _marqueeSelecting
            || _traditionalPenPointerDown
            || _penSegmentDragging
            || _gradientHandle != GradientHandleKind.None
            || _gradientEditSnapshot is not null
            || _spatialTransformPointerSession is not null
            || _viewPanning
            || _viewZooming
            || _viewOrbiting
            || _viewReferencePanning
            || _viewReferenceZooming;
        if (!CanStartTemporaryEyedropper(
                tool: _tool,
                altKeyDown: true,
                editorFocused: ContainsFocusedEditor(this),
                windowVisible: !IsDisposed && Visible,
                pointerInteractionActive: pointerInteractionActive)
            || _materialEditSession is not null)
        {
            _altKeyDown = false;
            return false;
        }

        _altEyedropperHeld = true;
        HideBrushColorPalette();
        _stage.ClearBrushTipCursor();
        _stage.ClearFillToolCursor();
        ClearFillHoverPreview();
        _stage.Cursor = EngineCursor(StageControl.SelectionArrowCursorFeedback.Crosshair);
        return true;
    }
    private void ReleaseTemporaryEyedropper()
    {
        _altKeyDown = false;
        // The gradient carry-over belongs to the sample gesture: ending the eyedropper (Alt release,
        // tool switch, deactivation) must not leave it able to swallow the next stage mouse-up.
        _eyedropperSamplesGradient = false;
        if (!_altEyedropperHeld) return;
        _altEyedropperHeld = false;
        RefreshInteractionCursorAtPointer();
    }

    private void CancelTemporaryEyedropper()
    {
        ReleaseTemporaryEyedropper();
    }


    private bool ApplyTemporaryCanvasPanCursor()
    {
        if (!_spacePanHeld && !_spacePanPointerActive) return false;
        _stage.ClearBrushTipCursor();
        _stage.ClearFillToolCursor();
        ClearFillHoverPreview();
        _stage.Cursor = EngineCursor(StageControl.SelectionArrowCursorFeedback.Move);
        return true;
    }

    private DrawingObjectInstanceDefinition? SelectedSceneInstance()
    {
        if (string.IsNullOrWhiteSpace(_selectedSceneInstanceId) || IsSceneMaskEditing()) return null;
        if (IsSceneCompositionContext() && ActiveScene() is { } scene)
            return EditableSceneInstance(scene, _selectedSceneInstanceId);
        return EnumerateEditableInstances().FirstOrDefault(instance => instance.Id == _selectedSceneInstanceId);
    }

    private static DrawingObjectInstanceDefinition? EditableSceneInstance(SceneDefinition scene, string id)
    {
        if (scene.FindInstance(id) is not { EditorHidden: false, EditorLocked: false } instance) return null;
        var layer = Array.IndexOf(scene.DrawingScene.LayerIds, instance.SceneLayerId);
        return layer >= 0 && !scene.DrawingScene.IsLayerEffectivelyLocked(layer) ? instance : null;
    }

    private IReadOnlyList<DrawingObjectInstanceDefinition> SelectedSceneInstances()
    {
        if (_selectedSceneInstanceIds.Count == 0) return [];
        return EnumerateEditableInstances(_selectedSceneInstanceIds).ToArray();
    }

    private IReadOnlyList<DrawingObjectInstanceDefinition> ActiveEditableInstances() =>
        EnumerateEditableInstances().ToArray();

    private IEnumerable<DrawingObjectInstanceDefinition> EnumerateEditableInstances(HashSet<string>? ids = null)
    {
        if (IsSceneMaskEditing()) yield break;
        var composition = IsSceneCompositionContext();
        var sceneDefinition = composition ? ActiveScene() : null;
        IEnumerable<DrawingObjectInstanceDefinition> instances = composition
            ? sceneDefinition?.Instances ?? []
            : ActiveDrawingObject()?.Instances ?? [];
        if (sceneDefinition is not null && ids is not null && ids.Count < sceneDefinition.Instances.Count / 4)
        {
            // Multi-selection follows scene order, even after reordering or undo.
            if (ids.Count == 1)
            {
                if (EditableSceneInstance(sceneDefinition, ids.First()) is { } match) yield return match;
                yield break;
            }
            instances = ids.Select(sceneDefinition.InstanceIndex).Where(i => i >= 0).Order()
                .Select(i => sceneDefinition.Instances[i]);
            ids = null;
        }
        // Check a layer's inherited locks only once per query. Never retain the
        // result across edits to the hierarchy or the current editing context.
        Dictionary<string, bool>? editableLayers = null;
        if (sceneDefinition is not null) editableLayers = new(StringComparer.Ordinal);
        foreach (var instance in instances)
        {
            if (ids is not null && !ids.Contains(instance.Id)) continue;
            if (instance.EditorHidden || instance.EditorLocked) continue;
            if (sceneDefinition is not null)
            {
                var layerId = instance.SceneLayerId;
                if (layerId is null) continue;
                if (editableLayers is null || !editableLayers.TryGetValue(layerId, out var editable))
                {
                    var layer = Array.IndexOf(sceneDefinition.DrawingScene.LayerIds, layerId);
                    editable = layer >= 0 && !sceneDefinition.DrawingScene.IsLayerEffectivelyLocked(layer);
                    if (editableLayers is not null) editableLayers[layerId] = editable;
                }
                if (!editable) continue;
            }
            yield return instance;
        }
    }

    private void RestoreTimelineInstanceSelection(
        IReadOnlyCollection<string> instanceIds,
        string? primaryInstanceId)
    {
        var candidates = EnumerateEditableInstances(instanceIds.ToHashSet(StringComparer.Ordinal)).ToArray();
        var resolved = ResolveTimelineInstanceSelection(candidates, instanceIds, primaryInstanceId);
        if (resolved.Instances.Length == 0) return;
        SetSceneInstanceSelection(resolved.Instances, resolved.Primary);
    }

    internal static (DrawingObjectInstanceDefinition[] Instances, DrawingObjectInstanceDefinition? Primary)
        ResolveTimelineInstanceSelection(
            IReadOnlyList<DrawingObjectInstanceDefinition> availableInstances,
            IReadOnlyCollection<string> instanceIds,
            string? primaryInstanceId)
    {
        ArgumentNullException.ThrowIfNull(availableInstances);
        ArgumentNullException.ThrowIfNull(instanceIds);
        if (instanceIds.Count == 0) return ([], null);

        var selectedIds = instanceIds.ToHashSet(StringComparer.Ordinal);
        var instances = availableInstances
            .Where(instance => selectedIds.Contains(instance.Id))
            .ToArray();
        var primary = instances.FirstOrDefault(instance =>
            string.Equals(instance.Id, primaryInstanceId, StringComparison.Ordinal));
        return (instances, primary ?? instances.LastOrDefault());
    }

    private VectorScene ActiveInstanceCompositionScene()
    {
        return IsSceneCompositionContext() ? _sceneEditStage : _drawingObjectUnderlayStage;
    }

    private SceneCompositionResult ActiveInstanceCompositionResult()
    {
        return IsSceneCompositionContext() ? _sceneCompositionResult : _drawingObjectUnderlayResult;
    }

    private bool TryResolveSceneInstanceAt(PointF world, out DrawingObjectInstanceDefinition instance)
    {
        var compositionScene = ActiveInstanceCompositionScene();
        var scene = IsSceneCompositionContext() ? ActiveScene() : null;
        if (!TryResolveCompositionInstance(
            compositionScene,
            ActiveInstanceCompositionResult(),
            scene?.Instances ?? ActiveEditableInstances(),
            world,
            0,
            SelectionToleranceWorld(),
            out instance,
            UsesFlatSceneMaskSelectionClipping(compositionScene)
                ? _stage.SceneCompositionMaskClips
                : null,
            _stage, scene)) return false;
        if (IsSceneCompositionContext() && !IsSceneDrawingContext()) return true;

        var localHit = _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
        if (!localHit.IsValid || !_scene.IsObjectSelectable(localHit.Key.ObjectIndex, _frame)) return true;
        var hostLayer = Array.IndexOf(_scene.LayerIds, instance.SceneLayerId);
        if (hostLayer >= 0 && hostLayer <= _scene.ObjectLayer[localHit.Key.ObjectIndex]) return true;
        instance = null!;
        return false;
    }

    internal static bool TryResolveCompositionInstance(
        VectorScene compositionScene,
        SceneCompositionResult compositionResult,
        IReadOnlyList<DrawingObjectInstanceDefinition> instances,
        PointF world,
        int frame,
        float toleranceWorld,
        out DrawingObjectInstanceDefinition instance,
        IReadOnlyList<SceneCompositionMaskClip>? maskClips = null,
        StageControl? maskStage = null,
        SceneDefinition? editableScene = null)
    {
        ArgumentNullException.ThrowIfNull(compositionScene);
        ArgumentNullException.ThrowIfNull(compositionResult);
        ArgumentNullException.ThrowIfNull(instances);
        instance = null!;
        if (maskStage is not null && compositionResult.LayerMasks is { ContentsByMaskLayer.Count: > 0 } plan)
        {
            using var regions = new SceneCompositionMaskRegions(compositionScene, plan, frame,
                index => maskStage.CreateCompositionMaskObjectPaths(compositionScene, index));
            var screen = maskStage.WorldToScreen(world.X, world.Y);
            var hit = compositionScene.HitTestElement(world, frame, toleranceWorld, objectIndex =>
            {
                var layer = compositionScene.ObjectLayer[objectIndex];
                if (StageControl.IsCompositionMaskArtworkHidden(compositionScene, plan, layer)) return false;
                using var clip = regions.CreateLayerClip(layer);
                return clip is null || clip.IsVisible(screen);
            });
            return hit.IsValid && TryResolveCompositionObjectOwner(
                compositionResult, instances, hit.Key.ObjectIndex, out instance, editableScene);
        }
        if (!SceneMaskSelectionHasClips(compositionScene, maskClips))
        {
            var hit = compositionScene.HitTestElement(world, frame, toleranceWorld);
            return hit.IsValid
                && TryResolveCompositionObjectOwner(
                    compositionResult,
                    instances,
                    hit.Key.ObjectIndex,
                    out instance, editableScene);
        }

        var visibleHit = compositionScene.HitTestElement(
            world,
            frame,
            toleranceWorld,
            objectIndex => SceneMaskSelectionPointVisible(
                compositionScene,
                objectIndex,
                world,
                maskClips!));
        return visibleHit.IsValid
            && TryResolveCompositionObjectOwner(
                compositionResult,
                instances,
                visibleHit.Key.ObjectIndex,
                out instance, editableScene);
    }

    internal static IReadOnlyList<DrawingObjectInstanceDefinition> FindCompositionInstancesInsideBounds(
        VectorScene compositionScene,
        SceneCompositionResult compositionResult,
        IReadOnlyList<DrawingObjectInstanceDefinition> instances,
        RectangleF bounds,
        IReadOnlyList<SceneCompositionMaskClip>? maskClips = null)
    {
        ArgumentNullException.ThrowIfNull(compositionScene);
        ArgumentNullException.ThrowIfNull(compositionResult);
        ArgumentNullException.ThrowIfNull(instances);
        if (instances.Count == 0 || bounds.Width <= 0.001f || bounds.Height <= 0.001f) return [];

        var applyMaskClips = SceneMaskSelectionHasClips(compositionScene, maskClips);
        var boundsByInstanceId = new Dictionary<string, RectangleF>(StringComparer.Ordinal);
        for (var objectIndex = 0; objectIndex < compositionScene.ObjectCount; objectIndex++)
        {
            if (!compositionResult.TryGetOwner(objectIndex, out var owner)) continue;
            var rootInstanceId = string.IsNullOrWhiteSpace(owner.RootInstanceId) ? owner.InstanceId : owner.RootInstanceId;
            var objectBounds = RectangleF.Empty;
            if (applyMaskClips
                && !TryGetSceneMaskSelectionVisibleBounds(
                    compositionScene,
                    objectIndex,
                    maskClips!,
                    out objectBounds))
            {
                continue;
            }
            if (!applyMaskClips) objectBounds = compositionScene.GetObjectWorldBounds(objectIndex);
            boundsByInstanceId[rootInstanceId] = boundsByInstanceId.TryGetValue(rootInstanceId, out var current)
                ? RectangleF.Union(current, objectBounds)
                : objectBounds;
        }

        return instances
            .Where(instance => boundsByInstanceId.TryGetValue(instance.Id, out var instanceBounds)
                && bounds.Contains(instanceBounds.Left, instanceBounds.Top)
                && bounds.Contains(instanceBounds.Right, instanceBounds.Bottom))
            .ToArray();
    }

    internal static IReadOnlyList<DrawingObjectInstanceDefinition> FindCompositionInstancesTouchingMarquee(
        VectorScene compositionScene,
        SceneCompositionResult compositionResult,
        IReadOnlyList<DrawingObjectInstanceDefinition> instances,
        PointF[] marquee,
        IReadOnlyList<SceneCompositionMaskClip>? maskClips = null)
    {
        if (instances.Count == 0 || marquee.Length < 3) return [];

        var bounds = RectangleF.FromLTRB(marquee.Min(point => point.X), marquee.Min(point => point.Y),
            marquee.Max(point => point.X), marquee.Max(point => point.Y));
        var applyMaskClips = SceneMaskSelectionHasClips(compositionScene, maskClips);
        var hits = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < compositionScene.ObjectCount; index++)
        {
            if (!compositionResult.TryGetOwner(index, out var owner)) continue;
            var rootId = string.IsNullOrWhiteSpace(owner.RootInstanceId) ? owner.InstanceId : owner.RootInstanceId;
            if (hits.Contains(rootId) || !compositionScene.GetObjectWorldBounds(index).IntersectsWith(bounds)) continue;
            PointF[][] contours;
            if (applyMaskClips)
            {
                if (!TryGetSceneMaskSelectionVisibleContours(compositionScene, index, maskClips!, out contours,
                        useStrokeOutlineForUnfilledShapes: true)) continue;
            }
            else
            {
                contours = SceneMaskSelectionObjectContours(compositionScene, index, useStrokeOutlineForUnfilledShapes: true);
            }
            if (VectorScene.ContoursIntersectPolygon(contours, marquee)) hits.Add(rootId);
        }

        return instances.Where(instance => hits.Contains(instance.Id)).ToArray();
    }

    private bool UsesFlatSceneMaskSelectionClipping(VectorScene compositionScene)
    {
        return IsSceneCompositionContext()
            && !IsSceneMaskEditing()
            && !_stage.UsesReferenceProjection
            && ReferenceEquals(compositionScene, _sceneEditStage)
            && _stage.HasSceneCompositionMaskClips(compositionScene);
    }

    private static bool TryResolveCompositionObjectOwner(
        SceneCompositionResult compositionResult,
        IReadOnlyList<DrawingObjectInstanceDefinition> instances,
        int objectIndex,
        out DrawingObjectInstanceDefinition instance,
        SceneDefinition? editableScene = null)
    {
        instance = null!;
        if (!compositionResult.TryGetOwner(objectIndex, out var owner)) return false;
        var rootInstanceId = string.IsNullOrWhiteSpace(owner.RootInstanceId)
            ? owner.InstanceId
            : owner.RootInstanceId;
        instance = editableScene is not null ? EditableSceneInstance(editableScene, rootInstanceId)!
            : instances.FirstOrDefault(candidate => candidate.Id == rootInstanceId)!;
        return instance is not null;
    }

    private static bool SceneMaskSelectionHasClips(
        VectorScene compositionScene,
        IReadOnlyList<SceneCompositionMaskClip>? maskClips)
    {
        return maskClips is { Count: > 0 }
            && maskClips.Any(clip => ReferenceEquals(clip.TargetScene, compositionScene));
    }

    private static bool SceneMaskSelectionPointVisible(
        VectorScene compositionScene,
        int objectIndex,
        PointF world,
        IReadOnlyList<SceneCompositionMaskClip> maskClips)
    {
        foreach (var clip in maskClips)
        {
            if (!ReferenceEquals(clip.TargetScene, compositionScene)
                || !clip.TargetObjectIndices.Contains(objectIndex))
            {
                continue;
            }

            var contours = SceneMaskSelectionMaskContours(clip);
            if (contours.Length == 0 || !SceneMaskSelectionPointInContours(world, contours)) return false;
        }
        return true;
    }

    private static bool TryGetSceneMaskSelectionVisibleBounds(
        VectorScene compositionScene,
        int objectIndex,
        IReadOnlyList<SceneCompositionMaskClip> maskClips,
        out RectangleF bounds)
    {
        bounds = RectangleF.Empty;
        if (!TryGetSceneMaskSelectionVisibleContours(
                compositionScene,
                objectIndex,
                maskClips,
                out var contours))
        {
            return false;
        }

        var left = float.MaxValue;
        var top = float.MaxValue;
        var right = float.MinValue;
        var bottom = float.MinValue;
        foreach (var point in contours.SelectMany(contour => contour))
        {
            left = Math.Min(left, point.X);
            top = Math.Min(top, point.Y);
            right = Math.Max(right, point.X);
            bottom = Math.Max(bottom, point.Y);
        }
        if (left == float.MaxValue || right <= left || bottom <= top) return false;
        bounds = RectangleF.FromLTRB(left, top, right, bottom);
        return !bounds.IsEmpty;
    }

    private static bool TryGetSceneMaskSelectionVisibleContours(
        VectorScene compositionScene,
        int objectIndex,
        IReadOnlyList<SceneCompositionMaskClip> maskClips,
        out PointF[][] contours,
        bool useStrokeOutlineForUnfilledShapes = false)
    {
        contours = [];
        var relevantClips = maskClips
            .Where(clip => ReferenceEquals(clip.TargetScene, compositionScene)
                && clip.TargetObjectIndices.Contains(objectIndex))
            .ToArray();
        if (relevantClips.Length == 0)
        {
            contours = SceneMaskSelectionObjectContours(compositionScene, objectIndex, useStrokeOutlineForUnfilledShapes);
            return contours.Length > 0;
        }

        try
        {
            var visible = SceneMaskSelectionToClipperPaths(
                SceneMaskSelectionObjectContours(compositionScene, objectIndex, useStrokeOutlineForUnfilledShapes));
            if (visible.Count == 0) return false;
            foreach (var clip in relevantClips)
            {
                var mask = SceneMaskSelectionToClipperPaths(SceneMaskSelectionMaskContours(clip));
                if (mask.Count == 0) return false;
                visible = SceneMaskSelectionIntersect(visible, mask);
                if (visible.Count == 0) return false;
            }

            contours = SceneMaskSelectionFromClipperPaths(visible);
            return contours.Length > 0;
        }
        catch (Exception exception) when (exception is
            ClipperLibException or OverflowException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static PointF[][] SceneMaskSelectionMaskContours(SceneCompositionMaskClip clip)
    {
        if (clip.Frame < 0) return [];
        var maskScene = clip.MaskScene;
        var contours = new List<PointF[]>();
        for (var objectIndex = 0; objectIndex < maskScene.ObjectCount; objectIndex++)
        {
            var layer = maskScene.ObjectLayer[objectIndex];
            if (!maskScene.IsObjectActive(objectIndex, clip.Frame)
                || !maskScene.ShouldRenderLayerContent(layer))
            {
                continue;
            }
            contours.AddRange(SceneMaskSelectionObjectContours(maskScene, objectIndex));
        }
        return contours.ToArray();
    }

    private static PointF[][] SceneMaskSelectionObjectContours(
        VectorScene scene, int objectIndex, bool useStrokeOutlineForUnfilledShapes = false)
    {
        if ((uint)objectIndex >= scene.ObjectCount) return [];
        var shape = scene.ShapeKind[objectIndex];
        var useStrokeOutline = shape is ShapeKind.Line or ShapeKind.Freeform or ShapeKind.BrushStroke
            || useStrokeOutlineForUnfilledShapes && scene.HasStroke(objectIndex) && !scene.HasFill(objectIndex);
        PointF[][] contours;
        if (shape == ShapeKind.Text && scene.TryGetTextWorldContours(objectIndex, out var textContours))
        {
            contours = textContours;
        }
        else if (useStrokeOutline)
        {
            contours = scene.GetStrokeOutlineContours(objectIndex);
        }
        else
        {
            contours = scene.GetDistortedObjectBoundaryContours(objectIndex);
        }

        if (contours.Length == 0)
        {
            if (useStrokeOutline) return [];
            var objectBounds = scene.GetObjectWorldBounds(objectIndex);
            if (objectBounds.IsEmpty) return [];
            contours = [[
                new PointF(objectBounds.Left, objectBounds.Top),
                new PointF(objectBounds.Right, objectBounds.Top),
                new PointF(objectBounds.Right, objectBounds.Bottom),
                new PointF(objectBounds.Left, objectBounds.Bottom)
            ]];
        }
        else if (useStrokeOutline && scene.TryGetObjectDistortionsView(objectIndex, out var distortions))
        {
            contours = contours
                .Select(contour => contour
                    .Select(point =>
                    {
                        var mapped = point;
                        foreach (var distortion in distortions) mapped = distortion.Map(mapped);
                        return mapped;
                    })
                    .ToArray())
                .ToArray();
        }

        return contours
            .Where(contour => contour.Length >= 3
                && contour.All(point => float.IsFinite(point.X) && float.IsFinite(point.Y)))
            .ToArray();
    }

    private const double SceneMaskSelectionClipperScale = 1000d;

    private static Paths64 SceneMaskSelectionToClipperPaths(IEnumerable<PointF[]> contours)
    {
        var result = new Paths64();
        foreach (var contour in contours)
        {
            if (contour.Length < 3) continue;
            var path = new Path64(contour.Length);
            foreach (var point in contour)
            {
                path.Add(new Point64(
                    checked((long)Math.Round(
                        point.X * SceneMaskSelectionClipperScale,
                        MidpointRounding.AwayFromZero)),
                    checked((long)Math.Round(
                        point.Y * SceneMaskSelectionClipperScale,
                        MidpointRounding.AwayFromZero))));
            }
            path = Clipper.StripDuplicates(path, true);
            if (path.Count >= 3 && Math.Abs(Clipper.Area(path)) > double.Epsilon) result.Add(path);
        }
        return result;
    }

    private static Paths64 SceneMaskSelectionIntersect(Paths64 subject, Paths64 clip)
    {
        var result = new Paths64();
        var clipper = new Clipper64 { PreserveCollinear = true };
        clipper.AddSubject(subject);
        clipper.AddClip(clip);
        if (!clipper.Execute(ClipType.Intersection, FillRule.EvenOdd, result)) result.Clear();
        return result;
    }

    private static PointF[][] SceneMaskSelectionFromClipperPaths(Paths64 paths)
    {
        return paths
            .Where(path => path.Count >= 3)
            .Select(path => path
                .Select(point => new PointF(
                    (float)(point.X / SceneMaskSelectionClipperScale),
                    (float)(point.Y / SceneMaskSelectionClipperScale)))
                .ToArray())
            .Where(contour => contour.Length >= 3)
            .ToArray();
    }

    private static bool SceneMaskSelectionPointInContours(
        PointF point,
        IReadOnlyList<PointF[]> contours)
    {
        var inside = false;
        foreach (var contour in contours)
        {
            if (SceneMaskSelectionPointOnBoundary(point, contour)) return true;
            if (SceneMaskSelectionPointInPolygon(point, contour)) inside = !inside;
        }
        return inside;
    }

    private static bool SceneMaskSelectionPointInPolygon(PointF point, IReadOnlyList<PointF> polygon)
    {
        if (polygon.Count < 3) return false;
        var inside = false;
        for (int current = 0, previous = polygon.Count - 1;
             current < polygon.Count;
             previous = current++)
        {
            var a = polygon[current];
            var b = polygon[previous];
            if ((a.Y > point.Y) == (b.Y > point.Y)) continue;
            var crossingX = (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X;
            if (point.X < crossingX) inside = !inside;
        }
        return inside;
    }

    private static bool SceneMaskSelectionPointOnBoundary(PointF point, IReadOnlyList<PointF> polygon)
    {
        if (polygon.Count < 2) return false;
        const double epsilonSquared = 0.000001d;
        for (var index = 0; index < polygon.Count; index++)
        {
            var start = polygon[index];
            var end = polygon[(index + 1) % polygon.Count];
            var dx = (double)end.X - start.X;
            var dy = (double)end.Y - start.Y;
            var lengthSquared = dx * dx + dy * dy;
            var parameter = lengthSquared <= epsilonSquared
                ? 0d
                : Math.Clamp(
                    ((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared,
                    0d,
                    1d);
            var offsetX = point.X - (start.X + dx * parameter);
            var offsetY = point.Y - (start.Y + dy * parameter);
            if (offsetX * offsetX + offsetY * offsetY <= epsilonSquared) return true;
        }
        return false;
    }

    private static IReadOnlyList<DrawingObjectInstanceDefinition> FindVisibleCompositionInstances(
        SceneCompositionResult compositionResult,
        IReadOnlyList<DrawingObjectInstanceDefinition> instances)
    {
        ArgumentNullException.ThrowIfNull(compositionResult);
        ArgumentNullException.ThrowIfNull(instances);

        var visibleIds = compositionResult.ObjectOwners.Values
            .Select(owner => string.IsNullOrWhiteSpace(owner.RootInstanceId) ? owner.InstanceId : owner.RootInstanceId)
            .ToHashSet(StringComparer.Ordinal);
        return instances.Where(instance => visibleIds.Contains(instance.Id)).ToArray();
    }

    private bool TryGetSelectedSceneInstanceBounds(out RectangleF bounds)
    {
        bounds = RectangleF.Empty;
        if (SelectedSceneInstances().Count == 0) return false;
        if (_selectedSceneInstanceObjectIndices.Length == 0) RefreshSelectedSceneInstanceObjectIndices();
        var compositionScene = ActiveInstanceCompositionScene();
        var found = false;
        foreach (var index in _selectedSceneInstanceObjectIndices)
        {
            if ((uint)index >= compositionScene.ObjectCount) continue;
            var objectBounds = compositionScene.CompositionBounds?[index] ?? compositionScene.GetObjectWorldBounds(index);
            bounds = found ? RectangleF.Union(bounds, objectBounds) : objectBounds;
            found = true;
        }

        return found && bounds.Width > 0.001f && bounds.Height > 0.001f;
    }

    private bool TryGetSelectedSceneInstanceFrame(out TransformOverlayFrame frame)
    {
        frame = default;
        var instances = SelectedSceneInstances();
        if (instances.Count != 1) return false;
        if (_selectedSceneInstanceObjectIndices.Length == 0) RefreshSelectedSceneInstanceObjectIndices();

        var state = instances[0].EvaluateState(_frame);
        var transform = DrawingObjectInstanceDefinition.CreatePlanarTransform(state);
        if (!Matrix3x2.Invert(transform, out var inverse)) return false;

        var compositionScene = ActiveInstanceCompositionScene();
        var minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        foreach (var objectIndex in _selectedSceneInstanceObjectIndices)
        {
            if ((uint)objectIndex >= compositionScene.ObjectCount) continue;
            if (compositionScene.Angle[objectIndex] == 0
                && compositionScene.TryGetBitmapObjectData(objectIndex, out var bitmap) && !bitmap.IsBrokenApart
                && !compositionScene.TryGetObjectDistortionsView(objectIndex, out _))
            {
                // Intact planar tiles have four corners. Expand the frame without
                // allocating contour arrays for every tile on every drag step.
                var halfWidth = compositionScene.Width[objectIndex] * .5f;
                var halfHeight = compositionScene.Height[objectIndex] * .5f;
                var x = compositionScene.X[objectIndex];
                var y = compositionScene.Y[objectIndex];
                Include(x - halfWidth, y - halfHeight);
                Include(x + halfWidth, y - halfHeight);
                Include(x + halfWidth, y + halfHeight);
                Include(x - halfWidth, y + halfHeight);
                continue;
            }
            var contours = compositionScene.GetObjectBoundaryContours(objectIndex);
            if (contours.Length == 0)
            {
                var bounds = compositionScene.GetObjectWorldBounds(objectIndex);
                contours = [[
                    new PointF(bounds.Left, bounds.Top),
                    new PointF(bounds.Right, bounds.Top),
                    new PointF(bounds.Right, bounds.Bottom),
                    new PointF(bounds.Left, bounds.Bottom)
                ]];
            }

            foreach (var contour in contours)
                foreach (var point in contour) Include(point.X, point.Y);
        }

        void Include(float x, float y)
        {
            var local = Vector2.Transform(new Vector2(x, y), inverse);
            minimum = Vector2.Min(minimum, local);
            maximum = Vector2.Max(maximum, local);
        }

        if (!float.IsFinite(minimum.X)
            || !float.IsFinite(minimum.Y)
            || !float.IsFinite(maximum.X)
            || !float.IsFinite(maximum.Y)
            || maximum.X - minimum.X <= 0.001f
            || maximum.Y - minimum.Y <= 0.001f)
        {
            return false;
        }

        var origin = Vector2.Transform(minimum, transform);
        var right = Vector2.Transform(new Vector2(maximum.X, minimum.Y), transform);
        var bottom = Vector2.Transform(new Vector2(minimum.X, maximum.Y), transform);
        frame = new TransformOverlayFrame(
            new PointF(origin.X, origin.Y),
            new PointF(right.X - origin.X, right.Y - origin.Y),
            new PointF(bottom.X - origin.X, bottom.Y - origin.Y));
        return frame.IsValid;
    }

    private void RefreshSelectedSceneInstanceObjectIndices()
    {
        if (_selectedSceneInstanceIds.Count == 0)
        {
            _selectedSceneInstanceObjectIndices = [];
            return;
        }

        var compositionScene = ActiveInstanceCompositionScene();
        var compositionResult = ActiveInstanceCompositionResult();
        var indices = new List<int>();
        for (var index = 0; index < compositionScene.ObjectCount; index++)
        {
            if (!compositionResult.TryGetOwner(index, out var owner)) continue;
            var rootInstanceId = string.IsNullOrWhiteSpace(owner.RootInstanceId) ? owner.InstanceId : owner.RootInstanceId;
            if (_selectedSceneInstanceIds.Contains(rootInstanceId)) indices.Add(index);
        }

        _selectedSceneInstanceObjectIndices = indices.ToArray();
    }

    private bool IsPointerInsideSelectedSceneInstance(PointF world)
    {
        if (!TryGetSelectedSceneInstanceBounds(out var bounds)) return false;
        var tolerance = SelectionToleranceWorld();
        bounds.Inflate(tolerance, tolerance);
        if (!bounds.Contains(world)) return false;

        var compositionScene = ActiveInstanceCompositionScene();
        if (!UsesFlatSceneMaskSelectionClipping(compositionScene)) return true;
        if (_selectedSceneInstanceObjectIndices.Length == 0) RefreshSelectedSceneInstanceObjectIndices();
        foreach (var objectIndex in _selectedSceneInstanceObjectIndices)
        {
            if (!TryGetSceneMaskSelectionVisibleBounds(
                    compositionScene,
                    objectIndex,
                    _stage.SceneCompositionMaskClips,
                    out var visibleBounds))
            {
                continue;
            }
            visibleBounds.Inflate(tolerance, tolerance);
            if (visibleBounds.Contains(world)
                && SceneMaskSelectionPointVisible(
                    compositionScene,
                    objectIndex,
                    world,
                    _stage.SceneCompositionMaskClips))
            {
                return true;
            }
        }
        return false;
    }

    private void SetSceneInstanceSelection(DrawingObjectInstanceDefinition instance, bool additive = false)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ClearSceneOpticsLightSelection();
        if (!_selectedSceneInstanceIds.Contains(instance.Id)
            || !additive && (_selectedSceneInstanceIds.Count != 1 || _selectedObjects.Count != 0))
        {
            _retainedTransformFrame = default;
        }
        if (!string.Equals(_selectedSceneInstanceId, instance.Id, StringComparison.Ordinal)) _transformFocus = null;
        if (!additive) _selectedSceneInstanceIds.Clear();
        _selectedSceneInstanceIds.Add(instance.Id);
        _selectedSceneInstanceId = instance.Id;
        _timeline.SelectSingleLayerTarget(instance.SceneLayerId, notifyActiveLayerChanged: false);
        if (_stage.Capture && !IsBlockSceneLayerEditing()) DismissStageLayerContentHighlight();
        if (!additive)
        {
            _selectedObjects.Clear();
            _selectedElements.Clear();
            _selectedObject = -1;
            _selectedElement = DrawingElementHit.None;
        }
        RefreshSelectedSceneInstanceObjectIndices();
        SyncSelectionToStage();
        UpdateSceneInstanceSelectionOverlay();
        // Selecting a different instance changes whether (and which) motion track is available, so
        // the timeline toggle and the Stage overlay must be refreshed here rather than only on the
        // next onion-skin rebuild.
        RebuildMotionTrackPreview();
    }

    private void SetSceneInstanceSelection(
        IEnumerable<DrawingObjectInstanceDefinition> instances,
        DrawingObjectInstanceDefinition? primary = null)
    {
        SetSceneInstanceSelectionCore(instances, primary, preserveDrawingSelection: false);
    }

    private void SetSceneInstanceSelectionCore(
        IEnumerable<DrawingObjectInstanceDefinition> instances,
        DrawingObjectInstanceDefinition? primary,
        bool preserveDrawingSelection,
        bool syncTimelineLayer = true)
    {
        var selected = instances
            .Where(instance => instance is not null)
            .DistinctBy(instance => instance.Id, StringComparer.Ordinal)
            .ToArray();
        if (selected.Length == 0)
        {
            ClearSelection();
            return;
        }

        ClearSceneOpticsLightSelection();
        if (!_selectedSceneInstanceIds.SetEquals(selected.Select(instance => instance.Id))
            || !preserveDrawingSelection && _selectedObjects.Count != 0)
        {
            _retainedTransformFrame = default;
        }
        _selectedSceneInstanceIds.Clear();
        foreach (var instance in selected) _selectedSceneInstanceIds.Add(instance.Id);
        var nextPrimary = primary is not null && _selectedSceneInstanceIds.Contains(primary.Id)
            ? primary
            : selected[^1];
        if (!string.Equals(_selectedSceneInstanceId, nextPrimary.Id, StringComparison.Ordinal)) _transformFocus = null;
        _selectedSceneInstanceId = nextPrimary.Id;
        _timeline.SelectSingleLayerTarget(nextPrimary.SceneLayerId, notifyActiveLayerChanged: false);
        if (_stage.Capture && !IsBlockSceneLayerEditing()) DismissStageLayerContentHighlight();
        if (!preserveDrawingSelection)
        {
            _selectedObjects.Clear();
            _selectedElements.Clear();
            _selectedObject = -1;
            _selectedElement = DrawingElementHit.None;
        }
        RefreshSelectedSceneInstanceObjectIndices();
        SyncSelectionToStage(syncTimelineLayer: syncTimelineLayer);
        UpdateSceneInstanceSelectionOverlay();
        RebuildMotionTrackPreview();
    }

    private void SetMixedSelection(
        IEnumerable<int> objectIndices,
        IEnumerable<DrawingObjectInstanceDefinition> instances,
        DrawingObjectInstanceDefinition? primaryInstance = null,
        bool deferPresentation = false)
    {
        SetSelection(objectIndices, deferPresentation: deferPresentation);
        var selectedInstances = instances.DistinctBy(instance => instance.Id, StringComparer.Ordinal).ToArray();
        if (selectedInstances.Length > 0)
        {
            SetSceneInstanceSelectionCore(
                selectedInstances,
                primaryInstance,
                preserveDrawingSelection: true);
        }
    }

    private void SetMixedSelection(
        IEnumerable<DrawingElementHit> hits,
        DrawingElementHit primary,
        IEnumerable<DrawingObjectInstanceDefinition> instances,
        DrawingObjectInstanceDefinition? primaryInstance = null)
    {
        SetSelection(hits, primary);
        var selectedInstances = instances.DistinctBy(instance => instance.Id, StringComparer.Ordinal).ToArray();
        if (selectedInstances.Length > 0)
        {
            SetSceneInstanceSelectionCore(
                selectedInstances,
                primaryInstance,
                preserveDrawingSelection: true);
        }
    }

    private void ClearSceneInstanceSelection()
    {
        var gizmoMotion = IsScene3DView()
            && _tool == ToolMode.Transform3D
            && _stage.SpatialTransformGizmoVisible
                ? SpatialGizmoMotion.Animated
                : SpatialGizmoMotion.Immediate;
        if (_spatialTransformKeyboardActive) CancelSpatialTransformKeyboard();
        _selectedSceneInstanceId = "";
        _selectedSceneInstanceIds.Clear();
        _selectedSceneInstanceObjectIndices = [];
        _sceneInstanceMoveActive = false;
        _transformFocus = null;
        _retainedTransformFrame = default;
        _stage.SetDrawingObjectSelectionOverlay(RectangleF.Empty);
        _stage.ClearReference3DSelection();
        _stage.ClearSpatialTransformGizmo(gizmoMotion);
    }

    private void UpdateSceneInstanceSelectionOverlay()
    {
        if (UpdateProjectedSceneSelectionPresentation()) return;
        if (_selectedSceneInstanceIds.Count > 1 && _selectedSceneInstanceObjectIndices.Length == 0)
            RefreshSelectedSceneInstanceObjectIndices();
        var members = _selectedSceneInstanceIds.Count > 1
            ? _stage.InstanceBoxes(ActiveInstanceCompositionScene(), ActiveInstanceCompositionResult(),
                _selectedSceneInstanceObjectIndices)
            : [];
        RectangleF bounds;
        bool hasBounds;
        if (members.Length > 0)
        {
            bounds = members.Aggregate(RectangleF.Union);
            hasBounds = true;
        }
        else hasBounds = TryGetSelectedSceneInstanceBounds(out bounds);
        _stage.SetDrawingObjectSelectionOverlay(hasBounds ? bounds : RectangleF.Empty,
            SelectedSceneInstance()?.EvaluatePosition(_frame), boxes: members);
    }

    private void SetSelection(int objectIndex, bool deferPresentation = false)
    {
        ClearSceneInstanceSelection();
        _transformFocus = null;
        _selectedObjects.Clear();
        _selectedElements.Clear();
        _selectedObject = _scene.IsObjectSelectable(objectIndex, _frame) && !IsSceneBlockFace(objectIndex) ? objectIndex : -1;
        if (_selectedObject >= 0) ClearSceneOpticsLightSelection();
        _selectedElement = DrawingElementHit.None;
        if (_selectedObject >= 0)
        {
            _selectedObjects.Add(_selectedObject);
            var selected = new HashSet<int>(_selectedObjects);
            foreach (var index in ExpandImportedComponents([_selectedObject]))
                if (selected.Add(index) && _scene.IsObjectSelectable(index, _frame)
                    && !IsSceneBlockFace(index))
                    _selectedObjects.Add(index);
        }
        SyncSelectionToStage(deferPresentation);
    }

    private void SetSelection(DrawingElementHit hit, bool deferPresentation = false)
    {
        ClearSceneInstanceSelection();
        _transformFocus = null;
        if (!hit.IsValid
            || (uint)hit.Key.ObjectIndex >= _scene.ObjectCount
            || !_scene.IsObjectSelectable(hit.Key.ObjectIndex, _frame) || IsSceneBlockFace(hit.Key.ObjectIndex))
        {
            ClearSelection(deferPresentation);
            return;
        }

        ClearSceneOpticsLightSelection();
        if (IsWholeObjectOnlyObject(hit.Key.ObjectIndex))
        {
            SetSelection(hit.Key.ObjectIndex, deferPresentation);
            return;
        }

        _selectedObjects.Clear();
        _selectedElements.Clear();
        _selectedObject = hit.Key.ObjectIndex;
        _selectedElement = hit;
        _selectedObjects.Add(_selectedObject);
        _selectedElements.Add(hit);
        SyncSelectionToStage(deferPresentation);
    }

    private void AddToSelection(DrawingElementHit hit, bool deferPresentation = false)
    {
        if (!hit.IsValid || (uint)hit.Key.ObjectIndex >= _scene.ObjectCount) return;
        var retainedInstances = SelectedSceneInstances().ToArray();
        var retainedPrimaryInstance = SelectedSceneInstance();
        if (IsWholeObjectOnlyObject(hit.Key.ObjectIndex))
        {
            var importedObjects = _selectedObjects.ToList();
            var component = _stage.SelectionComponent(hit.Key.ObjectIndex);
            if (component > 0 && importedObjects.Contains(hit.Key.ObjectIndex))
                importedObjects.RemoveAll(index => _stage.SelectionComponent(index) == component);
            else if (!importedObjects.Remove(hit.Key.ObjectIndex)) importedObjects.Add(hit.Key.ObjectIndex);
            SetMixedSelection(importedObjects, retainedInstances, retainedPrimaryInstance);
            return;
        }
        if (_selectedElements.Count > 0)
        {
            var elements = _selectedElements.ToList();
            var existing = elements.FindIndex(selected => selected.Key == hit.Key);
            if (existing >= 0) elements.RemoveAt(existing);
            else elements.Add(hit);

            if (elements.Count == 0)
            {
                SetMixedSelection([], retainedInstances, retainedPrimaryInstance);
                return;
            }

            SetMixedSelection(
                elements,
                existing >= 0 ? elements[^1] : hit,
                retainedInstances,
                retainedPrimaryInstance);
            return;
        }

        var objects = _selectedObjects.ToList();
        var objectPosition = objects.IndexOf(hit.Key.ObjectIndex);
        if (objectPosition >= 0) objects.RemoveAt(objectPosition);
        else objects.Add(hit.Key.ObjectIndex);

        if (objects.Count == 0)
        {
            SetMixedSelection([], retainedInstances, retainedPrimaryInstance);
            return;
        }

        SetMixedSelection(objects, retainedInstances, retainedPrimaryInstance);
    }

    private void SetSelection(
        IEnumerable<int> objectIndices,
        bool deferPresentation = false,
        bool allowInactiveObjects = false,
        bool syncTimelineLayer = true)
    {
        ClearSceneInstanceSelection();
        _transformFocus = null;
        _selectedObjects.Clear();
        _selectedElements.Clear();
        _selectedElement = DrawingElementHit.None;
        var seen = new HashSet<int>();
        foreach (var index in ExpandImportedComponents(objectIndices))
        {
            if ((uint)index >= _scene.ObjectCount
                || !allowInactiveObjects && !_scene.IsObjectSelectable(index, _frame)
                || IsSceneBlockFace(index)
                || !seen.Add(index))
            {
                continue;
            }
            _selectedObjects.Add(index);
        }

        _selectedObject = _selectedObjects.Count > 0 ? _selectedObjects[_selectedObjects.Count - 1] : -1;
        SyncSelectionToStage(deferPresentation, syncTimelineLayer);
    }

    private bool SelectAllObjectsInCurrentFrame() => SelectCurrentFrameObjects(invert: false);

    private bool SelectCurrentFrameObjects(bool invert)
    {
        if (IsShotDirectorContext()) return false;
        var objectIndices = Array.Empty<int>();
        if (IsEditableDrawingContext())
        {
            objectIndices = FindSelectableObjectIndices(_scene, _frame);
        }

        var editableInstances = ActiveEditableInstances();
        if (IsEditableDrawingContext())
        {
            editableInstances = editableInstances
                .Where(instance =>
                {
                    var layer = Array.IndexOf(_scene.LayerIds, instance.SceneLayerId);
                    return layer >= 0 && !_scene.IsLayerEffectivelyLocked(layer);
                })
                .ToArray();
        }

        var visibleInstances = FindVisibleCompositionInstances(
            ActiveInstanceCompositionResult(),
            editableInstances);
        if (invert)
        {
            objectIndices = objectIndices.Except(_selectedObjects).ToArray();
            visibleInstances = visibleInstances.Where(instance => !_selectedSceneInstanceIds.Contains(instance.Id)).ToArray();
        }
        if (visibleInstances.Count > 0)
        {
            SetMixedSelection(objectIndices, visibleInstances, visibleInstances[^1]);
        }
        else if (objectIndices.Length > 0)
        {
            SetSelection(objectIndices);
        }
        else
        {
            ClearSelection();
        }

        RequestObjectInspectorForSelection();
        UpdateInspector();
        _stage.Invalidate();
        return true;
    }

    private static int[] FindSelectableObjectIndices(VectorScene scene, int frame)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return Enumerable.Range(0, scene.ObjectCount)
            .Where(index => scene.IsObjectSelectable(index, frame))
            .ToArray();
    }

    private void SetSelection(
        IEnumerable<DrawingElementHit> hits,
        DrawingElementHit primary = default,
        bool deferPresentation = false)
    {
        ClearSceneInstanceSelection();
        _transformFocus = null;
        _selectedObjects.Clear();
        _selectedElements.Clear();
        var seenKeys = new HashSet<DrawingElementKey>();
        var seenObjects = new HashSet<int>();
        foreach (var hit in hits)
        {
            if (!hit.IsValid
                || (uint)hit.Key.ObjectIndex >= _scene.ObjectCount
                || !_scene.IsObjectSelectable(hit.Key.ObjectIndex, _frame)
                || IsSceneBlockFace(hit.Key.ObjectIndex)
                || !seenKeys.Add(hit.Key))
            {
                continue;
            }

            if (seenObjects.Add(hit.Key.ObjectIndex)) _selectedObjects.Add(hit.Key.ObjectIndex);
            if (!IsWholeObjectOnlyObject(hit.Key.ObjectIndex)) _selectedElements.Add(hit);
        }

        var selectedObjects = new HashSet<int>(_selectedObjects);
        foreach (var index in ExpandImportedComponents(_selectedObjects.ToArray()))
            if (selectedObjects.Add(index) && _scene.IsObjectSelectable(index, _frame)
                && !IsSceneBlockFace(index))
                _selectedObjects.Add(index);

        _selectedElement = primary.IsValid
            && !IsWholeObjectOnlyObject(primary.Key.ObjectIndex)
            && _selectedElements.Any(hit => hit.Key == primary.Key)
            ? _selectedElements.First(hit => hit.Key == primary.Key)
            : _selectedElements.Count > 0 ? _selectedElements[^1] : DrawingElementHit.None;
        _selectedObject = primary.IsValid && _selectedObjects.Contains(primary.Key.ObjectIndex)
            ? primary.Key.ObjectIndex
            : _selectedElement.IsValid
                ? _selectedElement.Key.ObjectIndex
                : _selectedObjects.Count > 0 ? _selectedObjects[^1] : -1;
        SyncSelectionToStage(deferPresentation);
    }

    private bool IsImportedSvgObject(int objectIndex)
    {
        return (uint)objectIndex < _scene.ObjectCount
            && _scene.ShapeKind[objectIndex] == ShapeKind.ImportedSvg;
    }

    private bool IsSceneBlockFace(int index) => IsSceneCompositionContext() && ActiveScene()?.BlockGrid is not null
        && !IsBlockSceneLayerEditing()
        && _scene.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey.HasValue;

    private bool IsWholeObjectOnlyObject(int objectIndex)
    {
        if ((uint)objectIndex >= _scene.ObjectCount) return false;
        var shape = _scene.ShapeKind[objectIndex];
        return _stage.IsBlockChunkSelectionMember(objectIndex) || shape is ShapeKind.ImportedSvg or ShapeKind.Text
            || shape == ShapeKind.Bitmap
                && (!_scene.TryGetBitmapObjectData(objectIndex, out var bitmap) || !bitmap.IsBrokenApart)
            || shape == ShapeKind.MixingStroke
                && !_scene.TryGetMixingBrushLocalRegion(objectIndex, out _)
            || _stage.SelectionComponent(objectIndex) > 0;
    }

    /// <summary>
    /// Outside symbol artwork, imported components are selected as one unit: touching any converted part brings the
    /// component's other parts along, so the Stage highlights one rectangular component box
    /// and the component transforms as a whole, like a placed symbol.
    /// </summary>
    private List<int> ExpandImportedComponents(IEnumerable<int> objectIndices)
    {
        var expanded = new List<int>();
        var seen = new HashSet<int>();
        HashSet<int>? components = null;
        foreach (var index in objectIndices)
        {
            if (!seen.Add(index)) continue;
            expanded.Add(index);
            var component = _stage.SelectionComponent(index);
            if (component != 0) (components ??= []).Add(component);
        }

        if (components is not null)
            for (var index = 0; index < _scene.ObjectCount; index++)
                if (components.Contains(_stage.SelectionComponent(index)) && seen.Add(index))
                    expanded.Add(index);
        ExpandBlockSceneChunks(expanded, seen);
        return expanded;
    }

    private void SyncSelectionToStage(
        bool deferPresentation = false,
        bool syncTimelineLayer = true)
    {
        RefreshSelectionArrowFeedback();
        _stage.SetBlockChunkSelectionGrid(BlockSceneSelectionGrid());
        var selectionChanged = _stage.SetSelectionState(
            _selectedObjects,
            _selectedObject,
            _selectedElements,
            _selectedElement);
        NotifyInspectorSelectionChanged(selectionChanged);
        if (syncTimelineLayer && (!IsSceneBuildingContext() || IsSceneDrawingContext()))
        {
            SyncTimelineLayerToPrimarySelection(_scene, _timeline, _selectedObject);
            if (_stage.Capture && (uint)_selectedObject < _scene.ObjectCount
                && _scene.ShapeKind[_selectedObject] != ShapeKind.Bitmap && !IsBlockSceneLayerEditing())
                DismissStageLayerContentHighlight();
        }
        if (_dismissedLayerContentHighlight is not null && _stage.IsBlockChunkSelectionMember(_selectedObject))
        {
            _dismissedLayerContentHighlight = null;
            RefreshStageLayerContentHighlight();
        }
        if (deferPresentation)
        {
            if (selectionChanged) QueueDeferredPresentationRefresh(DeferredPresentationRefresh.All);
            return;
        }

        CancelDeferredPresentationRefresh();
        UpdateTraditionalPenPathHandleOverlay();
        UpdateTransformOverlay();
        UpdateGradientOverlay();
        UpdateFillEdgeBezierOverlay();
    }

    internal static bool SyncTimelineLayerToPrimarySelection(
        VectorScene scene,
        TimelineStrip timeline,
        int primaryObject)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(timeline);
        if ((uint)primaryObject >= scene.ObjectCount) return false;

        var layer = (int)scene.ObjectLayer[primaryObject];
        if ((uint)layer >= scene.LayerCount) return false;
        return timeline.SelectSingleLayerTarget(scene.LayerIds[layer]);
    }

    private void UpdateTraditionalPenPathHandleOverlay()
    {
        _stage.SetPenPathHandlesVisible(HasTraditionalPenPathSelection());
    }

    private void UpdateTransformOverlay()
    {
        if (_tool != ToolMode.Distort || _selectedObjects.Count == 0) _pendingDistortAnchor = null;
        if (IsShotDirectorContext())
        {
            _stage.SetTransformOverlay(false, RectangleF.Empty);
            _stage.SetDistortOverlay(false, default);
            return;
        }
        Matrix4x4? referenceTransform = null;
        if (IsSceneReferenceView())
        {
            UpdateProjectedSceneSelectionPresentation();
            if (!IsProjectedScene2DTransformView())
            {
                _stage.SetTransformOverlay(false, RectangleF.Empty);
                _stage.SetDistortOverlay(false, default);
                return;
            }
            referenceTransform = ProjectedSceneTransformOverlay();
        }

        // When the motion track is driving Free Transform, the box wraps the selected frames'
        // anchors rather than the instance bounds; publishing it here keeps the handles, pivot and
        // hit-testing consistent with what the motion-track overlay draws.
        if (TryPublishMotionTrackTransformOverlay(referenceTransform)) return;
        // While a rotation drag is frozen the box is a rigid body turn of the frame captured at
        // pointer-down. Rebuilding it here from the freshly rotated geometry is exactly what made
        // the box (and the handle under the pointer) slide during the drag, so publish the rotated
        // capture instead of recomputing.
        if (_transformFrameFrozenForRotation && _tool == ToolMode.Transform)
        {
            var frozenFrame = RotatedFrozenTransformFrame(_drawingTransformAccumulatedAngle);
            var frozenFocus = _transformFrozenFocus is { } frozenFocusPoint
                ? RotatePointAround(frozenFocusPoint, _transformFrozenPivot, _drawingTransformAccumulatedAngle)
                : frozenFrame.Center;
            _transformCurrentBounds = frozenFrame.Bounds;
            _stage.SetDistortOverlay(false, default);
            _stage.SetTransformOverlay(true, frozenFrame, frozenFocus, referenceTransform);
            if (IsRotationHandle(_activeTransformHandle))
                _stage.Cursor = CursorForTransformHandle(_activeTransformHandle);
            return;
        }

        if (_tool == ToolMode.Transform && _retainedTransformFrame.IsValid
            && (_selectedObjects.Count != 0 || SelectedSceneInstance() is not null))
        {
            _stage.SetDistortOverlay(false, default);
            _stage.SetTransformOverlay(true, _retainedTransformFrame,
                ActiveTransformFocus(_retainedTransformFrame), referenceTransform);
            return;
        }

        var bounds = RectangleF.Empty;
        TransformOverlayFrame? orientedFrame = null;
        if (_tool is ToolMode.Transform or ToolMode.Distort)
        {
            var includeDrawing = IsBlockSceneLayerEditing() || _tool == ToolMode.Transform && IsEditableDrawingContext();
            if (SelectedSceneInstance() is not null)
            {
                if ((!includeDrawing || _selectedObjects.Count == 0)
                    && TryGetSelectedSceneInstanceFrame(out var frame))
                {
                    orientedFrame = frame;
                    bounds = frame.Bounds;
                }
                else
                {
                    TryGetSelectedSceneInstanceBounds(out bounds);
                }
            }
            if (SelectedSceneInstance() is null || includeDrawing)
            {
                foreach (var objectIndex in _selectedObjects)
                {
                    if ((uint)objectIndex >= _scene.ObjectCount || !_scene.IsObjectActive(objectIndex, _frame)) continue;
                    var objectBounds = TryGetSelectedMixingPartBounds(objectIndex, out var partBounds)
                        ? partBounds
                        : _scene.GetObjectWorldBounds(objectIndex);
                    bounds = bounds.IsEmpty ? objectBounds : RectangleF.Union(bounds, objectBounds);
                }
            }
        }

        if (_tool == ToolMode.Distort)
        {
            // Committed vector paths get a new guide. Images and instance keyframes
            // still expose their placement's editable warp.
            if (SelectedSceneInstance() is null
                && (_selectedObjects.Count == 0
                    || !_selectedObjects.All(i => _scene.SupportsDistortion(i))))
            {
                _stage.SetDistortOverlay(false, default);
                _stage.SetTransformOverlay(false, RectangleF.Empty);
                return;
            }

            var envelope = _activeTransformHandle != TransformHandleKind.None
                || _distortVisualHandleActive
                ? _distortCurrentEnvelope
                : TryResolveDistortWarp(out var persistedWarp)
                    ? persistedWarp.Envelope
                    : bounds.IsEmpty ? default : DistortEnvelope.FromBounds(bounds);
            _stage.SetTransformOverlay(false, RectangleF.Empty);
            _stage.SetDistortOverlay(
                !bounds.IsEmpty && envelope.IsValid,
                envelope,
                referenceTransform);
            return;
        }

        _stage.SetDistortOverlay(false, default);
        if (orientedFrame is { } selectedFrame)
        {
            _stage.SetTransformOverlay(
                _tool == ToolMode.Transform,
                selectedFrame,
                ActiveTransformFocus(selectedFrame),
                referenceTransform);
        }
        else
        {
            _stage.SetTransformOverlay(
                _tool == ToolMode.Transform,
                bounds,
                bounds.IsEmpty ? null : ActiveTransformFocus(bounds),
                referenceTransform);
        }
    }

    private bool TryGetSelectedMixingPartBounds(int objectIndex, out RectangleF bounds)
    {
        bounds = RectangleF.Empty;
        if (!_scene.TryGetMixingBrushLocalRegion(objectIndex, out _)) return false;

        var hasPoint = false;
        var left = float.MaxValue;
        var top = float.MaxValue;
        var right = float.MinValue;
        var bottom = float.MinValue;
        foreach (var hit in _selectedElements)
        {
            if (hit.Key.ObjectIndex != objectIndex || hit.Key.Kind != DrawingElementKind.Fill) continue;
            foreach (var contour in _scene.GetFillPartContours(hit, _frame))
            {
                foreach (var point in contour)
                {
                    if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) continue;
                    hasPoint = true;
                    left = Math.Min(left, point.X);
                    top = Math.Min(top, point.Y);
                    right = Math.Max(right, point.X);
                    bottom = Math.Max(bottom, point.Y);
                }
            }
        }

        if (!hasPoint) return false;
        bounds = RectangleF.FromLTRB(left, top, right, bottom);
        return !bounds.IsEmpty;
    }

    private void CancelStageSelection() => CancelStageSelectionCore(deferPresentation: false);

    private void CancelStageSelectionCore(bool deferPresentation)
    {
        if (RestoreUneditedMarqueeMaterialization())
        {
            ClearSelection(deferPresentation);
            _hierarchyPanel.RefreshScene();
            return;
        }

        var linesChanged = MergeCompatibleLinesAfterDrawingOperation();
        ClearSelection(deferPresentation);
        if (linesChanged) _hierarchyPanel.RefreshScene();
    }

    private bool RestoreUneditedMarqueeMaterialization()
    {
        var session = _marqueeMaterializationSession;
        _marqueeMaterializationSession = null;
        if (session is null || !ReferenceEquals(session.Scene, _scene)) return false;

        var snapshot = session.Snapshot;
        if (_undoStack.TryPeek(out var undo) && ReferenceEquals(undo.Snapshot, session.Snapshot))
        {
            _undoStack.Pop();
            _undoSequenceByEntry.Remove(undo);
            snapshot = ResolveUndoSnapshotAndConsumeMarqueeHistory(undo);
        }
        _scene.RestoreSnapshot(snapshot);
        _scene.EditFrame = _frame;
        _geometryDirty = false;
        _stage.ClearHoveredLineElement();
        return true;
    }

    private bool CanBreakApartObject(int objectIndex)
    {
        if ((uint)objectIndex >= _scene.ObjectCount || !_scene.IsObjectActive(objectIndex, _frame))
        {
            return false;
        }
        var shape = _scene.ShapeKind[objectIndex];
        if (shape is not (ShapeKind.ImportedSvg or ShapeKind.Text or ShapeKind.Bitmap)) return false;
        if (shape == ShapeKind.Bitmap
            && (!_scene.TryGetBitmapObjectData(objectIndex, out var bitmap) || bitmap.IsBrokenApart)) return false;
        if (shape == ShapeKind.Text
            && (!_scene.TryGetTextWorldContours(objectIndex, out var contours) || contours.Length == 0))
        {
            return false;
        }

        var layer = _scene.ObjectLayer[objectIndex];
        return _scene.GetLayerKind(layer) == DrawingLayerKind.Drawing
            && !_scene.IsLayerEffectivelyLocked(layer);
    }

    private bool CanBreakApartInstance(DrawingObjectInstanceDefinition instance)
    {
        var sceneDefinition = IsSceneCompositionContext() ? ActiveScene() : null;
        var container = sceneDefinition is null ? ActiveDrawingObject() : null;
        var instances = sceneDefinition?.Instances ?? container?.Instances;
        var source = sceneDefinition?.DrawingScene ?? container?.Scene;
        if (source is null || instances is null || !instances.Any(candidate => candidate.Id == instance.Id)) return false;
        var layer = Array.IndexOf(source.LayerIds, instance.SceneLayerId);
        return layer >= 0
            && source.GetLayerKind(layer) == DrawingLayerKind.Drawing
            && !source.IsLayerEffectivelyLocked(layer)
            && CanFlattenDrawingObject(instance.DrawingObjectId, new HashSet<string>(StringComparer.Ordinal));
    }

    private bool CanFlattenDrawingObject(string drawingObjectId, ISet<string> visited)
    {
        if (!visited.Add(drawingObjectId)) return false;
        try
        {
            var drawingObject = _drawingObjects.FirstOrDefault(item => item.Id == drawingObjectId);
            return drawingObject is not null
                && !drawingObject.Scene.HasLayerEffects
                && drawingObject.Instances.All(instance => CanFlattenDrawingObject(instance.DrawingObjectId, visited));
        }
        finally
        {
            visited.Remove(drawingObjectId);
        }
    }

    private void BreakApartStageSelection()
    {
        if (!IsDrawingWorkspaceContext && !IsSceneDrawingContext()
            || DrawingToolsBlocked()
            || !IsEditableDrawingContext())
        {
            return;
        }
        FinishPointerInteractionForFrameChange();
        _stageContextMenuBreakApartObjects = SelectedActiveDrawingObjectIndices();
        _stageContextMenuBreakApartInstances = SelectedSceneInstances().Select(instance => instance.Id).ToArray();
        if (_stageContextMenuBreakApartInstances.Length > 0 && _stageContextMenuBreakApartObjects.Length > 0) return;
        if (_stageContextMenuBreakApartInstances.Length > 0) BreakApartNestedInstances();
        else if (_stageContextMenuBreakApartObjects.Length > 0) BreakApartDrawingObjects();
    }

    private void BreakApartDrawingObjects()
    {
        var targets = _stageContextMenuBreakApartObjects
            .Where(CanBreakApartObject)
            .Distinct()
            .ToArray();
        if (targets.Length != _stageContextMenuBreakApartObjects.Length || targets.Length == 0) return;

        var targetDescriptors = targets
            .Select(index => (
                Key: new DrawingStackKey(_scene.ObjectOrder[index], _scene.ObjectSubOrder[index]),
                Shape: _scene.ShapeKind[index]))
            .ToArray();
        var layers = targets.Select(index => (int)_scene.ObjectLayer[index]).Distinct().ToArray();
        var wasProjectDirty = _projectDirty;
        var snapshot = CreateCanvasMutationSnapshot(targets, layers);
        var producedKeys = new List<DrawingStackKey>(targets.Length);
        var approximations = ImportedSvgBreakApproximation.None;
        try
        {
            var materializedTargets = targetDescriptors
                .Select(item => FindActiveObjectByStackKey(item.Key))
                .Where(index => CanBreakApartObject(index))
                .ToArray();
            if (materializedTargets.Length != targets.Length)
            {
                throw new InvalidOperationException("The selected objects changed before Break Apart could run.");
            }

            var importedTargets = targetDescriptors
                .Where(item => item.Shape == ShapeKind.ImportedSvg)
                .Select(item => FindActiveObjectByStackKey(item.Key))
                .ToArray();
            if (importedTargets.Length > 0)
            {
                var result = _scene.BreakApartImportedSvgObjects(importedTargets);
                producedKeys.AddRange(result.ProducedObjects.Select(index =>
                    new DrawingStackKey(_scene.ObjectOrder[index], _scene.ObjectSubOrder[index])));
                approximations |= result.Approximations;
            }

            var textTargets = targetDescriptors
                .Where(item => item.Shape == ShapeKind.Text)
                .Select(item => FindActiveObjectByStackKey(item.Key))
                .ToArray();
            if (textTargets.Length > 0)
            {
                var textObjects = _scene.BreakApartTextObjects(textTargets);
                if (textObjects.Length < textTargets.Length)
                {
                    throw new InvalidOperationException("One or more text objects could not be broken apart.");
                }
                producedKeys.AddRange(textObjects.Select(index =>
                    new DrawingStackKey(_scene.ObjectOrder[index], _scene.ObjectSubOrder[index])));
            }
            var bitmapTargets = targetDescriptors.Where(item => item.Shape == ShapeKind.Bitmap)
                .Select(item => FindActiveObjectByStackKey(item.Key)).ToArray();
            if (bitmapTargets.Length > 0)
            {
                var bitmapObjects = _scene.BreakApartBitmapObjects(bitmapTargets);
                if (bitmapObjects.Length != bitmapTargets.Length)
                    throw new InvalidOperationException("One or more images could not be broken apart.");
                producedKeys.AddRange(bitmapObjects.Select(index =>
                    new DrawingStackKey(_scene.ObjectOrder[index], _scene.ObjectSubOrder[index])));
            }
        }
        catch (Exception exception)
        {
            RestoreCanvasMutationSnapshot(snapshot);
            SetProjectDirty(wasProjectDirty);
            ShowBreakApartError(exception);
            return;
        }

        PushUndoSnapshot(snapshot);
        SetSelection(producedKeys.Select(FindActiveObjectByStackKey).Where(index => index >= 0));
        RefreshBreakApartPresentation();
        if (approximations != ImportedSvgBreakApproximation.None)
        {
            AppLog.Info($"Break Apart SVG approximations: {approximations}");
        }
    }

    private void BreakApartNestedInstances()
    {
        var sceneDefinition = IsSceneDrawingContext() ? ActiveScene() : null;
        var container = sceneDefinition is null ? ActiveDrawingObject() : null;
        var composition = (ICompositionDefinition?)sceneDefinition ?? container;
        if (composition is null) return;
        var requestedIds = _stageContextMenuBreakApartInstances.ToHashSet(StringComparer.Ordinal);
        var instances = composition.Instances
            .Where(instance => requestedIds.Contains(instance.Id))
            .ToArray();
        if (instances.Length != requestedIds.Count || instances.Length == 0 || instances.Any(instance => !CanBreakApartInstance(instance)))
        {
            return;
        }

        var prepared = new List<(DrawingObjectInstanceDefinition Instance, int HostLayer, VectorScene Scene)>(instances.Length);
        try
        {
            foreach (var instance in instances)
            {
                var hostLayer = Array.IndexOf(_scene.LayerIds, instance.SceneLayerId);
                var flattened = new VectorScene();
                SceneCompositionBuilder.BuildDrawingObjectInstanceForBreakApart(
                    flattened,
                    composition,
                    instance,
                    _drawingObjects,
                    _frame,
                    _playbackSettings.Fps);
                if (flattened.ObjectCount == 0) throw new InvalidDataException("The selected instance has no visible geometry at the current frame.");
                prepared.Add((instance, hostLayer, flattened));
            }
        }
        catch (Exception exception)
        {
            ShowBreakApartError(exception);
            return;
        }

        var instanceSnapshot = sceneDefinition?.CreateInstanceSnapshot() ?? container!.CreateInstanceSnapshot();
        var layerSnapshot = sceneDefinition?.CreateLayerSnapshot();
        var timelineSnapshot = sceneDefinition?.Timeline.CreateSnapshot();
        var wasProjectDirty = _projectDirty;
        var hostLayers = prepared.Select(item => item.HostLayer).Distinct().ToArray();
        var sceneSnapshot = CreateCanvasMutationSnapshot(affectedLayers: hostLayers);
        int[] produced;
        try
        {
            using (_scene.Timeline.BeginBatchUpdate())
            {
                foreach (var hostLayer in hostLayers) _scene.MaterializeAutoKeyframeInPlace(hostLayer, _frame);
            }

            var producedObjects = new List<int>();
            foreach (var item in prepared)
            {
                producedObjects.AddRange(_scene.AppendFlattenedSceneToLayer(item.Scene, item.HostLayer, _frame));
            }
            foreach (var item in prepared)
            {
                var hasFutureVisibleState = item.Instance.StateKeyframes.Any(keyframe =>
                    keyframe.Frame > 0 && keyframe.State.Visible);
                if (_frame == 0 && !hasFutureVisibleState)
                {
                    var removed = sceneDefinition is not null
                        ? _project.TryRemoveSceneInstance(sceneDefinition.Id, item.Instance.Id, out _)
                        : _project.TryRemoveDrawingObjectInstance(container!.Id, item.Instance.Id, out _);
                    if (!removed)
                    {
                        throw new InvalidOperationException("A selected symbol instance could not be removed.");
                    }
                }
                else if (!item.Instance.SetStateAtFrame(
                             _frame,
                             item.Instance.EvaluateState(_frame) with { Visible = false }))
                {
                    throw new InvalidOperationException("A selected symbol instance could not be hidden at the current frame.");
                }
            }
            produced = producedObjects.ToArray();
        }
        catch (Exception exception)
        {
            if (sceneDefinition is not null) sceneDefinition.RestoreInstanceSnapshot(instanceSnapshot);
            else container!.RestoreInstanceSnapshot(instanceSnapshot);
            _scene.RestoreSnapshot(sceneSnapshot);
            _scene.EditFrame = _frame;
            SetProjectDirty(wasProjectDirty);
            var restored = composition.Instances.Where(instance => requestedIds.Contains(instance.Id)).ToArray();
            if (restored.Length > 0) SetSceneInstanceSelection(restored, restored[^1]);
            RefreshBreakApartPresentation();
            ShowBreakApartError(exception);
            return;
        }

        if (sceneDefinition is not null)
            PushSceneTimelineUndo(sceneDefinition, timelineSnapshot!,
                layerSnapshot: layerSnapshot, instanceSnapshot: instanceSnapshot);
        else PushUndoSnapshot(sceneSnapshot, container, instanceSnapshot);
        SetSelection(produced);
        RefreshBreakApartPresentation();
        AppLog.Info($"Broke apart {prepared.Count} nested symbol instance(s) into {produced.Length} local object(s)");
    }

    private void RefreshBreakApartPresentation()
    {
        _timeline.RefreshTimeline();
        _timeline.SelectModelActiveTrack();
        _hierarchyPanel.RefreshScene();
        RefreshDrawingObjectAssetPresentation();
        _stage.ClearHoveredLineElement();
        UpdateInspector();
        UpdateStatusBar();
        _stage.Invalidate();
    }

    private void ShowBreakApartError(Exception exception)
    {
        AppLog.Error($"Break Apart failed: {exception}");
        var message = UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
            ? $"无法拆散所选对象。\r\n\r\n{exception.Message}"
            : $"The selected objects could not be broken apart.\r\n\r\n{exception.Message}";
        ModernMessageDialog.Show(
            this,
            message,
            UiLocalization.T("Break Apart"),
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private bool DeleteSelectedNestedDrawingObjectInstances()
    {
        if (!IsEditableDrawingContext()) return false;
        var container = ActiveDrawingObject();
        var selected = SelectedSceneInstances();
        if (container is null || selected.Count == 0) return false;

        var removed = new List<DrawingObjectInstanceDefinition>(selected.Count);
        foreach (var instance in selected)
        {
            if (_project.TryRemoveDrawingObjectInstance(container.Id, instance.Id, out var deleted)
                && deleted is not null)
            {
                removed.Add(deleted);
            }
        }
        if (removed.Count == 0) return false;

        ClearSelection();
        _timeline.RefreshTimeline();
        RefreshDrawingObjectAssetPresentation();
        AppLog.Info($"Deleted {removed.Count} nested symbol instance(s)");
        return true;
    }

    private void ShowStageContextMenu(Point screen)
    {
        if (IsShotDirectorContext()) return;
        _stageContextMenuLocation = screen;
        if (IsSceneWorkspaceSelected
            && IsSceneCompositionContext()
            && IsScene3DView()
            && !IsSceneMaskEditing())
        {
            PrepareScene3DContextMenu(screen);
            _scene3DContextMenu.Show(_stage, screen);
            return;
        }

        _stageContextMenu.Show(_stage, screen);
    }

    private bool TryGetStageContextDrawingElement(Point screen, out DrawingElementHit hit)
    {
        hit = DrawingElementHit.None;
        if (IsShotDirectorContext() || !IsEditableDrawingContext() || DrawingToolsBlocked()) return false;
        var candidate = _scene.HitTestElement(
            _stage.ScreenToWorld(screen),
            _frame,
            SelectionToleranceWorld());
        if (!candidate.IsValid || !_scene.IsObjectSelectable(candidate.Key.ObjectIndex, _frame)) return false;
        hit = candidate;
        return true;
    }

    private bool TryGetStageContextLineObject(Point screen, out int objectIndex)
    {
        objectIndex = -1;
        if (IsShotDirectorContext() || !IsEditableDrawingContext() || DrawingToolsBlocked()) return false;

        var world = _stage.ScreenToWorld(screen);
        var hit = _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
        if (hit.IsValid
            && hit.Key.Kind == DrawingElementKind.Stroke
            && _scene.CanConvertLineToFill(hit.Key.ObjectIndex, _frame))
        {
            objectIndex = hit.Key.ObjectIndex;
            return true;
        }

        objectIndex = _selectedObjects.FirstOrDefault(index => _scene.CanConvertLineToFill(index, _frame), -1);
        return objectIndex >= 0;
    }

    private bool TryGetStageContextNestedInstance(
        Point screen,
        out DrawingObjectInstanceDefinition instance)
    {
        instance = null!;
        if (IsSceneCompositionContext() || ActiveDrawingObject()?.Instances.Count is not > 0) return false;

        var world = _stage.ScreenToWorld(screen);
        return TryResolveSceneInstanceAt(world, out instance);
    }

    private void ConvertStageContextLineToFill()
    {
        if (DrawingToolsBlocked() || _stageContextMenuLineObject < 0) return;

        var selectedLines = _selectedObjects
            .Where(index => _scene.CanConvertLineToFill(index, _frame))
            .Distinct()
            .ToArray();
        var targets = selectedLines.Contains(_stageContextMenuLineObject)
            ? selectedLines
            : new[] { _stageContextMenuLineObject };
        if (targets.Length == 0) return;

        var snapshot = CreateCanvasMutationSnapshot(targets);
        var fillIndices = new List<int>(targets.Length);
        foreach (var target in targets)
        {
            if (_scene.TryConvertLineToFill(target, _frame, out var fillIndex))
            {
                fillIndices.Add(fillIndex);
                continue;
            }

            RestoreCanvasMutationSnapshot(snapshot);
            return;
        }

        PushUndoSnapshot(snapshot);
        SetSelection(fillIndices);
        _stage.ClearHoveredLineElement();
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
    }

    private bool TrySetNestedInstanceMarqueeSelection(RectangleF bounds)
    {
        if (bounds.Width <= 0.001f || bounds.Height <= 0.001f) return false;
        var selected = ResolveMarqueeInstanceSelection(bounds);
        if (selected.Count == 0) return false;
        SetMixedSelection(
            _additiveSelection ? _marqueeSelectionBase : [],
            selected,
            selected[^1],
            deferPresentation: true);
        return true;
    }

    private IReadOnlyList<DrawingObjectInstanceDefinition> ResolveMarqueeInstanceSelection(RectangleF bounds)
    {
        var compositionScene = ActiveInstanceCompositionScene();
        var compositionResult = ActiveInstanceCompositionResult();
        var instances = ActiveEditableInstances();
        var maskClips = UsesFlatSceneMaskSelectionClipping(compositionScene) ? _stage.SceneCompositionMaskClips : null;
        var selected = UsesStageObjectPicking(_tool)
            ? FindCompositionInstancesTouchingMarquee(compositionScene, compositionResult, instances,
                [new(bounds.Left, bounds.Top), new(bounds.Right, bounds.Top), new(bounds.Right, bounds.Bottom),
                    new(bounds.Left, bounds.Bottom)], maskClips)
            : FindCompositionInstancesInsideBounds(compositionScene, compositionResult, instances, bounds, maskClips);
        if (_additiveSelection && _marqueeInstanceSelectionBase.Length > 0)
        {
            var baseIds = _marqueeInstanceSelectionBase.ToHashSet(StringComparer.Ordinal);
            selected = instances
                .Where(instance => baseIds.Contains(instance.Id) || selected.Contains(instance))
                .ToArray();
        }
        return selected;
    }

    private void RestoreMarqueeBaseSelection()
    {
        if (!_additiveSelection)
        {
            ClearSelection();
            return;
        }

        var baseIds = _marqueeInstanceSelectionBase.ToHashSet(StringComparer.Ordinal);
        var instances = ActiveEditableInstances().Where(instance => baseIds.Contains(instance.Id)).ToArray();
        SetMixedSelection(
            _marqueeSelectionBase,
            instances,
            instances.Length > 0 ? instances[^1] : null);
    }

    private void MergeAndSimplifyLineSegments(Point screen)
    {
        if (DrawingToolsBlocked()) return;

        var targets = CollectLineMergeTargets(screen, out var lineWasHit);
        if (targets.Count < 2) return;
        if (lineWasHit) SetSelection(targets);

        var snapshot = CreateCanvasMutationSnapshot(targets);
        if (!MergeCompatibleLinesAfterDrawingOperation(targets))
        {
            RestoreCanvasMutationSnapshot(snapshot);
            return;
        }

        PushUndoSnapshot(snapshot);
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
    }

    private HashSet<int> CollectLineMergeTargets(Point screen, out bool lineWasHit)
    {
        var world = _stage.ScreenToWorld(screen);
        var hit = _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
        var targets = new HashSet<int>();
        lineWasHit = hit.IsValid
            && hit.Key.Kind == DrawingElementKind.Stroke
            && (uint)hit.Key.ObjectIndex < _scene.ObjectCount
            && _scene.ShapeKind[hit.Key.ObjectIndex] == ShapeKind.Line;
        if (lineWasHit)
        {
            foreach (var connected in _scene.GetConnectedStrokeElements(hit, _frame))
            {
                var objectIndex = connected.Key.ObjectIndex;
                if ((uint)objectIndex < _scene.ObjectCount && _scene.ShapeKind[objectIndex] == ShapeKind.Line)
                {
                    targets.Add(objectIndex);
                }
            }
        }
        else
        {
            foreach (var objectIndex in _selectedObjects)
            {
                if ((uint)objectIndex < _scene.ObjectCount && _scene.ShapeKind[objectIndex] == ShapeKind.Line)
                {
                    targets.Add(objectIndex);
                }
            }
        }

        IncludeMaterializedLineSiblings(targets);
        return targets;
    }

    private void IncludeMaterializedLineSiblings(HashSet<int> targets)
    {
        if (targets.Count == 0) return;
        var sourceOrders = targets
            .Where(index => (uint)index < _scene.ObjectCount)
            .Select(index => _scene.ObjectOrder[index])
            .ToHashSet();
        if (sourceOrders.Count == 0) return;

        for (var index = 0; index < _scene.ObjectCount; index++)
        {
            if (_scene.ShapeKind[index] != ShapeKind.Line
                || !_scene.IsObjectActive(index, _frame)
                || !sourceOrders.Contains(_scene.ObjectOrder[index]))
            {
                continue;
            }

            targets.Add(index);
        }
    }

    private void ClearSelection(bool deferPresentation = false) => SetSelection(-1, deferPresentation);

    private void ClearInactiveSelection()
    {
        if (_selectedObjects.Any(index => !_scene.IsObjectSelectable(index, _frame)))
        {
            ClearSelection();
        }
    }

    private PointF SnapDrawingPoint(PointF point)
    {
        return ResolveSmartDrawingPoint(point);
    }

    private void UpdateDrawingPreview(PointF start, PointF end, ToolMode tool)
    {
        if (tool == ToolMode.Line)
        {
            end = ResolveDrawingLineEnd(start, end, temporarilySnapAngle: IsShiftPressed());
            var material = ActiveDrawingPreviewMaterial(ShapeKind.Line);
            _stage.SetDrawingPreview(start, end, material.Color, material.Stroke, showHandles: false);
            return;
        }

        var preview = _shapeDrawingPreviewScene ??= new VectorScene();
        if (preview.LayerCount == 0 || preview.FrameCount <= _stage.Frame)
        {
            preview.CreateEmpty(frameCount: _scene.FrameCount);
        }
        preview.RemoveObjectAt(0);
        AddDrawnShape(preview, start, end, ToolShapeKind(tool) ?? _drawSettings.ShapeKind);
        _stage.BindDragPreviewScene(preview, drawingPreview: true);
    }

    private (Color Color, float Stroke) ActiveDrawingPreviewMaterial(ShapeKind shape) =>
        ResolveDrawingPreviewMaterial(
            shape,
            ActiveColor(),
            ActiveStrokeColor(),
            ActiveStrokeUnits());

    internal static (Color Color, float Stroke) ResolveDrawingPreviewMaterial(
        ShapeKind shape,
        Color fillColor,
        Color strokeColor,
        float strokeUnits) =>
        (shape == ShapeKind.Line ? strokeColor : fillColor, strokeUnits);

    internal static (PointF Start, PointF End) ResolveShapeDragBounds(
        PointF anchor,
        PointF pointer,
        bool keepAspectRatio,
        bool fromCenter)
    {
        var dx = pointer.X - anchor.X;
        var dy = pointer.Y - anchor.Y;
        if (keepAspectRatio)
        {
            var side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = MathF.CopySign(side, dx == 0 ? 1 : dx);
            dy = MathF.CopySign(side, dy == 0 ? 1 : dy);
        }

        if (!fromCenter) return (anchor, new PointF(anchor.X + dx, anchor.Y + dy));
        return (
            new PointF(anchor.X - dx, anchor.Y - dy),
            new PointF(anchor.X + dx, anchor.Y + dy));
    }

    private int ShapeVertexCountFor(ShapeKind shape)
    {
        return shape switch
        {
            ShapeKind.Polygon => _drawSettings.PolygonSides,
            ShapeKind.Star => _drawSettings.StarPoints,
            _ => 0
        };
    }

}
