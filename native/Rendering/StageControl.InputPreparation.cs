namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    // A standalone Stage can receive wheel input before MainForm has finished
    // preparing its tools. Compile these methods once while the HWND opens.
    private static int _zoomInputQueued;
    private static void QueueZoomInputPreparation()
    {
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled
            || Interlocked.Exchange(ref _zoomInputQueued, 1) != 0) return;
        _ = Task.Run(static () =>
        {
            StageInputPreparation.Compile(typeof(StageControl),
                nameof(ZoomAt), nameof(ApplyZoomAt), nameof(CameraForZoomAt), nameof(PulseVectorPreview),
                nameof(PulsePlanarHighlightPreview), nameof(ShouldUseGdiRasterZoomPreview),
                nameof(CanUseGdiRasterZoomPreview), nameof(CompleteReferenceCameraTransitionForDirectInput),
                nameof(ShouldUseZoomLodPreview), nameof(ZoomAtSmooth), nameof(QueueSmoothZoom),
                nameof(ZoomReferenceCamera), nameof(ApplyReferenceZoom), nameof(PulseReferenceNavigationPreview),
                nameof(PulseZoomLodIdleTimer), nameof(ScrollReferenceCamera), nameof(Update));
            StageInputPreparation.Compile(typeof(Reference3DRenderPlanCacheKey), nameof(Reference3DRenderPlanCacheKey.Equals));
        });
    }

    internal static void PrepareNavigationCode() =>
        StageInputPreparation.Compile(typeof(StageControl),
            nameof(OnMouseDown), nameof(OnMouseMove), nameof(OnMouseUp), nameof(OnMouseCaptureChanged),
            nameof(TryBeginExistingGuideDrag), nameof(BeginInteractiveInput), nameof(EndInteractiveInput),
            nameof(LogSlowPointerFeedback), nameof(SetMotionTrackHover), nameof(SetShotMonitorScrubbing),
            nameof(PresentPendingInteractiveFrame),
            nameof(Pan), nameof(OnMouseWheel), nameof(StartSmoothZoomFrames),
            "get_" + nameof(SmoothZoomValue), "get_" + nameof(SmoothZoomFrameInterval),
            nameof(PresentSmoothZoomFrame),
            nameof(AdvanceSmoothZoomFrame), nameof(SetCanvasRotation),
            nameof(TryGetObjectArrowSelectionBounds), nameof(SetDrawingObjectSelectionOverlay),
            nameof(HitTestFillEdgeBezierOverlay), nameof(HitTestHoveredLineHandle),
            nameof(GetCompositionHighlightContours), nameof(TryAccumulateTerrainInstanceHighlight),
            nameof(GetHighlightOcclusionContours), nameof(CollectLocalHighlightFills),
            nameof(GetLayerContentHighlightWorldContours), nameof(RenderNestedEffect), nameof(RenderFilteredRange),
            nameof(DrawGradientRings), nameof(DrawRadialGradientFill), nameof(FilterSourceBounds),
            nameof(CaptureSymbolEditingReference), nameof(PrepareLiveSymbolReference), nameof(BindSymbolReferenceStage));
}

internal sealed partial class Direct2DStageRenderer
{
    internal static void PrepareNavigationCode()
    {
        _ = OutlineShaders.Value;
        // The initial frame populates caches. Only a subsequent frame compares
        // the keys, which used to compile both comparisons on the first press.
        StageInputPreparation.Compile(typeof(MeshKey), nameof(MeshKey.Equals));
        StageInputPreparation.Compile(typeof(HostKey), nameof(HostKey.Equals));
        StageInputPreparation.Compile(typeof(CachedObjectPathGeometry), nameof(CachedObjectPathGeometry.Matches));
        StageInputPreparation.Compile(typeof(Direct2DStageRenderer), nameof(PrepareComposedVectors),
            nameof(DrawComposedVectors), nameof(DrawVectorGroup), nameof(DrawFilterTile),
            nameof(DescribeVectorObjects), nameof(TryDrawComposedHost));
        StageInputPreparation.Compile(typeof(LayerBlendCompositor), nameof(LayerBlendCompositor.RenderIsolatedGroup),
            "CompositeChildren", "CompositeSurface", "CompositeRegion");
        StageInputPreparation.Compile(typeof(SymbolFilterRasterizer), nameof(SymbolFilterRasterizer.Apply),
            "FlashBlur", "FlashAxis");
        StageInputPreparation.Compile(typeof(Direct2DStageRenderer), nameof(DrawObjectArrowAdornments),
            nameof(DrawLayerContentHighlightCore), nameof(TryDrawCachedLayerContentHighlight),
            nameof(TryDrawDenseUnderlay), nameof(DrawLayerContentHighlightObject),
            nameof(DrawLayerContentHighlightObjectCore), nameof(DrawLayerContentHighlightPolyline),
            nameof(DrawLayerContentHighlightGeometry));
        StageInputPreparation.Compile(typeof(Vector2D.RenderCore.GpuOutlineStream),
            nameof(Vector2D.RenderCore.GpuOutlineStream.TryUpload), nameof(Vector2D.RenderCore.GpuOutlineStream.Draw));
        StageInputPreparation.Compile(typeof(Vector2D.RenderCore.GpuTriangleStream),
            nameof(Vector2D.RenderCore.GpuTriangleStream.UpdatePoses), nameof(Vector2D.RenderCore.GpuTriangleStream.Draw),
            "UploadIndexed", "DrawRange", "EnsureIsolation");
        // Prepare code only. The render thread still owns scene reads, mesh
        // buffers, Direct2D objects and the immediate context.
        StageInputPreparation.Compile(typeof(Direct2DStageRenderer),
            nameof(PrepareSymbolReferenceForDraw), nameof(DrawIsolatedSymbolEditingReference),
            nameof(DrawLiveSymbolEditingReference), nameof(PrepareFilteredRange), nameof(PrepareHostMesh),
            nameof(PrepareMesh), nameof(PrepareMeshShapes), nameof(CreateLocalPathGeometry),
            nameof(CompileMeshRange), nameof(DrawMeshRuns), nameof(DrawMeshRange), nameof(TryDrawMeshPanSurface));
        StageInputPreparation.Compile(typeof(Vector2D.RenderCore.TriangleBuilder),
            nameof(Vector2D.RenderCore.TriangleBuilder.TryPlace), nameof(Vector2D.RenderCore.TriangleBuilder.Fill),
            nameof(Vector2D.RenderCore.TriangleBuilder.Stroke), nameof(Vector2D.RenderCore.TriangleBuilder.Upload));
    }
}
