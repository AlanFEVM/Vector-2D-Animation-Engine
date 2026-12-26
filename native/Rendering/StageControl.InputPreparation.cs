namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    internal static void PrepareNavigationCode() =>
        StageInputPreparation.Compile(typeof(StageControl),
            nameof(OnMouseDown), nameof(OnMouseMove), nameof(OnMouseUp), nameof(OnMouseCaptureChanged),
            nameof(TryBeginExistingGuideDrag), nameof(BeginInteractiveInput), nameof(EndInteractiveInput),
            nameof(LogSlowPointerFeedback), nameof(SetMotionTrackHover), nameof(PresentPendingInteractiveFrame),
            nameof(Pan), nameof(PulseVectorPreview), nameof(PulsePlanarHighlightPreview),
            nameof(OnMouseWheel), nameof(ZoomAtSmooth), nameof(QueueSmoothZoom), nameof(StartSmoothZoomFrames),
            "get_" + nameof(SmoothZoomValue), "get_" + nameof(SmoothZoomFrameInterval),
            nameof(PresentSmoothZoomFrame),
            nameof(AdvanceSmoothZoomFrame), nameof(ShouldUseGdiRasterZoomPreview),
            nameof(CanUseGdiRasterZoomPreview), nameof(SetCanvasRotation),
            nameof(TryGetObjectArrowSelectionBounds), nameof(SetDrawingObjectSelectionOverlay),
            nameof(HitTestFillEdgeBezierOverlay), nameof(HitTestHoveredLineHandle),
            nameof(GetCompositionHighlightContours), nameof(TryAccumulateTerrainInstanceHighlight),
            nameof(GetHighlightOcclusionContours), nameof(CollectLocalHighlightFills),
            nameof(GetLayerContentHighlightWorldContours), nameof(RenderNestedEffect), nameof(RenderFilteredRange),
            nameof(DrawGradientRings), nameof(DrawRadialGradientFill), nameof(FilterSourceBounds));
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
            nameof(Vector2D.RenderCore.GpuTriangleStream.UpdatePoses));
    }
}
