using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed partial class MainForm : Form
{
    private void StageMouseDoubleClick(object? sender, MouseEventArgs e)
    {
        if (IsLassoTool(_tool) && HandleLassoMouseDoubleClick(e)) return;

        if (_tool == ToolMode.Pen)
        {
            if (_traditionalPenPointerDown) FinishTraditionalPenPoint(e.Location);
            FinishTraditionalPenPointerDrag();
            CancelTraditionalPenPath();
            return;
        }

        if (_tool == ToolMode.SimplePen)
        {
            if (_penSegmentDragging) CommitPenSegment();
            FinishPenSegmentPointerDrag();
            CancelPenCurve();
            return;
        }

        if (e.Button == MouseButtons.Left
            && _motionTrackEnabled
            && _tool is ToolMode.ObjectSelect or ToolMode.Select or ToolMode.Transform
            && (_motionTrackDragSession is not null
                || _motionTrackMarqueeActive
                || _stage.MotionTrackVisible && _stage.HitTestMotionTrackAnchor(e.Location) >= 0))
        {
            return;
        }

        if (e.Button != MouseButtons.Left
            || _tool == ToolMode.Transform && (_additiveSelection || IsShiftPressed())
            || _forceMarqueeOnPointerDown
            || IsScene3DView())
        {
            return;
        }

        if (_fillEdgePreSelect.HasValue
            || _fillEdgeNoUiArc.HasValue
            || _fillEdgeDetachPending.HasValue
            || _fillEdgeDetachMoving.HasValue
            || _arcDragSession is not null
            || _fillEdgeBezierArmedSession is not null
            || _fillEdgeBezierEditSession is not null) return;

        var extensionHandled = false;
        HandleNativeExtensionStageDoubleClick(e, ref extensionHandled);
        if (extensionHandled) return;

        var world = _stage.ScreenToWorld(e.Location);
        if (IsSceneCompositionContext() && !IsSceneDrawingContext())
        {
            if (UsesStageObjectPicking(_tool) && !_applicationSettings.SelectionArrows.DoubleClickEntersSymbols) return;
            if (TryResolveSceneTransformInstance(e.Location, world, out var instance))
            {
                var owner = new SceneCompositionObjectOwner(instance.Id, instance.DrawingObjectId, instance.Id);
                if (!BeginSceneSymbolEditing(owner)) OpenDrawingObjectEditor(instance.DrawingObjectId);
            }

            return;
        }

        if ((!UsesStageObjectPicking(_tool) || _applicationSettings.SelectionArrows.DoubleClickEntersSymbols)
            && TryResolveSceneInstanceAt(world, out var nestedInstance))
        {
            var owner = new SceneCompositionObjectOwner(nestedInstance.Id,
                nestedInstance.DrawingObjectId, nestedInstance.Id);
            if ((IsSymbolEditing || IsSceneDrawingContext()) && BeginSceneSymbolEditing(owner)) return;
            var parent = ActiveDrawingObject();
            if (OpenDrawingObjectEditor(owner.DrawingObjectId))
            {
                if (parent is not null) _basicSymbolParents.Push((parent.Id, owner.DrawingObjectId));
                return;
            }
        }

        var hit = _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
        if (SupportsMarqueeSelection(_tool)
            && (IsDrawingWorkspaceContext || IsSceneMaskEditing() || IsSceneDrawingContext())
            && TryBeginExistingTextEdit(hit))
        {
            return;
        }

        if (!UsesSelectionGeometryEditing) return;
        if (hit.IsValid && IsWholeObjectOnlyObject(hit.Key.ObjectIndex))
        {
            _pendingClickSelection = DrawingElementHit.None;
            _marqueeSelecting = false;
            _marqueeStart = null;
            _stage.ClearMarquee();
            SetSelection(hit.Key.ObjectIndex);
            UpdateInspector();
            _stage.Invalidate();
            return;
        }
        if (!hit.IsValid || hit.Key.Kind is not (DrawingElementKind.Stroke or DrawingElementKind.BoundaryStroke)) return;

        var connected = _scene.GetConnectedStrokeElements(hit, _frame);
        if (connected.Length == 0) return;

        _pendingClickSelection = DrawingElementHit.None;
        _marqueeSelecting = false;
        _marqueeStart = null;
        _stage.ClearMarquee();
        SetSelection(connected, hit);
        _pointerHitWasAlreadySelected = true;
        CaptureEditStart(_selectedObject);
        UpdateInspector();
        _stage.Invalidate();
    }

    private void StageMouseMove(object? sender, MouseEventArgs e)
    {
        if (_textDraftDragStart is { } textStart)
        {
            _stage.SetMarquee(textStart, e.Location);
            return;
        }
        if (UpdateCanvasRotationPointer(e)) return;
        if (HandleReferenceCameraRightLookMouseMove(e)) return;
        if (UpdateCanvasViewDrag(e)) return;
        if (_transientViewNavigationActive && _lastMouse is null)
        {
            UpdateZoomBrushTip(e.Location);
            return;
        }

        if (_brushColorPaletteActive)
        {
            UpdateBrushColorPaletteHover(e.Location);
            return;
        }

        if (_tabletPressurePointerId is not null) return;

        if (IsLassoTool(_tool) && _lassoPointerActive)
        {
            if (_tool == ToolMode.PolygonLasso || (e.Button & MouseButtons.Left) != 0)
                UpdateLassoPointer(e.Location);
            return;
        }

        var extensionPointerMoveHandled = false;
        HandleNativeExtensionStagePointerMove(e, ref extensionPointerMoveHandled);
        if (extensionPointerMoveHandled) return;

        if (UpdateSpatialTransformKeyboardPointer(e.Location)) return;

        if (MotionTrackPointerMove(e)) return;

        if (_motionTrackMarqueeActive)
        {
            UpdateMotionTrackMarquee(e.Location);
            return;
        }

        if (_shotFramingPointerSession is not null)
        {
            if (e.Button == MouseButtons.Left) UpdateShotFramingPointer(e.Location);
            UpdateShotFramingGizmoCursor(e.Location);
            return;
        }

        if (_sceneLightGizmoPointerSession is not null)
        {
            if (e.Button == MouseButtons.Left) QueueSceneLightGizmoPointer(e.Location);
            UpdateSceneLightGizmoCursor(e.Location);
            return;
        }

        if (_fillEdgeNoUiArc.HasValue)
        {
            if (e.Button == MouseButtons.Left) UpdateFillEdgeNoUiArc(_stage.ScreenToWorld(e.Location));
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (_fillEdgeDetachMoving.HasValue)
        {
            if (e.Button == MouseButtons.Left) UpdateFillEdgeDetachMove(_stage.ScreenToWorld(e.Location));
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (_fillEdgeDetachPending.HasValue)
        {
            if (e.Button == MouseButtons.Left && PointerDragExceeded(e.Location))
                BeginFillEdgeDetach(_fillEdgeDetachPending.Value, _stage.ScreenToWorld(e.Location));
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (_fillEdgePreSelect.HasValue)
        {
            if (e.Button == MouseButtons.Left && PointerDragExceeded(e.Location))
                BeginFillEdgeNoUiArc(_fillEdgePreSelect.Value, _stage.ScreenToWorld(e.Location));
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (_tool == ToolMode.SnapPoint)
        {
            if (_snapPointEditSession is not null)
            {
                if (e.Button == MouseButtons.Left) UpdateSnapPointPointer(e.Location);
            }
            else
            {
                UpdateSnapPointHover(e.Location);
            }
            return;
        }

        if (_lastMouse is null)
        {
            if (IsShotDirectorContext())
            {
                UpdateShotFramingGizmoCursor(e.Location);
                return;
            }

            if (_tool == ToolMode.Pen)
            {
                UpdateTraditionalPenHover(e.Location);
                return;
            }

            if (_tool == ToolMode.SimplePen)
            {
                UpdatePenHover(e.Location);
                return;
            }

            if (TryBegin3DViewDragFromMove(e)) return;
            QueueHoverFeedback(e.Location);
            return;
        }

        if (e.Button == MouseButtons.Left && TransformSelectionClickPending)
        {
            if (!PointerDragExceeded(e.Location)) return;
            // A drag stays a drag even if it returns to the press point.
            _additiveSelection = false;
        }
        var dx = e.X - _lastMouse.Value.X;
        var dy = e.Y - _lastMouse.Value.Y;
        _lastMouse = e.Location;
        if (_spatialTransformPointerSession is not null)
        {
            if (e.Button == MouseButtons.Left) QueueSpatialTransformPointer(e.Location);
            UpdateSpatialTransformCursor(e.Location);
            return;
        }
        if (IsBrushTool(_tool) || _tool == ToolMode.Eraser)
        {
            _stage.SetBrushTipCursor(e.Location, ActiveBrushShape(), ActiveStrokeUnits(), _tool == ToolMode.Eraser);
        }
        else if (_tool == ToolMode.Fill)
        {
            if (EffectiveStageTool() == ToolMode.Eyedropper)
            {
                // Holding Alt over the canvas turns the fill pointer into a live eyedropper.
                _stage.ClearFillToolCursor();
                ClearFillHoverPreview();
                _stage.Cursor = EngineCursor(StageControl.SelectionArrowCursorFeedback.Crosshair);
            }
            else
            {
                _stage.SetFillToolCursor(e.Location, ActiveColor());
                UpdateFillHoverPreview(e.Location);
            }
        }

        if (_gradientHandle != GradientHandleKind.None && e.Button == MouseButtons.Left)
        {
            UpdateGradientHandle(_stage.ScreenToWorld(e.Location));
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (_fillEdgeBezierArmedSession is { } armedFillEdgeSession)
        {
            if (e.Button == MouseButtons.Left)
            {
                UpdateArmedFillEdgeBezierPreview(
                    armedFillEdgeSession,
                    _stage.ScreenToWorld(e.Location),
                    e.Location,
                    PointerMovedFromStart(e.Location));
            }
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (_fillEdgeBezierEditSession is { } fillEdgeSession)
        {
            if (ShouldUpdateFillEdgeBezierPointer(
                    e.Button,
                    fillEdgeSession.IncludesAnchorInsertion,
                    PointerMovedFromStart(e.Location) || fillEdgeSession.BoundaryGeometryChanged))
            {
                QueueFillEdgeBezierPointer(_stage.ScreenToWorld(e.Location));
            }
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (_lineBranchDragSession is not null)
        {
            if (e.Button == MouseButtons.Left) QueueLineToolPointer(e.Location);
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (_arcDragSession is not null)
        {
            if (e.Button == MouseButtons.Left) QueueLineToolPointer(e.Location);
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (_cornerDragSession is not null)
        {
            if (e.Button == MouseButtons.Left) QueueLineToolPointer(e.Location);
            UpdateInteractionCursor(e.Location);
            return;
        }

        if (IsShotDirectorContext()
            && !_spacePanPointerActive
            && !_viewPanning
            && !_viewZooming
            && !_viewOrbiting
            && !_viewReferencePanning
            && !_viewReferenceZooming)
        {
            UpdateShotFramingGizmoCursor(e.Location);
            return;
        }

        if (IsSceneCompositionContext() && !IsSceneDrawingContext())
        {
            HandleSceneCompositionPointerMove(e, dx, dy);
            return;
        }

        if (_sceneInstanceMoveActive
            || SelectedSceneInstance() is not null
                && (_activeTransformHandle != TransformHandleKind.None
                    || _tool == ToolMode.Distort && _distortVisualHandleActive))
        {
            HandleSceneCompositionPointerMove(e, dx, dy);
            return;
        }

        if (_tool == ToolMode.Pen && _traditionalPenAnchorEditing && e.Button == MouseButtons.Left)
        {
            if (PointerDragExceeded(e.Location)) QueueMoveSelectedFromPointer(_stage.ScreenToWorld(e.Location));
            return;
        }

        if (_tool == ToolMode.Pen && _traditionalPenPointerDown && e.Button == MouseButtons.Left)
        {
            UpdateTraditionalPenHandles(e.Location);
            return;
        }

        if (_tool == ToolMode.SimplePen && _penSegmentDragging && e.Button == MouseButtons.Left)
        {
            UpdatePenControl(e.Location);
            return;
        }

        if ((_tool is ToolMode.Transform or ToolMode.Distort)
            && (_activeTransformHandle != TransformHandleKind.None
                || _tool == ToolMode.Distort && _distortVisualHandleActive)
            && e.Button == MouseButtons.Left)
        {
            if (!PointerMovedFromStart(e.Location) && !_geometryDirty && !_distortPreviewChanged
                && !_stage.BlockChunkDragActive) return;
            QueueDrawingTransformPointer(_stage.ScreenToWorld(e.Location));
            return;
        }

        if (TryPromote3DViewDragFromMove(e))
        {
            if (_viewReferencePanning)
            {
                _stage.PanReferenceCamera(dx, dy);
            }
            else if (_viewReferenceZooming)
            {
                _stage.DollyReferenceCameraByPixels(dy);
            }
            else if (_viewOrbiting)
            {
                _stage.RotateReferenceCamera(dx, dy);
            }

            return;
        }

        if (_tool == ToolMode.Hand)
        {
            _stage.Pan(dx, dy);
        }
        else if (SupportsMarqueeSelection(_tool) && _marqueeSelecting && _marqueeStart is not null && e.Button == MouseButtons.Left)
        {
            _stage.SetMarquee(_marqueeStart.Value, e.Location);
        }
        else if (IsSelectionArrow(_tool) && _pendingClickSelection.IsValid && e.Button == MouseButtons.Left)
        {
            if (PointerDragExceeded(e.Location))
            {
                var hit = _pendingClickSelection;
                _pendingClickSelection = DrawingElementHit.None;
                ResolvePendingArrowDragSelection(hit);
                QueueMoveSelectedFromPointer(_stage.ScreenToWorld(e.Location));
                UpdateInteractionCursor(e.Location);
            }
        }
        else if (IsSelectionArrow(_tool) && _forceMarqueeOnPointerDown && e.Button == MouseButtons.Left)
        {
            if (PointerDragExceeded(e.Location))
            {
                BeginBlankMarqueeSelection(e.Location);
            }
        }
        else if ((IsSelectionArrow(_tool) || _mixedSelectionMove is not null)
            && _selectedObject >= 0 && _startWorld is not null && _selectedStart is not null && e.Button == MouseButtons.Left)
        {
            if (!ShouldUpdateSelectionPointer(
                    _activeHandle,
                    PointerMovedFromStart(e.Location) || _undoCapturedForPointerEdit || _stage.BlockChunkDragActive,
                    PointerDragExceeded(e.Location)))
            {
                return;
            }
            QueueMoveSelectedFromPointer(_stage.ScreenToWorld(e.Location));
            UpdateInteractionCursor(e.Location);
        }
        else if (IsFreehandTool(_tool) && _freehandDrawing && e.Button == MouseButtons.Left)
        {
            AppendFreehandSample(e.Location);
        }
        else if (IsDrawingTool(_tool) && _startWorld is not null && e.Button == MouseButtons.Left)
        {
            if (_tool == ToolMode.Line) QueueLineToolPointer(e.Location);
            else UpdateDrawingPreview(_startWorld.Value, _stage.ScreenToWorld(e.Location), _tool);
        }
    }

    private void UpdateHoveredLineControls(Point screen)
    {
        if (!UsesSelectionGeometryEditing || !IsEditableDrawingContext() || IsScene3DView())
        {
            _stage.ClearHoveredLineElement();
            return;
        }

        if (TryFindLineEndpointHit(screen, out var endpointLine, out var endpointHandle))
        {
            _stage.SetHoveredLineElement(endpointLine, endpointHandle);
            return;
        }

        if (TryGetObjectArrowMoveTarget(screen, out _))
        {
            _stage.ClearHoveredLineElement();
            return;
        }

        var overlayHit = _stage.HitTestFillEdgeBezierOverlay(screen);
        var hit = _scene.HitTestElement(_stage.ScreenToWorld(screen), _frame, SelectionToleranceWorld());
        if (FillEdgeOverlayOwnsPointer(overlayHit, IsSelectableLineHit(hit)))
        {
            _stage.ClearHoveredLineElement();
            return;
        }

        if (TryFindSelectedLineControlHit(screen, out var selectedLine))
        {
            _stage.SetHoveredLineElement(selectedLine);
            return;
        }

        if (_stage.HitTestHoveredLineHandle(screen) != EditHandleKind.None) return;

        if (hit.IsValid
            && hit.Key.Kind is DrawingElementKind.Stroke or DrawingElementKind.BoundaryStroke
            && (uint)hit.Key.ObjectIndex < _scene.ObjectCount
            && _scene.IsObjectSelectable(hit.Key.ObjectIndex, _frame)
            && _stage.TryResolveEditableBezierHit(screen, hit, out var editableHit))
        {
            _stage.SetHoveredLineElement(editableHit);
            return;
        }

        if (ShouldKeepHoveredPencilSegment(
                _scene,
                _selectedObjects,
                _selectedElements,
                _stage.HoveredLineElement))
        {
            return;
        }

        _stage.ClearHoveredLineElement();
    }

    internal static bool ShouldKeepHoveredPencilSegment(
        VectorScene scene,
        IReadOnlyCollection<int> selectedObjects,
        IReadOnlyCollection<DrawingElementHit> selectedElements,
        DrawingElementHit hovered)
    {
        if (!hovered.IsValid
            || (uint)hovered.Key.ObjectIndex >= scene.ObjectCount
            || scene.ShapeKind[hovered.Key.ObjectIndex] != ShapeKind.Freeform
            || !selectedObjects.Contains(hovered.Key.ObjectIndex))
        {
            return false;
        }

        return !selectedElements.Any(hit => hit.Key.ObjectIndex == hovered.Key.ObjectIndex)
            || selectedElements.Any(hit => hit.Key == hovered.Key);
    }

    private bool IsSelectableLineHit(DrawingElementHit hit)
    {
        return hit.IsValid
            && hit.Key.Kind == DrawingElementKind.Stroke
            && (uint)hit.Key.ObjectIndex < _scene.ObjectCount
            && _scene.ShapeKind[hit.Key.ObjectIndex] == ShapeKind.Line
            && _scene.IsObjectSelectable(hit.Key.ObjectIndex, _frame);
    }

    private void BeginSceneCompositionPointer(MouseEventArgs e, DrawingObjectInstanceDefinition? resolved = null)
    {
        if (IsShotDirectorContext()
            || e.Button != MouseButtons.Left
            || IsSceneReferenceView() && !IsProjectedScene2DTransformView())
        {
            return;
        }
        if (_tool is not (ToolMode.ObjectSelect or ToolMode.Select or ToolMode.Transform or ToolMode.Distort)) return;

        _stage.Capture = true;
        _lastMouse = e.Location;
        _startScreen = e.Location;
        _startWorld = _stage.TransformOverlayScreenToWorld(e.Location);
        _activeTransformHandle = TransformHandleKind.None;
        _sceneInstanceMoveActive = false;
        ClearInstanceTimelineEditTracking();
        _forceMarqueeOnPointerDown = false;
        _additiveSelection = SupportsMarqueeSelection(_tool) && IsShiftPressed();
        _pendingClickSelection = DrawingElementHit.None;

        if (_tool == ToolMode.Transform)
        {
            BeginSceneInstanceTransformPointer(e);
        }
        else if (_tool == ToolMode.Distort)
        {
            BeginDistortPointer(e);
        }
        else
        {
            BeginSceneInstanceMovePointer(_startWorld.Value, resolved);
        }

        UpdateInteractionCursor(e.Location);
    }

    private bool TryBeginNestedDrawingObjectPointer(MouseEventArgs e)
    {
        if (IsSceneBuildingContext() && !IsSceneDrawingContext()
            || e.Button != MouseButtons.Left
            || _tool is not (ToolMode.ObjectSelect or ToolMode.Select or ToolMode.Transform or ToolMode.Distort)
            || !EnumerateEditableInstances().Any())
        {
            return false;
        }

        var world = _stage.ScreenToWorld(e.Location);
        if (_tool == ToolMode.Transform && SelectionTransformHandle(e.Location) != TransformHandleKind.None
            || _tool == ToolMode.Distort && SelectedSceneInstance() is not null
                && _stage.HitTestDistortHandle(e.Location) != TransformHandleKind.None)
        {
            // A local drawing handle may cover a nested instance. Keep the gesture
            // with its owner so the release can still pick through the handle.
            if (SelectedSceneInstance() is null) return false;
            BeginSceneCompositionPointer(e);
            return true;
        }

        if (!TryResolveSceneInstanceAt(world, out var hit))
        {
            if (_tool != ToolMode.Distort) return false;
            hit = null!;
            var localHit = _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
            if (localHit.IsValid && _scene.IsObjectSelectable(localHit.Key.ObjectIndex, _frame)) return false;
            if (!IsPointerInsideSelectedSceneInstance(world)) return false;
        }

        BeginSceneCompositionPointer(e, hit);
        return true;
    }

    private void BeginSceneInstanceMovePointer(PointF world, DrawingObjectInstanceDefinition? instance)
    {
        if (!_movingMultiSelection && (instance is not null || TryResolveSceneInstanceAt(world, out instance)))
        {
            PickStageInstance(instance, IsShiftPressed());
            _sceneInstanceMoveActive = true;
            _transformLastPointer = world;
        }
        else if (_movingMultiSelection)
        {
            _sceneInstanceMoveActive = true;
            _transformLastPointer = world;
        }
        else
        {
            BeginBlankMarqueeSelection(_startScreen!.Value);
        }

        if (_sceneInstanceMoveActive)
        {
            _sceneSnapMoveStartPointer = world;
            // A click needs neither a copy of every timeline and instance nor
            // transform sessions for the selected paths. Snapshot before the
            // first mutation, including Alt-drag duplication.
            if (!IsSceneDrawingContext() || IsMovingBlockSceneLayer() || _stage.UsesReferenceProjection)
                BeginSceneInstanceTransformPreview();
            else
                _pendingInstanceMovePreview = true;
            _duplicateProjectedDragArmed = IsAltPressed() && !IsShiftPressed();
        }
        if (_pendingInstanceMovePreview) QueueDeferredPresentationRefresh(DeferredPresentationRefresh.Inspector);
        else UpdateInspector();
    }

    private bool _pendingInstanceMovePreview;

    private bool TransformSelectionClickPending => _tool == ToolMode.Transform
        && _additiveSelection && !_forceMarqueeOnPointerDown
        && _activeTransformHandle != TransformHandleKind.None
        && !IsBlockSceneLayerEditing() && !(_motionTrackEnabled && _stage.MotionTrackVisible);

    // A handle can cover another symbol, or even the entire body of a small symbol.
    // Only its drag owns the transform. A Shift-click picks the artwork underneath.
    private void ToggleTransformTargetAt(Point screen)
    {
        var world = _stage.ScreenToWorld(screen);
        if ((IsSceneCompositionContext() || ActiveDrawingObject()?.Instances.Count > 0)
            && TryResolveSceneTransformInstance(screen, world, out var instance))
        {
            if (_selectedSceneInstanceIds.Contains(instance.Id))
            {
                ToggleOffStageInstance(instance.Id);
                return;
            }
            SetSceneInstanceSelection(instance, additive: true);
        }
        else if (IsEditableDrawingContext())
        {
            var hit = HitTestSelectionArrow(_scene, world, _frame, SelectionToleranceWorld());
            if (!hit.IsValid || !_scene.IsObjectSelectable(hit.Key.ObjectIndex, _frame)) return;
            AddToSelection(hit);
        }
        else return;
        UpdateInspector();
        _stage.InvalidateOverlay();
    }

    private TransformHandleKind SelectionTransformHandle(Point screen)
    {
        var handle = _stage.HitTestTransformHandle(screen);
        if (handle != TransformHandleKind.Move || IsBlockSceneLayerEditing()
            || _motionTrackEnabled && _stage.MotionTrackVisible) return handle;
        // The entire oriented frame is a move target, including transparent gaps.
        // Shift picks through it. Ctrl/Alt still distinguish artwork from blank space.
        if (IsShiftPressed()) return TransformHandleKind.None;
        if (!IsControlPressed() && !IsAltPressed()) return handle;
        var world = _stage.ScreenToWorld(screen);
        if ((IsSceneCompositionContext() || ActiveDrawingObject()?.Instances.Count > 0)
            && TryResolveSceneTransformInstance(screen, world, out var instance))
            return _selectedSceneInstanceIds.Contains(instance.Id) ? handle : TransformHandleKind.None;
        if (!IsEditableDrawingContext()) return TransformHandleKind.None;
        var hit = HitTestSelectionArrow(_scene, world, _frame, SelectionToleranceWorld());
        return hit.IsValid && _selectedObjects.Contains(hit.Key.ObjectIndex) ? handle : TransformHandleKind.None;
    }

    private void BeginSceneInstanceTransformPointer(MouseEventArgs e)
    {
        var handle = SelectionTransformHandle(e.Location);
        if (handle == TransformHandleKind.None)
        {
            var world = _stage.TransformOverlayScreenToWorld(e.Location);
            var hasSelectableTarget = TryResolveSceneTransformInstance(
                e.Location,
                world,
                out var instance);
            if (!hasSelectableTarget)
            {
                BeginBlankMarqueeSelection(e.Location);
                return;
            }
            PickStageInstance(instance, _additiveSelection);
            UpdateInspector();
            handle = TransformHandleKind.Move;
        }

        if (SelectedSceneInstance() is null) return;
        _activeTransformHandle = handle;
        _drawingTransformStartFrame = _stage.TransformFrame;
        _drawingTransformStartFocus = _transformFocus;
        _transformCurrentBounds = _stage.TransformBounds;
        _transformLastPointer = _stage.TransformOverlayScreenToWorld(e.Location);
        if (handle == TransformHandleKind.Focus) return;
        if (handle == TransformHandleKind.Move) _sceneSnapMoveStartPointer = _transformLastPointer;
        if (handle == TransformHandleKind.Move && !IsMovingBlockSceneLayer())
            _pendingInstanceMovePreview = true;
        else
            BeginSceneInstanceTransformPreview();
        _duplicateProjectedDragArmed = handle == TransformHandleKind.Move
            && IsAltPressed() && !IsShiftPressed();
        _transformPivot = TransformPivotFor(handle, _stage.TransformFrame);
        _transformLastAngle = TransformPointerAngle(_transformLastPointer, _transformPivot);
        if (IsRotationHandle(handle)) TryBeginRotationTransformFrame();
    }

    private void HandleSceneCompositionPointerMove(MouseEventArgs e, int dx, int dy)
    {
        if (TryPromote3DViewDragFromMove(e))
        {
            if (_viewReferencePanning) _stage.PanReferenceCamera(dx, dy);
            else if (_viewReferenceZooming) _stage.DollyReferenceCameraByPixels(dy);
            else if (_viewOrbiting) _stage.RotateReferenceCamera(dx, dy);
            return;
        }

        if (_viewReferencePanning)
        {
            _stage.PanReferenceCamera(dx, dy);
            return;
        }

        if (_viewReferenceZooming)
        {
            _stage.DollyReferenceCameraByPixels(dy);
            return;
        }

        if (_viewPanning)
        {
            _stage.Pan(dx, dy);
            return;
        }

        if (_viewZooming)
        {
            _stage.ZoomAt(
                e.Location,
                (float)Math.Clamp(Math.Exp(-dy * 0.01), 0.2, 5.0),
                interactivePreview: true);
            UpdateNavigationStatusThrottled();
            return;
        }

        if (_viewOrbiting)
        {
            _stage.RotateReferenceCamera(dx, dy);
            return;
        }

        if (UpdateProjectedSceneMovePointer(e)) return;
        if (SupportsMarqueeSelection(_tool)
            && _marqueeSelecting
            && _marqueeStart is not null
            && e.Button == MouseButtons.Left)
        {
            _stage.SetMarquee(_marqueeStart.Value, e.Location);
            return;
        }

        if (IsSceneReferenceView() && !IsProjectedScene2DTransformView()) return;

        var world = _stage.TransformOverlayScreenToWorld(e.Location);
        if (_tool == ToolMode.Transform
            && _activeTransformHandle != TransformHandleKind.None
            && e.Button == MouseButtons.Left)
        {
            // With a motion track on Stage the same Free Transform gesture edits the selected
            // frames' anchors rather than the instance's current frame.
            if (PointerDragExceeded(e.Location))
            {
                if (ApplyMotionTrackTransform(world)) return;
                ApplySceneInstanceTransform(world);
            }

            return;
        }

        if (_tool == ToolMode.Distort
            && (_activeTransformHandle != TransformHandleKind.None || _distortVisualHandleActive)
            && e.Button == MouseButtons.Left)
        {
            if (PointerDragExceeded(e.Location))
            {
                if (IsMovingBlockSceneLayer() && _spatialTransformEditSession is not null) MoveSelectedSceneInstance(world);
                else QueueDrawingTransformPointer(world);
            }
            return;
        }

        if (IsSelectionArrow(_tool) && _sceneInstanceMoveActive && e.Button == MouseButtons.Left)
        {
            if (PointerDragExceeded(e.Location)) MoveSelectedSceneInstance(world);
            return;
        }

        UpdateInteractionCursor(e.Location);
    }

    private void MoveSelectedSceneInstance(PointF world)
    {
        _pendingInstanceToggle = null;
        if (_pendingInstanceMovePreview)
        {
            _pendingInstanceMovePreview = false;
            BeginSceneInstanceTransformPreview();
        }
        if (_duplicateProjectedDragArmed && !DuplicateProjectedSceneDrag()) return;
        var instances = MotionTransformInstances();
        if (instances.Count == 0) return;
        if (!_stage.SelectionMoveFeedbackActive && !_stage.UsesReferenceProjection
            && ReferenceEquals(_stage.Scene, ActiveInstanceCompositionScene()))
        {
            var composition = ActiveInstanceCompositionResult();
            var ids = instances.Select(instance => instance.Id).ToHashSet(StringComparer.Ordinal);
            _stage.BeginSelectionMoveFeedback(Enumerable.Range(0, _stage.Scene.ObjectCount)
                .Where(index => composition.TryGetOwner(index, out var owner)
                    && ids.Contains(string.IsNullOrWhiteSpace(owner.RootInstanceId) ? owner.InstanceId : owner.RootInstanceId)));
        }
        if (!IsScene3DView() && _startWorld is { } axisStart) world = ConstrainStageMove(world, axisStart);
        var spatialSession = _spatialTransformEditSession;
        if (spatialSession is not null && _sceneSnapMoveStartPointer is { } snapStart)
        {
            var rawDelta = new Vector3(world.X - snapStart.X, world.Y - snapStart.Y, 0);
            var delta = ResolveSceneSnapDelta(rawDelta, correction => new Vector3(correction.X, correction.Y, 0));
            if (!IsScene3DView() && (ModifierKeys & Keys.Shift) != 0)
                delta = ConstrainPlanarMove(delta.X, delta.Y);
            if (IsMovingBlockSceneLayer() && (_drawingTransformSession is not null || delta.X != 0 || delta.Y != 0))
            {
                if (_drawingTransformSession is null)
                {
                    spatialSession.DrawingLayers = spatialSession.Scene.CreateLayerSnapshot();
                    MaterializeAutomaticKeyframesForCanvasEdit(DrawingMotionEditTargets());
                    _drawingTransformSession = _scene.BeginTransformSession(_scene.ExpandMotionTransformObjects(_selectedObjects, _frame));
                }
                if (_scene.ApplyTranslationSessionForPreview(_drawingTransformSession, delta.X, delta.Y))
                {
                    _geometryDirty = true;
                    InvalidatePointerTopologyQueries();
                }
                if (_tool == ToolMode.Distort)
                {
                    _distortCurrentEnvelope = _distortStartEnvelope.WithHandle(TransformHandleKind.Move,
                        _drawingTransformStartPointer, new PointF(_drawingTransformStartPointer.X + delta.X,
                            _drawingTransformStartPointer.Y + delta.Y));
                    _stage.SetDistortOverlay(true, _distortCurrentEnvelope, ProjectedSceneTransformOverlay());
                }
            }
            var changed = false;
            foreach (var instance in instances)
            {
                if (!spatialSession.StartStates.TryGetValue(instance.Id, out var start)) continue;
                var next = start with
                {
                    X = VectorUnits.Quantize(start.X + delta.X),
                    Y = VectorUnits.Quantize(start.Y + delta.Y)
                };
                var editFrame = PrepareInstanceStateTimelineEdit(instance);
                changed |= instance.SetStateAtFrame(editFrame, next);
            }
            if (!changed) return;
            if (_tool == ToolMode.Transform && _drawingTransformStartFrame.IsValid)
            {
                _retainedTransformFrame = TranslateTransformFrame(_drawingTransformStartFrame, delta.X, delta.Y);
                _transformFocus = _drawingTransformStartFocus;
                TranslateCustomTransformFocus(delta.X, delta.Y);
            }
            spatialSession.Changed = true;
            _sceneInstanceTimelineDirty = true;
            _transformLastPointer = world;
            if (!PreviewSelectedSceneInstanceStates(translationOnly: true))
            {
                RebuildEditableInstanceComposition();
                UpdateInspector();
            }
            return;
        }

        _stage.ClearSceneSnapIndicator();
        var dx = world.X - _transformLastPointer.X;
        var dy = world.Y - _transformLastPointer.Y;
        if (Math.Abs(dx) <= 0.0001f && Math.Abs(dy) <= 0.0001f) return;

        CaptureNestedInstancePointerUndo();

        foreach (var instance in instances)
        {
            var editFrame = PrepareInstanceStateTimelineEdit(instance);
            var position = instance.EvaluatePosition(editFrame);
            instance.SetPositionAtFrame(editFrame, new PointF(
                VectorUnits.Quantize(position.X + dx),
                VectorUnits.Quantize(position.Y + dy)));
        }
        _sceneInstanceTimelineDirty = true;
        if (_tool == ToolMode.Transform && _retainedTransformFrame.IsValid)
        {
            _retainedTransformFrame = TranslateTransformFrame(_retainedTransformFrame, dx, dy);
        }
        TranslateCustomTransformFocus(dx, dy);
        _transformLastPointer = world;
        if (!PreviewSelectedSceneInstanceStates(translationOnly: true)) PreviewTranslateSelectedSceneInstance(dx, dy);
    }

    private void ApplySceneInstanceTransform(PointF world)
    {
        var instance = SelectedSceneInstance();
        var instances = MotionTransformInstances();
        if (instance is null || instances.Count == 0 || _activeTransformHandle == TransformHandleKind.None) return;

        if (_activeTransformHandle == TransformHandleKind.Move)
        {
            MoveSelectedSceneInstance(world);
            return;
        }

        if (_activeTransformHandle == TransformHandleKind.Focus)
        {
            _transformFocus = VectorUnits.Quantize(world);
            UpdateTransformOverlay();
            // The motion track traces this anchor, so resample it live while the operator drags it.
            RebuildMotionTrackPreview();
            _stage.Invalidate();
            return;
        }

        CaptureNestedInstancePointerUndo();

        var changed = false;
        Func<PointF, PointF>? previewTransform = null;
        if (IsRotationHandle(_activeTransformHandle))
        {
            // A frozen rotation turns around the pivot captured at pointer-down. The live pivot is
            // derived from the box, so using it here would let the pivot chase its own rotation.
            var pivot = _transformFrameFrozenForRotation ? _transformFrozenPivot : _transformPivot;
            var angle = TransformPointerAngle(world, pivot);
            var delta = RotationPointerDelta(angle);
            if (Math.Abs(delta) <= 0.0001f) return;
            var cos = MathF.Cos(delta);
            var sin = MathF.Sin(delta);
            foreach (var selectedInstance in instances)
            {
                var editFrame = PrepareInstanceStateTimelineEdit(selectedInstance);
                var state = selectedInstance.EvaluateState(editFrame);
                var operationPivot = DrawingObjectInstanceDefinition.RotationPivotScenePosition(state);
                var rotatedPivot = RotatePointAround(
                    new PointF(operationPivot.X, operationPivot.Y),
                    pivot,
                    delta);
                selectedInstance.SetStateAtFrame(editFrame, state with
                {
                    X = VectorUnits.Quantize(state.X + rotatedPivot.X - operationPivot.X),
                    Y = VectorUnits.Quantize(state.Y + rotatedPivot.Y - operationPivot.Y),
                    RotationZ = NormalizeDegrees(state.RotationZ + delta * 57.29578f)
                });
            }
            _drawingTransformAccumulatedAngle += delta;
            previewTransform = point => new PointF(
                pivot.X + (point.X - pivot.X) * cos - (point.Y - pivot.Y) * sin,
                pivot.Y + (point.X - pivot.X) * sin + (point.Y - pivot.Y) * cos);
            changed = true;
        }
        else if (IsSkewHandle(_activeTransformHandle))
        {
            var oriented = instances.Count == 1 && _stage.TransformFrame.IsValid;
            var factor = _stage.TransformFrame.IsValid
                ? SkewFactor(_activeTransformHandle, _stage.TransformFrame, _transformLastPointer, world)
                : SkewFactor(_activeTransformHandle, _transformCurrentBounds, _transformLastPointer, world);
            if (Math.Abs(factor) <= 0.0001f) return;
            var degrees = MathF.Atan(factor) * 57.29578f;
            foreach (var selectedInstance in instances)
            {
                var editFrame = PrepareInstanceStateTimelineEdit(selectedInstance);
                var state = selectedInstance.EvaluateState(editFrame);
                InstanceFrameState next;
                if (IsHorizontalSkewHandle(_activeTransformHandle))
                {
                    next = state with { SkewX = Math.Clamp(state.SkewX + degrees, -80, 80) };
                }
                else
                {
                    next = state with { SkewY = Math.Clamp(state.SkewY + degrees, -80, 80) };
                }
                if (oriented) next = KeepWorldPointFixed(state, next, _transformPivot);
                selectedInstance.SetStateAtFrame(editFrame, next);
            }

            changed = true;
        }
        else
        {
            var frame = _stage.TransformFrame;
            var oriented = instances.Count == 1 && frame.IsValid;
            float scaleX;
            float scaleY;
            if (oriented)
            {
                if (!TryGetOrientedScaleFactors(
                        frame,
                        _activeTransformHandle,
                        world,
                        out scaleX,
                        out scaleY))
                {
                    return;
                }
            }
            else
            {
                if (!TryGetLocalDrawingScaleFactors(frame, _activeTransformHandle, world, out scaleX, out scaleY))
                {
                    return;
                }
            }
            (scaleX, scaleY) = ConstrainTransformScaleFactors(
                _activeTransformHandle,
                scaleX,
                scaleY,
                FreeTransformKeepsAspectRatio());
            if (Math.Abs(scaleX - 1) <= 0.0001f && Math.Abs(scaleY - 1) <= 0.0001f) return;
            var pivot = _transformPivot;
            foreach (var selectedInstance in instances)
            {
                var editFrame = PrepareInstanceStateTimelineEdit(selectedInstance);
                var state = selectedInstance.EvaluateState(editFrame);
                var next = state with
                {
                    // Preserve the sign so crossing the anchor flips the instance instead of
                    // being clamped back to a positive scale; only the magnitude is bounded.
                    ScaleX = ClampScaleMagnitude(state.ScaleX * scaleX, 0.01f, 1000f),
                    ScaleY = ClampScaleMagnitude(state.ScaleY * scaleY, 0.01f, 1000f)
                };
                next = oriented
                    ? KeepWorldPointFixed(state, next, pivot)
                    : MoveScalePivotWithGroup(state, next, pivot, scaleX, scaleY);
                selectedInstance.SetStateAtFrame(editFrame, next);
            }
            if (!oriented)
            {
                previewTransform = point => new PointF(
                    pivot.X + (point.X - pivot.X) * scaleX,
                    pivot.Y + (point.Y - pivot.Y) * scaleY);
            }
            changed = true;
        }

        if (!changed) return;
        if (!IsRotationHandle(_activeTransformHandle)) _retainedTransformFrame = default;
        _sceneInstanceTimelineDirty = true;
        _transformLastPointer = world;
        if (PreviewSelectedSceneInstanceStates()
            || previewTransform is not null && PreviewTransformSelectedSceneInstance(previewTransform))
        {
            _transformCurrentBounds = _stage.TransformBounds;
            return;
        }

        RebuildEditableInstanceComposition();
        _transformCurrentBounds = _stage.TransformBounds;
        UpdateInspector();
    }

    private void PreviewTranslateSelectedSceneInstance(float dx, float dy)
    {
        if (_selectedSceneInstanceObjectIndices.Length == 0) return;
        ActiveInstanceCompositionScene().TranslateObjectsForPreview(_selectedSceneInstanceObjectIndices, dx, dy);
        _stage.PulseVectorPreview(transforming: true);
        _sceneInstancePreviewDirty = true;
        UpdateSceneInstanceSelectionOverlay();
        UpdateTransformOverlay();
        _stage.Invalidate();
    }

    private bool _instanceOnionSkinRefreshPending;

    private int PrepareInstanceStateTimelineEdit(DrawingObjectInstanceDefinition instance)
    {
        var editFrame = _spatialTransformEditSession is { } session
            && session.EditFrames.TryGetValue(instance.Id, out var capturedFrame)
            ? capturedFrame : ResolveInstanceStateEditFrameForCurrentContext(instance);
        _sceneInstanceTimelineEditedFrames.Add(editFrame);
        if (!_timeline.AutoKeyframeEnabled
            || !_sceneInstanceTimelineEnsuredKeys.Add((instance.SceneLayerId, editFrame)))
        {
            return editFrame;
        }

        if (IsSceneCompositionContext())
        {
            var scene = ActiveScene();
            var timeline = SceneInstanceEditTimeline(scene);
            var track = timeline?.FindTrackByTargetId(instance.SceneLayerId);
            if (scene is null || timeline is null || track is null) return editFrame;
            if (editFrame >= track.Duration) timeline.SetTrackDuration(track.Id, editFrame + 1);
            var exposure = track.EvaluateExposure(editFrame);
            if (!exposure.IsKeyframe || !exposure.HasContent)
            {
                var inserted = timeline.InsertKeyframe(track.Id, editFrame);
                _sceneInstanceTimelineDirty |= inserted;
                _instanceOnionSkinRefreshPending |= inserted;
            }
            _sceneInstanceTimelineDirty |= CaptureInstanceStateKeyframes(scene, instance.SceneLayerId, editFrame);
            return editFrame;
        }

        var drawingObject = ActiveDrawingObject();
        if (drawingObject is null) return editFrame;
        var layer = Array.IndexOf(drawingObject.Scene.LayerIds, instance.SceneLayerId);
        if (layer >= 0)
        {
            var inserted = drawingObject.Scene.InsertTimelineKeyframe(layer, editFrame);
            _sceneInstanceTimelineDirty |= inserted;
            _instanceOnionSkinRefreshPending |= inserted;
            _sceneInstanceTimelineDirty |= CaptureInstanceStateKeyframes(drawingObject, instance.SceneLayerId, editFrame);
        }

        return editFrame;
    }

    private AnimationTimeline? SceneInstanceEditTimeline(SceneDefinition? scene) =>
        scene is not null && ReferenceEquals(_timeline.Context, scene) ? _timeline.BoundTimeline : scene?.Timeline;

    private int ResolveInstanceStateEditFrameForCurrentContext(DrawingObjectInstanceDefinition instance)
    {
        var timeline = IsSceneCompositionContext()
            ? SceneInstanceEditTimeline(ActiveScene())
            : ActiveDrawingObject()?.Timeline;
        return timeline is null
            ? Math.Max(0, _frame)
            : ResolveInstanceStateEditFrame(
                timeline,
                instance.SceneLayerId,
                _frame,
                _timeline.AutoKeyframeEnabled);
    }

    internal static int ResolveInstanceStateEditFrame(
        AnimationTimeline timeline,
        string targetId,
        int frame,
        bool autoKeyframeEnabled)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        frame = Math.Max(0, frame);
        if (autoKeyframeEnabled) return frame;

        var exposure = timeline.EvaluateTargetExposure(targetId, frame);
        return exposure.SourceKeyframeFrame >= 0 ? exposure.SourceKeyframeFrame : 0;
    }

    private bool RefreshEditedInstanceTimelineTweens()
    {
        var sceneDefinition = IsSceneCompositionContext() ? ActiveScene() : null;
        var drawingObject = sceneDefinition is null ? ActiveDrawingObject() : null;
        if (sceneDefinition is null && drawingObject is null) return false;

        var changed = false;
        foreach (var editFrame in _sceneInstanceTimelineEditedFrames.Order())
        {
            changed |= sceneDefinition is not null
                ? sceneDefinition.RefreshTimelineTweenMaterializationsAtEndpointFrame(editFrame)
                : drawingObject!.RefreshTimelineTweenMaterializationsAtEndpointFrame(editFrame);
        }

        return changed;
    }

    private void ClearInstanceTimelineEditTracking()
    {
        _sceneInstanceTimelineEnsuredKeys.Clear();
        _sceneInstanceTimelineEditedFrames.Clear();
        _instanceOnionSkinRefreshPending = false;
    }

    private bool PreviewTransformSelectedSceneInstance(Func<PointF, PointF> transform)
    {
        if (_selectedSceneInstanceObjectIndices.Length == 0) return false;
        ActiveInstanceCompositionScene().TransformObjects(
            _selectedSceneInstanceObjectIndices,
            transform,
            rebuildGeometryIndex: false);
        _stage.PulseVectorPreview(transforming: true);
        _sceneInstancePreviewDirty = true;
        UpdateSceneInstanceSelectionOverlay();
        UpdateTransformOverlay();
        _stage.Invalidate();
        return true;
    }

    private int[] _instancePreviewObjects = [];

    private void BeginSceneInstanceTransformPreview()
    {
        if (_mixedSelectionMove is null && IsSceneCompositionContext()) BeginSpatialTransformEdit(allowScene2D: true);
        _sceneInstanceTransformPreviews.Clear();
        var compositionScene = ActiveInstanceCompositionScene();
        var compositionResult = ActiveInstanceCompositionResult();
        var instances = MotionTransformInstances();
        var byRoot = instances.ToDictionary(instance => instance.Id, _ => new List<int>(), StringComparer.Ordinal);
        for (var index = 0; index < compositionScene.ObjectCount; index++)
        {
            if (!compositionResult.TryGetOwner(index, out var owner)) continue;
            var id = string.IsNullOrWhiteSpace(owner.RootInstanceId) ? owner.InstanceId : owner.RootInstanceId;
            if (byRoot.TryGetValue(id, out var indices)) indices.Add(index);
        }
        foreach (var instance in instances)
        {
            var indices = byRoot[instance.Id];
            if (indices.Count == 0) continue;
            _sceneInstanceTransformPreviews[instance.Id] = new SceneInstanceTransformPreview(
                instance,
                instance.EvaluateState(_frame),
                compositionScene.BeginTransformSession(indices, wholeInstance: true));
        }
        _instancePreviewObjects = byRoot.Count > 1 ? byRoot.Values.SelectMany(indices => indices).ToArray() : [];
    }

    private bool PreviewSelectedSceneInstanceStates(bool translationOnly = false)
    {
        if (_sceneInstanceTransformPreviews.Count != 0 && IsProjectedScene2DTransformView())
        {
            _instanceOnionSkinRefreshPending = false;
            RebuildSceneComposition(refreshScenePanels: false);
            return true;
        }
        // Auto Key split a held exposure. Refresh once after all selected layers are keyed,
        // including when the caller will translate the composed selection directly.
        if (_instanceOnionSkinRefreshPending)
        {
            _instanceOnionSkinRefreshPending = false;
            if (IsTimelineOnionSkinEnabled()) RebuildOnionSkinPreviewCore();
        }
        if (_sceneInstanceTransformPreviews.Count == 0) return false;
        var compositionScene = ActiveInstanceCompositionScene();
        var changed = false;
        var startRevision = compositionScene.GeometryRevision;
        var rigidBatch = translationOnly && _instancePreviewObjects.Length > 0;
        foreach (var preview in _sceneInstanceTransformPreviews.Values)
        {
            var instance = preview.Instance;
            var currentState = instance.EvaluateState(_frame);
            if (translationOnly && currentState == (preview.StartState with { X = currentState.X, Y = currentState.Y }))
            {
                var previous = compositionScene.GeometryRevision;
                if (compositionScene.ApplyTranslationSessionForPreview(preview.Session,
                        currentState.X - preview.StartState.X, currentState.Y - preview.StartState.Y,
                        composedInstance: true))
                {
                    rigidBatch &= !compositionScene.RigidPreviewChangesSince(previous).IsEmpty;
                    changed = true;
                }
                continue;
            }
            rigidBatch = false;
            if (!TryCreateInstancePreviewTransform(preview.StartState, currentState, out var transform)) continue;
            var initial = preview.StartState;
            // A small object count can still represent a dense mesh. Let the
            // session check whether rotation preserves the local paths.
            if (IsRotationHandle(_activeTransformHandle) && _stage.UnderlayScene == compositionScene
                && _stage.NavigationPreviewEnabled && _stage.GpuAccelerationActive
                && currentState == (initial with { X = currentState.X, Y = currentState.Y, RotationZ = currentState.RotationZ })
                && compositionScene.TryPreviewPathRotation(preview.Session, transform,
                    (currentState.RotationZ - initial.RotationZ) * (MathF.PI / 180)))
            {
                changed = true;
                continue;
            }
            // Primitive position/size/rotation cannot represent shear, and cannot represent a
            // mirror either because Width/Height/Angle are always positively oriented. Convert
            // only the composed preview; the transform session retains the source geometry.
            var skewChanged = currentState.SkewX != preview.StartState.SkewX
                || currentState.SkewY != preview.StartState.SkewY;
            var flipped = currentState.ScaleX * preview.StartState.ScaleX < 0f
                || currentState.ScaleY * preview.StartState.ScaleY < 0f;
            compositionScene.ApplyTransformSession(
                preview.Session,
                transform,
                convertPrimitivesToPaths: skewChanged || flipped,
                rebuildGeometryIndex: false);
            changed = true;
        }

        if (!changed) return translationOnly && _sceneInstancePreviewDirty;
        if (rigidBatch) compositionScene.PublishRigidPreviewBatch(startRevision, _instancePreviewObjects);
        _stage.PulseVectorPreview(transforming: true);
        _sceneInstancePreviewDirty = true;
        UpdateSceneInstanceSelectionOverlay();
        UpdateTransformOverlay();
        _stage.Invalidate();
        return true;
    }

    private static bool TryCreateInstancePreviewTransform(
        InstanceFrameState start,
        InstanceFrameState current,
        out Func<PointF, PointF> transform)
    {
        var startTransform = DrawingObjectInstanceDefinition.CreatePlanarTransform(start);
        if (!Matrix3x2.Invert(startTransform, out var inverseStart))
        {
            transform = static point => point;
            return false;
        }

        var currentTransform = DrawingObjectInstanceDefinition.CreatePlanarTransform(current);
        transform = point =>
        {
            var local = Vector2.Transform(new Vector2(point.X, point.Y), inverseStart);
            var world = Vector2.Transform(local, currentTransform);
            return new PointF(world.X, world.Y);
        };
        return true;
    }

    private void BeginTransformPointer(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var handle = SelectionTransformHandle(e.Location);
        if (handle == TransformHandleKind.None)
        {
            var hit = HitTestSelectionArrow(_scene, _stage.ScreenToWorld(e.Location), _frame, SelectionToleranceWorld());
            var hasSelectableTarget = hit.IsValid && _scene.IsObjectSelectable(hit.Key.ObjectIndex, _frame);
            if (ShouldBeginTransformMarquee(handle, hasSelectableTarget)) BeginBlankMarqueeSelection(e.Location);
            else if (hasSelectableTarget)
            {
                if (_additiveSelection && (_selectedObjects.Count > 0 || _selectedSceneInstanceIds.Count > 0))
                    AddToSelection(hit, deferPresentation: true);
                else
                    SetSelection(hit, deferPresentation: true);
                if (!_selectedObjects.Contains(hit.Key.ObjectIndex) || _selectedSceneInstanceIds.Count > 0) return;
                UpdateTransformOverlay();
                handle = TransformHandleKind.Move;
            }
            if (handle == TransformHandleKind.None) return;
        }

        _activeTransformHandle = handle;
        _drawingTransformStartFrame = _stage.TransformFrame;
        _transformCurrentBounds = _stage.TransformBounds;
        _transformLastPointer = _stage.ScreenToWorld(e.Location);
        _duplicateDragArmed = handle == TransformHandleKind.Move && IsAltPressed() && !IsShiftPressed();
        _drawingTransformSession = null;
        _drawingTransformStartBounds = _transformCurrentBounds;
        _drawingTransformStartPointer = _transformLastPointer;
        _drawingTransformStartFocus = _transformFocus;
        _pointerTopologyQueriesInvalidated = false;
        if (handle == TransformHandleKind.Focus) return;
        _transformPivot = TransformPivotFor(handle, _drawingTransformStartFrame);
        _transformLastAngle = TransformPointerAngle(_transformLastPointer, _transformPivot);
        _drawingTransformAccumulatedAngle = 0;
        EndRotationTransformFrame();
        if (IsRotationHandle(handle)) TryBeginRotationTransformFrame();
    }

    // Inserting an anchor splits the tool's guide without changing the drawing.
    // Keep that handle available for the next drag, never in the saved object.
    private sealed record PendingDistortAnchor(VectorScene Scene, long Revision, int Frame, int[] Targets, DistortWarp Warp);
    private PendingDistortAnchor? _pendingDistortAnchor;

    private void BeginDistortPointer(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var world = _stage.TransformOverlayScreenToWorld(e.Location);

        var existingWarp = TryResolveDistortWarp(out var activeWarp);
        if (!existingWarp)
        {
            var overlayEnvelope = _stage.DistortFrame;
            var bounds = _stage.DistortFrame.Bounds;
            if (bounds.IsEmpty) bounds = _stage.TransformBounds;
            if (bounds.IsEmpty && _selectedObjects.Count > 0) bounds = _scene.GetObjectWorldBounds(_selectedObjects[0]);
            if (bounds.IsEmpty)
            {
                var hit = _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
                var hasSelectableTarget = hit.IsValid
                    && _scene.IsObjectSelectable(hit.Key.ObjectIndex, _frame);
                if ((!IsSceneCompositionContext() || IsSceneDrawingContext()) && hasSelectableTarget)
                {
                    if (_scene.TryGetMixingBrushLocalRegion(hit.Key.ObjectIndex, out _)) SetSelection(hit, deferPresentation: true);
                    else SetSelection(hit.Key.ObjectIndex, deferPresentation: true);
                }
                else if (TryResolveSceneTransformInstance(e.Location, world, out var instance))
                {
                    SetSceneInstanceSelection(instance, additive: IsShiftPressed());
                }
                else if (!IsProjectedScene2DTransformView())
                {
                    BeginBlankMarqueeSelection(e.Location);
                }
                else if (!IsShiftPressed()) ClearStageAndTimelineSelectionFromEmptyClick();

                UpdateInspector();
                UpdateTransformOverlay();
                return;
            }
            activeWarp = overlayEnvelope.IsValid
                ? new DistortWarp(TransformOverlayFrame.FromBounds(bounds), overlayEnvelope)
                : DistortWarp.FromBounds(bounds);
        }

        _distortSourceFrame = activeWarp.Source;
        _distortStartEnvelope = activeWarp.Envelope;
        _distortCurrentEnvelope = activeWarp.Envelope;
        _distortVisualHandleActive = false;
        _activeDistortVisualHandle = default;
        _distortReplaceExistingWarp = existingWarp && _pendingDistortAnchor is null;

        var hasVisualHandle = _stage.TryHitTestDistortVisualHandle(e.Location, out var visualHandle);
        if (IsControlPressed()
            && !hasVisualHandle
            && _stage.TryHitTestDistortBoundary(e.Location, out var boundaryHit)
            && _distortCurrentEnvelope.TryInsertAnchor(
                boundaryHit.Side,
                boundaryHit.SourceT,
                out var insertedEnvelope,
                out var insertedHandle))
        {
            _activeTransformHandle = TransformHandleKind.None;
            _distortVisualHandleActive = true;
            _activeDistortVisualHandle = insertedHandle;
            _drawingTransformStartPointer = world;
            _drawingTransformSession = null;
            _geometryDirty = false;
            _distortStartEnvelope = insertedEnvelope;
            _distortCurrentEnvelope = insertedEnvelope;
            var insertedWarp = new DistortWarp(_distortSourceFrame, insertedEnvelope);
            if (!existingWarp && SelectedSceneInstance() is null && _selectedObjects.Count > 0
                && _selectedObjects.All(i => !_scene.TryGetObjectDistortionsView(i, out _)))
            {
                _pendingDistortAnchor = new(_scene, _scene.GeometryRevision, _frame, _selectedObjects.ToArray(), insertedWarp);
                _stage.SetDistortOverlay(true, insertedEnvelope, ProjectedSceneTransformOverlay());
            }
            else if (PresentDistortPointerPreview(insertedWarp))
            {
                _stage.SetDistortOverlay(
                    true,
                    insertedEnvelope,
                    ProjectedSceneTransformOverlay());
                _stage.Invalidate();
            }
            return;
        }

        if (hasVisualHandle)
        {
            _activeTransformHandle = TransformHandleKind.None;
            _distortVisualHandleActive = true;
            _activeDistortVisualHandle = visualHandle;
        }
        else
        {
            _activeTransformHandle = _stage.HitTestDistortHandle(e.Location);
            _distortVisualHandleActive = false;
        }

        var handle = _activeTransformHandle;
        if (!HasActiveDistortHandle(handle, _distortVisualHandleActive))
        {
            if (SelectedSceneInstance() is not null
                && IsPointerInsideSelectedSceneTransformInstance(e.Location, world))
            {
                UpdateInspector();
                return;
            }

            var hit = _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
            var hasSelectableTarget = hit.IsValid && _scene.IsObjectSelectable(hit.Key.ObjectIndex, _frame);
            if (ShouldBeginTransformMarquee(handle, hasSelectableTarget)
                && SelectedSceneInstance() is null)
            {
                BeginBlankMarqueeSelection(e.Location);
            }
            else if (hit.IsValid && hasSelectableTarget)
            {
                if (_scene.TryGetMixingBrushLocalRegion(hit.Key.ObjectIndex, out _)) SetSelection(hit, deferPresentation: true);
                else SetSelection(hit.Key.ObjectIndex, deferPresentation: true);
            }
            else if (TryResolveSceneTransformInstance(e.Location, world, out var instance))
            {
                SetSceneInstanceSelection(instance);
            }

            UpdateInspector();
            UpdateTransformOverlay();
            return;
        }

        _drawingTransformStartPointer = _stage.TransformOverlayScreenToWorld(e.Location);
        if (IsMovingBlockSceneLayer())
        {
            _drawingTransformStartBounds = _stage.DistortFrame.Bounds;
            _drawingTransformStartFocus = _transformFocus;
            if (SelectedSceneInstance() is not null)
            {
                _sceneSnapMoveStartPointer = _drawingTransformStartPointer;
                BeginSceneInstanceTransformPreview();
            }
        }
        _drawingTransformSession = null;
        _geometryDirty = false;
        _pointerTopologyQueriesInvalidated = false;
        _stage.SetDistortOverlay(
            true,
            _distortCurrentEnvelope,
            ProjectedSceneTransformOverlay());
    }

    private bool TryResolveSceneTransformInstance(
        Point screen,
        PointF world,
        out DrawingObjectInstanceDefinition instance)
    {
        return IsProjectedScene2DTransformView()
            ? TryResolveProjectedSceneInstance(screen, out instance)
            : TryResolveSceneInstanceAt(world, out instance);
    }

    private bool IsPointerInsideSelectedSceneTransformInstance(Point screen, PointF world)
    {
        if (!IsProjectedScene2DTransformView()) return IsPointerInsideSelectedSceneInstance(world);
        return TryResolveProjectedSceneInstance(screen, out var instance)
            && _selectedSceneInstanceIds.Contains(instance.Id);
    }

    private void ApplyDistortFromPointer(PointF world)
    {
        if (!_distortVisualHandleActive && _activeTransformHandle == TransformHandleKind.None
            || !_distortSourceFrame.IsValid
            || !_distortStartEnvelope.IsValid)
        {
            return;
        }

        var candidate = _distortVisualHandleActive
            ? _distortStartEnvelope.WithHandle(
                _activeDistortVisualHandle,
                _drawingTransformStartPointer,
                world,
                preserveSmoothTangent: IsShiftPressed())
            : _activeTransformHandle == TransformHandleKind.Move
            ? _distortStartEnvelope.WithHandle(
                TransformHandleKind.Move,
                _drawingTransformStartPointer,
                world)
            : _distortStartEnvelope.WithHandle(
                _activeTransformHandle,
                _drawingTransformStartPointer,
                world);
        if (candidate == _distortCurrentEnvelope || !candidate.IsValid) return;
        var warp = new DistortWarp(_distortSourceFrame, candidate);
        if (!PresentDistortPointerPreview(warp)) return;
        _distortCurrentEnvelope = candidate;
        _stage.SetDistortOverlay(
            true,
            candidate,
            ProjectedSceneTransformOverlay());
    }

    private bool PresentDistortPointerPreview(DistortWarp warp)
    {
        if (!warp.IsValid || !EnsureDistortPointerPreviewTargets()) return false;
        var overrides = new Dictionary<int, DistortWarp[]>(_distortPreviewBaseStacks.Count);
        DistortWarp[]? shared = null;
        foreach (var (objectIndex, baseline) in _distortPreviewBaseStacks)
        {
            // Stacks are immutable between paints. Most selections share a single warp.
            if (baseline.Length == 0 || baseline.Length == 1 && _distortPreviewReplaceLast.Contains(objectIndex))
            {
                overrides[objectIndex] = shared ??= [warp];
                continue;
            }
            DistortWarp[] next;
            if (_distortPreviewReplaceLast.Contains(objectIndex) && baseline.Length > 0)
            {
                next = baseline.ToArray();
                next[^1] = warp;
            }
            else
            {
                next = new DistortWarp[baseline.Length + 1];
                baseline.CopyTo(next, 0);
                next[^1] = warp;
            }
            overrides[objectIndex] = next;
        }

        if (_distortPreviewScene is null || overrides.Count == 0) return false;
        _stage.SetDistortPreview(_distortPreviewScene, overrides, editingStrokes: ReferenceEquals(_distortPreviewScene, _scene));
        _distortPreviewChanged = true;
        return true;
    }

    private bool EnsureDistortPointerPreviewTargets()
    {
        if (_distortPreviewScene is not null && _distortPreviewBaseStacks.Count > 0) return true;
        _distortPreviewBaseStacks.Clear();
        _distortPreviewReplaceLast.Clear();

        var selectedInstances = SelectedSceneInstances();
        if (selectedInstances.Count > 0)
        {
            if (_selectedSceneInstanceObjectIndices.Length == 0) RefreshSelectedSceneInstanceObjectIndices();
            var instancesById = selectedInstances.ToDictionary(instance => instance.Id, StringComparer.Ordinal);
            var compositionScene = ActiveInstanceCompositionScene();
            var compositionResult = ActiveInstanceCompositionResult();
            foreach (var objectIndex in _selectedSceneInstanceObjectIndices.Distinct())
            {
                if ((uint)objectIndex >= compositionScene.ObjectCount
                    || !compositionResult.TryGetOwner(objectIndex, out var owner)) continue;
                var rootInstanceId = string.IsNullOrWhiteSpace(owner.RootInstanceId)
                    ? owner.InstanceId
                    : owner.RootInstanceId;
                if (!instancesById.TryGetValue(rootInstanceId, out var instance)) continue;
                _distortPreviewBaseStacks[objectIndex] = compositionScene.TryGetObjectDistortionsView(
                    objectIndex,
                    out var existing)
                    ? existing.ToArray()
                    : [];
                if (instance.EvaluateState(_frame).Distortion is { IsValid: true })
                {
                    _distortPreviewReplaceLast.Add(objectIndex);
                }
            }
            _distortPreviewScene = compositionScene;
            return _distortPreviewBaseStacks.Count > 0;
        }

        foreach (var objectIndex in _selectedObjects.Distinct())
        {
            if ((uint)objectIndex >= _scene.ObjectCount) continue;
            var existing = _scene.TryGetObjectDistortionsView(objectIndex, out var stored)
                ? stored.ToArray()
                : [];
            _distortPreviewBaseStacks[objectIndex] = existing;
            if (_distortReplaceExistingWarp && existing.Length > 0)
            {
                _distortPreviewReplaceLast.Add(objectIndex);
            }
        }
        _distortPreviewScene = _scene;
        return _distortPreviewBaseStacks.Count > 0;
    }

    private void CompleteDistortPointerPreview()
    {
        if (!_distortPreviewChanged)
        {
            ClearDistortPointerPreviewState();
            return;
        }

        var warp = new DistortWarp(_distortSourceFrame, _distortCurrentEnvelope);
        _distortPreviewChanged = false;
        try
        {
            if (warp.IsValid && ApplyPersistentDistortWarp(warp)) _pendingDistortAnchor = null;
        }
        finally
        {
            ClearDistortPointerPreviewState();
        }
    }

    private void CancelDistortPointerPreview()
    {
        _distortPreviewChanged = false;
        ClearDistortPointerPreviewState();
    }

    private void ClearDistortPointerPreviewState()
    {
        _stage.ClearDistortPreview();
        _distortPreviewScene = null;
        _distortPreviewBaseStacks.Clear();
        _distortPreviewReplaceLast.Clear();
    }

    private bool TryResolveDistortWarp(out DistortWarp warp)
    {
        warp = default;
        var instance = SelectedSceneInstance();
        if (_pendingDistortAnchor is { } anchor)
        {
            if (instance is null && ReferenceEquals(anchor.Scene, _scene) && anchor.Revision == _scene.GeometryRevision
                && _frame == anchor.Frame && _selectedObjects.SequenceEqual(anchor.Targets))
            {
                warp = anchor.Warp;
                return true;
            }
            _pendingDistortAnchor = null;
        }
        if (instance is not null)
        {
            var state = instance.EvaluateState(_frame);
            if (state.Distortion is { IsValid: true } distortion
                && TryGetInstanceWorldTransform(instance, state, out var matrix))
            {
                warp = distortion.AffineTransform(matrix);
                return warp.IsValid;
            }
        }

        if (_selectedObjects.Count == 1
            && _scene.TryGetObjectDistortions(_selectedObjects[0], out var distortions)
            && distortions.Length > 0)
        {
            warp = distortions[^1];
            return warp.IsValid;
        }

        return false;
    }

    private bool TryGetInstanceWorldTransform(
        DrawingObjectInstanceDefinition instance,
        InstanceFrameState state,
        out Matrix3x2 transform)
    {
        var drawingObject = _drawingObjects.FirstOrDefault(item =>
            string.Equals(item.Id, instance.DrawingObjectId, StringComparison.Ordinal));
        if (drawingObject is null)
        {
            transform = Matrix3x2.Identity;
            return false;
        }

        transform = Matrix3x2.CreateTranslation(-drawingObject.Anchor.X, -drawingObject.Anchor.Y)
            * DrawingObjectInstanceDefinition.CreatePlanarTransform(state);
        return Matrix3x2.Invert(transform, out _);
    }

    private static PointF TransformPoint(PointF point, Matrix3x2 transform)
    {
        var mapped = Vector2.Transform(new Vector2(point.X, point.Y), transform);
        return new PointF(mapped.X, mapped.Y);
    }

    private bool ApplyPersistentDistortWarp(DistortWarp warp)
    {
        if (!warp.IsValid) return false;
        if (SelectedSceneInstances() is { Count: > 0 } selectedInstances)
        {
            if (!_undoCapturedForPointerEdit)
            {
                if (_timeline.Context is SceneDefinition activeScene)
                {
                    var timelineSnapshot = activeScene.Timeline.CreateSnapshot();
                    var layerSnapshot = activeScene.CreateLayerSnapshot();
                    var instanceSnapshot = activeScene.CreateInstanceSnapshot();
                    PushSceneTimelineUndo(activeScene, timelineSnapshot, layerSnapshot, instanceSnapshot);
                }
                else if (ActiveDrawingObject() is { } container)
                {
                    var snapshot = _scene.CreateSnapshot();
                    PushUndoSnapshot(snapshot, container, container.CreateInstanceSnapshot());
                    _pointerUndoSnapshot = snapshot;
                }
                else
                {
                    return false;
                }
                _undoCapturedForPointerEdit = true;
            }
            var changed = false;
            foreach (var instance in selectedInstances)
            {
                var editFrame = PrepareInstanceStateTimelineEdit(instance);
                var state = instance.EvaluateState(editFrame);
                if (!TryGetInstanceWorldTransform(instance, state, out var matrix)
                    || !Matrix3x2.Invert(matrix, out var inverse)) continue;
                var localWarp = warp.Transform(point => TransformPoint(point, inverse));
                if (!localWarp.IsValid) continue;
                changed |= instance.SetStateAtFrame(editFrame, state with { Distortion = localWarp });
            }
            if (changed)
            {
                _sceneInstanceTimelineDirty = true;
                _sceneInstancePreviewDirty = true;
            }
            return changed;
        }

        if (_selectedObjects.Count == 0) return false;
        CapturePointerUndoSnapshot();
        var updates = new List<(int ObjectIndex, IReadOnlyList<DistortWarp> Distortions)>();
        foreach (var objectIndex in _selectedObjects.Distinct())
        {
            if ((uint)objectIndex >= _scene.ObjectCount) continue;
            var next = _scene.TryGetObjectDistortionsView(objectIndex, out var existing)
                ? existing.ToList()
                : new List<DistortWarp>();
            if (_distortReplaceExistingWarp && next.Count > 0) next[^1] = warp;
            else if (next.Count == 0 || next[^1] != warp) next.Add(warp);
            updates.Add((objectIndex, next));
        }
        var changedObjects = _scene.CommitObjectDistortions(updates, _stage.GetDistortGeometryForCommit);
        if (changedObjects)
        {
            if (_scene.RefreshTimelineTweenMaterializationsAtEndpointFrame(_frame)) RebuildOnionSkinPreview();
            MarkProjectDirty();
        }
        return changedObjects;
    }

    private void ApplyTransformFromPointer(PointF world)
    {
        // Basic Drawing routes Free Transform here; when the motion track owns the box the gesture
        // edits the selected frames instead of the selected drawing objects.
        if (ApplyMotionTrackTransform(world)) return;
        if (_selectedObjects.Count == 0 || _activeTransformHandle == TransformHandleKind.None) return;

        if (_activeTransformHandle == TransformHandleKind.Focus)
        {
            _transformFocus = VectorUnits.Quantize(world);
            UpdateTransformOverlay();
            _stage.Invalidate();
            return;
        }

        if (_activeTransformHandle == TransformHandleKind.Move)
        {
            world = ConstrainStageMove(world, _drawingTransformStartPointer);
            world = ResolveSmartMovePointer(world, _drawingTransformStartPointer, _drawingTransformStartBounds);
            world = ConstrainStageMove(world, _drawingTransformStartPointer);
            var dx = world.X - _drawingTransformStartPointer.X;
            var dy = world.Y - _drawingTransformStartPointer.Y;
            if (IsMovingBlockSceneLayer() && PreviewBlockChunkMove(dx, dy)) return;
            if (Math.Abs(dx) <= 0.0001f
                && Math.Abs(dy) <= 0.0001f
                && _drawingTransformSession is null)
            {
                return;
            }

            if (!TryEnsureDrawingTransformSession(out var session)) return;
            if (!_scene.ApplyTranslationSessionForPreview(session, dx, dy)) return;
            InvalidatePointerTopologyQueries();
            _transformFocus = _drawingTransformStartFocus is { } focus
                ? VectorUnits.Quantize(new PointF(focus.X + dx, focus.Y + dy))
                : null;
            if (_drawingTransformStartFrame.IsValid)
            {
                _retainedTransformFrame = TranslateTransformFrame(_drawingTransformStartFrame, dx, dy);
            }
        }
        else if (IsRotationHandle(_activeTransformHandle))
        {
            var angle = TransformPointerAngle(world, _transformPivot);
            var pointerDelta = RotationPointerDelta(angle);
            if (Math.Abs(pointerDelta) <= 0.0001f) return;
            _drawingTransformAccumulatedAngle += pointerDelta;
            if (!TryEnsureDrawingTransformSession(out var session)) return;
            var cos = MathF.Cos(_drawingTransformAccumulatedAngle);
            var sin = MathF.Sin(_drawingTransformAccumulatedAngle);
            var pivot = _transformPivot;
            _scene.ApplyTransformSession(
                session,
                point => new PointF(
                    pivot.X + (point.X - pivot.X) * cos - (point.Y - pivot.Y) * sin,
                    pivot.Y + (point.X - pivot.X) * sin + (point.Y - pivot.Y) * cos),
                convertPrimitivesToPaths: false,
                rebuildGeometryIndex: false);
        }
        else if (IsSkewHandle(_activeTransformHandle))
        {
            if (_selectedObjects.Any(index => IsWholeObjectOnlyObject(index)
                && _scene.ShapeKind[index] != ShapeKind.Bitmap)) return;
            var frame = _drawingTransformStartFrame;
            if (!TryGetFrameCoordinates(frame, _drawingTransformStartPointer, out var start)
                || !TryGetFrameCoordinates(frame, world, out var current)) return;
            var horizontal = IsHorizontalSkewHandle(_activeTransformHandle);
            var factor = horizontal ? current.X - start.X : current.Y - start.Y;
            var farEdge = _activeTransformHandle is TransformHandleKind.SkewTop or TransformHandleKind.SkewLeft;
            var anchor = farEdge ? 1f : 0f;
            if (farEdge) factor = -factor;
            if (Math.Abs(factor) <= 0.0001f && _drawingTransformSession is null) return;
            if (!TryEnsureDrawingTransformSession(out var session)) return;
            TransformDrawingSelectionInFrame(session, frame, horizontal
                ? new Matrix3x2(1, 0, factor, 1, -anchor * factor, 0)
                : new Matrix3x2(1, factor, 0, 1, 0, -anchor * factor), Math.Abs(factor) > 0.0001f);
        }
        else
        {
            var frame = _drawingTransformStartFrame;
            var keepAspectRatio = FreeTransformKeepsAspectRatio();
            if (SmartSnapActive && keepAspectRatio
                && TryGetLocalDrawingScaleFactors(frame, _activeTransformHandle, world, out var rawScaleX, out var rawScaleY))
            {
                var uniform = ConstrainTransformScaleFactors(_activeTransformHandle, rawScaleX, rawScaleY, true);
                var (x, y) = TransformHandleCoordinates(_activeTransformHandle);
                var original = new PointF(frame.Origin.X + frame.AxisX.X * x + frame.AxisY.X * y,
                    frame.Origin.Y + frame.AxisX.Y * x + frame.AxisY.Y * y);
                world = new(_transformPivot.X + (original.X - _transformPivot.X) * uniform.ScaleX,
                    _transformPivot.Y + (original.Y - _transformPivot.Y) * uniform.ScaleY);
            }
            world = ResolveSmartResizePointer(world, _transformPivot, _activeTransformHandle, keepAspectRatio);
            if (!TryGetLocalDrawingScaleFactors(frame, _activeTransformHandle, world, out var scaleX, out var scaleY)) return;

            (scaleX, scaleY) = ConstrainTransformScaleFactors(_activeTransformHandle, scaleX, scaleY, keepAspectRatio);
            if (Math.Abs(scaleX - 1) <= 0.0001f && Math.Abs(scaleY - 1) <= 0.0001f
                && _drawingTransformSession is null) return;
            if (!TryEnsureDrawingTransformSession(out var session)) return;

            // Parametric primitives cannot represent a mirror. Convert when crossing the anchor.
            var flipped = scaleX < 0f || scaleY < 0f;
            var (u, v) = TransformHandleCoordinates(OppositeTransformHandle(_activeTransformHandle));
            TransformDrawingSelectionInFrame(session, frame,
                Matrix3x2.CreateScale(scaleX, scaleY, new Vector2(u, v)), flipped);
        }

        _transformLastPointer = world;
        _geometryDirty = true;
        UpdateTransformOverlay();
        _transformCurrentBounds = _stage.TransformBounds;
        _stage.Invalidate();
    }

    private bool TryEnsureDrawingTransformSession(out VectorScene.TransformSession session)
    {
        if (_drawingTransformSession is not null)
        {
            session = _drawingTransformSession;
            return true;
        }

        if (_duplicateDragArmed && _activeTransformHandle == TransformHandleKind.Move)
        {
            _duplicateDragArmed = false;
            _duplicateSelectionKey = null;
            if (!DuplicateStageSelection()) { session = null!; return false; }
            _undoCapturedForPointerEdit = true;
            _pointerUndoSnapshot = _undoStack.TryPeek(out var undo) ? undo.Snapshot : null;
        }
        var materializeSelectedParts = _selectedElements.Count > 0;
        CapturePointerUndoSnapshot(
            allowSharedGeometry: _activeTransformHandle == TransformHandleKind.Move
                && !materializeSelectedParts);
        if (materializeSelectedParts)
        {
            var materialized = _pointerUndoSnapshot is { } rollbackSnapshot
                ? _scene.MaterializeSelectedParts(
                    _selectedElements.Select(hit => hit.Key).ToArray(),
                    _frame,
                    rollbackSnapshot)
                : _scene.MaterializeSelectedParts(
                    _selectedElements.Select(hit => hit.Key).ToArray(),
                    _frame);
            if (!materialized.Success || materialized.Parts.Length == 0)
            {
                if (_undoCapturedForPointerEdit && _undoStack.TryPop(out var undo))
                {
                    RestoreCancelledMarqueeHistory(undo);
                    RestoreCanvasMutationSnapshot(undo.Snapshot);
                }
                _undoCapturedForPointerEdit = false;
                _pointerUndoSnapshot = null;
                _pointerUndoSnapshotWithSharedGeometry = null;
                session = null!;
                return false;
            }

            var selectedObjects = materialized.Parts
                .Select(part => part.Result.ObjectIndex)
                .Distinct()
                .ToArray();
            var transformFocus = _transformFocus;
            SetSelection(selectedObjects, deferPresentation: true);
            _transformFocus = transformFocus;
            _geometryDirty |= materialized.Changed;
            if (materialized.Changed) QueueDeferredPresentationRefresh(DeferredPresentationRefresh.Hierarchy);
        }

        var transformObjects = _scene.ExpandMotionTransformObjects(_selectedObjects, _frame);
        if (_activeTransformHandle == TransformHandleKind.Move)
            _stage.BeginSelectionMoveFeedback(transformObjects);
        _drawingTransformSession = _scene.BeginTransformSession(transformObjects);
        session = _drawingTransformSession;
        return true;
    }

    private void TransformDrawingSelectionInFrame(VectorScene.TransformSession session,
        TransformOverlayFrame frame, Matrix3x2 localTransform, bool convertPrimitivesToPaths)
    {
        var localToWorld = new Matrix3x2(frame.AxisX.X, frame.AxisX.Y, frame.AxisY.X, frame.AxisY.Y,
            frame.Origin.X, frame.Origin.Y);
        if (!Matrix3x2.Invert(localToWorld, out var worldToLocal)) return;
        var transform = worldToLocal * localTransform * localToWorld;
        PointF TransformPoint(PointF point)
        {
            var result = Vector2.Transform(new Vector2(point.X, point.Y), transform);
            return new PointF(result.X, result.Y);
        }

        _scene.ApplyTransformSession(session, TransformPoint, convertPrimitivesToPaths, rebuildGeometryIndex: false);
        var origin = TransformPoint(frame.Origin);
        var right = TransformPoint(frame.TopRight);
        var bottom = TransformPoint(frame.BottomLeft);
        _retainedTransformFrame = new TransformOverlayFrame(origin,
            new PointF(right.X - origin.X, right.Y - origin.Y), new PointF(bottom.X - origin.X, bottom.Y - origin.Y));
    }

    private static TransformOverlayFrame TranslateTransformFrame(TransformOverlayFrame frame, float dx, float dy) =>
        frame with { Origin = new PointF(frame.Origin.X + dx, frame.Origin.Y + dy) };

    private PointF TransformPivotFor(TransformHandleKind handle, TransformOverlayFrame frame)
    {
        if (IsRotationHandle(handle)) return _transformFocus ?? frame.Center;
        return handle switch
        {
            TransformHandleKind.TopLeft => frame.BottomRight,
            TransformHandleKind.Top => Midpoint(frame.BottomLeft, frame.BottomRight),
            TransformHandleKind.TopRight => frame.BottomLeft,
            TransformHandleKind.Right => Midpoint(frame.TopLeft, frame.BottomLeft),
            TransformHandleKind.BottomRight => frame.TopLeft,
            TransformHandleKind.Bottom => Midpoint(frame.TopLeft, frame.TopRight),
            TransformHandleKind.BottomLeft => frame.TopRight,
            TransformHandleKind.Left => Midpoint(frame.TopRight, frame.BottomRight),
            _ => frame.Center
        };
    }

    private PointF ActiveTransformFocus(RectangleF bounds)
    {
        return _transformFocus ?? new PointF(bounds.Left + bounds.Width * 0.5f, bounds.Top + bounds.Height * 0.5f);
    }

    private PointF ActiveTransformFocus(TransformOverlayFrame frame)
    {
        return _transformFocus ?? frame.Center;
    }

    private void TranslateCustomTransformFocus(float dx, float dy)
    {
        if (_transformFocus is not { } focus) return;
        _transformFocus = VectorUnits.Quantize(new PointF(focus.X + dx, focus.Y + dy));
    }

    private static bool IsRotationHandle(TransformHandleKind handle)
    {
        return handle is TransformHandleKind.Rotate
            or TransformHandleKind.RotateTopLeft
            or TransformHandleKind.RotateTopRight
            or TransformHandleKind.RotateBottomRight
            or TransformHandleKind.RotateBottomLeft;
    }

    private static bool IsSkewHandle(TransformHandleKind handle)
    {
        return handle is TransformHandleKind.SkewTop
            or TransformHandleKind.SkewRight
            or TransformHandleKind.SkewBottom
            or TransformHandleKind.SkewLeft;
    }

    private static bool IsHorizontalSkewHandle(TransformHandleKind handle)
    {
        return handle is TransformHandleKind.SkewTop or TransformHandleKind.SkewBottom;
    }

    private static float SkewFactor(TransformHandleKind handle, RectangleF bounds, PointF previous, PointF current)
    {
        return handle switch
        {
            TransformHandleKind.SkewTop => -(current.X - previous.X) / Math.Max(1, bounds.Height),
            TransformHandleKind.SkewBottom => (current.X - previous.X) / Math.Max(1, bounds.Height),
            TransformHandleKind.SkewLeft => -(current.Y - previous.Y) / Math.Max(1, bounds.Width),
            TransformHandleKind.SkewRight => (current.Y - previous.Y) / Math.Max(1, bounds.Width),
            _ => 0
        };
    }

    private static float SkewFactor(
        TransformHandleKind handle,
        TransformOverlayFrame frame,
        PointF previous,
        PointF current)
    {
        var delta = new Vector2(current.X - previous.X, current.Y - previous.Y);
        var axisX = new Vector2(frame.AxisX.X, frame.AxisX.Y);
        var axisY = new Vector2(frame.AxisY.X, frame.AxisY.Y);
        var width = Math.Max(1f, axisX.Length());
        var height = Math.Max(1f, axisY.Length());
        var alongX = Vector2.Dot(delta, Vector2.Normalize(axisX));
        var alongY = Vector2.Dot(delta, Vector2.Normalize(axisY));
        return handle switch
        {
            TransformHandleKind.SkewTop => -alongX / height,
            TransformHandleKind.SkewBottom => alongX / height,
            TransformHandleKind.SkewLeft => -alongY / width,
            TransformHandleKind.SkewRight => alongY / width,
            _ => 0
        };
    }

    private static bool TryGetOrientedScaleFactors(
        TransformOverlayFrame frame,
        TransformHandleKind handle,
        PointF pointer,
        out float scaleX,
        out float scaleY)
    {
        scaleX = 1f;
        scaleY = 1f;
        if (!TryGetFrameCoordinates(frame, pointer, out var local)) return false;
        var (handleX, handleY) = TransformHandleCoordinates(handle);
        var (pivotX, pivotY) = TransformHandleCoordinates(OppositeTransformHandle(handle));
        if (ChangesTransformWidth(handle)) scaleX = (local.X - pivotX) / (handleX - pivotX);
        if (ChangesTransformHeight(handle)) scaleY = (local.Y - pivotY) / (handleY - pivotY);
        // The ratios are already signed: dragging past the opposite anchor yields a negative
        // factor that mirrors the instance. Only reject degenerate magnitudes, not the sign.
        return float.IsFinite(scaleX)
            && float.IsFinite(scaleY)
            && Math.Abs(scaleX) > 0.01f
            && Math.Abs(scaleY) > 0.01f;
    }

    private static bool TryGetLocalDrawingScaleFactors(TransformOverlayFrame frame, TransformHandleKind handle,
        PointF pointer, out float scaleX, out float scaleY)
    {
        scaleX = scaleY = 1f;
        if (!TryGetFrameCoordinates(frame, pointer, out var local)) return false;
        var width = new Vector2(frame.AxisX.X, frame.AxisX.Y).Length();
        var height = new Vector2(frame.AxisY.X, frame.AxisY.Y).Length();
        var bounds = new RectangleF(0, 0, width, height);
        return TryGetResizedTransformScaleFactors(bounds, TransformPivot(handle, bounds), handle,
            new PointF(local.X * width, local.Y * height), out scaleX, out scaleY);
    }

    private static bool TryGetFrameCoordinates(TransformOverlayFrame frame, PointF point, out PointF local)
    {
        var determinant = frame.AxisX.X * frame.AxisY.Y - frame.AxisX.Y * frame.AxisY.X;
        if (Math.Abs(determinant) <= 0.000001f)
        {
            local = PointF.Empty;
            return false;
        }

        var dx = point.X - frame.Origin.X;
        var dy = point.Y - frame.Origin.Y;
        local = new PointF(
            (dx * frame.AxisY.Y - dy * frame.AxisY.X) / determinant,
            (frame.AxisX.X * dy - frame.AxisX.Y * dx) / determinant);
        return float.IsFinite(local.X) && float.IsFinite(local.Y);
    }

    private static (float X, float Y) TransformHandleCoordinates(TransformHandleKind handle)
    {
        return handle switch
        {
            TransformHandleKind.TopLeft => (0f, 0f),
            TransformHandleKind.Top => (0.5f, 0f),
            TransformHandleKind.TopRight => (1f, 0f),
            TransformHandleKind.Right => (1f, 0.5f),
            TransformHandleKind.BottomRight => (1f, 1f),
            TransformHandleKind.Bottom => (0.5f, 1f),
            TransformHandleKind.BottomLeft => (0f, 1f),
            TransformHandleKind.Left => (0f, 0.5f),
            _ => (0.5f, 0.5f)
        };
    }

    private static TransformHandleKind OppositeTransformHandle(TransformHandleKind handle)
    {
        return handle switch
        {
            TransformHandleKind.TopLeft => TransformHandleKind.BottomRight,
            TransformHandleKind.Top => TransformHandleKind.Bottom,
            TransformHandleKind.TopRight => TransformHandleKind.BottomLeft,
            TransformHandleKind.Right => TransformHandleKind.Left,
            TransformHandleKind.BottomRight => TransformHandleKind.TopLeft,
            TransformHandleKind.Bottom => TransformHandleKind.Top,
            TransformHandleKind.BottomLeft => TransformHandleKind.TopRight,
            TransformHandleKind.Left => TransformHandleKind.Right,
            _ => TransformHandleKind.None
        };
    }

    private static bool ChangesTransformWidth(TransformHandleKind handle)
    {
        return handle is TransformHandleKind.TopLeft
            or TransformHandleKind.TopRight
            or TransformHandleKind.Right
            or TransformHandleKind.BottomRight
            or TransformHandleKind.BottomLeft
            or TransformHandleKind.Left;
    }

    private static bool ChangesTransformHeight(TransformHandleKind handle)
    {
        return handle is TransformHandleKind.TopLeft
            or TransformHandleKind.Top
            or TransformHandleKind.TopRight
            or TransformHandleKind.BottomRight
            or TransformHandleKind.Bottom
            or TransformHandleKind.BottomLeft;
    }

    /// <summary>
    /// Shift temporarily reverses the preferred scaling mode. By default scaling is proportional
    /// and Shift releases the aspect ratio; enabling the preference reverses those two modes.
    /// </summary>
    private bool FreeTransformKeepsAspectRatio() =>
        FreeTransformKeepsAspectRatio(
            _applicationSettings.FreeTransformShiftProportionalEnabled,
            IsShiftPressed());

    internal static bool FreeTransformKeepsAspectRatio(bool useShiftForProportionalScaling, bool shiftPressed) =>
        useShiftForProportionalScaling == shiftPressed;

    internal static (float ScaleX, float ScaleY) ConstrainTransformScaleFactors(
        TransformHandleKind handle,
        float scaleX,
        float scaleY,
        bool keepAspectRatio)
    {
        if (!keepAspectRatio) return (scaleX, scaleY);

        var changesWidth = ChangesTransformWidth(handle);
        var changesHeight = ChangesTransformHeight(handle);
        if (!changesWidth && !changesHeight) return (scaleX, scaleY);

        // Compare how far each axis moved from its resting magnitude, so a flipped (negative)
        // factor can still win the uniform comparison and keep its sign.
        var uniformScale = changesWidth && changesHeight
            ? Math.Abs(Math.Abs(scaleX) - 1f) >= Math.Abs(Math.Abs(scaleY) - 1f) ? scaleX : scaleY
            : changesWidth ? scaleX : scaleY;
        return (uniformScale, uniformScale);
    }

    private static InstanceFrameState KeepWorldPointFixed(
        InstanceFrameState previous,
        InstanceFrameState next,
        PointF fixedWorldPoint)
    {
        var previousTransform = DrawingObjectInstanceDefinition.CreatePlanarTransform(previous);
        if (!Matrix3x2.Invert(previousTransform, out var inversePrevious)) return next;
        var local = Vector2.Transform(
            new Vector2(fixedWorldPoint.X, fixedWorldPoint.Y),
            inversePrevious);
        var mapped = Vector2.Transform(local, DrawingObjectInstanceDefinition.CreatePlanarTransform(next));
        return next with
        {
            X = VectorUnits.Quantize(next.X + fixedWorldPoint.X - mapped.X),
            Y = VectorUnits.Quantize(next.Y + fixedWorldPoint.Y - mapped.Y)
        };
    }

    private static InstanceFrameState MoveScalePivotWithGroup(
        InstanceFrameState previous,
        InstanceFrameState next,
        PointF groupPivot,
        float scaleX,
        float scaleY)
    {
        var operationPivot = DrawingObjectInstanceDefinition.ScalePivotScenePosition(previous);
        var target = new PointF(
            groupPivot.X + (operationPivot.X - groupPivot.X) * scaleX,
            groupPivot.Y + (operationPivot.Y - groupPivot.Y) * scaleY);
        return next with
        {
            X = VectorUnits.Quantize(previous.X + target.X - operationPivot.X),
            Y = VectorUnits.Quantize(previous.Y + target.Y - operationPivot.Y)
        };
    }

    private static PointF TransformPivot(TransformHandleKind handle, RectangleF bounds)
    {
        return handle switch
        {
            TransformHandleKind.TopLeft => new PointF(bounds.Right, bounds.Bottom),
            TransformHandleKind.Top => new PointF(bounds.Left + bounds.Width * 0.5f, bounds.Bottom),
            TransformHandleKind.TopRight => new PointF(bounds.Left, bounds.Bottom),
            TransformHandleKind.Right => new PointF(bounds.Left, bounds.Top + bounds.Height * 0.5f),
            TransformHandleKind.BottomRight => new PointF(bounds.Left, bounds.Top),
            TransformHandleKind.Bottom => new PointF(bounds.Left + bounds.Width * 0.5f, bounds.Top),
            TransformHandleKind.BottomLeft => new PointF(bounds.Right, bounds.Top),
            TransformHandleKind.Left => new PointF(bounds.Right, bounds.Top + bounds.Height * 0.5f),
            _ => new PointF(bounds.Left + bounds.Width * 0.5f, bounds.Top + bounds.Height * 0.5f)
        };
    }

    // A resize handle anchors the opposite edge or corner, and dragging the pointer across that
    // anchor must yield a mirrored (negative) scale factor. Clamping the moving edge onto the
    // anchor - as the previous bounds builder did - silently swallowed every flip and squashed
    // the selection to a sliver instead.
    //
    // The inward distance is measured from the anchor towards the handle's own starting side, so
    // a handle at rest reports exactly 1 and only a real crossing produces a negative ratio.
    internal static bool TryGetResizedTransformScaleFactors(
        RectangleF startBounds,
        PointF pivot,
        TransformHandleKind handle,
        PointF pointer,
        out float scaleX,
        out float scaleY)
    {
        const float degenerate = 0.0001f;
        scaleX = 1f;
        scaleY = 1f;
        var changesWidth = ChangesTransformWidth(handle);
        var changesHeight = ChangesTransformHeight(handle);
        if (!changesWidth && !changesHeight) return false;

        var (handleX, handleY) = TransformHandleCoordinates(handle);
        if (changesWidth)
        {
            if (startBounds.Width <= 0f) return false;
            var signedWidth = handleX <= 0f ? pivot.X - pointer.X : pointer.X - pivot.X;
            if (Math.Abs(signedWidth) <= degenerate) return false;
            scaleX = ApplyScaleFloor(signedWidth / startBounds.Width, FloorScale(startBounds.Width));
        }

        if (changesHeight)
        {
            if (startBounds.Height <= 0f) return false;
            var signedHeight = handleY <= 0f ? pivot.Y - pointer.Y : pointer.Y - pivot.Y;
            if (Math.Abs(signedHeight) <= degenerate) return false;
            scaleY = ApplyScaleFloor(signedHeight / startBounds.Height, FloorScale(startBounds.Height));
        }

        return float.IsFinite(scaleX) && float.IsFinite(scaleY);
    }

    // Keep a one-unit floor on the resulting edge length, expressed as a scale floor. Capped at 1
    // so a selection already smaller than one unit cannot be forced to grow on grab.
    private static float FloorScale(float startExtent) =>
        Math.Min(1f, 1f / startExtent);

    // Raise a scale factor to at least `minimum` in magnitude while preserving its sign, so a
    // flipped (negative) factor stays negative. Enlargement beyond 1 is never limited here.
    private static float ApplyScaleFloor(float value, float minimum)
    {
        if (!float.IsFinite(value)) return value < 0f ? -minimum : minimum;
        if (Math.Abs(value) >= minimum) return value;
        return value < 0f ? -minimum : minimum;
    }

    // Instance scale limits bound how small or large an instance may become. Bounding the
    // magnitude keeps a flipped (negative) factor negative, so clamping cannot undo a flip.
    private static float ClampScaleMagnitude(float value, float minimum, float maximum)
    {
        if (!float.IsFinite(value)) return value < 0f ? -minimum : minimum;
        var magnitude = Math.Clamp(Math.Abs(value), minimum, maximum);
        return value < 0f ? -magnitude : magnitude;
    }

    private static float TransformPointerAngle(PointF point, PointF pivot) => MathF.Atan2(point.Y - pivot.Y, point.X - pivot.X);

    private float _rotationPointerAngle;

    private float RotationPointerDelta(float angle)
    {
        // Keep the unsnapped pointer arc so pressing or releasing Shift never loses motion.
        _rotationPointerAngle += NormalizeAngle(angle - _transformLastAngle);
        _transformLastAngle = angle;
        const float step = MathF.PI / 4;
        var target = IsShiftPressed() ? MathF.Round(_rotationPointerAngle / step) * step : _rotationPointerAngle;
        return target - _drawingTransformAccumulatedAngle;
    }

    private static float NormalizeAngle(float angle)
    {
        while (angle > MathF.PI) angle -= MathF.Tau;
        while (angle < -MathF.PI) angle += MathF.Tau;
        return angle;
    }

    private static PointF RotatePointAround(PointF point, PointF pivot, float radians)
    {
        var cos = MathF.Cos(radians);
        var sin = MathF.Sin(radians);
        var x = point.X - pivot.X;
        var y = point.Y - pivot.Y;
        return new PointF(pivot.X + x * cos - y * sin, pivot.Y + x * sin + y * cos);
    }

    private static float NormalizeDegrees(float degrees)
    {
        while (degrees > 180) degrees -= 360;
        while (degrees <= -180) degrees += 360;
        return degrees;
    }

    // Captures the transform box at rotation start so the rest of the drag can rotate it rigidly.
    // Returns false when the box is degenerate, in which case rotation falls back to recomputing
    // the frame from the live geometry.
    private bool TryBeginRotationTransformFrame()
    {
        _rotationPointerAngle = 0;
        _drawingTransformAccumulatedAngle = 0;
        var frame = _stage.TransformFrame;
        if (!frame.IsValid) return false;
        _transformFrozenFrame = frame;
        _transformFrozenPivot = _transformPivot;
        _transformFrozenFocus = _transformFocus;
        _transformFrameFrozenForRotation = true;
        return true;
    }

    private void EndRotationTransformFrame()
    {
        _transformFrameFrozenForRotation = false;
        _transformFrozenFrame = default;
        _transformFrozenPivot = PointF.Empty;
        _transformFrozenFocus = null;
    }

    // The box the overlay should draw for the current rotation drag. While frozen the captured
    // frame is turned by the same angle the geometry received, so the box stays glued to the
    // shape and the handle under the pointer never slides away.
    private TransformOverlayFrame RotatedFrozenTransformFrame(float radians)
    {
        var frame = _transformFrozenFrame;
        var pivot = _transformFrozenPivot;
        return new TransformOverlayFrame(
            RotatePointAround(frame.Origin, pivot, radians),
            RotateVector(frame.AxisX, radians),
            RotateVector(frame.AxisY, radians));
    }

    private static PointF RotateVector(PointF vector, float radians)
    {
        var cos = MathF.Cos(radians);
        var sin = MathF.Sin(radians);
        return new PointF(
            vector.X * cos - vector.Y * sin,
            vector.X * sin + vector.Y * cos);
    }

    private bool TryFindLineEndpointHit(Point screen, out DrawingElementHit line, out EditHandleKind handle)
    {
        // Resolve anchors across candidates before a retained curvature handle or
        // an unselected line's body gets a chance to start an arc drag.
        line = DrawingElementHit.None;
        handle = EditHandleKind.None;
        var hit = _scene.HitTestElement(_stage.ScreenToWorld(screen), _frame, SelectionToleranceWorld());
        var wholeLine = hit.IsValid && hit.Key.Kind == DrawingElementKind.Stroke
            && _scene.ShapeKind[hit.Key.ObjectIndex] == ShapeKind.Line
                ? new DrawingElementHit(new DrawingElementKey(hit.Key.ObjectIndex, DrawingElementKind.Stroke, 0), 0, 0, 1)
                : DrawingElementHit.None;
        var bestDistance = float.PositiveInfinity;
        var candidates = new[] { wholeLine, hit, _selectedElement, _stage.HoveredLineElement }
            .Concat(_selectedElements)
            .Concat(_selectedObjects.Select(objectIndex => new DrawingElementHit(
                new DrawingElementKey(objectIndex, DrawingElementKind.Stroke, 0), 0, 0, 1)));
        var endpointCandidates = candidates.ToArray();
        // A topology hit can cover only the last part of a source curve. At a
        // physical source anchor, retain the complete line and its connections;
        // materializing that part would replace the shared endpoint before dragging.
        foreach (var candidate in endpointCandidates)
        {
            if (!candidate.IsValid || candidate.Key.Kind != DrawingElementKind.Stroke
                || (uint)candidate.Key.ObjectIndex >= _scene.ObjectCount
                || _scene.ShapeKind[candidate.Key.ObjectIndex] != ShapeKind.Line
                || !_scene.IsObjectSelectable(candidate.Key.ObjectIndex, _frame)) continue;
            var whole = new DrawingElementHit(
                new DrawingElementKey(candidate.Key.ObjectIndex, DrawingElementKind.Stroke, 0), 0, 0, 1);
            var wholeHandle = _stage.HitTestLineElementHandle(screen, whole);
            if (wholeHandle is not (EditHandleKind.LineStart or EditHandleKind.LineEnd)) continue;
            line = whole;
            handle = wholeHandle;
            return true;
        }
        foreach (var candidate in endpointCandidates)
        {
            var selectableBoundary = candidate.IsValid
                && candidate.Key.Kind == DrawingElementKind.BoundaryStroke
                && (uint)candidate.Key.ObjectIndex < _scene.ObjectCount
                && _scene.IsObjectSelectable(candidate.Key.ObjectIndex, _frame);
            if (!(IsSelectableLineHit(candidate) || selectableBoundary)
                || !_stage.TryResolveEditableBezierHit(screen, candidate, out var editable)) continue;
            var candidateHandle = _stage.HitTestLineElementHandle(screen, editable);
            if (candidateHandle is not (EditHandleKind.LineStart or EditHandleKind.LineEnd)) continue;
            if (!_stage.TryGetEditableBezierWorldPoints(editable, out var start, out _, out _, out var end)) continue;
            var endpoint = candidateHandle == EditHandleKind.LineStart ? start : end;
            var distance = Distance(screen, _stage.WorldToScreen(endpoint.X, endpoint.Y));
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            line = editable;
            handle = candidateHandle;
        }
        return line.IsValid;
    }

    private bool TryFindSelectedLineControlHit(Point screen, out DrawingElementHit line)
    {
        line = DrawingElementHit.None;
        var hovered = DrawingElementHit.None;
        var seen = new HashSet<DrawingElementKey>();

        bool TryCandidate(DrawingElementHit candidate)
        {
            if (!candidate.IsValid
                || candidate.Key.Kind is not (DrawingElementKind.Stroke or DrawingElementKind.BoundaryStroke)
                || (uint)candidate.Key.ObjectIndex >= _scene.ObjectCount
                || !seen.Add(candidate.Key))
            {
                return false;
            }

            if ((candidate.Key.Kind == DrawingElementKind.BoundaryStroke
                    || _scene.ShapeKind[candidate.Key.ObjectIndex] == ShapeKind.Line)
                && _stage.TryResolveEditableBezierHit(screen, candidate, out var presentedCandidate))
            {
                candidate = presentedCandidate;
            }
            if (_stage.HitTestLineElementHandle(screen, candidate) == EditHandleKind.None) return false;

            hovered = candidate;
            return true;
        }

        if (_selectedElement.IsValid && TryCandidate(_selectedElement))
        {
            line = hovered;
            return true;
        }
        foreach (var candidate in _selectedElements)
        {
            if (!TryCandidate(candidate)) continue;
            line = hovered;
            return true;
        }

        foreach (var objectIndex in _selectedObjects)
        {
            if ((uint)objectIndex >= _scene.ObjectCount || _scene.ShapeKind[objectIndex] != ShapeKind.Line) continue;
            if (TryCandidate(new DrawingElementHit(
                    new DrawingElementKey(objectIndex, DrawingElementKind.Stroke, 0),
                    0,
                    0,
                    1)))
            {
                line = hovered;
                return true;
            }
        }

        return false;
    }

    private void CaptureFillEdgeBezierOverlayBase(int objectIndex)
    {
        if ((uint)objectIndex >= _scene.ObjectCount)
        {
            _fillEdgeBezierOverlayBaseObject = -1;
            _fillEdgeBezierOverlayBasePosition = PointF.Empty;
            return;
        }

        _fillEdgeBezierOverlayBaseObject = objectIndex;
        _fillEdgeBezierOverlayBasePosition = new PointF(_scene.X[objectIndex], _scene.Y[objectIndex]);
    }

    private bool TryBegin3DViewDragFromMove(MouseEventArgs e)
    {
        if (!IsSceneReferenceView()) return false;
        if (MouseButtonDown(e, MouseButtons.Middle))
        {
            BeginGlobalViewDrag(e);
            return true;
        }

        if (MouseButtonDown(e, MouseButtons.Right) && IsAltPressed())
        {
            BeginGlobalViewDrag(e, referencePan: true);
            return true;
        }

        return false;
    }

    private bool TryPromote3DViewDragFromMove(MouseEventArgs e)
    {
        if (!IsSceneReferenceView()) return false;
        if (_viewPanning || _viewZooming || _viewOrbiting || _viewReferencePanning || _viewReferenceZooming) return false;
        if (MouseButtonDown(e, MouseButtons.Middle))
        {
            BeginGlobalViewDrag(e);
            return true;
        }

        if (MouseButtonDown(e, MouseButtons.Right) && IsAltPressed())
        {
            BeginGlobalViewDrag(e, referencePan: true);
            return true;
        }

        return false;
    }

    private bool PointerDragExceeded(Point current)
    {
        if (_startScreen is not { } start) return false;
        return Math.Abs(current.X - start.X) + Math.Abs(current.Y - start.Y) > 6;
    }

    private bool PointerMovedFromStart(Point current)
    {
        return _startScreen is { } start && current != start;
    }

    private void BeginMarqueeFromPendingSelection(Point current)
    {
        _marqueeSelecting = true;
        _marqueeStart = _startScreen ?? current;
        _marqueeSelectionBase = _additiveSelection ? _selectedObjects.ToArray() : [];
        _marqueeInstanceSelectionBase = _additiveSelection ? _selectedSceneInstanceIds.ToArray() : [];
        _pendingClickSelection = DrawingElementHit.None;
        _selectedStart = null;
        _curveControlStart = null;
        _curveControl2Start = null;
        _freehandBezierEditStart = null;
        _freehandBezierEditObject = -1;
        _freehandBezierEditSegment = -1;
        _resizeStartCenter = null;
        _resizeStartSize = null;
        _textAreaResizeStartData = null;
        _activeHandle = EditHandleKind.None;
        _selectedMoveStarts.Clear();
        _selectedCurveStarts.Clear();
        _selectedCurve2Starts.Clear();
        _selectedGradientStarts.Clear();
        _lineEndpointEditStarts.Clear();
        _lineEndpointFillIntersections.Clear();
        _lineEndpointFillIntersectionsCaptured = false;
        _stage.SetMarquee(_marqueeStart.Value, current);
    }

    private void BeginBlankMarqueeSelection(Point current)
    {
        DismissStageLayerContentHighlight();
        BeginMarqueeFromPendingSelection(current);
        if (_additiveSelection) return;

        _marqueeSelectionCancellationPending = true;
        ClearSelection(deferPresentation: true);
    }

    private void FinalizePendingMarqueeSelectionCancellation(bool deferPresentation = false)
    {
        if (!_marqueeSelectionCancellationPending) return;
        _marqueeSelectionCancellationPending = false;
        CancelStageSelectionCore(deferPresentation);
    }

    private void StageMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _textDraftDragStart.HasValue)
        {
            FinishTextDraftDrag(e.Location);
            return;
        }
        var selectionGesture = e.Button == MouseButtons.Left && _canvasRotationPointer is null && !_canvasRotationHeld
            && !_spacePanHeld && !_spacePanPointerActive
            && !_brushColorPaletteActive && _tabletPressurePointerId is null
            && !_viewPanning && !_viewZooming && !_viewOrbiting && !_viewReferencePanning && !_viewReferenceZooming
            && _sceneLightGizmoPointerSession is null && _shotFramingPointerSession is null
            && !_marqueeSelectionCancellationPending && !IsShotDirectorContext()
            && _tool is ToolMode.ObjectSelect or ToolMode.Select or ToolMode.Transform or ToolMode.Transform3D
                or ToolMode.Distort or ToolMode.FreehandLasso or ToolMode.PolygonLasso or ToolMode.Text;
        var instanceClick = _pendingInstanceMovePreview;
        var click = selectionGesture && !PointerDragExceeded(e.Location);
        var toggle = click ? _pendingInstanceToggle : null;
        // A body hit has already picked on press. Only a handle needs a second hit test.
        var coveredTarget = click && TransformSelectionClickPending
            && _activeTransformHandle != TransformHandleKind.Move ? _startScreen : null;
        StageMouseUpCore(sender, e);
        if (coveredTarget is { } press) ToggleTransformTargetAt(press);
        else if (toggle is not null) ToggleOffStageInstance(toggle);
        if (!selectionGesture || _inspectorCategory == InspectorCategory.None) return;
        RequestObjectInspectorForSelection();
        if (instanceClick && (_pendingPresentationRefresh & DeferredPresentationRefresh.Inspector) != 0)
            PostDeferredPresentationRefresh();
        else if (_objectInspectorSelectionPending) UpdateInspector();
    }

    private void StageMouseUpCore(object? sender, MouseEventArgs e)
    {
        if (_canvasRotationPointer is not null)
        {
            UpdateCanvasRotationPointer(e);
            EndCanvasRotation();
            return;
        }
        if (_tool == ToolMode.Select && e.Button == MouseButtons.Left
            && (ModifierKeys & (Keys.Control | Keys.Alt | Keys.Shift)) == (Keys.Control | Keys.Alt)
            && _startScreen is not null && !PointerDragExceeded(e.Location))
        {
            if (_projectedSceneMoveStartRayOrigin is not null) CancelProjectedSceneMovePointer();
            FinishPointerInteraction();
            CycleOccludedStageSelection(e.Location);
            return;
        }

        if (HandleReferenceCameraRightLookMouseUp(e)) return;

        if (_tabletPressurePointerId is not null && e.Button == MouseButtons.Left) return;
        if (_brushColorPaletteActive)
        {
            UpdateBrushColorPaletteHover(e.Location);
            return;
        }

        if (e.Button == MouseButtons.Left && PointerDragExceeded(e.Location))
        {
            if (_fillEdgeDetachPending is { } detachPending)
                BeginFillEdgeDetach(detachPending, _stage.ScreenToWorld(e.Location));
            else if (_fillEdgePreSelect is { } preSelect)
                BeginFillEdgeNoUiArc(preSelect, _stage.ScreenToWorld(e.Location));
        }

        var extensionPointerUpHandled = false;
        HandleNativeExtensionStagePointerUp(e, ref extensionPointerUpHandled);
        if (extensionPointerUpHandled) return;

        if (_fillEdgeNoUiArc.HasValue)
        {
            if (e.Button == MouseButtons.Left) UpdateFillEdgeNoUiArc(_stage.ScreenToWorld(e.Location));
            CompleteFillEdgeNoUiArc();
            return;
        }

        if (_fillEdgeDetachMoving.HasValue)
        {
            if (e.Button == MouseButtons.Left) UpdateFillEdgeDetachMove(_stage.ScreenToWorld(e.Location));
            CompleteFillEdgeDetach();
            return;
        }

        if (_fillEdgeDetachPending.HasValue)
        {
            var pending = _fillEdgeDetachPending.Value;
            _fillEdgeDetachPending = null;
            SelectPreSelectObject((pending.ObjectIndex, pending.PartIndex), e.Location);
            FinishPointerInteraction();
            return;
        }

        if (_fillEdgePreSelect.HasValue)
        {
            SelectPreSelectObject(_fillEdgePreSelect.Value, e.Location);
            _fillEdgePreSelect = null;
            FinishPointerInteraction();
            return;
        }

        if (IsLassoTool(_tool) && HandleLassoMouseUp(e)) return;

        if (HandleSpatialTransformKeyboardMouseUp(e)) return;

        if (_shotFramingPointerSession is not null)
        {
            if (e.Button == MouseButtons.Left) UpdateShotFramingPointer(e.Location);
            CompleteShotFramingPointer();
            return;
        }

        if (_sceneLightGizmoPointerSession is not null)
        {
            if (e.Button == MouseButtons.Left)
            {
                ClearPendingSceneLightGizmoPointer();
                UpdateSceneLightGizmoPointer(e.Location);
            }
            CompleteSceneLightGizmoPointer();
            return;
        }

        if (_snapPointEditSession is not null)
        {
            if (e.Button == MouseButtons.Left) UpdateSnapPointPointer(e.Location);
            CompleteSnapPointPointer();
            FinishPointerInteraction();
            return;
        }

        if (_spacePanPointerActive)
        {
            EndTemporaryCanvasPanPointer();
            return;
        }

        if (_eyedropperSamplesGradient)
        {
            // The temporary eyedropper handed a gradient to the fill tool; releasing Alt brings the
            // fill pointer back already previewing that gradient instead of the last solid color.
            // The sample click never opened a pointer interaction, but the up still settles it:
            // leaving _lastMouse/_startScreen behind would keep the canvas "busy" for navigation.
            _eyedropperSamplesGradient = false;
            FinishPointerInteraction();
            return;
        }

        if (_viewPanning || _viewZooming || _viewOrbiting || _viewReferencePanning || _viewReferenceZooming)
        {
            EndGlobalViewDrag();
            return;
        }

        if (IsShotDirectorContext())
        {
            FinishPointerInteraction();
            return;
        }

        if (_spatialTransformPointerSession is not null)
        {
            if (e.Button == MouseButtons.Left)
            {
                ClearPendingSpatialTransformPointer();
                UpdateSpatialTransformPointer(e.Location);
                CompleteSpatialTransformPointer();
            }
            else if (e.Button == MouseButtons.Right)
            {
                CancelSpatialTransformPointer();
            }
            return;
        }

        if (_projectedSceneMoveStartRayOrigin is not null)
        {
            UpdateProjectedSceneMovePointer(e);
            CompleteProjectedSceneMovePointer();
            return;
        }

        if (e.Button == MouseButtons.Left
            && IsSelectionArrow(_tool)
            && _pendingClickSelection.IsValid
            && PointerDragExceeded(e.Location))
        {
            var hit = _pendingClickSelection;
            _pendingClickSelection = DrawingElementHit.None;
            ResolvePendingArrowDragSelection(hit);
        }

        if (e.Button == MouseButtons.Left
            && (IsSelectionArrow(_tool) || _mixedSelectionMove is not null)
            && _selectedObject >= 0
            && _selectedStart is not null
            && !_forceMarqueeOnPointerDown
            && !_marqueeSelecting
            && _fillEdgeBezierArmedSession is null
            && _fillEdgeBezierEditSession is null
            && _lineBranchDragSession is null
            && _arcDragSession is null
            && _cornerDragSession is null
            && (PointerMovedFromStart(e.Location) || _undoCapturedForPointerEdit || _stage.BlockChunkDragActive)
            && (!_duplicateDragArmed || PointerDragExceeded(e.Location)))
        {
            QueueMoveSelectedFromPointer(_stage.ScreenToWorld(e.Location));
        }

        if (e.Button == MouseButtons.Left && PointerDragExceeded(e.Location)
            && (_sceneInstanceMoveActive
                || IsMovingBlockSceneLayer() && _spatialTransformEditSession is not null
                || _tool == ToolMode.Transform && _activeTransformHandle == TransformHandleKind.Move
                    && SelectedSceneInstance() is not null
                    && (!_stage.MotionTrackVisible || _stage.TransformBoundsVisible)))
        {
            MoveSelectedSceneInstance(_stage.TransformOverlayScreenToWorld(e.Location));
        }

        if (e.Button == MouseButtons.Left
            && (_tool is ToolMode.Transform or ToolMode.Distort)
            && SelectedSceneInstance() is null
            && (!TransformSelectionClickPending || PointerDragExceeded(e.Location))
            && (_activeTransformHandle != TransformHandleKind.None
                || _tool == ToolMode.Distort && _distortVisualHandleActive)
            && (PointerMovedFromStart(e.Location) || _geometryDirty || _distortPreviewChanged || _stage.BlockChunkDragActive))
        {
            QueueDrawingTransformPointer(_stage.ScreenToWorld(e.Location));
        }

        if (_fillEdgeBezierEditSession is { } releaseFillEdgeSession
            && ShouldUpdateFillEdgeBezierPointer(e.Button,
                releaseFillEdgeSession.IncludesAnchorInsertion,
                PointerMovedFromStart(e.Location) || releaseFillEdgeSession.BoundaryGeometryChanged))
        {
            QueueFillEdgeBezierPointer(_stage.ScreenToWorld(e.Location));
        }

        // Line gestures calculate their final geometry from the release position below.
        // Do not spend another preview pass on an older queued mouse move.
        _pendingLineToolScreen = null;
        FlushLineDragPreview();

        if (_fillEdgeBezierArmedSession is { } armedFillEdgeSession)
        {
            if (e.Button == MouseButtons.Left)
            {
                UpdateArmedFillEdgeBezierPreview(
                    armedFillEdgeSession,
                    _stage.ScreenToWorld(e.Location),
                    e.Location,
                    PointerMovedFromStart(e.Location));
            }
            if (!armedFillEdgeSession.ResetCurvature && !armedFillEdgeSession.PointerMoved)
            {
                CancelArmedFillEdgeBezierPointer();
                FinishPointerInteraction();
                return;
            }

            armedFillEdgeSession.CompleteAfterPreparation = true;
            PrepareArmedFillEdgeBezierPointer(armedFillEdgeSession.Generation);
            return;
        }

        if (_fillEdgeBezierEditSession is not null)
        {
            CompleteFillEdgeBezierPointer();
            FinishPointerInteraction();
            return;
        }

        if (_lineBranchDragSession is not null)
        {
            CompleteLineBranchDrag(e.Location, e.Button);
            FinishPointerInteraction();
            return;
        }

        if (_arcDragSession is not null)
        {
            CompleteArcDrag(e.Location, e.Button);
            FinishPointerInteraction();
            return;
        }

        if (_cornerDragSession is not null)
        {
            CompleteCornerDrag(e.Location, e.Button);
            FinishPointerInteraction();
            return;
        }

        if (_marqueeSelecting)
        {
            CompleteMarqueeSelection(e.Location);
            _stage.ClearDrawingPreview();
            FinishPointerInteraction();
            return;
        }

        if (MotionTrackPointerUp(e)) return;

        if (_tool == ToolMode.Pen && _traditionalPenAnchorEditing)
        {
            CompleteTraditionalPenAnchorEdit();
            UpdateTraditionalPenHover(e.Location);
            return;
        }

        if (_tool == ToolMode.Pen)
        {
            if (_traditionalPenPointerDown) FinishTraditionalPenPoint(e.Location);
            FinishTraditionalPenPointerDrag();
            if (_traditionalPenCurrentAnchor is not null) UpdateTraditionalPenHover(e.Location);
            return;
        }

        if (_tool == ToolMode.SimplePen)
        {
            if (_penSegmentDragging)
            {
                UpdatePenControl(e.Location);
                CommitPenSegment();
            }
            FinishPenSegmentPointerDrag();
            return;
        }

        if (IsSelectionArrow(_tool) && _pendingClickSelection.IsValid)
        {
            SetSelection(_pendingClickSelection, deferPresentation: true);
            _stage.InvalidateOverlay();
        }

        if (_freehandDrawing)
        {
            AppendFreehandSample(e.Location, force: true, updatePreview: _pencilStroke is null);
            CommitFreehandStroke();
            FinishPointerInteraction();
            return;
        }

        if (IsDrawingTool(_tool) && !IsFreehandTool(_tool) && _startWorld is not null && _startScreen is not null)
        {
            var dx = e.X - _startScreen.Value.X;
            var dy = e.Y - _startScreen.Value.Y;
            if (Math.Abs(dx) + Math.Abs(dy) > 3) AddDrawnObject(_startWorld.Value, _stage.ScreenToWorld(e.Location), _tool);
        }

        _stage.ClearDrawingPreview();
        FinishPointerInteraction();
    }

    private void StageMouseCaptureChanged(object? sender, EventArgs e)
    {
        if (_stage.Capture) return;
        CommitNativeExtensionPointerSession();
        // WinForms releases capture after MouseUp, between polygon vertices.
        if (_lassoPointerActive
            && _tool == ToolMode.PolygonLasso
            && !_lassoPointerDown)
        {
            return;
        }
        FinishLostPointerCapture();
    }

    private void FinishLostPointerCapture()
    {
        if (CancelTextDraftDrag()) return;
        if (_canvasRotationPointer is not null) { EndCanvasRotation(cancel: true); return; }
        if (ReferenceCameraRightLookSessionActive)
        {
            CancelReferenceCameraRightLook();
            return;
        }

        if (CancelLassoPointerForLifecycle()) return;

        if (_fillEdgeNoUiArc is { } boundaryArc)
        {
            _fillEdgeNoUiArc = null;
            RestoreCanvasMutationSnapshot(boundaryArc.Snapshot);
            FinishPointerInteraction();
            _stage.Invalidate();
            return;
        }

        if (_fillEdgeDetachMoving.HasValue)
        {
            CompleteFillEdgeDetach();
            return;
        }

        FinalizePendingMarqueeSelectionCancellation();
        if (_shotFramingPointerSession is not null)
        {
            CompleteShotFramingPointer();
            return;
        }
        if (_sceneLightGizmoPointerSession is not null)
        {
            CompleteSceneLightGizmoPointer();
            return;
        }
        if (_snapPointEditSession is not null)
        {
            CompleteSnapPointPointer();
            FinishPointerInteraction();
            return;
        }
        if (_spatialTransformKeyboardActive)
        {
            CancelSpatialTransformKeyboard();
            return;
        }
        if (_spatialTransformPointerSession is not null)
        {
            CompleteSpatialTransformPointer();
            return;
        }
        if (_projectedSceneMoveStartRayOrigin is not null)
        {
            CompleteProjectedSceneMovePointer();
            return;
        }
        if (_spacePanPointerActive)
        {
            EndTemporaryCanvasPanPointer();
            return;
        }
        if (_viewPanning || _viewZooming || _viewOrbiting || _viewReferencePanning || _viewReferenceZooming)
        {
            EndGlobalViewDrag();
            return;
        }

        if (_lineBranchDragSession is not null)
        {
            CancelLineBranchDrag(restore: true);
            FinishPointerInteraction();
            return;
        }

        if (_arcDragSession is not null)
        {
            CancelArcDrag(restore: true);
            FinishPointerInteraction();
            return;
        }

        if (_cornerDragSession is not null)
        {
            CancelCornerDrag(restore: true);
            FinishPointerInteraction();
            return;
        }

        FlushLineDragPreview();

        if (_fillEdgeBezierArmedSession is not null)
        {
            CancelArmedFillEdgeBezierPointer();
            FinishPointerInteraction();
            return;
        }

        if (_fillEdgeBezierEditSession is not null)
        {
            CompleteFillEdgeBezierPointer();
            FinishPointerInteraction();
            return;
        }

        if (_traditionalPenAnchorEditing)
        {
            CompleteTraditionalPenAnchorEdit();
            return;
        }

        if (_traditionalPenPointerDown)
        {
            var pointer = _stage.PointToClient(Cursor.Position);
            FinishTraditionalPenPoint(pointer);
            FinishTraditionalPenPointerDrag();
            _stage.ClearPenAnchorGuides();
            if (_traditionalPenCurrentAnchor is not null) UpdateTraditionalPenHover(pointer);
            return;
        }

        if (_penSegmentDragging)
        {
            if (!CommitPenSegment())
            {
                _penEndWorld = null;
                _penControlWorld = null;
            }
            FinishPenSegmentPointerDrag();
            _stage.ClearDrawingPreview();
            _stage.ClearPenAnchorGuides();
            return;
        }

        if (_gradientEditSnapshot is not null)
        {
            CompleteGradientPointer();
            FinishPointerInteraction();
            return;
        }

        if (_lastMouse is null
            && !_freehandDrawing
            && !_marqueeSelecting
            && !_marqueeSelectionCancellationPending)
        {
            return;
        }
        if (_gradientEditSnapshot is not null) CancelGradientPointer(restore: true);
        CancelFreehandStroke();
        _marqueeSelecting = false;
        _marqueeStart = null;
        _stage.ClearDrawingPreview();
        _stage.ClearMarquee();
        FinishPointerInteraction();
        _stage.Invalidate();
    }

    private void FinishPointerInteractionForFrameChange()
    {
        EndCanvasRotation(cancel: true);
        CancelStageNumericTransform();
        _duplicateDragArmed = false;
        _subtractMarquee = false;
        _intersectMarquee = false;
        ResetSmartSnapping();
        EndTransientViewNavigation(restoreFeedback: false);
        CancelReferenceCameraRightLook();
        CancelTemporaryCanvasPan();
        if (CancelLassoPointerForLifecycle()) return;
        if (_shotFramingPointerSession is not null) CancelShotFramingPointer();
        if (_sceneLightGizmoPointerSession is not null) CancelSceneLightGizmoPointer();
        if (_snapPointEditSession is not null) CancelSnapPointPointer(restore: true);
        if (_projectedSceneMoveStartRayOrigin is not null) CancelProjectedSceneMovePointer();
        else if (_spatialTransformKeyboardActive) CancelSpatialTransformKeyboard();
        else if (_spatialTransformPointerSession is not null) CancelSpatialTransformPointer();
        else if (_spatialTransformEditSession is not null) CancelSpatialTransformEdit();
        if (_lastMouse is not null
            || _freehandDrawing
            || _marqueeSelecting
            || _marqueeSelectionCancellationPending
            || _viewPanning
            || _viewZooming
            || _viewOrbiting
            || _viewReferencePanning
            || _viewReferenceZooming)
        {
            FinishLostPointerCapture();
        }

        // A frame change re-centres the onion skin, so the anchor drag and box selection are no
        // longer anchored to what the operator grabbed.
        AbortMotionTrackPointerSession();

        _pendingClickSelection = DrawingElementHit.None;
        CancelTraditionalPenPath();
        CancelPenCurve();
        _forceMarqueeOnPointerDown = false;
        _additiveSelection = false;
        _marqueeSelecting = false;
        _marqueeStart = null;
        _marqueeSelectionBase = [];
        _marqueeInstanceSelectionBase = [];
        _fillBoundaryLineLinks.Clear();
        _fillBoundaryLineLinksCaptured = false;
        _lineEndpointFillIntersections.Clear();
        _lineEndpointFillIntersectionsCaptured = false;
        _stage.ClearMarquee();
        _retainedTransformFrame = default;
    }

    private bool HasActiveCanvasPointerInteraction(bool includeCapture = true)
    {
        return includeCapture && _stage.Capture
            || _textDraftDragStart.HasValue
            || ReferenceCameraRightLookSessionActive
            || _lassoPointerActive
            || _lastMouse is not null
            || _freehandDrawing
            || _tabletPressurePointerId is not null
            || _marqueeSelecting
            || _marqueeSelectionCancellationPending
            || _traditionalPenPointerDown
            || _traditionalPenAnchorEditing
            || _penSegmentDragging
            || _gradientEditSnapshot is not null
            || _fillEdgePreSelect.HasValue
            || _fillEdgeNoUiArc.HasValue
            || _fillEdgeDetachPending.HasValue
            || _fillEdgeDetachMoving.HasValue
            || _fillEdgeBezierArmedSession is not null
            || _fillEdgeBezierEditSession is not null
            || _lineBranchDragSession is not null
            || _arcDragSession is not null
            || _cornerDragSession is not null
            || _drawingTransformSession is not null
            || _shotFramingPointerSession is not null
            || _sceneLightGizmoPointerSession is not null
            || _spatialTransformPointerSession is not null
            || _spatialTransformEditSession is not null
            || _sceneInstanceMoveActive
            || _snapPointEditSession is not null
            || _spacePanPointerActive
            || _viewPanning
            || _viewZooming
            || _viewOrbiting
            || _viewReferencePanning
            || _viewReferenceZooming;
    }

    private void FinishPointerInteractionForContextChange()
    {
        // Extension-owned pointer sessions (for example the block brush) must not survive a tool,
        // frame or workspace change, so they finish through the same context-change path.
        CommitNativeExtensionPointerSession();
        EndCanvasRotation(cancel: true);
        CancelStageNumericTransform();
        _duplicateDragArmed = false;
        _subtractMarquee = false;
        _intersectMarquee = false;
        ResetSmartSnapping();
        EndTransientViewNavigation(restoreFeedback: false);
        CancelReferenceCameraRightLook();
        CancelReferenceCameraKeyboardNavigation();
        CancelTemporaryCanvasPan();
        if (CancelLassoPointerForLifecycle()) return;
        if (_shotFramingPointerSession is not null)
        {
            CancelShotFramingPointer();
            return;
        }
        if (_sceneLightGizmoPointerSession is not null)
        {
            CancelSceneLightGizmoPointer();
            return;
        }
        if (_snapPointEditSession is not null) CancelSnapPointPointer(restore: true);
        if (_projectedSceneMoveStartRayOrigin is not null)
        {
            CancelProjectedSceneMovePointer();
            return;
        }
        if (_spatialTransformKeyboardActive)
        {
            CancelSpatialTransformKeyboard();
            return;
        }
        if (_spatialTransformPointerSession is not null)
        {
            CancelSpatialTransformPointer();
            return;
        }
        if (_spatialTransformEditSession is not null)
        {
            CancelSpatialTransformEdit();
        }
        if (_fillEdgeBezierArmedSession is not null || _fillEdgeBezierEditSession is not null)
        {
            CancelFillEdgeBezierPointer(restore: true);
            FinishPointerInteraction();
            return;
        }
        if (_lineBranchDragSession is not null)
        {
            CancelLineBranchDrag(restore: true);
            FinishPointerInteraction();
            return;
        }
        if (_arcDragSession is not null)
        {
            CancelArcDrag(restore: true);
            FinishPointerInteraction();
            return;
        }

        if (_cornerDragSession is not null)
        {
            CancelCornerDrag(restore: true);
            FinishPointerInteraction();
            return;
        }
        if (_gradientEditSnapshot is not null)
        {
            CancelGradientPointer(restore: true);
            FinishPointerInteraction();
            return;
        }
        if (_traditionalPenPointerDown || _traditionalPenAnchorEditing)
        {
            CancelTraditionalPenPath();
            return;
        }
        if (_penSegmentDragging)
        {
            CancelPenCurve();
            return;
        }
        if (HasActiveCanvasPointerInteraction()) FinishLostPointerCapture();
        _retainedTransformFrame = default;
    }

    private void FinishPointerInteraction()
    {
        _pendingInstanceToggle = null;
        var selectionOnly = IsSelectionArrow(_tool) && IsSceneDrawingContext()
            && !_geometryDirty && !_sceneInstanceTimelineDirty && !_sceneInstancePreviewDirty
            && !_undoCapturedForPointerEdit && _spatialTransformEditSession is null
            && !_stage.BlockChunkDragActive && !_stage.UsesReferenceProjection;
        var committedUnderlay = false;
        _pendingInstanceMovePreview = false;
        var blockOffset = _stage.BlockChunkDragOffset;
        CompleteBlockChunkMove();
        var retainTransformFrame = _tool == ToolMode.Transform
            && _activeTransformHandle != TransformHandleKind.None
            && (_geometryDirty || _sceneInstanceTimelineDirty);
        // Commit can remap the selected geometry and refresh the overlay before it returns.
        var completedFrame = retainTransformFrame ? _stage.TransformFrame : default;
        if (completedFrame.IsValid && !blockOffset.IsEmpty)
        {
            completedFrame = TranslateTransformFrame(_drawingTransformStartFrame, blockOffset.X, blockOffset.Y);
        }
        var completedFocus = _transformFocus;
        _duplicateProjectedDragArmed = false;
        _duplicateDragArmed = false;
        _subtractMarquee = false;
        _intersectMarquee = false;
        CancelArmedFillEdgeBezierPointer();
        _fillEdgePreSelect = null;
        CancelReferenceCameraRightLook();
        _sceneSnapMoveStartPointer = null;
        _stage.ClearSceneSnapIndicator();
        CompleteDistortPointerPreview();
        if (_spatialTransformEditSession is not null
            && _spatialTransformPointerSession is null
            && _projectedSceneMoveStartRayOrigin is null)
        {
            var commitInstances = _sceneInstancePreviewDirty && !_geometryDirty
                && IsSceneDrawingContext() && !_stage.UsesReferenceProjection
                && _spatialTransformEditSession.DrawingLayers is null;
            var priorResult = _sceneCompositionResult;
            CompleteSpatialTransformEdit();
            committedUnderlay = commitInstances && !ReferenceEquals(priorResult, _sceneCompositionResult);
        }
        if (_geometryDirty
            && _freehandBezierEditObject >= 0
            && _freehandBezierEditSegment >= 0)
        {
            _scene.CompleteFreehandBezierPreview(
                _freehandBezierEditObject,
                rebuildGeometryIndex: false);
        }
        FinalizePointerUndoSnapshot();
        _stage.ClearSelectionFillDragFront();
        var lineMergeSeedKeys = _lineEndpointEditStarts
            .Select(edit => edit.ObjectIndex)
            .Concat(_selectedObjects)
            .Where(index => (uint)index < _scene.ObjectCount
                && _scene.ShapeKind[index] == ShapeKind.Line)
            .Select(index => new DrawingStackKey(
                _scene.ObjectOrder[index],
                _scene.ObjectSubOrder[index]))
            .Distinct()
            .ToArray();
        var preserveSharedBoundarySplit = _lineEndpointFillIntersections.Any(intersection =>
            intersection.PathAnchors.Length > 0);
        var linkedFillKeys = _fillBoundaryLineLinks
            .Select(link => link.FillObjectIndex)
            .Where(index => (uint)index < _scene.ObjectCount && _scene.HasFill(index))
            .Select(index => new DrawingStackKey(
                _scene.ObjectOrder[index],
                _scene.ObjectSubOrder[index]))
            .Distinct()
            .ToArray();
        FinalizePendingMarqueeSelectionCancellation();
        if (_lineBranchDragSession is not null) CancelLineBranchDrag(restore: true);
        if (_arcDragSession is not null) CancelArcDrag(restore: true);
        if (_cornerDragSession is not null) CancelCornerDrag(restore: true);
        ResetLineDragPreview();
        _lastMouse = null;
        _startScreen = null;
        _startWorld = null;
        _selectedStart = null;
        _curveControlStart = null;
        _curveControl2Start = null;
        _freehandBezierEditStart = null;
        _freehandBezierEditObject = -1;
        _freehandBezierEditSegment = -1;
        _selectedMoveStarts.Clear();
        _selectedCurveStarts.Clear();
        _selectedCurve2Starts.Clear();
        _lineEndpointEditStarts.Clear();
        _fillBoundaryLineLinks.Clear();
        _fillBoundaryLineLinksCaptured = false;
        _lineEndpointFillIntersections.Clear();
        _lineEndpointFillIntersectionsCaptured = false;
        _detachedSelectionForMove = false;
        _independentMarqueeStrokeMove = false;
        _pointerHitWasAlreadySelected = false;
        _selectionWasEmptyOnPointerDown = false;
        _forceMarqueeOnPointerDown = false;
        _additiveSelection = false;
        _pendingClickSelection = DrawingElementHit.None;
        _marqueeSelectionBase = [];
        _marqueeInstanceSelectionBase = [];
        _undoCapturedForPointerEdit = false;
        _pointerUndoSnapshot = null;
        _pointerUndoSnapshotWithSharedGeometry = null;
        _pointerTopologyQueriesInvalidated = false;
        _resizeStartCenter = null;
        _resizeStartSize = null;
        _textAreaResizeStartData = null;
        _activeHandle = EditHandleKind.None;
        _activeTransformHandle = TransformHandleKind.None;
        _drawingTransformSession = null;
        _drawingTransformStartFrame = default;
        _pendingDrawingTransformWorld = null;
        EndRotationTransformFrame();
        _distortStartEnvelope = default;
        _distortCurrentEnvelope = default;
        _distortSourceFrame = default;
        _activeDistortVisualHandle = default;
        _distortVisualHandleActive = false;
        _distortReplaceExistingWarp = false;
        _distortPreviewScene = null;
        _distortPreviewBaseStacks.Clear();
        _distortPreviewReplaceLast.Clear();
        _distortPreviewChanged = false;
        _drawingTransformStartBounds = RectangleF.Empty;
        _drawingTransformStartFocus = null;
        _drawingTransformAccumulatedAngle = 0;
        _sceneInstanceMoveActive = false;
        _movingMultiSelection = false;
        var mixedMove = _mixedSelectionMove;
        _mixedSelectionMove = null;
        _sceneInstanceTransformPreviews.Clear();
        _instancePreviewObjects = [];
        if (_sceneInstanceTimelineDirty)
        {
            if (RefreshEditedInstanceTimelineTweens())
            {
                _sceneInstancePreviewDirty = true;
            }
            _sceneInstanceTimelineDirty = false;
            _timeline.RefreshTimeline();
        }
        ClearInstanceTimelineEditTracking();
        if (_sceneInstancePreviewDirty)
        {
            RebuildEditableInstanceComposition();
            UpdateInspector();
            ConsumeDeferredPresentationRefresh(DeferredPresentationRefresh.Inspector);
        }
        if (_geometryDirty)
        {
            _scene.CompleteDeferredBuild();
            long? overwriteRevision = IsEditableDrawingContext() ? _scene.GeometryRevision : null;
            var fillsOverwritten = ApplySelectedFillOverwriteAfterGeometryEdit();
            var fillsChanged = MergeSelectedFillsAfterGeometryEdit(
                connectNearby: true,
                additionalFillKeys: linkedFillKeys,
                checkedSelectionRevision: fillsOverwritten ? null : overwriteRevision);
            var lineMergeSeeds = lineMergeSeedKeys
                .Select(FindObjectByStackKey)
                .Where(index => index >= 0)
                .ToArray();
            var linesChanged = !preserveSharedBoundarySplit
                && MergeCompatibleLinesAfterDrawingOperation(LocalLineMergeScope(lineMergeSeeds));
            var topologySeeds = _selectedObjects
                .Concat(lineMergeSeedKeys.Select(FindObjectByStackKey))
                .Where(index => (uint)index < _scene.ObjectCount)
                .Distinct()
                .ToArray();
            var strokesSplit = MaterializeEditedStrokeIntersections(topologySeeds);
            if (fillsOverwritten || fillsChanged || linesChanged || strokesSplit)
            {
                _hierarchyPanel.RefreshScene();
                ConsumeDeferredPresentationRefresh(DeferredPresentationRefresh.Hierarchy);
            }
            if (_scene.RefreshTimelineTweenMaterializationsAtEndpointFrame(_frame))
            {
                RebuildOnionSkinPreview();
            }
            _geometryDirty = false;
            if (IsBlockSceneLayerEditing() && ActiveScene() is { BlockGrid: { } grid } blockScene)
                grid.TrySynchronizeArtworkOffsets(blockScene.DrawingScene, _project);
            UpdateInspector();
            ConsumeDeferredPresentationRefresh(DeferredPresentationRefresh.Inspector);
        }
        if (mixedMove?.Starts is not null) RestoreMixedMoveSelection(mixedMove);
        if (_stage.FillEdgeBezierOverlayTranslation != PointF.Empty) UpdateFillEdgeBezierOverlay();
        if (completedFrame.IsValid && (_selectedObjects.Count != 0 || SelectedSceneInstance() is not null))
        {
            _retainedTransformFrame = completedFrame;
            _transformFocus = completedFocus;
        }
        // Selecting an instance can change the timeline target without changing
        // any artwork. Rebinding the underlay here discards every resident mesh.
        // CompleteSpatialTransformEdit also binds the committed underlay. Do not
        // build it a second time if the frame and every source are still current.
        if ((selectionOnly || committedUnderlay) && _sceneCompositionCacheFrame == _frame
            && ReferenceEquals(_stage.UnderlayScene, _sceneEditStage)
            && SceneCompositionSourcesMatch(ActiveScene(), allowDrawingUnderlay: true))
            RefreshStageLayerContentHighlight();
        else if (IsSceneMaskEditing() || IsSceneDrawingContext()) RebuildDrawingObjectUnderlay();
        UpdateTransformOverlay();
        _stage.ClearSelectionDragPreview();
        _stage.Capture = false;
        _fillEdgeSuppressOverlay = false;
        _fillEdgeNoUiArc = null;
        _fillEdgeDetachPending = null;
        _fillEdgeDetachMoving = null;
        if (UsesObjectSelection && _selectionArrowGeometryFeedback)
            ClearSelection(deferPresentation: true);
        RefreshSelectionArrowFeedback();
        RefreshInteractionCursorAtPointer();
    }

    private void StageDragEnter(object? sender, DragEventArgs e)
    {
        if (IsShotDirectorContext())
        {
            ClearDrawingObjectDragPreview();
            e.Effect = DragDropEffects.None;
            return;
        }

#if !EXCLUDE_BENCHMARKS
        if (e.Data?.GetData(typeof(CharacterPlacement)) is CharacterPlacement)
        {
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            e.Effect = CanInsertCharacter() ? DragDropEffects.Copy : DragDropEffects.None;
            return;
        }
#endif
        if (e.Data?.GetDataPresent(typeof(VaultStageDragData)) == true)
        {
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            e.Effect = TryResolveLibraryStageDrop(e.Data, out _) ? DragDropEffects.Copy : DragDropEffects.None;
            return;
        }
        if (TryResolveDroppedExternalSvgAsset(e.Data, out var externalSvgAsset, out var externalSvgPath))
        {
            UpdateFileDropFeedback(
                e,
                CanImportSvg(),
                externalSvgAsset.Id,
                () => BuildExternalSvgDropPreviewScene(externalSvgPath));
            return;
        }
        if (TryResolveDroppedImageAsset(e.Data, out var imageAsset, out var imagePath))
        {
            UpdateFileDropFeedback(
                e,
                CanPlaceImage(),
                imageAsset.Id,
                () => BuildImageDropPreviewScene(imageAsset, imagePath));
            return;
        }
        if (TryResolveDroppedImageFiles(e.Data, out _))
        {
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            e.Effect = CanPlaceImage() ? DragDropEffects.Copy : DragDropEffects.None;
            return;
        }
        if (TryResolveDroppedImageFile(e.Data, out var imageFilePath, out var imageFileAsset))
        {
            UpdateFileDropFeedback(
                e,
                CanPlaceImage(),
                imageFileAsset?.Id ?? imageFilePath,
                () => imageFileAsset is null
                    ? null
                    : BuildImageDropPreviewScene(imageFileAsset, imageFilePath));
            return;
        }
        if (TryResolveDroppedSvgFile(e.Data, out var svgFilePath))
        {
            UpdateFileDropFeedback(
                e,
                CanImportSvg(),
                svgFilePath,
                () => BuildSvgFileDropPreviewScene(svgFilePath));
            return;
        }

        ClearImportedObjectDragPreview();
        if (!TryResolveDroppedDrawingObject(e.Data, out var drawingObject))
        {
            ClearDrawingObjectDragPreview();
            e.Effect = DragDropEffects.None;
            return;
        }

        var canPlace = CanPlaceDroppedDrawingObject(drawingObject);
        e.Effect = canPlace ? DragDropEffects.Copy : DragDropEffects.None;
        if (canPlace && TryDragEventWorldPosition(e, out var world))
        {
            UpdateDrawingObjectDragPreview(drawingObject, world);
        }
        else
        {
            e.Effect = DragDropEffects.None;
            ClearDrawingObjectDragPreview();
        }
    }

    /// <summary>
    /// Reports the effect for a file-backed drop and positions its preview. The preview
    /// scene is built once per distinct dragged file (<paramref name="previewKey"/>) and
    /// only when it is actually needed, so hovering never mutates the project.
    /// </summary>
    private void UpdateFileDropFeedback(
        DragEventArgs e,
        bool canDrop,
        string previewKey,
        Func<VectorScene?> buildPreview)
    {
        ClearDrawingObjectDragPreview();
        if (!canDrop || !TryDragEventWorldPosition(e, out var world))
        {
            ClearImportedObjectDragPreview();
            e.Effect = canDrop ? DragDropEffects.Copy : DragDropEffects.None;
            return;
        }

        e.Effect = DragDropEffects.Copy;
        if (_dragPreviewImportedScene is null
            || !string.Equals(_dragPreviewImportedKey, previewKey, StringComparison.Ordinal))
        {
            var preview = buildPreview();
            if (preview is null)
            {
                ClearImportedObjectDragPreview();
                return;
            }

            _dragPreviewImportedKey = previewKey;
            _dragPreviewImportedScene = preview;
            _dragPreviewPosition = world;
            _stage.BindDragPreviewScene(preview);
            return;
        }

        var dx = world.X - _dragPreviewPosition.X;
        var dy = world.Y - _dragPreviewPosition.Y;
        if (Math.Abs(dx) <= 0.0001f && Math.Abs(dy) <= 0.0001f) return;
        _dragPreviewImportedScene.TranslateAllObjectsForPreview(dx, dy);
        _dragPreviewPosition = world;
        _stage.Invalidate();
    }

    private void StageDragOver(object? sender, DragEventArgs e)
    {
        StageDragEnter(sender, e);
    }

    private void StageDragLeave(object? sender, EventArgs e)
    {
        ClearDrawingObjectDragPreview();
        ClearImportedObjectDragPreview();
    }

    private bool CanPlaceDroppedDrawingObject(DrawingObjectDefinition drawingObject)
    {
        if (IsShotDirectorContext() || IsSceneMaskEditing()) return false;
        return IsSceneCompositionContext()
            ? ActiveScene() is not null
            : ActiveDrawingObject() is { } container && _project.CanContainDrawingObject(container.Id, drawingObject.Id);
    }

    private PointF DragEventWorldPosition(DragEventArgs e)
    {
        var client = _stage.PointToClient(new Point(e.X, e.Y));
        return TryGetSceneBasePlanePoint(client, out var world)
            ? world
            : _stage.ScreenToWorld(client);
    }

    private bool TryDragEventWorldPosition(DragEventArgs e, out PointF world)
    {
        var client = _stage.PointToClient(new Point(e.X, e.Y));
        return TryGetSceneBasePlanePoint(client, out world);
    }

    private void UpdateDrawingObjectDragPreview(DrawingObjectDefinition drawingObject, PointF world)
    {
        if (!string.Equals(_dragPreviewDrawingObjectId, drawingObject.Id, StringComparison.Ordinal)
            || _stage.DragPreviewScene is null)
        {
            _dragPreviewDrawingObjectId = drawingObject.Id;
            _dragPreviewPosition = world;
            var composition = SceneCompositionBuilder.BuildDrawingObjectPreview(
                _dragPreviewStage,
                drawingObject,
                _drawingObjects,
                world,
                _frame,
                parentFps: _playbackSettings.Fps);
            _stage.BindDragPreviewScene(_dragPreviewStage, composition: composition);
            return;
        }

        var dx = world.X - _dragPreviewPosition.X;
        var dy = world.Y - _dragPreviewPosition.Y;
        if (Math.Abs(dx) <= 0.0001f && Math.Abs(dy) <= 0.0001f) return;
        _dragPreviewStage.TranslateAllObjectsForPreview(dx, dy);
        _dragPreviewPosition = world;
        _stage.Invalidate();
    }

    private Point? _pendingLineToolScreen;
    private bool _lineToolPreviewStarted;

    private void QueueLineToolPointer(Point screen)
    {
        _pendingLineToolScreen = screen;
        if (PointerDragExceeded(screen))
        {
            // Crossing the drag threshold must survive input coalescing, even if the
            // pointer returns to its press position before the next preview frame.
            if (_lineBranchDragSession is { } branch) branch.DragExceeded = true;
            if (_arcDragSession is { } arc) arc.DragExceeded = true;
            if (_cornerDragSession is { } corner) corner.DragExceeded = true;
        }
        if (_lineToolPreviewStarted && _lineDragPreviewTimer.Enabled)
        {
            PostPendingFrameCoalescedWork();
            return;
        }

        // Present the first move immediately, even if a hover tick is still armed.
        // Subsequent input replaces the pending position until the next frame/tick.
        _lineToolPreviewStarted = true;
        _pendingHoverScreen = null;
        ApplyPendingLineToolPreview();
        _lineDragPreviewTimer.Start();
    }

    private bool ApplyPendingLineToolPreview()
    {
        if (_pendingLineToolScreen is not { } screen) return false;
        _pendingLineToolScreen = null;
        if (_lineBranchDragSession is not null) UpdateLineBranchDrag(screen);
        else if (_arcDragSession is not null) UpdateArcDrag(screen);
        else if (_cornerDragSession is not null) UpdateCornerDrag(screen);
        else if (_tool == ToolMode.Line && _startWorld is { } start)
            UpdateDrawingPreview(start, _stage.ScreenToWorld(screen), ToolMode.Line);
        else return false;
        return true;
    }

    private void QueueFillEdgeBezierPointer(PointF world)
    {
        _pendingFillEdgeBezierWorld = world;
        if (_lineDragPreviewTimer.Enabled)
        {
            PostPendingFrameCoalescedWork();
            return;
        }
        ApplyPendingFillEdgeBezierPreview();
        _lineDragPreviewTimer.Start();
    }

    private void QueueDrawingTransformPointer(PointF world)
    {
        _pendingDrawingTransformWorld = world;
        if (_lineDragPreviewTimer.Enabled)
        {
            PostPendingFrameCoalescedWork();
            return;
        }
        ApplyPendingDrawingTransformPreview();
        _lineDragPreviewTimer.Start();
    }

    private void QueueHoverFeedback(Point screen)
    {
        _pendingHoverScreen = screen;
        if (_lineDragPreviewTimer.Enabled)
        {
            PostPendingFrameCoalescedWork();
            return;
        }
        ApplyPendingHoverFeedback();
        _lineDragPreviewTimer.Start();
    }

    private void QueueFreehandPreview()
    {
        if (!_freehandDrawing) return;
        _pendingFreehandPreview = true;
        if (_freehandPressureBrush || _tool is ToolMode.Brush or ToolMode.Pencil)
        {
            ApplyPendingFreehandPreview();
            if (_pendingFreehandPreview) _lineDragPreviewTimer.Start();
            return;
        }
        if (_lineDragPreviewTimer.Enabled)
        {
            PostPendingFrameCoalescedWork();
            return;
        }
        ApplyPendingFreehandPreview();
        _lineDragPreviewTimer.Start();
    }

    private void TickLineDragPreview()
    {
        var applied = ApplyPendingLineToolPreview();
        applied |= ApplyPendingLineDragPreview();
        applied |= ApplyPendingFillEdgeBezierPreview();
        applied |= ApplyPendingDrawingTransformPreview();
        applied |= ApplyPendingSceneLightGizmoPointer();
        applied |= ApplyPendingSpatialTransformPointer();
        applied |= ApplyPendingHoverFeedback();
        applied |= ApplyPendingFreehandPreview();
        if (!applied) _lineDragPreviewTimer.Stop();
    }

    private void StageFrameRendered(object? sender, EventArgs e)
    {
        if (_playing && _playbackWarmupPending)
        {
            // Start the playback clock after the first frame has actually
            // reached the screen, so its asynchronous preparation and paint
            // latency cannot create a catch-up jump on the next tick.
            _playbackWarmupPending = false;
            _playbackAccumulator = 0;
            _clock.Restart();
        }
        // Render FPS measures completed presentations, including repeated playback frames.
        _rendersThisSample++;
        ArmDrawingPreparation();
        PostArmedFillEdgeBezierPreparation();
        PostPendingFrameCoalescedWork();
        PostDeferredPresentationRefresh();
    }

    private void AdvanceFrameWorkGeneration()
    {
        unchecked
        {
            _frameWorkGeneration++;
        }
    }

    private void PostPendingFrameCoalescedWork()
    {
        if (!HasPendingFrameCoalescedWork(includeThrottledFreehand: false)
            || _postedFrameWorkGeneration == _frameWorkGeneration
            || IsDisposed
            || Disposing
            || !IsHandleCreated)
        {
            return;
        }

        var generation = _frameWorkGeneration;
        _postedFrameWorkGeneration = generation;
        try
        {
            BeginInvoke(() => ApplyPostedFrameCoalescedWork(generation));
        }
        catch (InvalidOperationException)
        {
            if (_postedFrameWorkGeneration == generation) _postedFrameWorkGeneration = -1;
        }
    }

    private void ApplyPostedFrameCoalescedWork(int generation)
    {
        if (_postedFrameWorkGeneration == generation) _postedFrameWorkGeneration = -1;
        if (IsDisposed
            || Disposing
            || generation != _frameWorkGeneration
            || !HasPendingFrameCoalescedWork(includeThrottledFreehand: false))
        {
            return;
        }

        TickLineDragPreview();
        _stage.PresentPendingInteractiveFrame();
    }

    private void QueueDeferredPresentationRefresh(
        DeferredPresentationRefresh refreshes,
        bool refreshLineEndpointStyles = true)
    {
        if (refreshes == DeferredPresentationRefresh.None) return;
        ClearDeferredPresentationOverlays(refreshes);
        _pendingPresentationRefresh |= refreshes;
        if ((refreshes & DeferredPresentationRefresh.Inspector) != 0)
        {
            _pendingInspectorRefreshLineEndpointStyles |= refreshLineEndpointStyles;
        }
        unchecked
        {
            _presentationRefreshGeneration++;
        }
        _stage.InvalidateOverlay();
    }

    private void ClearDeferredPresentationOverlays(DeferredPresentationRefresh refreshes)
    {
        if ((refreshes & DeferredPresentationRefresh.PenOverlay) != 0)
        {
            _stage.SetPenPathHandlesVisible(false);
        }
        if ((refreshes & DeferredPresentationRefresh.TransformOverlay) != 0)
        {
            _stage.SetTransformOverlay(
                transformMode: _tool == ToolMode.Transform,
                bounds: RectangleF.Empty);
            _stage.SetDistortOverlay(
                distortMode: _tool == ToolMode.Distort,
                envelope: default);
        }
        if ((refreshes & DeferredPresentationRefresh.GradientOverlay) != 0)
        {
            _stage.ClearGradientOverlay();
        }
        if ((refreshes & DeferredPresentationRefresh.FillEdgeBezierOverlay) != 0)
        {
            ClearFillEdgeBezierOverlayState();
        }
    }

    private void PostDeferredPresentationRefresh()
    {
        if (CanvasViewDragActive || _transientViewNavigationActive) return;
        if (_pendingPresentationRefresh == DeferredPresentationRefresh.None
            || _postedPresentationRefreshGeneration == _presentationRefreshGeneration
            || IsDisposed
            || Disposing
            || !IsHandleCreated)
        {
            return;
        }
        if (!ShouldPostDeferredPresentationRefresh(
                _stage.Capture,
                _lastMouse is not null,
                _undoCapturedForPointerEdit))
        {
            return;
        }

        var generation = _presentationRefreshGeneration;
        _postedPresentationRefreshGeneration = generation;
        try
        {
            BeginInvoke(() => ApplyDeferredPresentationRefresh(generation));
        }
        catch (InvalidOperationException)
        {
            if (_postedPresentationRefreshGeneration == generation)
            {
                _postedPresentationRefreshGeneration = -1;
            }
        }
    }

    internal static bool ShouldPostDeferredPresentationRefresh(
        bool stageHasCapture,
        bool pointerActive,
        bool firstMutationPrepared)
    {
        return !stageHasCapture || !pointerActive;
    }

    private void ApplyDeferredPresentationRefresh(int generation)
    {
        if (_postedPresentationRefreshGeneration == generation)
        {
            _postedPresentationRefreshGeneration = -1;
        }
        if (IsDisposed || Disposing || generation != _presentationRefreshGeneration) return;
        if (CanvasViewDragActive || _transientViewNavigationActive) return;

        var refreshes = _pendingPresentationRefresh;
        var refreshLineEndpointStyles = _pendingInspectorRefreshLineEndpointStyles;
        _pendingPresentationRefresh = DeferredPresentationRefresh.None;
        _pendingInspectorRefreshLineEndpointStyles = false;
        ApplyDeferredPresentationOverlays(refreshes);
        if ((refreshes & DeferredPresentationRefresh.Hierarchy) != 0)
        {
            _hierarchyPanel.RefreshScene();
        }
        if ((refreshes & DeferredPresentationRefresh.Inspector) != 0)
        {
            UpdateInspector(refreshLineEndpointStyles);
        }
        if ((refreshes & DeferredPresentationRefresh.Overlays) != 0)
        {
            RefreshInteractionCursorAtPointer();
        }
    }

    private void FlushDeferredPresentationOverlaysForPointerHitTest()
    {
        var refreshes = _pendingPresentationRefresh & DeferredPresentationRefresh.Overlays;
        if (refreshes == DeferredPresentationRefresh.None) return;

        _pendingPresentationRefresh &= ~refreshes;
        ApplyDeferredPresentationOverlays(refreshes);
        RefreshInteractionCursorAtPointer();
    }

    private void ApplyDeferredPresentationOverlays(DeferredPresentationRefresh refreshes)
    {
        if ((refreshes & DeferredPresentationRefresh.PenOverlay) != 0)
        {
            UpdateTraditionalPenPathHandleOverlay();
        }
        if ((refreshes & DeferredPresentationRefresh.TransformOverlay) != 0)
        {
            UpdateTransformOverlay();
        }
        if ((refreshes & DeferredPresentationRefresh.GradientOverlay) != 0)
        {
            UpdateGradientOverlay();
        }
        if ((refreshes & DeferredPresentationRefresh.FillEdgeBezierOverlay) != 0)
        {
            UpdateFillEdgeBezierOverlay();
        }
    }

    private void CancelDeferredPresentationRefresh()
    {
        if (_pendingPresentationRefresh == DeferredPresentationRefresh.None
            && _postedPresentationRefreshGeneration < 0)
        {
            return;
        }

        _pendingPresentationRefresh = DeferredPresentationRefresh.None;
        _pendingInspectorRefreshLineEndpointStyles = false;
        unchecked
        {
            _presentationRefreshGeneration++;
        }
        _postedPresentationRefreshGeneration = -1;
    }

    private void ConsumeDeferredPresentationRefresh(DeferredPresentationRefresh refreshes)
    {
        _pendingPresentationRefresh &= ~refreshes;
        if ((refreshes & DeferredPresentationRefresh.Inspector) != 0)
        {
            _pendingInspectorRefreshLineEndpointStyles = false;
        }
    }

    private bool HasPendingFrameCoalescedWork(bool includeThrottledFreehand = true)
    {
        return _pendingLineToolScreen is not null
            || _pendingLineDragWorld is not null
            || _pendingFillEdgeBezierWorld is not null
            || _pendingDrawingTransformWorld is not null
            || _pendingSceneLightGizmoScreen is not null
            || _pendingSpatialTransformScreen is not null
            || _pendingHoverScreen is not null
            || (_pendingFreehandPreview && (includeThrottledFreehand || !IsFreehandPreviewThrottled()));
    }

    private bool ApplyPendingFillEdgeBezierPreview()
    {
        if (_pendingFillEdgeBezierWorld is not { } world) return false;
        _pendingFillEdgeBezierWorld = null;
        UpdateFillEdgeBezierPointer(world);
        return true;
    }

    private bool ApplyPendingDrawingTransformPreview()
    {
        if (_pendingDrawingTransformWorld is not { } world) return false;
        _pendingDrawingTransformWorld = null;
        if (_tool == ToolMode.Distort && !IsMovingBlockSceneLayer()) ApplyDistortFromPointer(world);
        else ApplyTransformFromPointer(world);
        return true;
    }

    private bool ApplyPendingHoverFeedback()
    {
        if (_pendingHoverScreen is not { } screen) return false;
        _pendingHoverScreen = null;
        if (CanvasNavigationFeedbackSuspended) return false;
        UpdateHoveredLineControls(screen);
        UpdateInteractionCursor(screen);
        return true;
    }

    private bool ApplyPendingFreehandPreview()
    {
        if (!_pendingFreehandPreview) return false;
        // Leave the latest samples queued for the timer when this frame is too early.
        if (IsFreehandPreviewThrottled()) return true;
        _pendingFreehandPreview = false;
        if (!_freehandDrawing) return false;
        UpdateFreehandPreview();
        return true;
    }

    private void FlushFillEdgeBezierPreview()
    {
        ApplyPendingFillEdgeBezierPreview();
        if (!HasPendingFrameCoalescedWork()) _lineDragPreviewTimer.Stop();
    }

    private void ClearDrawingObjectDragPreview()
    {
        if (string.IsNullOrEmpty(_dragPreviewDrawingObjectId) && _stage.DragPreviewScene is null) return;
        _dragPreviewDrawingObjectId = "";
        _dragPreviewPosition = PointF.Empty;
        _stage.BindDragPreviewScene(null);
    }

    private void ClearImportedObjectDragPreview()
    {
        if (_dragPreviewImportedScene is null) return;
        _dragPreviewImportedKey = "";
        _dragPreviewImportedScene = null;
        _dragPreviewPosition = PointF.Empty;
        _stage.BindDragPreviewScene(null);
    }

    private void StageDragDrop(object? sender, DragEventArgs e)
    {
        if (IsShotDirectorContext())
        {
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            e.Effect = DragDropEffects.None;
            return;
        }

#if !EXCLUDE_BENCHMARKS
        if (e.Data?.GetData(typeof(CharacterPlacement)) is CharacterPlacement character)
        {
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            e.Effect = InsertCharacter(character, DragEventWorldPosition(e)) ? DragDropEffects.Copy : DragDropEffects.None;
            return;
        }
#endif
        if (e.Data?.GetDataPresent(typeof(VaultStageDragData)) == true)
        {
            var dropPosition = DragEventWorldPosition(e);
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            e.Effect = TryResolveLibraryStageDrop(e.Data, out var batch) && PlaceLibraryAssets(batch, dropPosition)
                ? DragDropEffects.Copy : DragDropEffects.None;
            return;
        }
        if (TryResolveDroppedExternalSvgAsset(e.Data, out var externalSvgAsset, out _))
        {
            var dropPosition = DragEventWorldPosition(e);
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            UseExternalSvgAssetLink(externalSvgAsset.Id, dropPosition);
            return;
        }
        if (TryResolveDroppedImageAsset(e.Data, out var imageAsset, out _))
        {
            var dropPosition = DragEventWorldPosition(e);
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            PlaceImageAsset(imageAsset.Id, dropPosition);
            return;
        }
        if (TryResolveDroppedImageFiles(e.Data, out var imageFiles))
        {
            var dropPosition = DragEventWorldPosition(e);
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            ImportImageAssetsFromFiles(imageFiles, dropPosition);
            return;
        }
        if (TryResolveDroppedImageFile(e.Data, out var imageFile, out var knownImageAsset))
        {
            var dropPosition = DragEventWorldPosition(e);
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            PlaceDroppedImageFile(imageFile, knownImageAsset, dropPosition);
            return;
        }
        if (TryResolveDroppedSvgFile(e.Data, out var svgFile))
        {
            var dropPosition = DragEventWorldPosition(e);
            ClearDrawingObjectDragPreview();
            ClearImportedObjectDragPreview();
            ImportSvgFile(svgFile, dropPosition);
            return;
        }

        ClearImportedObjectDragPreview();
        if (!TryResolveDroppedDrawingObject(e.Data, out var drawingObject))
        {
            ClearDrawingObjectDragPreview();
            return;
        }
        ClearDrawingObjectDragPreview();
        var client = _stage.PointToClient(new Point(e.X, e.Y));
        if (!TryGetSceneBasePlanePoint(client, out var world)) return;

        if (IsSceneBuildingContext())
        {
            if (IsSceneMaskEditing()) return;
            var scene = ActiveScene();
            if (scene is null) return;
            if (!_project.TryAddSceneInstance(
                    scene.Id,
                    drawingObject.Id,
                    world,
                    0,
                    out _))
            {
                return;
            }

            _timeline.RefreshTimeline();
            ApplyBoundTimelineDuration();
            RebuildSceneComposition();
            _sceneEditorPanel.BindProject(_scenes, _activeSceneIndex, _drawingObjects);
            AppLog.Info($"Placed symbol in scene: {drawingObject.Name} -> {scene.Name}");
            return;
        }

        var container = ActiveDrawingObject();
        if (container is null) return;
        var targetLayerId = container.Scene.ResolveInstanceLayerId(null);
        if (!_project.TryAddDrawingObjectInstance(
                container.Id,
                drawingObject.Id,
                world,
                targetLayerId,
                out var nestedInstance)
            || nestedInstance is null)
        {
            ModernMessageDialog.Show(
                this,
                UiLocalization.T("A symbol cannot contain itself or create a recursive containment cycle."),
                UiLocalization.T("Symbol"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        RebuildDrawingObjectUnderlay();
        SetSceneInstanceSelection(nestedInstance);
        _sceneEditorPanel.BindProject(_scenes, _activeSceneIndex, _drawingObjects);
        UpdateInspector();
        _stage.Invalidate();
        var targetLayer = Array.IndexOf(container.Scene.LayerIds, nestedInstance.SceneLayerId);
        var targetLayerName = targetLayer >= 0 ? container.Scene.LayerNames[targetLayer] : nestedInstance.SceneLayerId;
        AppLog.Info($"Placed nested symbol: {drawingObject.Name} -> {container.Name} / {targetLayerName}");
    }

    internal static bool TryResolveDroppedSvgFile(IDataObject? data, out string fileName)
    {
        fileName = "";
        if (data?.GetDataPresent(DataFormats.FileDrop) != true
            || data.GetData(DataFormats.FileDrop) is not string[] files
            || files.Length != 1
            || string.IsNullOrWhiteSpace(files[0])
            || !string.Equals(Path.GetExtension(files[0]), ".svg", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        fileName = files[0];
        return true;
    }

    private bool TryResolveDroppedDrawingObject(IDataObject? data, out DrawingObjectDefinition drawingObject)
    {
        drawingObject = null!;
        string? drawingObjectId = null;
        if (data?.GetData(typeof(DrawingObjectDragData)) is DrawingObjectDragData reference
            && string.Equals(reference.ProjectId, _project.Id, StringComparison.Ordinal))
        {
            drawingObjectId = reference.DrawingObjectId;
        }
        else if (data?.GetData(typeof(VaultItem)) is VaultItem item
            && string.Equals(item.ReferenceKind, "DrawingObject", StringComparison.Ordinal))
        {
            drawingObjectId = item.ReferenceId;
        }
        else if (data?.GetData(typeof(VaultItem)) is VaultItem legacyItem)
        {
            const string prefix = "DrawingObjectId:";
            drawingObjectId = legacyItem.Payload
                .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..]
                .Trim();
        }

        drawingObject = _drawingObjects.FirstOrDefault(item => item.Id == drawingObjectId)!;
        return drawingObject is not null;
    }

}
