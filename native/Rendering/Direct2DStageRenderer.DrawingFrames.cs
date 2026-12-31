using System.Runtime.InteropServices;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    // The editor's composition LRU owns frame identity. Cache only the exact
    // viewport before overlays. A seek still binds the editable host, owners,
    // mask plan and selection, even when it needs no triangle submissions.
    internal const long DrawingFrameBudget = 64L * 1024 * 1024;
    private readonly List<DrawingFrame> _drawingFrames = [];
    internal readonly record struct DrawingRevision(long Geometry, long Summary, long Active,
        long Layers, long Timeline, int EditFrame)
    {
        internal DrawingRevision(VectorScene scene) : this(scene.GeometryRevision, scene.SummaryRevision,
            scene.ActiveContentRevision, scene.LayerPresentationRevision, scene.Timeline.Revision, scene.EditFrame) { }
    }

    internal readonly record struct DrawingCanvas(SceneCanvasSettings? Settings, int Dpi, int Border, float Rotation)
    {
        internal DrawingCanvas(StageControl stage) : this(stage.CanvasPresentation?.Settings, stage.DeviceDpi,
            Theme.Muted.ToArgb(), stage.PlanarCanvasRotation) { }
    }

    private readonly record struct DrawingView(long Revision, Size Size, StageViewState Camera, int Background,
        DrawingCanvas Canvas);
    private DrawingView _drawingView;
    private sealed record DrawingFrame(object Key, StageViewState Camera, DrawingRevision Host, DrawingRevision Underlay,
        ID2D1Bitmap Image, RenderStats Stats, RenderStats Editable,
        Dictionary<string, (BitmapImageRasterKey, BitmapSampling)>? Sources = null,
        float? PanStroke = null, WeakReference<SceneCompositionMaskPlan>? PanMasks = null,
        StageControl.FrameClip[]? Clips = null);
    internal long DrawingFrameHits { get; private set; }
    internal long DrawingFrameBuilds { get; private set; }
    internal long DrawingFrameDirectPresents { get; private set; }

    // Keep in sync with DrawPlanarEditorOverlays. Only the exact opaque
    // drawing can go straight to Present. A tool, guide, selection or
    // terrain overlay still enters the regular Direct2D drawing session.
    private static bool NeedsDrawingOverlays(StageControl stage)
    {
        if (stage.SelectedObject >= 0 || stage.SelectedObjects.Count != 0 || stage.SelectedElements.Count != 0
            || stage.DrawingObjectSelectionVisible || stage.DrawingObjectAnchorVisible || HasHoveredLine(stage)
            || stage.TransformBoundsVisible || stage.DistortBoundsVisible || stage.SelectionSweepVisible
            || stage.MotionTrackVisible || stage.FillEdgeBezierOverlayVisible || stage.LayerContentHighlightVisible
            || stage.SnapPointOverlayPoints.Count > 0 || stage.SnapPointOverlayCandidate is not null
            || stage.SceneSnapIndicatorTarget is not null || stage.SmartSnapLines.Count != 0
            || stage.PenAnchorGuidesVisible || stage.PenDirectionHandlesVisible || stage.DrawingPreviewVisible
            || stage.FreehandPreviewVisible || stage.PressureInkPieces.Count != 0 || stage.FillPreviewVisible
            || stage.FillAnimationVisible || stage.GradientOverlayVisible || stage.MarqueeVisible
            || stage.LassoPreviewVisible || stage.BrushTipCursorVisible || stage.BrushColorPaletteVisible
            || stage.ObjectArrowEndpoint is not null || stage.LineCursor is not null
            || stage.ShotFrameCollectionVisible && stage.ShotFrameDisplays.Count != 0
            || stage.ShotFramingGizmoVisible || stage.TryGetActiveMaskLayer(out _) || stage.HasRulerGuides
            || stage.BlockChunkEditing || stage.TryGetBlockChunkOutline(stackalloc PointF[4])
            || stage.TryGetBlockBrushPreview(out _, out _) || stage.TryGetBlockBrushCursor(out _, out _)
            || stage.GetBlockLayerHighlightRuns().Count != 0 || stage.GetBlockLayerOccludedRuns().Count != 0)
            return true;
        for (int i = 0; i < stage.Scene.LayerCount; i++)
            if (stage.Scene.IsCollisionTerrainLayer(i)) return true;
        return false;
    }

    private RenderStats ReplayDrawingFrame(StageControl stage, DrawingFrame frame)
    {
        ReplayBaseScenePassOrder(stage);
        DrawingFrameHits++;
        LastSceneDrawPath = "drawing-frame";
        LastBaseFrameCacheReuses = 1;
        return frame.Stats;
    }

    private void ClearDrawingFrames()
    {
        foreach (var frame in _drawingFrames) frame.Image.Dispose();
        _drawingFrames.Clear();
        _drawingView = default;
    }

    private object? DrawingFrameKey(StageControl stage, bool allowPan = false)
    {
        if (stage.CachedDrawingFrame is not ({ } key, var frame) || frame != stage.Frame
            || stage.SceneCompositionResultScene is not { } underlay
            || (stage.UnderlayScene is null
                ? !stage.IsBoundEmptyExposure || stage.VectorPreviewActive || stage.Scene.HasSymbolFilters
                    || stage.CompositionMasksFor(underlay) is not null || !VectorOnly(stage.Scene)
                : !stage.IsUnderlayHostScene(stage.Scene) || !ReferenceEquals(underlay, stage.UnderlayScene)
                    || !ReferenceEquals(stage.SceneCompositionResult?.HostLayerRanges, stage.UnderlayHostLayerRanges))
            // Imported sheets can pack tens of thousands of nodes into a
            // handful of paths. Retain the same fully validated viewport.
            || underlay.ObjectCount + stage.Scene.ObjectCount < 128
                && underlay.VirtualAtomCount + stage.Scene.VirtualAtomCount < 4096
            || _gpuDevice is null || _target != _gpuDevice.Context || _capturingShotPreview || DisableRenderCoreForRegression
            || !stage.NavigationPreviewEnabled || stage.PlaybackActive || stage.RenderingCanvasOutput
            || stage.RenderingPlanarShot || stage.ShotWorkspacePreviewActive || stage.RendersReferenceProjection
            || stage.UsesReferenceProjection || stage.ReferenceCameraTransitionActive
            || stage.SymbolEditingReference is not null || stage.CanvasEnvironment is not null
            || stage.CanvasPresentation?.Image is not null || stage.CanvasPresentation?.SurfaceScene is not null
            || stage.BlockChunkGrid is not null
            || stage.DragPreviewScene is not null || stage.OnionSkinScene is not null
            || stage.SceneCompositionMaskClips.Count != 0 && (stage.UnderlayScene is null || stage.VectorPreviewActive)
            || stage.SmoothZoomActive
            || stage.VectorPreviewActive && (!allowPan || stage.VectorTransformPreviewActive || stage.VectorZoomFrame)
            || stage.HeightResizeCapacity != 0
            || stage.HasDistortPreview || stage.SelectionMoveFeedbackActive || stage.SelectionFillDragFrontActive
            || stage.SelectionDragPreviewActive || stage.BlockChunkDragActive || stage.FillEdgeBezierPointerEditing
            || stage.InstanceMovePreviewObjects is not null || stage.Scene.HasObjectDistortions
            || underlay.HasObjectDistortions || (long)stage.Width * stage.Height * 4 > DrawingFrameBudget / 2)
            return null;

        UpdateDrawingView(stage);
        return key;
    }

    private void UpdateDrawingView(StageControl stage)
    {
        var view = new DrawingView(stage.Reference3DWorkspaceFrameCacheRevision, stage.ClientSize,
            stage.CaptureViewState(), stage.BackColor.ToArgb(), new(stage));
        // Different settled cameras share the same bounded LRU. A change to
        // workspace, canvas or target still retires all of its entries.
        if (_drawingView != view)
        {
            if ((_drawingView with { Camera = view.Camera }) != view) ClearDrawingFrames();
            _drawingView = view;
        }
    }

    // Only borrow an already settled, fully opaque drawing. No preview enters
    // the frame LRU. The checkerboard is screen-fixed, and non-Cartesian
    // grids can change their guides at the edge of the viewport.
    private float? DrawingPanStroke(StageControl stage)
    {
        if (_meshFrame || _vectorTree is not null || _drawPlanarColorGroups || stage.PlanarCanvasRotation != 0
            || stage.UnderlayScene is not { ObjectCount: >= 512 } art
            || stage.BackColor.A != 255 || stage.WorldGridType != WorldGridType.Cartesian
            || stage.CanvasPresentation is { Settings: var settings }
                && (settings.BackgroundKind != SceneBackgroundKind.Solid || (settings.ColorArgb >>> 24) != 255)
            || stage.Scene.HasLayerOutline || art.HasLayerOutline
            || stage.Scene.HasSymbolFilters || art.HasSymbolFilters
            || stage.RequiresObjectRendererForDragPreview(stage.Scene) || stage.RequiresObjectRendererForDragPreview(art)
            || stage.CompositionMasksFor(stage.Scene) is not null
            || !VectorOnly(stage.Scene) || !VectorOnly(art)) return null;
        return Math.Max(StrokeLimit(stage.Scene), StrokeLimit(art));

        static float StrokeLimit(VectorScene scene)
        {
            float extra = 0;
            for (int i = 0; i < scene.ObjectCount; i++)
                if (scene.Stroke[i] > 0) extra = Math.Max(extra, ExtraPanStroke(scene, i));
            return extra;
        }
    }

    private DrawingFrame? FindDrawingPan(StageControl stage, object key)
    {
        if (_meshFrame || _vectorTree is not null || _filteredPreviewLayer >= 0 || _drawPlanarColorGroups)
            return null;
        var view = _drawingView.Camera;
        for (int i = _drawingFrames.Count - 1; i >= 0; i--)
        {
            var frame = _drawingFrames[i];
            var previous = frame.Camera;
            if (frame.Key != key || frame.PanStroke is not { } stroke || !PanMasksMatch(stage, frame)
                || previous with { CameraX = view.CameraX, CameraY = view.CameraY } != view
                || frame.Host != new DrawingRevision(stage.Scene)
                || frame.Underlay != new DrawingRevision(stage.UnderlayScene!)) continue;
            // The grid's origin marker has a 5.1 px radius and is culled
            // when its centre leaves the client rectangle.
            if (TrySetPanOverlap(stage, previous.CameraX, previous.CameraY, stroke, edgeGuard: 6))
                return frame;
        }
        return null;
    }

    // Layer clips are built from the full render order before edge culling.
    // Only the same immutable plan can borrow an interior with masked pixels.
    private static bool PanMasksMatch(StageControl stage, DrawingFrame frame)
    {
        var plan = stage.CompositionMasksFor(stage.UnderlayScene!);
        return frame.PanMasks is null ? plan is null
            : frame.PanMasks.TryGetTarget(out var saved) && saved == plan;
    }

    private void CopyDrawingPan(DrawingFrame source)
    {
        var area = _planarPanOverlap;
        var from = Rect(area.X - _planarPanOffset.X, area.Y - _planarPanOffset.Y, area.Width, area.Height);
        _target!.DrawBitmap(source.Image, Rect(area.X, area.Y, area.Width, area.Height),
            1, BitmapInterpolationMode.NearestNeighbor, from);
    }

    private DrawingFrame? FindDrawingFrame(StageControl stage, object key)
    {
        for (int i = _drawingFrames.Count - 1; i >= 0; i--)
        {
            var frame = _drawingFrames[i];
            if (frame.Key != key || frame.Camera != _drawingView.Camera) continue;
            if (stage.VectorPreviewActive && (frame.PanStroke is null || !PanMasksMatch(stage, frame))) continue;
            if (frame.Host != new DrawingRevision(stage.Scene)
                || frame.Underlay != new DrawingRevision(stage.SceneCompositionResultScene!)
                || !stage.FrameClipsMatch(frame.Clips)
                || frame.Sources is { } sources && !ShotBitmapSourcesMatch(stage, sources))
            {
                _drawingFrames.RemoveAt(i);
                frame.Image.Dispose();
                ClearBaseFrameCache();
                return null;
            }
            if (i != _drawingFrames.Count - 1)
            {
                _drawingFrames.RemoveAt(i);
                _drawingFrames.Add(frame);
            }
            return frame;
        }
        return null;
    }

    private void StoreDrawingFrame(StageControl stage, object key, RenderStats stats, RenderStats editable)
    {
        // Some FLA timelines use ordinary D2D paths for an entire frame.
        // Only retain a complete draw. A preview, a draw-limit truncation or
        // an unresolved asset must not outlive the paint that produced it.
        if (stage.SceneCompositionResultScene is not { } underlay || stats.TileLod || editable.TileLod
            || stage.SceneCompositionResult?.CompositeBitmaps.Count > 0) return;
        if (!_meshFrame && (stats.TileDraws != 0 || stats.VisibleObjects != stats.DrawnObjects
            || _filteredPreviewLayer >= 0 || !_drawPlanarColorGroups && _vectorTree is null
                && (stage.Scene.HasSymbolFilters || underlay.HasSymbolFilters)))
            return;
        // An empty exposure was admitted only for a pure vector host.
        Dictionary<string, (BitmapImageRasterKey, BitmapSampling)>? sources = null;
        if (stage.UnderlayScene is not null && !TryCaptureDrawingSources(stage, out sources)) return;
        // External clips belong to the editable scene or its nested artwork.
        // Match both on a settled seek, never borrow a masked image for pan.
        if (stage.CaptureFrameClips() is not { } clips) return;
        MakeDrawingFrameRoom(stage.ClientSize);
        ID2D1Bitmap? image = null;
        try
        {
            image = _target!.CreateBitmap(_targetSize, IntPtr.Zero, 0, new BitmapProperties(_target.PixelFormat, 96, 96));
            if (image.CopyFromRenderTarget(Point.Empty, _target, stage.ClientRectangle).Failure) return;
            var stroke = sources is null && clips.Length == 0 ? DrawingPanStroke(stage) : null;
            var masks = stroke is null ? null : stage.CompositionMasksFor(stage.UnderlayScene!);
            _drawingFrames.Add(new(key, _drawingView.Camera, new(stage.Scene), new(underlay), image,
                stats, editable, sources, stroke, masks is null ? null : new(masks), clips));
            DrawingFrameBuilds++;
            image = null;
        }
        finally { image?.Dispose(); }
    }

    internal static bool VectorOnly(VectorScene scene)
    {
        foreach (var kind in scene.ShapeKind.AsSpan(0, scene.ObjectCount))
            if (kind is not (ShapeKind.Path or ShapeKind.Freeform)) return false;
        return true;
    }

    // Include both the editable host and its nested placements. Limit this
    // path to small sets of fully resolved images. An inactive Cel has no
    // influence on the pixels of the frame being stored.
    internal static bool TryCaptureDrawingSources(StageControl stage,
        out Dictionary<string, (BitmapImageRasterKey, BitmapSampling)>? sources)
    {
        sources = null;
        if (stage.UnderlayScene is not { } underlay) return false;
        HashSet<string>? assets = null;
        for (int pass = 0; pass < 2; pass++)
        {
            var scene = pass == 0 ? stage.Scene : underlay;
            if (VectorOnly(scene)) continue;
            foreach (var index in scene.GetActiveObjectIndices(stage.Frame))
            {
                var kind = scene.ShapeKind[index];
                if (kind is ShapeKind.Path or ShapeKind.Freeform) continue;
                if (kind != ShapeKind.Bitmap || !scene.TryGetBitmapObjectData(index, out var bitmap)) return false;
                assets ??= new(StringComparer.Ordinal);
                assets.Add(bitmap.ImageAssetId);
                if (assets.Count > 64) return false;
            }
        }
        if (assets is null) return true;
        if (stage.BitmapImageKeyResolver is null) return false;
        // A clipped bitmap may never have been drawn. The project rasterizer
        // publishes its source proof on first decode. Still require the live
        // key to agree, and never decode a set that exceeds the history limit.
        var verified = new Dictionary<string, (BitmapImageRasterKey, BitmapSampling)>(assets.Count, StringComparer.Ordinal);
        foreach (var id in assets)
        {
            if (!stage.TryDecodeBitmapImage(id, out var image) || !stage.TryGetBitmapImageKey(id, out var key)
                || image.Key != key) return false;
            verified.Add(id, (key, stage.BitmapImageSampling(id)));
        }
        sources = verified;
        return true;
    }

    private void MakeDrawingFrameRoom(Size size)
    {
        var bytes = (long)size.Width * size.Height * 4;
        while (_drawingFrames.Count >= 8 || bytes * (_drawingFrames.Count + 1) > DrawingFrameBudget)
        {
            _drawingFrames[0].Image.Dispose();
            _drawingFrames.RemoveAt(0);
        }
    }

    internal bool HasDrawingFrame(StageControl stage) =>
        DrawingFrameKey(stage) is { } key && FindDrawingFrame(stage, key) is not null;

    internal bool HasPreparedDrawing(object key) =>
        _drawingFrames.Exists(frame => frame.Key == key && frame.Camera == _drawingView.Camera);

    // The preparation STA owns a separate D3D device. Only plain BGRA bytes
    // cross the thread boundary, never a texture, a device or a control.
    internal sealed record PreparedDrawing(byte[] Pixels, RenderStats Stats, RenderStats Editable, DrawingCanvas Canvas);

    internal PreparedDrawing? ReadDrawingFrame(StageControl stage)
    {
        if (stage.SceneCompositionMaskClips.Count != 0 || !TryRender(stage, out _) || DrawingFrameKey(stage) is not { } key
            || FindDrawingFrame(stage, key) is not { } frame) return null;
        using var buffer = _gpuDevice!.Context.CreateBitmap(_targetSize, IntPtr.Zero, 0,
            new BitmapProperties1(frame.Image.PixelFormat, 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        buffer.CopyFromBitmap(Point.Empty, frame.Image, stage.ClientRectangle).CheckError();
        var data = buffer.Map(MapOptions.Read);
        try
        {
            int stride = checked(stage.Width * 4);
            var pixels = new byte[checked(stride * stage.Height)];
            for (int row = 0; row < stage.Height; row++)
                Marshal.Copy(IntPtr.Add(data.Bits, checked((int)data.Pitch * row)), pixels, row * stride, stride);
            return new(pixels, frame.Stats, frame.Editable, _drawingView.Canvas);
        }
        finally
        {
            buffer.Unmap();
            ClearDrawingFrames();
        }
    }

    internal bool UploadDrawingFrame(StageControl stage, object key, int frame, VectorScene underlay, PreparedDrawing prepared)
    {
        if (stage.SceneCompositionMaskClips.Count != 0 || !HasDrawingFrame(stage) || prepared.Canvas != _drawingView.Canvas
            || prepared.Pixels.LongLength != (long)stage.Width * stage.Height * 4) return false;
        // A settled, short timeline can fit its whole current view. An earlier
        // camera must not evict an exposure we already counted as ready when
        // the worker started. Interactive pans without prefetch keep their LRU.
        for (var i = _drawingFrames.Count - 1; i >= 0; i--)
        {
            var old = _drawingFrames[i];
            if (old.Camera == _drawingView.Camera) continue;
            _drawingFrames.RemoveAt(i);
            old.Image.Dispose();
        }
        MakeDrawingFrameRoom(stage.ClientSize);
        var pin = GCHandle.Alloc(prepared.Pixels, GCHandleType.Pinned);
        try
        {
            var image = _target!.CreateBitmap(_targetSize, pin.AddrOfPinnedObject(), (uint)stage.Width * 4,
                new BitmapProperties(_target.PixelFormat, 96, 96));
            _drawingFrames.Add(new(key, _drawingView.Camera, new DrawingRevision(stage.Scene) with { EditFrame = frame },
                new(underlay), image, prepared.Stats, prepared.Editable));
            return true;
        }
        finally { pin.Free(); }
    }
}
