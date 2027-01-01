using System.Reflection;
using System.Runtime.CompilerServices;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private static int _stageInputPreparationQueued;

    // Release uses full optimization on the first call. Compile the cold input
    // paths once per process, concurrently with form construction. Never dispatch
    // synthetic input, touch the document, or wait for the worker on the UI thread.
    private static void QueueStageInputPreparation()
    {
        if (!RuntimeFeature.IsDynamicCodeCompiled ||
            Interlocked.Exchange(ref _stageInputPreparationQueued, 1) != 0) return;
        _ = Task.Run(static () =>
        {
            StageInputPreparation.Compile(typeof(MainForm),
                nameof(StageMouseDown), nameof(StageMouseMove), nameof(StageMouseUp), nameof(StageMouseUpCore),
                nameof(BeginCanvasRotationPointer), nameof(UpdateCanvasRotationPointer),
                nameof(BeginGlobalViewDrag), nameof(UpdateCanvasViewDrag), nameof(EndGlobalViewDrag),
                nameof(HandleReferenceCameraRightLookMouseDown), nameof(HandleReferenceCameraRightLookMouseMove),
                nameof(HandleReferenceCameraRightLookMouseUp), nameof(ClearCanvasNavigationFeedback),
                nameof(IsSceneReferenceView), nameof(IsControlPressed), nameof(IsShiftPressed),
                nameof(HandleSpatialTransformKeyboardMouseDown), nameof(HandleSpatialTransformKeyboardMouseUp),
                nameof(HandleNativeExtensionStageClick), nameof(HandleNativeExtensionStagePointerUp),
                nameof(CancelFreehandStroke), nameof(ClearBrushPreviewTrajectory),
                nameof(ClearShapeGradientBrushPreview), "get_" + nameof(IsBrushAreaPreviewBound),
                nameof(StageMouseCaptureChanged), nameof(FinishLostPointerCapture), nameof(FlushLineDragPreview),
                nameof(ApplyPendingLineToolPreview), nameof(ApplyPendingLineDragPreview),
                nameof(ApplyPendingFillEdgeBezierPreview), nameof(ApplyPendingDrawingTransformPreview),
                nameof(RefreshInteractionCursorAtPointer), nameof(StageMouseWheel),
                nameof(BeginTransientViewNavigation), nameof(UpdateNavigationStatusThrottled),
                nameof(ApplySceneInstanceTransform), nameof(MoveSelectedSceneInstance),
                nameof(CaptureNestedInstancePointerUndo), nameof(PrepareInstanceStateTimelineEdit),
                nameof(TranslateCustomTransformFocus), nameof(PreviewSelectedSceneInstanceStates));
            StageControl.PrepareNavigationCode();
            Direct2DStageRenderer.PrepareNavigationCode();
            StageInputPreparation.Compile(typeof(VectorScene), nameof(VectorScene.ApplyTranslationSessionForPreview),
                nameof(VectorScene.TryPreviewPathRotation), nameof(VectorScene.UpdateFillBoundaryLineLinks));
            StageInputPreparation.Compile(typeof(DrawingObjectInstanceDefinition),
                nameof(DrawingObjectInstanceDefinition.SetPositionAtFrame));
            StageInputPreparation.Compile(typeof(MainForm),
                nameof(TryBeginProjectedScenePointer), nameof(BeginMotionTrackPointer),
                nameof(TryBeginShotFramingGizmoPointer), nameof(TryBeginModifiedStageInstanceMarquee),
                nameof(TryBeginNestedDrawingObjectPointer), nameof(TryResolveSceneInstanceAt),
                nameof(TryResolveCompositionInstance), nameof(TryResolveCompositionObjectOwner),
                nameof(BeginSceneCompositionPointer), nameof(BeginSceneInstanceMovePointer),
                nameof(SetSceneInstanceSelection), nameof(RefreshSelectedSceneInstanceObjectIndices),
                nameof(TryGetSelectedSceneInstanceBounds), nameof(FinishPointerInteraction),
                nameof(SelectionToleranceWorld), nameof(UpdateInteractionCursor), nameof(CompleteMarqueeSelection),
                nameof(ResolveMarqueeInstanceSelection), nameof(FindCompositionInstancesTouchingMarquee),
                nameof(TrySetNestedInstanceMarqueeSelection), nameof(SetMixedSelection), nameof(SetSceneInstanceSelectionCore),
                nameof(BeginSceneInstanceTransformPreview), nameof(BeginSpatialTransformEdit),
                nameof(UpdateSceneInstanceSelectionOverlay), nameof(SceneMaskSelectionObjectContours),
                nameof(TryGetObjectArrowMoveTarget), nameof(UpdateSpatialTransformCursor),
                nameof(RefreshSceneLayerContentHighlight), nameof(GetLayerCompositionHighlightObjects));
            StageInputPreparation.Compile(typeof(StageControl), nameof(StageControl.InstanceBoxes),
                nameof(StageControl.TryGetVectorSelectionBoxes));
            StageInputPreparation.Compile(typeof(VectorScene), nameof(VectorScene.MaterializeMarqueeSelectionParts),
                nameof(VectorScene.QuerySelectableDrawingObjects), nameof(VectorScene.ContoursIntersectPolygon),
                nameof(VectorScene.BeginTransformSession));
            StageInputPreparation.Compile(typeof(TimelineStrip), nameof(TimelineStrip.SelectSingleLayerTarget),
                "set_" + nameof(TimelineStrip.CurrentFrame), "InvalidateFrameTransition", "TryPaintPlayheadStrip");
            // Compile the first seek and shortcut branches on this worker.
            // Never send a synthetic edit or advance the real playhead.
            StageInputPreparation.Compile(typeof(MainForm), nameof(HandleTimelineShortcut), nameof(SetFrame), nameof(SetFrameCore),
                nameof(StopPlayback), nameof(UpdateTimelineFrameStatus), nameof(PrepareSceneFrameCompositionCache),
                nameof(BindDerivedSceneFrame), nameof(BindSceneDrawingUnderlay), nameof(SceneCompositionHostMatches));
            StageInputPreparation.Compile(typeof(MainForm),
                nameof(CaptureSceneInstanceEdit), nameof(CaptureSceneTranslation), nameof(TryRecomposeTranslation),
                nameof(CompleteSpatialTransformEdit), nameof(ApplyInspectorInstanceTransform),
                nameof(CaptureDocumentRedo), nameof(CaptureInverseInstanceEdits), nameof(RestoreInstanceEdits),
                nameof(RedoLastEdit), nameof(TryGetSelectedSceneInstanceFrame), nameof(TryGetInspectorObjectGeometry));
            StageInputPreparation.Compile(typeof(VectorScene), nameof(VectorScene.ReplaceComposedRange));
            StageInputPreparation.Compile(typeof(DrawingObjectInstancePanel), nameof(DrawingObjectInstancePanel.SetInstance));
            StageInputPreparation.Compile(typeof(ObjectGeometryPanel), nameof(ObjectGeometryPanel.SetGeometry));
            StageInputPreparation.Compile(typeof(UnderlaySources), nameof(UnderlaySources.Matches),
                nameof(UnderlaySources.ImageKeyFor));
            StageInputPreparation.Compile(typeof(VectorScene), "HitTestElementCore", "CollectHitCandidates",
                "ObjectMayContainHitPoint", "HitElement", "CollectTopologyCandidates", "HitStrokeElement",
                "FillContainsRawPoint", "PointInCompoundPolygonOrOnBoundary", "CurveSamplesHit",
                // Instance picking also walks the editable fill and stroke topology.
                // Prepare the code only. The scene and its caches stay on the UI thread.
                "TryInverseMapObjectHitPoint", "OwnsFillUnit", "FillPartIndex", "BuildFillPartition",
                "BuildFillPartitionCore", "BuildTopologyCutterPaths", "TryJoinClipperPaths",
                "ExecuteFillRegions", "CollectFillRegions", "IsSelectionHitExposed", "IsSelectionPointExposed",
                "QuerySelectionFillOccluders", "IsOpaqueSelectionFill", "HitBoundaryStrokeElement",
                "StrokeSplits", "SegmentIntersectionParameters", "BuildBoundaryStrokeParts",
                "BuildPathBezierBoundaryStrokeParts", "BuildCurveParts", "PrepareTopologyLineCurves");
            // These branches are first reached from a workspace click. Compile
            // their code on the existing worker without constructing controls,
            // binding a scene or allocating a preview surface in the background.
            StageInputPreparation.Compile(typeof(MainForm),
                nameof(BindSceneEditStageCore), nameof(RebuildSceneCompositionCore),
                nameof(BuildShotDirectorState), nameof(SetPostWorkspace), nameof(CreatePostWorkspace),
                nameof(CreateMediaBin), nameof(CreatePostInspector), nameof(RefreshPostWorkspace),
                nameof(RefreshMediaCards), nameof(ShowPostFrame));
            StageInputPreparation.Compile(typeof(SceneCompositionBuilder), nameof(SceneCompositionBuilder.Build));
            StageInputPreparation.Compile(typeof(TimelineStrip), nameof(TimelineStrip.SetPostMode),
                "CreatePostPanel", "BindPostTracks", "UpdatePostCommands");
            // Prepare the first in-place edit without opening a symbol or
            // allocating its scene snapshots on this worker.
            StageInputPreparation.Compile(typeof(MainForm),
                nameof(BeginSceneSymbolEditing), nameof(ApplySymbolEditingReference), nameof(ExitParentSymbolEditing),
                nameof(UpdateDrawingPreview), nameof(AddDrawnShape), nameof(AddDrawnObject),
                nameof(BeginDrawingToolCommit), nameof(CompleteObjectDrawingCommit), nameof(CaptureUndoSnapshot),
                nameof(UndoLastEditCore));
        });
    }

    private void PreparePanCursors(object? sender, EventArgs e)
    {
        Shown -= PreparePanCursors;
        // The existing Stage cache owns the two handles and their DPI lifetime.
        if (IsDisposed || Disposing || _stage.IsDisposed) return;
        try
        {
            EngineCursor(StageControl.SelectionArrowCursorFeedback.PanHand);
            EngineCursor(StageControl.SelectionArrowCursorFeedback.PanHandGrab);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or ArgumentException)
        {
            AppLog.Warn("Could not prepare pan cursors: " + ex.Message);
        }
    }
}

internal static class StageInputPreparation
{
    internal static void Compile(Type owner, params string[] names)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly
            | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (string name in names)
        {
            try
            {
                foreach (var member in owner.GetMember(name, MemberTypes.Method, flags))
                    if (member is MethodInfo { ContainsGenericParameters: false, IsAbstract: false } method)
                        RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
            {
                // Preparation is optional. The runtime can still compile on demand.
                System.Diagnostics.Debug.WriteLine(ex);
            }
        }
    }
}
