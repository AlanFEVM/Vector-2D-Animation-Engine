using System.Diagnostics;

namespace VectorAnimationEngine;

/// <summary>
/// 绘制与场景视图共用的滚轮缩放平滑层。
/// 滚轮是离散输入：每个刻度只产生一次事件，直接按事件改视图会让画面"一格一跳"，
/// 快速滚动时 WM_PAINT 还会被后续滚轮消息挤掉，表现为缩放与鼠标刻度同步的顿挫。
/// 这里把离散输入累积成目标缩放，再由独立的高刷新率帧循环逼近目标：
/// 帧循环一次只投递一个回调，因此不会抢占指针输入，也不需要等下一次滚轮消息。
/// </summary>
internal sealed partial class StageControl
{
    /// <summary>一整格滚轮（120）对应的缩放倍率。提高灵敏度即提高该值。</summary>
    internal const float WheelZoomStepBase = 1.25f;

    /// <summary>平面视图缩放下限，与 <see cref="ApplyZoomAt"/> 的钳制保持一致。</summary>
    internal const float MinimumZoom = 0.02f;

    /// <summary>平面视图缩放上限，与 <see cref="ApplyZoomAt"/> 的钳制保持一致。</summary>
    internal const float MaximumZoom = 64f;
    private const float MinimumReferenceZoom = 0.25f;
    private const float MaximumReferenceZoom = 8f;
    private const float MinimumReferenceDistance = 2000f;
    private const float MaximumReferenceDistance = 80000f;

    // 40 ms 时间常数：单格滚轮约 150 ms 走完 97% 的剩余距离，既能跟住连续滚轮，又消除了单格跳变。
    private const double SmoothZoomTimeConstantMilliseconds = 40;

    // 剩余对数距离低于 0.1% 时直接落到目标，避免指数尾部无限逼近导致帧循环停不下来。
    private const double SmoothZoomSettleLogTolerance = 0.001;

    // Leave scheduling headroom inside the 5 ms interaction budget. Only one
    // callback can be outstanding, including while a slow frame is presented.
    private long SmoothZoomFrameInterval => Math.Max(1, Stopwatch.Frequency /
        (_smoothZoomMode == SmoothZoomMode.Canvas && GpuAccelerationActive ? 300 : 144));

    private enum SmoothZoomMode { Canvas, ReferenceScale, ReferenceDistance }

    private bool _smoothZoomActive;
    private SmoothZoomMode _smoothZoomMode;
    private float _smoothZoomTarget = 1;
    private Point _smoothZoomAnchor;
    private bool _smoothZoomInteractivePreview = true;
    private long _smoothZoomLastTick;
    private System.Threading.Timer? _smoothZoomFrameTimer;
    private int _smoothZoomFramePosted;
    private long _smoothZoomNextFrameAt;
    private bool _smoothZoomTimerResolution;

    /// <summary>平滑缩放会话是否仍在逼近目标（回归与状态查询使用）。</summary>
    internal bool SmoothZoomActive => _smoothZoomActive;

    /// <summary>
    /// 滚轮缩放：把离散滚轮输入累积成目标缩放，并按帧率平滑逼近。
    /// 返回时视图已经推进了第一小步，因此手感与原来的即时缩放一致，但不会再出现整格跳变。
    /// </summary>
    public void ZoomAtSmooth(Point screen, float factor, bool interactivePreview = true)
    {
        if (!float.IsFinite(factor) || factor <= 0) return;
        if (!IsHandleCreated || IsDisposed || Disposing || _disposingResources)
        {
            // 没有可呈现的窗口句柄时没有帧循环可用，退回即时缩放，避免输入被静默丢弃。
            ZoomAt(screen, factor, interactivePreview);
            return;
        }

        _smoothZoomAnchor = screen;
        _smoothZoomInteractivePreview = interactivePreview;
        QueueSmoothZoom(factor, SmoothZoomMode.Canvas);
    }

    internal void ScrollReferenceCamera(float wheelDelta, bool zoomOnly)
    {
        if (!float.IsFinite(wheelDelta) || wheelDelta == 0 || ShotWorkspacePreviewActive) return;
        var dolly = !zoomOnly && UsesPerspectiveDolly;
        var factor = MathF.Pow(dolly ? ReferenceWheelDollyBase : 1f / ReferenceWheelDollyBase, wheelDelta / 120f);
        if (!float.IsFinite(factor) || factor <= 0) return;
        if (!IsHandleCreated || IsDisposed || Disposing || _disposingResources)
        {
            if (dolly) DollyReferenceCamera(wheelDelta);
            else ZoomReferenceCamera(factor);
            return;
        }

        CompleteReferenceCameraTransitionForDirectInput();
        QueueSmoothZoom(factor, dolly ? SmoothZoomMode.ReferenceDistance : SmoothZoomMode.ReferenceScale);
    }

    private void QueueSmoothZoom(float factor, SmoothZoomMode mode)
    {
        if (_smoothZoomActive && _smoothZoomMode != mode) CancelSmoothZoom();
        _smoothZoomMode = mode;
        var current = SmoothZoomValue;
        var previousTarget = _smoothZoomActive ? _smoothZoomTarget : current;
        var (minimum, maximum) = mode switch
        {
            SmoothZoomMode.ReferenceScale => (MinimumReferenceZoom, MaximumReferenceZoom),
            SmoothZoomMode.ReferenceDistance => (MinimumReferenceDistance, MaximumReferenceDistance),
            _ => (MinimumZoom, MaximumZoom)
        };
        var target = (float)Math.Clamp((double)previousTarget * factor, minimum, maximum);
        if (!_smoothZoomActive)
        {
            // 已在缩放上下限：视图不会变化，不必开启帧循环。
            if (target == current) return;
            _smoothZoomActive = true;
            _smoothZoomTarget = target;
            _smoothZoomLastTick = Stopwatch.GetTimestamp() - SmoothZoomFrameInterval;
            StartSmoothZoomFrames();
        }
        else if (target == _smoothZoomTarget)
        {
            return;
        }
        else
        {
            _smoothZoomTarget = target;
        }

        AdvanceSmoothZoomFrame(Stopwatch.GetTimestamp());
    }

