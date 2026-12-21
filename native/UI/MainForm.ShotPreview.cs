using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.DXGI;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private const int WmShotPreviewTick = 0x8000 + 0x562;
    private ShotPreviewDisplayClock? _shotPreviewDisplayClock;
    private int _shotPreviewClockGeneration;
    private ShotPreviewFrameKey? _shotPreviewFrameKey;
    internal (int Frame, double CameraTime) LastCapturedShotSample { get; private set; }
    internal double ShotPreviewDisplayRefreshHz => _shotPreviewDisplayClock?.DisplayRefreshHz ?? 0;

    private readonly record struct ShotPreviewFrameKey(
        ShotPreviewSourceState Source, SceneShotSettings Settings, SceneShotSettings ParallaxAnchor,
        Size Size, double TimeSeconds, SceneShotMicroMotionSettings MicroMotion, IntPtr OutputWindow);

    private void UpdateShotPreviewScheduler()
    {
        if (!_shotDirectorInitialized || IsDisposed || Disposing || !IsHandleCreated
            || !Visible || WindowState == FormWindowState.Minimized || !_shotPreviewOverlay.Visible)
        {
            StopShotPreviewScheduler();
            return;
        }

        var display = Screen.FromControl(_shotPreviewOverlay).DeviceName;
        _shotPreviewDisplayClock ??= new ShotPreviewDisplayClock(this, Handle, ++_shotPreviewClockGeneration, display);
        _shotPreviewDisplayClock.DisplayName = display;
        _stage.ExpandedShotPreviewVisible = _shotPreviewOverlay.Expanded && _shotPreviewOverlay.HasPreview;
        _stage.SetShotMonitorVisible(_shotPreviewOverlay.Visible && _shotPreviewOverlay.HasPreview);
    }

    private void StopShotPreviewScheduler()
    {
        _stage.ExpandedShotPreviewVisible = false;
        _stage.SetShotMonitorVisible(false);
        _shotPreviewDisplayClock?.Dispose();
        _shotPreviewDisplayClock = null;
        _shotPreviewFrameKey = null;
        // The Post monitor owns the same renderer while the floating monitor is hidden.
        if (!_postWorkspace || _shotPreviewOverlay.HasPreview) _stage.ReleaseShotPreviewResources();
        if (!_shotPreviewOverlay.IsDisposed) _shotPreviewOverlay.SetPreview(null);
    }

    // The worker only waits on the selected output and posts a bounded UI callback. Scene, GDI and
    // shared SVG resources are always read on the UI thread, after the current edit/frame handoff.
    private sealed class ShotPreviewDisplayClock : IDisposable
    {
        private readonly MainForm _owner;
        private readonly CancellationTokenSource _cancellation = new();
        private readonly PlaybackUiTickGate _gate = new();
        private readonly IntPtr _window;
        private readonly Action _tick;
        private readonly Task _worker;
        private string _displayName;
        private int _stopped;
        private bool _captureFailureLogged;
        private long _displayIntervalTicks = Stopwatch.Frequency / 60;
        private long _lastTickFinishedAt;
        private long _earliestNextTickAt;

        public ShotPreviewDisplayClock(MainForm owner, IntPtr window, int generation, string displayName)
        {
            _owner = owner;
            _window = window;
            Generation = generation;
            _displayName = displayName;
            _tick = Capture;
            _worker = Task.Factory.StartNew(Run, CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        public int Generation { get; }
        public double DisplayRefreshHz => (double)Stopwatch.Frequency / Interlocked.Read(ref _displayIntervalTicks);

        public void RunReservedTick()
        {
            if (_gate.IsReserved) _gate.ExecuteReserved(_tick);
        }

        // A newly installed composition needs more work than a camera-only sample.
        // Queue it as soon as the playhead is painted, sharing the display clock's
        // single pending callback and its backpressure after a slow capture.
        public void RequestCompositionTick()
        {
            if (Stopwatch.GetTimestamp() >= Interlocked.Read(ref _earliestNextTickAt)) PostTick();
        }

        private void PostTick()
        {
            if (Volatile.Read(ref _stopped) != 0 || !_gate.TryReserve()) return;
            if (!PostWorkbenchMessage(_window, WmShotPreviewTick, (IntPtr)Generation, IntPtr.Zero))
                _gate.CancelReservation();
        }

        public string DisplayName
        {
            get => Volatile.Read(ref _displayName);
            set => Volatile.Write(ref _displayName, value);
        }

        public void Capture()
        {
            var startedAt = Stopwatch.GetTimestamp();
            try { TickCore(); }
            finally
            {
                var finishedAt = Stopwatch.GetTimestamp();
                Interlocked.Exchange(ref _lastTickFinishedAt, finishedAt);
                var captureTicks = finishedAt - startedAt;
                var delayTicks = captureTicks;
                if (_owner._stage.ShotPreviewDrivesPlayback)
                {
                    var intervalTicks = Interlocked.Read(ref _displayIntervalTicks);
                    if (_owner._playing && _owner.ActiveScene()?.FindShot(_owner._activeShotId) is { } shot)
                    {
                        var sampleTicks = (long)(Stopwatch.Frequency * PlaybackFrameStepSeconds(shot.PlaybackFps));
                        intervalTicks = Math.Max(intervalTicks, sampleTicks);
                    }
                    // A monitor capture can span multiple refreshes and still finish
                    // within one camera sample on a high-refresh display.
                    delayTicks = Math.Max(0, captureTicks - intervalTicks);
                }
                Interlocked.Exchange(ref _earliestNextTickAt, finishedAt + delayTicks);
            }
        }

        private void TickCore()
        {
            if (Volatile.Read(ref _stopped) != 0 || !ReferenceEquals(_owner._shotPreviewDisplayClock, this)) return;
            _owner.UpdateShotPreviewScheduler();
            if (!ReferenceEquals(_owner._shotPreviewDisplayClock, this)) return;
            try
            {
                _owner.RenderShotPreviewFrame();
                _captureFailureLogged = false;
            }
            catch (Exception ex)
            {
                if (!_captureFailureLogged) AppLog.Error("Shot preview capture failed", ex);
                _captureFailureLogged = true;
                _owner._shotPreviewFrameKey = null;
                _owner._stage.ReleaseShotPreviewResources();
                _owner._shotPreviewOverlay.SetPreview(null);
                _owner._stage.ExpandedShotPreviewVisible = false;
            }
        }

        private void Run()
        {
            IDXGIOutput? output = null;
            var boundDisplay = "";
            var retryAt = 0L;
            var fallbackMilliseconds = 1000d / 60d;
            var nextFallbackAt = Stopwatch.GetTimestamp();
            try
            {
                while (!_cancellation.IsCancellationRequested)
                {
                    var display = DisplayName;
                    if (display != boundDisplay || output is null && Stopwatch.GetTimestamp() >= retryAt)
                    {
                        output?.Dispose();
                        output = null;
                        boundDisplay = display;
                        try { output = FindOutput(display); }
                        catch (Exception ex) { AppLog.Warn($"Shot preview display clock unavailable: {ex.Message}"); }
                        fallbackMilliseconds = GetFallbackInterval(display);
                        Interlocked.Exchange(ref _displayIntervalTicks,
                            Math.Max(1L, (long)(Stopwatch.Frequency * fallbackMilliseconds / 1000d)));
                        nextFallbackAt = Stopwatch.GetTimestamp();
                        retryAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
                    }

                    if (output is not null)
                    {
                        try { output.WaitForVBlank(); }
                        catch (Exception ex)
                        {
                            AppLog.Warn($"Shot preview display wait failed: {ex.Message}");
                            output.Dispose();
                            output = null;
                            retryAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
                            nextFallbackAt = Stopwatch.GetTimestamp();
                            continue;
                        }
                    }
                    // A hardware pulse near the expected deadline supplies the cadence.
                    // Applying the fallback delay to that pulse can miss the next vblank.
                    // An inactive output may return immediately, so still pace early returns.
                    var now = Stopwatch.GetTimestamp();
                    var interval = Interlocked.Read(ref _displayIntervalTicks);
                    var hardwarePulse = output is not null && now >= nextFallbackAt - interval / 4;
                    var pulseAt = hardwarePulse ? now : Math.Max(nextFallbackAt, now);
                    nextFallbackAt = pulseAt + interval;
                    var afterUiTick = Interlocked.Read(ref _lastTickFinishedAt)
                        + Math.Max(1L, Stopwatch.Frequency / 1000);
                    var nextPostAt = Math.Max(Math.Max(pulseAt, afterUiTick),
                        Interlocked.Read(ref _earliestNextTickAt));
                    var wait = (int)Math.Ceiling((nextPostAt - now) * 1000d / Stopwatch.Frequency);
                    if (wait > 0 && _cancellation.Token.WaitHandle.WaitOne(wait)) break;

                    PostTick();
                }
            }
            finally { output?.Dispose(); }
        }

        private static IDXGIOutput? FindOutput(string display)
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for (uint adapterIndex = 0; factory.EnumAdapters1(adapterIndex, out var adapter).Success; adapterIndex++)
            {
                using (adapter)
                {
                    for (uint outputIndex = 0; adapter.EnumOutputs(outputIndex, out var output).Success; outputIndex++)
                    {
                        try
                        {
                            if (output.Description.AttachedToDesktop && output.Description.DeviceName == display)
                                return output;
                        }
                        catch { output.Dispose(); throw; }
                        output.Dispose();
                    }
                }
            }
            return null;
        }

        private static double GetFallbackInterval(string display)
        {
            var dc = CreateDC("DISPLAY", display, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return 1000d / 60d;
            try
            {
                var hertz = GetDeviceCaps(dc, 116); // VREFRESH; 0/1 mean the default/unknown rate.
                return 1000d / (hertz > 1 ? hertz : 60);
            }
            finally { DeleteDC(dc); }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
            _cancellation.Cancel();
            _ = _worker.ContinueWith(_ => _cancellation.Dispose(), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDC(string driver, string device, string? output, IntPtr initData);
        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr dc, int index);
        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteDC(IntPtr dc);
    }
}
