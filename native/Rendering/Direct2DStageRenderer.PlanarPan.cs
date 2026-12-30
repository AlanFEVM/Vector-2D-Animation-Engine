using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    // Keep only the transparent, fully composited artwork. The grid, canvas,
    // editing reference and overlays are rendered separately at the new view.
    private readonly record struct PlanarPanKey(Reference3DBaseFrameRenderState Content,
        long HostActive, long HostLayers, long ArtActive, long ArtLayers, long Selection,
        Size Size, float Zoom);

    private ID2D1Bitmap1? _planarPanSurface;
    private PlanarPanKey _planarPanKey;
    private List<int> _planarPanDescription = [], _planarPanScratch = [];
    private const int PanDescriptionLimit = 4 * 1024 * 1024;
    private const int PanBlockSize = 512;
    private readonly List<int> _panBlockOffsets = [];
    private readonly List<int>[] _panComparisonBuffers = new List<int>[8];
    private float _panExtraStroke;
    private readonly List<int> _planarPanEdges = [];
    private double _planarPanCameraX, _planarPanCameraY;
    private Point _planarPanOffset;
    private Rectangle _planarPanOverlap;
    private RectangleF _planarPanInterior;
    private RectangleF _panStrokeInterior;
    internal int LastPlanarPanReusedObjects { get; private set; }

    private bool PreparePlanarPan(StageControl stage, ID2D1DeviceContext context)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var host = stage.Scene;
        if (_gpuDevice is null || _capturingShotPreview || context.Transform != Matrix3x2.Identity
            || !stage.NavigationPreviewEnabled || !stage.IsUnderlayHostScene(host)
            || stage.UnderlayScene is not { ObjectCount: >= 512 } art
            || stage.VectorTransformPreviewActive || stage.PlaybackActive || stage.PlanarCanvasRotation != 0
            || stage.SymbolEditingReference is not null || stage.BlockChunkGrid is not null || stage.BlockChunkDragActive
            || stage.SelectionMoveFeedbackActive || stage.SelectionFillDragFrontActive || stage.SelectionDragPreviewActive
            || stage.DragPreviewScene is not null || stage.FillEdgeBezierPointerEditing || stage.HasDistortPreview
            || stage.SceneHasDistortionsForRendering(host) || stage.SceneHasDistortionsForRendering(art)
            || 4L * _targetSize.Width * _targetSize.Height > MaxRetainedPlanarSurfaceBytes) return false;

        var key = new PlanarPanKey(stage.CreateReference3DBaseFrameRenderState() with
            { PresentationRevision = stage.PlanarContentRevision },
            host.ActiveContentRevision, host.LayerPresentationRevision, art.ActiveContentRevision,
            art.LayerPresentationRevision, stage.SelectionGeometryRevision, stage.ClientSize, stage.Zoom);
        var description = _planarPanScratch;
        description.Clear();
        var extraStroke = 0f;
        if (!DescribeLayers(host)
            || !AppendPanObjects(host, 0, host.ObjectCount, description, PanDescriptionLimit, ref extraStroke)
            || !DescribeLayers(art)) return false;

        var scale = (double)stage.Zoom / VectorUnits.UnitsPerPixel;
        bool eligible = _planarPanSurface is not null && stage.VectorPreviewActive && key == _planarPanKey;
        bool match = eligible
            && _panBlockOffsets.Count > 0 && description.Count == _panBlockOffsets[0]
            && CollectionsMarshal.AsSpan(description).SequenceEqual(
                CollectionsMarshal.AsSpan(_planarPanDescription)[..description.Count])
            && MatchesPanObjects(art);
        if (!match)
        {
            _panBlockOffsets.Clear();
            for (int first = 0; first < art.ObjectCount; first += PanBlockSize)
            {
                _panBlockOffsets.Add(description.Count);
                if (!AppendPanObjects(art, first, Math.Min(first + PanBlockSize, art.ObjectCount),
                    description, PanDescriptionLimit, ref extraStroke)) return false;
            }
            _panBlockOffsets.Add(description.Count);
            _panExtraStroke = extraStroke;
            match = eligible && CollectionsMarshal.AsSpan(description)
                .SequenceEqual(CollectionsMarshal.AsSpan(_planarPanDescription));
            (_planarPanScratch, _planarPanDescription) = (_planarPanDescription, description);
        }
        if (match)
        {
            extraStroke = _panExtraStroke;
            var x = (_planarPanCameraX - stage.CameraX) * scale;
            var y = (_planarPanCameraY - stage.CameraY) * scale;
            var dx = Math.Round(x);
            var dy = Math.Round(y);
            if ((dx != 0 || dy != 0) && Math.Abs(dx) < stage.Width && Math.Abs(dy) < stage.Height
                && Math.Abs(x - dx) <= IntegerPanAlignmentTolerance && Math.Abs(y - dy) <= IntegerPanAlignmentTolerance)
            {
                var shifted = stage.ClientRectangle;
                shifted.Offset((int)dx, (int)dy);
                var overlap = Rectangle.Intersect(stage.ClientRectangle, shifted);
                // Leave room for AA, hairlines and joins of objects culled on
                // either side of the old/new viewport boundary.
                var margin = (int)Math.Ceiling(extraStroke * scale) + 2;
                if (margin > 0 && margin < Math.Min(overlap.Width, overlap.Height) / 4)
                {
                    // A stationary axis has identical clipping in both views.
                    // Even objects crossing its viewport boundary can be copied.
                    var mx = dx == 0 ? 0 : margin;
                    var my = dy == 0 ? 0 : margin;
                    overlap.Inflate(-mx, -my);
                    _planarPanOverlap = overlap;
                    _planarPanOffset = new Point((int)dx, (int)dy);
                    _planarPanInterior = Interior(margin);
                    _panStrokeInterior = margin == 2 ? _planarPanInterior : Interior(2);
                    // Track the actual integer shift to bound cumulative rounding error.
                    _planarPanCameraX -= dx / scale;
                    _planarPanCameraY -= dy / scale;
                    return true;

                    RectangleF Interior(int padding)
                    {
                        var box = overlap;
                        box.Inflate(dx == 0 ? 0 : -padding, dy == 0 ? 0 : -padding);
                        var a = stage.ScreenToWorld(box.Location);
                        var b = stage.ScreenToWorld(new Point(box.Right, box.Bottom));
                        const float extent = float.MaxValue / 2;
                        return RectangleF.FromLTRB(dx == 0 ? -extent : a.X, dy == 0 ? -extent : a.Y,
                            dx == 0 ? extent : b.X, dy == 0 ? extent : b.Y);
                    }
                }
            }
        }
        _planarPanKey = key;
        _planarPanCameraX = stage.CameraX;
        _planarPanCameraY = stage.CameraY;
        return true;

        bool DescribeLayers(VectorScene scene)
        {
            // In-place paint edits need not advance the geometry revision.
            // Compare ordered values, including objects outside the old view.
            if (scene.HasLayerOutline) return false;
            description.Add(scene.ObjectCount);
            for (var layer = 0; layer < scene.LayerCount; layer++)
            {
                var mode = scene.LayerBlendModes[layer];
                if (mode is not (LayerBlendMode.Normal or LayerBlendMode.Isolate) && PlanarBlendMode(mode) is null)
                    return false;
                if (stage.TryGetUnderlayLayerRange(scene, layer, out var range))
                {
                    description.Add(layer);
                    description.Add(range.Start);
                    description.Add(range.Count);
                }
            }
            description.Add(-1);
            return description.Count <= PanDescriptionLimit;
        }
    }

    // Only the owner builds a new key. Readers compare exact, ordered words
    // against bounded blocks, including offscreen geometry and in-place edits.
    private bool MatchesPanObjects(VectorScene art)
    {
        int blocks = _panBlockOffsets.Count - 1;
        if (blocks != (art.ObjectCount + PanBlockSize - 1) / PanBlockSize) return false;
        int workers = ParallelBatch.WorkerCount(art.ObjectCount, 4096,
            ParallelBatch.MaximumWorkerCountFor(_panComparisonBuffers.Length));
        if (workers == 1) return MatchRange(0);

        var mismatch = 0;
        Parallel.For(0, workers, worker =>
        {
            if (!MatchRange(worker)) Interlocked.Exchange(ref mismatch, 1);
        });
        return mismatch == 0;

        bool MatchRange(int worker)
        {
            var words = _panComparisonBuffers[worker] ??= [];
            var saved = CollectionsMarshal.AsSpan(_planarPanDescription);
            float unused = 0;
            for (int block = blocks * worker / workers; block < blocks * (worker + 1) / workers; block++)
            {
                int start = _panBlockOffsets[block], size = _panBlockOffsets[block + 1] - start;
                // Unusually large paths fall back to the original owner-thread build.
                if (size > PanDescriptionLimit / _panComparisonBuffers.Length) return false;
                int first = block * PanBlockSize;
                words.Clear();
                if (!AppendPanObjects(art, first, Math.Min(first + PanBlockSize, art.ObjectCount), words,
                        size, ref unused, compare: true)
                    || !CollectionsMarshal.AsSpan(words).SequenceEqual(saved.Slice(start, size))) return false;
            }
            return true;
        }
    }

    private static bool AppendPanObjects(VectorScene scene, int first, int end, List<int> description,
        int wordLimit, ref float extraStroke, bool compare = false)
    {
        for (var i = first; i < end; i++)
        {
            description.Add(scene.ObjectLayer[i]);
            description.Add(scene.ObjectKeyframeFrame[i]);
            description.Add(scene.ObjectHidden[i] ? 1 : 0);
            description.Add((int)scene.ObjectOrder[i]);
            description.Add((int)(scene.ObjectOrder[i] >> 32));
            var order = BitConverter.DoubleToInt64Bits(scene.ObjectSubOrder[i]);
            description.Add((int)order);
            description.Add((int)(order >> 32));
            description.Add(scene.IsPathOpen(i) ? 1 : 0);
            if (scene.GetHiddenBoundaryStrokeParts(i) is { Count: > 0 }) return false;
            if (!VectorLayerCache.AppendObject(description, scene, i, wordLimit, allowPolygons: true, storedNodesOnly: compare)
                || !VectorLayerCache.AppendPaint(description, scene, i) || description.Count > wordLimit) return false;
            if (!compare && scene.Stroke[i] > 0)
            {
                // A path without an SVG style uses D2D's default miter
                // limit. Freehand strokes default to round caps and joins.
                var style = scene.GetSvgStrokeStyle(i);
                var factor = style is { Join: SvgNativeJoin.Miter } miter ? miter.MiterLimit
                    : style is null && scene.ShapeKind[i] == ShapeKind.Path ? 10f : 1f;
                if (style is { Cap: SvgNativeCap.Square }) factor = Math.Max(1.42f, factor);
                extraStroke = Math.Max(extraStroke, (factor - 1) * scene.Stroke[i] * .5f);
            }
        }
        return true;
    }

    private bool CanReusePanObject(VectorScene scene, int index)
    {
        var bounds = _renderOrder.CollectedWorldBounds(index);
        if (_planarPanInterior.Contains(bounds)) return true;
        // Round and bevel strokes already include their full half-width in
        // world bounds. Keep the two-pixel AA guard and the original copy
        // rectangle. Only square caps and miter joins can extend farther.
        if (scene.ShapeKind[index] != ShapeKind.Freeform || !_panStrokeInterior.Contains(bounds)) return false;
        if (scene.GetSvgStrokeStyle(index) is not { } style) return true;
        return style.Cap != SvgNativeCap.Square && style.Join != SvgNativeJoin.Miter
            && scene.TryGetStoredFreehandNodes(index, out _);
    }

    private List<int> PlanarPanEdgeObjects(VectorScene scene, IReadOnlyList<int> objects)
    {
        _planarPanEdges.Clear();
        for (var i = 0; i < objects.Count; i++)
        {
            var index = objects[i];
            if (!CanReusePanObject(scene, index)) _planarPanEdges.Add(index);
        }
        LastPlanarPanReusedObjects += objects.Count - _planarPanEdges.Count;
        return _planarPanEdges;
    }

    private void CopyPlanarPanOverlap(ID2D1DeviceContext context)
    {
        var area = _planarPanOverlap;
        context.PushAxisAlignedClip(Rect(area.X, area.Y, area.Width, area.Height), AntialiasMode.Aliased);
        try
        {
            // Crossing objects were drawn in full. Replace even transparent
            // pixels in the overlap to avoid double blending their coverage.
            context.DrawImage(_planarPanSurface!, new Vector2(_planarPanOffset.X, _planarPanOffset.Y),
                null, InterpolationMode.NearestNeighbor, CompositeMode.BoundedSourceCopy);
        }
        finally { context.PopAxisAlignedClip(); }
    }

    private void RetainPlanarPanSurface(ID2D1Bitmap1 surface)
    {
        var old = _planarPanSurface;
        _planarPanSurface = surface;
        if (old is not null) ReturnPlanarSurface(old);
        else if (4L * _targetSize.Width * _targetSize.Height * (_planarSurfacePool.Count + _planarFrameSurfaces.Count + 1)
            > MaxRetainedPlanarSurfaceBytes)
            (_planarFrameSurfaces.TryPop(out var spare) ? spare : _planarSurfacePool.Pop()).Dispose();
    }

    private void ClearPlanarPan()
    {
        _planarPanSurface?.Dispose();
        _planarPanSurface = null;
        _planarPanKey = default;
        _planarPanOverlap = default;
        _panBlockOffsets.Clear();
        _planarPanDescription.Clear();
        _planarPanScratch.Clear();
    }
}