    /// <summary>取消平滑缩放并保留当前画面（程序化缩放与视图替换时调用）。</summary>
    internal void CancelSmoothZoom()
    {
        if (_smoothZoomFrameTimer is null && !_smoothZoomActive && !_smoothZoomTimerResolution) return;
        StopSmoothZoomFrames();
        _smoothZoomActive = false;
    }

    private float SmoothZoomValue => _smoothZoomMode switch
    {
        SmoothZoomMode.ReferenceScale => ReferenceZoomScale,
        SmoothZoomMode.ReferenceDistance => ReferenceDistance,
        _ => Zoom
    };

    private void ApplySmoothZoomValue(float value)
    {
        if (_smoothZoomMode == SmoothZoomMode.Canvas)
            ApplyZoomAt(_smoothZoomAnchor, value, _smoothZoomInteractivePreview);
        else
            ApplyReferenceZoom(value, dolly: _smoothZoomMode == SmoothZoomMode.ReferenceDistance);
    }

    private void AdvanceSmoothZoomFrame(long now)
    {
        if (!_smoothZoomActive) return;
        var elapsed = Stopwatch.GetElapsedTime(_smoothZoomLastTick, now).TotalMilliseconds;
        _smoothZoomLastTick = now;
        if (elapsed <= 0) elapsed = SmoothZoomFrameInterval * 1000d / Stopwatch.Frequency;
        else if (elapsed > 250) elapsed = 250;

        var current = SmoothZoomValue;
        var target = _smoothZoomTarget;
        if (!(current > 0) || !float.IsFinite(target) || target <= 0)
        {
            CancelSmoothZoom();
            return;
        }

        // 在对数空间插值：任意缩放级别下每帧的视觉推进量一致，不会在低缩放下发飘、高缩放下发黏。
        var remaining = Math.Log(target / (double)current);
        if (Math.Abs(remaining) <= SmoothZoomSettleLogTolerance)
        {
            // A wheel reversal may follow immediately. Keep the existing 1 ms clock
            // through the camera's navigation burst, then release it at preview idle.
            StopSmoothZoomFrames(keepResolution: _referenceNavigationPreviewActive && _zoomLodPreviewTimer.Enabled);
            _smoothZoomActive = false;
            ApplySmoothZoomValue(target);
            return;
        }

        var progress = 1d - Math.Exp(-elapsed / SmoothZoomTimeConstantMilliseconds);
        var next = (float)(target * Math.Exp(-remaining * (1d - progress)));
        ApplySmoothZoomValue(next);
    }

    private void StartSmoothZoomFrames()
    {
        if (_smoothZoomFrameTimer is not null) return;
        // 1 ms 定时器精度，避免系统默认粒度限制连续缩放。
        if (!_smoothZoomTimerResolution) _smoothZoomTimerResolution = BeginSceneRefreshTimerResolution(1) == 0;
        var interval = SmoothZoomFrameInterval;
        Volatile.Write(ref _smoothZoomNextFrameAt, Stopwatch.GetTimestamp() + interval);
        _smoothZoomFrameTimer = new System.Threading.Timer(_ =>
        {
            var now = Stopwatch.GetTimestamp();
            if (now < Volatile.Read(ref _smoothZoomNextFrameAt)
                || Interlocked.CompareExchange(ref _smoothZoomFramePosted, 1, 0) != 0) return;
            Volatile.Write(ref _smoothZoomNextFrameAt, now + interval);
            try { BeginInvoke((Action)PresentSmoothZoomFrame); }
            catch (InvalidOperationException) { Interlocked.Exchange(ref _smoothZoomFramePosted, 0); }
        }, null, 1, 1);
    }

    private void PresentSmoothZoomFrame()
    {
        try
        {
            if (_smoothZoomFrameTimer is null || _disposingResources || IsDisposed || Disposing
                || !IsHandleCreated || !Visible || !_smoothZoomActive
                || _smoothZoomMode != SmoothZoomMode.Canvas && (!UsesReferenceProjection || ShotWorkspacePreviewActive)
                || _smoothZoomMode == SmoothZoomMode.ReferenceDistance && !UsesPerspectiveDolly)
            {
                CancelSmoothZoom();
                return;
            }

            AdvanceSmoothZoomFrame(Stopwatch.GetTimestamp());
            // 平滑帧由定时器驱动而不是 WM_PAINT，必须同步呈现：否则下一次滚轮消息会把这一帧挤掉。
            if (!_paintInProgress) Update();
        }
        finally { Interlocked.Exchange(ref _smoothZoomFramePosted, 0); }
    }

    private void StopSmoothZoomFrames(bool keepResolution = false)
    {
        Interlocked.Exchange(ref _smoothZoomFrameTimer, null)?.Dispose();
        Interlocked.Exchange(ref _smoothZoomFramePosted, 0);
        if (!keepResolution) ReleaseSmoothZoomResolution();
    }

    private void ReleaseSmoothZoomResolution()
    {
        if (!_smoothZoomTimerResolution) return;
        _smoothZoomTimerResolution = false;
        EndSceneRefreshTimerResolution(1);
    }
}
