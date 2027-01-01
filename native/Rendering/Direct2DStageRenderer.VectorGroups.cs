using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private sealed record VectorGroup(int[] Key, PointF Origin, float Zoom, Rectangle Area, ID2D1Bitmap1 Pixels, int Bytes)
    {
        internal long LastFrame;
    }
    private int _vectorBytes;
    private readonly Dictionary<int, VectorGroup> _vectorGroups = [];
    private readonly List<int> _vectorKey = [];
    private ID2D1DeviceContext? _vectorRecorder;
    private (StageControl Stage, VectorScene Scene, int Frame, Size Size) _vectorView;
    private System.Windows.Forms.Timer? _vectorWarmup;
    private bool _vectorWarmupAttempted;
    internal long VectorGroupReuses { get; private set; }

    private bool _timelineGroups;

    internal void ClearVectorGroups(bool preserveMeshes = false, bool archiveMeshes = false,
        bool keepTimelineGroups = false)
    {
        ClearPlanarPan();
        if (!preserveMeshes) ClearMesh(archiveMeshes);
        ClearFilteredRange();
        ClearComposedFilters(preserveMeshes);
        StopVectorWarmup();
        _vectorWarmupAttempted = false;
        _vectorView = default;
        // Only immutable pixels survive. The new frame must recalculate visibility,
        // masks, paint and the full ordered geometry at exactly the same camera.
        if (keepTimelineGroups && _timelineGroups) return;
        _timelineGroups = false;
        foreach (var entry in _vectorGroups.Values) entry.Pixels.Dispose();
        _vectorBytes = 0;
        _vectorGroups.Clear();
        _vectorRecorder?.Dispose();
        _vectorRecorder = null;
    }

    private int? TryDrawVectorGroups(StageControl stage, VectorScene scene, int limit,
        CompositionMaskGeometries? masks, SceneCompositionMaskPlan? plan)
    {
        using var navigationTrace = NavigationTrace.Measure();
        if (_underlayDrawingRange is not { } range || scene.ObjectCount < 512 || limit < _renderOrder.VisibleCount
            || !stage.NavigationPreviewEnabled || _target is not ID2D1DeviceContext context || _gpuDevice is null || _capturingShotPreview
            || _recordingPlanarColorGroup || _drawPlanarColorGroups || stage.RenderingCanvasOutput
            || stage.RenderingPlanarShot || stage.PlaybackActive || stage.PlanarCanvasRotation != 0
            || stage.HasDistortPreview || stage.SelectionMoveFeedbackActive || stage.SelectionFillDragFrontActive
            || stage.SelectionDragPreviewActive || stage.DragPreviewScene is not null || stage.BlockChunkDragActive
            || stage.SceneHasDistortionsForRendering(scene)
            || scene.RequiresIsolatedLayerCompositing && _filteredPreviewLayer < 0) return null;

        var view = (stage, scene, stage.Frame, stage.ClientSize);
        if (_timelineGroups || _vectorView != view)
        {
            ClearVectorGroups(preserveMeshes: true);
            _vectorView = view;
        }
        if (!stage.VectorPreviewActive)
        {
            if (!_vectorWarmupAttempted && _vectorGroups.Count == 0 && _vectorWarmup is null && _renderOrder.VisibleCount >= 512
                && stage.UnderlayHostLayerRanges is { } ranges
                && Array.FindIndex(scene.ShapeKind, 0, scene.ObjectCount, static kind => kind is ShapeKind.Path or ShapeKind.Freeform) >= 0)
                ScheduleVectorWarmup(stage, scene, context, ranges);
            return null;
        }
        StopVectorWarmup();
        // Match DrawLayers painter order and count each visible object exactly once.
        // Entire groups fall back for masks, outlines and unsupported paint.
        var drawn = 0;
        var origin = stage.WorldToScreen(0, 0);
        for (int high = Math.Min(scene.LayerCount, range.Start + range.Count) - 1; high >= range.Start;)
        {
            var low = Math.Max(range.Start, high - 15);
            var eligible = DescribeVectorGroup(stage, scene, high, low, plan, out var count);
            if (count > 0 && !(eligible && DrawVectorGroup(stage, scene, context, origin, high, low)))
            {
                for (var layer = high; layer >= low; layer--)
                {
                    var objects = _renderOrder.GetLayerObjects(layer);
                    if (objects.Count > 0) DrawLayerObjects(stage, scene, layer, objects, 0, masks, plan);
                }
            }
            drawn += count;
            high = low - 1;
        }
        return drawn;
    }

    private void StopVectorWarmup()
    {
        _vectorWarmup?.Dispose();
        _vectorWarmup = null;
    }

    // Use the UI thread between paints. Never issue draws to the presentation
    // target here, or retain scene object indices across a composition change.
    private void ScheduleVectorWarmup(StageControl stage, VectorScene scene, ID2D1DeviceContext context,
        IReadOnlyDictionary<int, (int Start, int Count)> ranges)
    {
        var pending = new Queue<(int High, int Low)>();
        foreach (var (start, count) in ranges.Values)
        {
            for (int high = Math.Min(scene.LayerCount, start + count) - 1; high >= start && pending.Count < 128; high -= 16)
                pending.Enqueue((high, Math.Max(start, high - 15)));
            if (pending.Count >= 128) break;
        }
        if (pending.Count == 0) return;
        var camera = (stage.CameraX, stage.CameraY, stage.Zoom);
        var revision = (scene.GeometryRevision, scene.ActiveContentRevision, scene.SummaryRevision,
            scene.LayerPresentationRevision, scene.ObjectCount);
        var timer = _vectorWarmup = new System.Windows.Forms.Timer { Interval = 15 };
        timer.Tick += (_, _) =>
        {
            if (_vectorWarmup != timer) return;
            if (stage.IsDisposed || !stage.Visible || stage.Capture || stage.PlaybackActive || stage.VectorPreviewActive
                || stage.RenderingCanvasOutput || stage.RenderingPlanarShot || stage.RendersReferenceProjection
                || stage.PlanarCanvasRotation != 0 || stage.HasDistortPreview || stage.SelectionMoveFeedbackActive
                || stage.SelectionFillDragFrontActive || stage.SelectionDragPreviewActive || stage.DragPreviewScene != null
                || stage.BlockChunkDragActive || _target != context || stage.UnderlayScene != scene
                || stage.UnderlayHostLayerRanges != ranges || _vectorView != (stage, scene, stage.Frame, stage.ClientSize)
                || camera != (stage.CameraX, stage.CameraY, stage.Zoom)
                || revision != (scene.GeometryRevision, scene.ActiveContentRevision, scene.SummaryRevision,
                    scene.LayerPresentationRevision, scene.ObjectCount))
            {
                StopVectorWarmup();
                return;
            }
            var editable = stage.Scene;
            _vectorWarmupAttempted = true;
            try
            {
                var started = Stopwatch.GetTimestamp();
                stage.Scene = scene;
                var plan = stage.CompositionMasksFor(scene);
                var origin = stage.WorldToScreen(0, 0);
                while (pending.TryDequeue(out var range))
                {
                    if (DescribeVectorGroup(stage, scene, range.High, range.Low, plan, out var count) && count > 0)
                        DrawVectorGroup(stage, scene, context, origin, range.High, range.Low, prepareOnly: true);
                    if (_vectorGroups.Count >= 128 || Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 3) break;
                }
                if (pending.Count == 0 || _vectorGroups.Count >= 128) StopVectorWarmup();
            }
            catch (Exception ex)
            {
                StopVectorWarmup();
                AppLog.Error("Could not prepare vector previews", ex);
            }
            finally { stage.Scene = editable; }
        };
        timer.Start();
    }

    private bool DescribeVectorGroup(StageControl stage, VectorScene scene, int high, int low,
        SceneCompositionMaskPlan? plan, out int count)
    {
        _vectorKey.Clear();
        count = 0;
        var eligible = true;
        for (var layer = high; layer >= low; layer--)
        {
            var objects = _underlayRenderOrder.GetLayerObjects(layer);
            count += objects.Count;
            if (objects.Count > 0 && eligible) eligible = DescribeVectorLayer(stage, scene, layer, objects, plan);
        }
        return eligible;
    }

    private bool DescribeVectorLayer(StageControl stage, VectorScene scene, int layer,
        IReadOnlyList<int> objects, SceneCompositionMaskPlan? plan)
    {
        if (!scene.GetEffectiveLayerOutlineColor(layer).IsEmpty || scene.GetLayerKind(layer) != DrawingLayerKind.Drawing || !scene.ShouldRenderLayerContent(layer)
            || scene.LayerOpacity[layer] != 1 || scene.TryGetMaskLayerIndex(layer, out _)
            || plan != null && (plan.ClipsByLayer.ContainsKey(layer) || StageControl.IsCompositionMaskArtworkHidden(scene, plan, layer)))
            return false;
        _vectorKey.Add(layer);
        _vectorKey.Add(objects.Count);
        foreach (var i in objects)
        {
            _vectorKey.Add(i);
            _vectorKey.Add(scene.IsPathOpen(i) ? 1 : 0);
            if (scene.HasGradient(i) || stage.IsObjectHiddenForRendering(scene, i)
                || stage.GetSceneCompositionMaskClips(i).Count != 0 || scene.GetHiddenBoundaryStrokeParts(i) is { Count: > 0 }
                || !VectorLayerCache.AppendObject(_vectorKey, scene, i)) return false;
        }
        return true;
    }

    private ID2D1DeviceContext VectorRecorder(ID2D1DeviceContext context)
    {
        if (_vectorRecorder is not null) return _vectorRecorder;
        using var device = context.Device;
        return _vectorRecorder = device.CreateDeviceContext(DeviceContextOptions.None);
    }

    private int TimelineGroupSlot()
    {
        // The hash selects a slot only. Both replay paths also compare the
        // complete ordered control points, masks and paint.
        var hash = new HashCode();
        hash.AddBytes(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_vectorKey)));
        return hash.ToHashCode() & int.MaxValue;
    }

    private bool TryReplayTimelineColor(ID2D1DeviceContext context, PointF origin, float zoom,
        SymbolFlashColorTransform color)
    {
        if (!_vectorGroups.TryGetValue(TimelineGroupSlot(), out var group)
            || group.Zoom != zoom || group.Origin != origin
            || !CollectionsMarshal.AsSpan(_vectorKey).SequenceEqual(group.Key)) return false;

        // The cached source is already isolated and premultiplied. At exact
        // pixel alignment the matrix can read that surface directly instead
        // of copying it through a transparent viewport-sized bitmap first.
        using var effect = CreatePlanarColorMatrix(context, group.Pixels, color, 1);
        using var output = effect.Output;
        context.DrawImage(output, new Vector2(group.Area.Left, group.Area.Top), null,
            InterpolationMode.NearestNeighbor, CompositeMode.SourceOver);
        group.LastFrame = _freehandFrame;
        VectorGroupReuses++;
        return true;
    }

    private bool DrawVectorGroup(StageControl stage, VectorScene scene, ID2D1DeviceContext context,
        PointF origin, int high, int low, bool prepareOnly = false, Action? record = null)
    {
        using var navigationTrace = NavigationTrace.Measure();
        if (_timelineGroups && record is not null && high >= 0) high = TimelineGroupSlot();
        if (_vectorGroups.TryGetValue(high, out var group))
        {
            if (prepareOnly) return true;
            var ratio = stage.Zoom / group.Zoom;
            if ((record is not null ? CanReplayComposed(stage, group.Zoom, group.Origin, origin)
                    : ratio is >= .75f and <= 1.2f && (!stage.VectorTransformPreviewActive || ratio == 1))
                && CollectionsMarshal.AsSpan(_vectorKey).SequenceEqual(group.Key))
            {
                ReplayVectorGroup(context, group, origin, ratio);
                return true;
            }
            // Rebuild changed groups on the same transparent surface as the first
            // draw. Painting directly over the backdrop changes mask edge coverage.
            _vectorGroups.Remove(high);
            _vectorBytes -= group.Bytes;
            group.Pixels.Dispose();
        }
        if (_timelineGroups && _vectorGroups.Count >= 128)
            EvictOldTimelineGroups();
        if (_vectorGroups.Count >= 128) return false;
        var recorder = VectorRecorder(context);
        using var commands = recorder.CreateCommandList();
        try
        {
            recorder.Target = commands;
            _target = recorder;
            recorder.BeginDraw();
            try
            {
                if (record is not null) record();
                else
                {
                    for (var layer = high; layer >= low; layer--)
                        SceneRenderOrder.DrawObjectPasses(scene, _underlayRenderOrder.GetLayerObjects(layer), 0, null,
                            i => DrawObject(stage, i, SceneRenderPass.Fill), i => DrawObject(stage, i, SceneRenderPass.Stroke));
                }
            }
            finally { recorder.EndDraw().CheckError(); }
            commands.Close().CheckError();
        }
        finally
        {
            _target = context;
            recorder.Target = null;
        }

        // Use unclipped command bounds, including strokes outside the viewport.
        // A pan can reveal those edges without changing the visible object list.
        using var buildTrace = NavigationTrace.Measure("BuildGroupPixels");
        var bounds = recorder.GetImageLocalBounds(commands);
        var area = Rectangle.FromLTRB((int)MathF.Floor(bounds.Left) - 2, (int)MathF.Floor(bounds.Top) - 2,
            (int)MathF.Ceiling(bounds.Right) + 2, (int)MathF.Ceiling(bounds.Bottom) + 2);
        var bytes = ((long)area.Width * area.Height + _vectorKey.Count) * 4;
        if (_timelineGroups && bytes > 48 * 1024 * 1024 - _vectorBytes)
            EvictOldTimelineGroups();
        if (area.Width is <= 0 or > 4096 || area.Height is <= 0 or > 4096 || bytes > 48 * 1024 * 1024 - _vectorBytes)
        {
            using var overflowTrace = NavigationTrace.Measure("DrawUncachedGroup");
            if (!prepareOnly) context.DrawImage(commands);
            return true;
        }
        var pixels = recorder.CreateBitmap(new Vortice.Mathematics.SizeI(area.Width, area.Height), IntPtr.Zero, 0,
            new BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm,
                Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));
        try
        {
            using var replayTrace = NavigationTrace.Measure("RasterizeGroupCommands");
            // Timeline ranges have no enclosing host clip or layer. Like planar
            // colour groups, schedule the transparent surface in the live batch
            // instead of flushing a second device context for each moving group.
            if (_timelineGroups && record is not null && !prepareOnly)
            {
                using var previous = context.Target;
                var transform = context.Transform;
                try
                {
                    context.Target = pixels;
                    Rasterize(context);
                }
                finally
                {
                    context.Target = previous;
                    context.Transform = transform;
                }
            }
            else
            {
                recorder.Target = pixels;
                recorder.BeginDraw();
                try { Rasterize(recorder); }
                finally { recorder.EndDraw().CheckError(); }
            }

            void Rasterize(ID2D1DeviceContext target)
            {
                target.Transform = Matrix3x2.CreateTranslation(-area.Left, -area.Top);
                target.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 0));
                target.DrawImage(commands);
            }
            group = new(_vectorKey.ToArray(), origin, stage.Zoom, area, pixels, (int)bytes) { LastFrame = _freehandFrame };
            _vectorGroups.Add(high, group);
            _vectorBytes += group.Bytes;
        }
        finally
        {
            recorder.Transform = Matrix3x2.Identity;
            recorder.Target = null;
            if (!_vectorGroups.ContainsKey(high)) pixels.Dispose();
        }
        if (!prepareOnly) DrawGroupPixels(context, group, area.Left, area.Top, 1, true);
        return true;
    }

    private void EvictOldTimelineGroups()
    {
        // Prefer older frames, then evict a single previous-frame entry.
        // Most of the last frame may still be needed later in painter order.
        int? victim = null;
        foreach (var (key, entry) in _vectorGroups)
        {
            if (entry.LastFrame == _freehandFrame) continue;
            if (victim is null || entry.LastFrame < _vectorGroups[victim.Value].LastFrame)
                victim = key;
        }
        if (victim is { } slot && _vectorGroups.Remove(slot, out var stale))
        {
            _vectorBytes -= stale.Bytes;
            stale.Pixels.Dispose();
        }
    }

    private void ReplayVectorGroup(ID2D1DeviceContext context, VectorGroup group, PointF origin, float ratio)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var x = origin.X + (group.Area.Left - group.Origin.X) * ratio;
        var y = origin.Y + (group.Area.Top - group.Origin.Y) * ratio;
        var snap = Math.Abs(x - MathF.Round(x)) < .001f && Math.Abs(y - MathF.Round(y)) < .001f && ratio == 1;
        DrawGroupPixels(context, group, x, y, ratio, snap);
        group.LastFrame = _freehandFrame;
        VectorGroupReuses++;
    }

    private static void DrawGroupPixels(ID2D1DeviceContext context, VectorGroup group, float x, float y, float ratio, bool snap)
    {
        DrawNavigationPixels(context, group.Pixels, snap ? MathF.Round(x) : x, snap ? MathF.Round(y) : y,
            group.Area.Width, group.Area.Height, ratio, snap);
    }

    private static void DrawNavigationPixels(ID2D1RenderTarget target, ID2D1Bitmap pixels,
        float x, float y, int width, int height, float scale, bool snap)
    {
        var destination = Rect(x, y, width * scale, height * scale);
        var source = Rect(0, 0, width, height);
        if (scale != 1 && target is ID2D1DeviceContext context)
        {
            context.DrawBitmap(pixels, destination, 1, InterpolationMode.Cubic, source, null);
            return;
        }
        target.DrawBitmap(pixels, destination, 1,
            snap ? BitmapInterpolationMode.NearestNeighbor : BitmapInterpolationMode.Linear, source);
    }
}
