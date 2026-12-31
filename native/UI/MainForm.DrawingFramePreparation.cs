using System.Collections.Concurrent;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private readonly record struct DrawingPreparationKey(UnderlaySources Sources, long Revision,
        Size Size, StageViewState View, decimal Fps, int Count);
    private DrawingPreparationKey? _drawingPreparationKey;
    private long _drawingPreparationAfter;
    private DrawingPreparation? _drawingPreparation;
    private Thread? _drawingWorker;
    private VectorProject.PlaybackSnapshot.VectorFrameCapture? _drawingCapture;
    private System.Windows.Forms.Timer? _drawingPreparationTimer;
    private const int WmDrawingCapture = 0x8000 + 0x563;
    private int _drawingCaptureGeneration;
    private bool _drawingCapturePosted;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetQueueStatus(uint flags);

    private void ContinueDrawingCapture(IntPtr generation)
    {
        if (generation != (IntPtr)_drawingCaptureGeneration) return;
        _drawingCapturePosted = false;
        // Posted work has priority over input in the Windows message pump.
        // Yield to queued input, paint, timers and other window work. The
        // existing timer resumes after the queue drains, even if posting fails.
        const uint allInput = 0x04FF;
        if (_drawingCapture is not null && !Disposing && !IsDisposed && IsHandleCreated
            && (GetQueueStatus(allInput) >> 16) == 0) TickDrawingPreparation();
    }

    private void EndDrawingPreparation()
    {
        _drawingPreparationTimer?.Dispose();
        _drawingPreparationTimer = null;
        _drawingCapture = null;
        _drawingCapturePosted = false;
        unchecked { _drawingCaptureGeneration++; }
        _drawingPreparation = null;
    }

    private void CancelDrawingPreparation()
    {
        if (_drawingPreparation is not null) _drawingPreparation.Cancelled = true;
        EndDrawingPreparation();
        _drawingPreparationKey = null;
    }

    private void ArmDrawingPreparation()
    {
        // A successful first paint already establishes the view. Start the
        // stability interval here instead of waiting for two general idle ticks.
        if (_drawingPreparationKey is null && _stage.CachedDrawingFrame.Key is not null
            && !_playing && !Disposing && !IsDisposed)
            TickDrawingPreparation();
    }

    private void DrawingPreparationTick(object? sender, EventArgs args)
    {
        if (_drawingCapture is not null || _drawingPreparation?.Ready.IsEmpty == false
            || _drawingWorker?.IsAlive != true) TickDrawingPreparation();
    }

    // Warm short, dense, all-vector timelines only after a stable, successful
    // foreground paint. Do not start a second device while an old job winds down.
    private bool TickDrawingPreparation()
    {
        if (_playing || _postWorkspace || _sceneInstancePreviewDirty || IsDisposed
            || _sceneFrameCompositions.Count == 0 || _sceneFrameCompositions[0].Sources is not { } sources
            || !_stage.Visible || !_stage.IsHandleCreated || HasActiveCanvasPointerInteraction()
            || WindowState == FormWindowState.Minimized || _timeline.IsScrubbingPlayhead
            || _sceneCompositionCacheScene is not { FrameCount: >= 2 and <= MaximumSceneFrameCompositions } scene
            || scene.HasOnionSkinPreviewEnabled || !_stage.HasDrawingFrame
            || (long)_stage.Width * _stage.Height * 4 * scene.FrameCount > Direct2DStageRenderer.DrawingFrameBudget)
        {
            CancelDrawingPreparation();
            return false;
        }

        var key = new DrawingPreparationKey(sources, _stage.Reference3DWorkspaceFrameCacheRevision,
            _stage.ClientSize, _stage.CaptureViewState(), _playbackSettings.Fps, scene.FrameCount);
        if (_drawingPreparationKey != key)
        {
            CancelDrawingPreparation();
            _drawingPreparationKey = key;
            const int stabilityInterval = 100;
            _drawingPreparationAfter = Environment.TickCount64 + stabilityInterval;
            _drawingPreparationTimer = new() { Interval = stabilityInterval };
            _drawingPreparationTimer.Tick += DrawingPreparationTick;
            _drawingPreparationTimer.Start();
            return true;
        }
        try
        {
            if (_drawingPreparation is null && _drawingCapture is null)
            {
                if (_drawingPreparationAfter == long.MaxValue) return false;
                if (_drawingWorker?.IsAlive == true || Environment.TickCount64 < _drawingPreparationAfter) return true;
                _drawingPreparationAfter = long.MaxValue;
                EndDrawingPreparation();
                if (_sceneFrameCompositions.Count == key.Count
                        && _sceneFrameCompositions.All(f => _stage.HasPreparedDrawing(f.ImageKey))
                    || _project.ExternalSvgAssets.Count != 0 || scene.Canvas is { ImageAssetId.Length: > 0 }
                    || !CanPrepareVectorFrames(scene)
                    || scene.Layers.Any(l => l.Kind == SceneLayerKind.Mask || !string.IsNullOrEmpty(l.MaskLayerId))
                    || _sceneEditStage.VirtualAtomCount > MaximumSceneFrameCompositionAtoms / key.Count
                    || scene.DrawingScene.VirtualAtomCount + _drawingObjects.Sum(o => o.Scene.VirtualAtomCount)
                        > MaximumSceneFrameCompositionAtoms
                    || Environment.GetEnvironmentVariable("VECTOR_DISABLE_PLAYBACK_PREFETCH") == "1"
                    || Environment.GetEnvironmentVariable("VECTOR_PREPARE_ALL_WORKSPACE_FRAMES") == "1"
                    || !sources.Matches(scene, _drawingObjects)) return false;
                _drawingCapture = new(_project, scene);
                // WM_TIMER yields to queued input and paint. Keep the 1 ms
                // capture budget without adding a full frame between slices.
                _drawingPreparationTimer = new() { Interval = 1 };
                _drawingPreparationTimer.Tick += DrawingPreparationTick;
                _drawingPreparationTimer.Start();
            }
            if (_drawingCapture is not null)
            {
                if (!sources.Matches(scene, _drawingObjects))
                {
                    CancelDrawingPreparation();
                    return false;
                }
                var snapshot = _drawingCapture.Advance();
                if (snapshot is null)
                {
                    // One 1 ms slice per dispatch, without a timer interval
                    // between slices on an otherwise idle workstation.
                    if (!_drawingCapturePosted && IsHandleCreated && !Disposing)
                        _drawingCapturePosted = PostWorkbenchMessage(Handle, WmDrawingCapture,
                            (IntPtr)_drawingCaptureGeneration, IntPtr.Zero);
                    return true;
                }
                _drawingCapture = null;
                _drawingPreparationTimer!.Interval = 16;
                if (!sources.Matches(scene, _drawingObjects))
                {
                    EndDrawingPreparation();
                    return false;
                }
                var state = _stage.CaptureReference3DPlaybackPreparationState();
                var preparation = new DrawingPreparation();
                _drawingPreparation = preparation;
                _drawingWorker = preparation.Start(snapshot, state with
                {
                    SceneDefinition = null,
                    CanvasPresentation = state.CanvasPresentation is { } canvas
                        ? canvas with { SurfaceScene = null } : null
                }, _frame, key.Fps, _sceneFrameCompositions.Where(f => _stage.HasPreparedDrawing(f.ImageKey))
                    .Select(f => f.Frame).ToArray());
            }

            // Publish at most one upload per idle tick. A foreground seek can
            // always win the race, including while a worker is still drawing.
            if (_drawingPreparation is not null && _drawingPreparation.Ready.TryDequeue(out var item)
                && item.Frame != _frame && !_sceneFrameCompositions.Any(f =>
                    f.Frame == item.Frame && _stage.HasPreparedDrawing(f.ImageKey))
                && SceneCompositionHostMatches(scene)
                && sources.Matches(scene, _drawingObjects))
            {
                var underlay = item.Scene;
                var total = _sceneFrameCompositions.Where(f => f.Frame != item.Frame).Sum(f => f.Scene.VirtualAtomCount);
                if (total + underlay.VirtualAtomCount > MaximumSceneFrameCompositionAtoms) return true;
                var entry = new SceneFrameComposition(item.Frame, underlay, item.Composition,
                    underlay.GeometryRevision, underlay.SummaryRevision, underlay.ActiveContentRevision,
                    underlay.LayerPresentationRevision, sources);
                if (_stage.UploadDrawingFrame(entry.ImageKey, item.Frame, underlay, item.Image))
                {
                    _sceneFrameCompositions.RemoveAll(f => f.Frame == item.Frame);
                    // The current binding stays at the end of the editor LRU.
                    _sceneFrameCompositions.Insert(0, entry);
                }
            }
            if (_drawingWorker?.IsAlive != true && _drawingPreparation?.Ready.IsEmpty == true)
                EndDrawingPreparation();
        }
        catch (Exception ex)
        {
            if (_drawingPreparation is not null) _drawingPreparation.Cancelled = true;
            EndDrawingPreparation();
            _drawingPreparationAfter = long.MaxValue;
            AppLog.Warn("Drawing frame preparation skipped: " + ex.Message);
        }
        return true;
    }

    private sealed class DrawingPreparation
    {
        internal volatile bool Cancelled;
        internal readonly ConcurrentQueue<(int Frame, VectorScene Scene, SceneCompositionResult Composition,
            Direct2DStageRenderer.PreparedDrawing Image)> Ready = new();

        internal Thread Start(VectorProject.PlaybackSnapshot snapshot, Reference3DPlaybackPreparationState state,
            int current, decimal fps, int[] preparedFrames)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    if (Cancelled) return;
                    var project = snapshot.Restore();
                    var scene = project.Scenes[0];
                    var host = scene.DrawingScene;
                    if (Cancelled || !Direct2DStageRenderer.VectorOnly(host)) return;
                    using var stage = new StageControl(host, initializeRulers: false)
                        { Visible = false, Size = new(state.Width, state.Height) };
                    var curves = new VectorScene.CompositionCurveCache();
                    long atoms = 0;
                    for (int step = 1; step < scene.FrameCount && !Cancelled; step++)
                    {
                        var frame = (current + step) % scene.FrameCount;
                        if (preparedFrames.Contains(frame)) continue;
                        var underlay = new VectorScene { CompositionCurves = curves };
                        var composition = SceneCompositionBuilder.Build(underlay, scene, project.DrawingObjects,
                            frame, fps, includeDirectDrawing: false, compositeWithHostLayers: true);
                        underlay.CompositionCurves = null;
                        atoms += underlay.VirtualAtomCount;
                        if (Cancelled || atoms > MaximumSceneFrameCompositionAtoms) return;
                        if (underlay.ObjectCount < 512 || !Direct2DStageRenderer.VectorOnly(underlay)) continue;
                        var image = stage.PrepareDrawingFrame(state with { SceneDefinition = scene },
                            host, underlay, composition, frame);
                        if (!Cancelled && image is not null) Ready.Enqueue((frame, underlay, composition, image));
                    }
                }
                catch (Exception ex) { AppLog.Warn("Background drawing frame preparation skipped: " + ex.Message); }
            }) { Name = "Drawing frame preparation", IsBackground = true, Priority = ThreadPriority.BelowNormal };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return thread;
        }
    }
}
