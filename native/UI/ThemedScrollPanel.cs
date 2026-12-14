using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

/// <summary>
/// A compact vertical scroll host that follows the workbench palette without
/// relying on the operating system's non-client scrollbar rendering.
/// </summary>
internal sealed class ThemedScrollPanel : UserControl
{
    private const int RevealDurationMilliseconds = 280;
    private const int WsExComposited = 0x02000000;
    // Allow for message dispatch within a 16.7 ms frame at 60 Hz.
    private const int ScrollFrameIntervalMilliseconds = 14;
    private const int ScrollFrameMessage = 0x8000 + 0x26;
    private const uint TimePeriodic = 0x0001;
    private const uint TimeKillSynchronous = 0x0100;
    internal const int ScrollTrackWidth = 6;
    private const int ScrollRailInset = 3;
    private const int MinimumThumbHeight = 28;
    private const int ScrollLineHeight = 28;
    private const int WheelLineHeight = 10;

    private readonly Panel _viewport = new();
    private readonly Panel _content = new();
    private bool _updatingLayout;
    private bool _scrollBarHovered;
    private bool _draggingThumb;
    private int _scrollOffset;
    private int _dragOffset;
    private System.Windows.Forms.Timer? _wheelTimer;
    private ScrollTimerCallback? _scrollTimerCallback;
    private uint _scrollTimerId;
    private nint _scrollTimerWindow;
    private nint _scrollTimerGeneration;
    private int _scrollFramePending;
    private double _wheelTarget;
    private double _wheelAnimatedOffset;
    private long _lastWheelTick;
    private long _revealStarted;
    private int _revealStartOffset;
    private bool _layingOutSection;
    private int _pointerFocusDepth;

    public ThemedScrollPanel()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint,
            true);
        AccessibleRole = AccessibleRole.Pane;
        AccessibleName = "Scrollable inspector";
        AccessibleDescription = "Scrollable inspector content";
        BackColor = Theme.Panel;
        TabStop = false;

        _viewport.BackColor = Theme.Panel;
        _viewport.TabStop = false;
        _viewport.MouseWheel += ContentMouseWheel;
        _viewport.Controls.Add(_content);
        Controls.Add(_viewport);

        _content.BackColor = Theme.Panel;
        _content.TabStop = false;
        _content.ControlAdded += ContentControlAdded;
        _content.ControlRemoved += ContentControlRemoved;
        _content.Layout += (_, _) => UpdateScrollMetrics();
        _content.MouseWheel += ContentMouseWheel;
        // The panel itself can hold focus (programmatic Focus), so it must also react.
        MouseWheel += ContentMouseWheel;
    }

    private bool _showScrollBar = true;
    public bool ShowScrollBar
    {
        get => _showScrollBar;
        set
        {
            if (_showScrollBar == value) return;
            _showScrollBar = value;
            _draggingThumb = false;
            Capture = false;
            UpdateScrollMetrics();
            Invalidate();
        }
    }

    /// <summary>
    /// Opt-in: lets a host park focus on the panel itself. TabStop stays false, so the
    /// panel never joins tab navigation, but wheel input routed to the focused control
    /// stays inside the scroll host instead of escaping to an outer panel.
    /// </summary>
    public bool ContentFocusable
    {
        get => GetStyle(ControlStyles.Selectable);
        set => SetStyle(ControlStyles.Selectable, value);
    }

    public Panel Content => _content;

    internal bool IsInspectorPage { get; init; }
    internal bool UseDocumentScrollBar { get; init; }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            // The section background, native editors and moving siblings have separate HWNDs.
            // Composite the visible inspector page so an intermediate erase cannot reach the screen.
            if (IsInspectorPage) parameters.ExStyle |= WsExComposited;
            return parameters;
        }
    }

    private int TrackInset => IsInspectorPage ? 0 : ScrollRailInset;
    private int TrackWidth => UseDocumentScrollBar ? LogicalToDeviceUnits(11) : ScrollTrackWidth;
    private int ScrollRailWidth => TrackWidth + 2 * TrackInset;
    public int ContentViewportWidth => Math.Max(0, ClientSize.Width - (ShowScrollBar ? ScrollRailWidth : 0));

    public bool ScrollOverClosedSelectors { get; set; }
    public bool AnimateFocusScroll { get; set; }

    public Padding ContentPadding
    {
        get => _content.Padding;
        set
        {
            if (_content.Padding == value) return;
            _content.Padding = value;
            UpdateScrollMetrics();
        }
    }

    public int ScrollPosition => _scrollOffset;

    private int _contentLayoutDepth;
    private bool _contentMetricsPending;

    public void SuspendContentLayout()
    {
        _contentLayoutDepth++;
        _content.SuspendLayout();
    }

    public void ResumeContentLayout(bool performLayout)
    {
        _content.ResumeLayout(performLayout: false);
        _contentLayoutDepth--;
        if (performLayout || _contentMetricsPending) UpdateScrollMetrics();
    }

    public void RestoreScrollPosition(int position)
    {
        UpdateScrollMetrics();
        SetScrollPosition(position);
    }

    internal void FocusContentFromPointer(Control control)
    {
        // Let a section collapse finish returning to the new scroll range.
        if (_scrollOffset <= MaximumScroll) CancelWheelScroll();
        _pointerFocusDepth++;
        try { control.Focus(); }
        finally { _pointerFocusDepth--; }
    }

    public void LayoutSectionChange(Control heading, int openingHeight, Action layout)
    {
        CancelWheelScroll();
        _layingOutSection = true;
        SuspendContentLayout();
        try
        {
            layout();
        }
        finally
        {
            try { ResumeContentLayout(performLayout: true); }
            finally { _layingOutSection = false; }
        }

        var position = _scrollOffset;
        if (openingHeight > 0 && heading.Visible && heading.IsHandleCreated && _viewport.IsHandleCreated)
        {
            var top = _viewport.PointToClient(heading.PointToScreen(Point.Empty)).Y;
            var height = Math.Min(openingHeight, _viewport.ClientSize.Height);
            position += top < 0 ? top : Math.Max(0, top + height - _viewport.ClientSize.Height);
        }
        AnimateScrollTo(position, expanding: openingHeight > 0);
    }

    private void AnimateScrollTo(int position, bool expanding = false)
    {
        // The new rows may not contribute to MaximumScroll until the next layout frame.
        var target = expanding ? Math.Max(0, position) : Math.Clamp(position, 0, MaximumScroll);
        if (!Visible || !IsHandleCreated || !UiMotion.AnimationsEnabled || target == _scrollOffset)
        {
            SetScrollPosition(target);
            return;
        }

        _wheelTarget = target;
        _revealStartOffset = _scrollOffset;
        _revealStarted = Stopwatch.GetTimestamp();
        StartScrollTimer();
    }

    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        _viewport.BackColor = BackColor;
        _content.BackColor = BackColor;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        UpdateScrollMetrics();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) UpdateScrollMetrics();
        else CancelWheelScroll();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        CancelWheelScroll();
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != ScrollFrameMessage)
        {
            base.WndProc(ref m);
            return;
        }

        if (_scrollTimerId == 0 || m.WParam != _scrollTimerGeneration) return;
        Interlocked.Exchange(ref _scrollFramePending, 0);
        AnimateWheelScroll();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!ShowScrollBar || MaximumScroll <= 0) return;

        var track = ScrollTrackBounds();
        var thumb = ScrollThumbBounds(track);
        if (UseDocumentScrollBar)
        {
            using var brush = new SolidBrush(_draggingThumb || _scrollBarHovered ? Theme.Accent : Theme.BorderHover);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var center = track.Left + track.Width / 2;
            var inset = track.Top / 4;
            var baseline = track.Top - inset;
            using var arrow = new SolidBrush(Theme.Muted);
            e.Graphics.FillPolygon(arrow, new Point[] { new(center, inset), new(track.Left, baseline), new(track.Right, baseline) });
            e.Graphics.FillPolygon(arrow, new Point[] { new(center, Height - inset), new(track.Left, Height - baseline), new(track.Right, Height - baseline) });
            var diameter = Math.Min(thumb.Width, thumb.Height);
            if (diameter <= 0) return;
            e.Graphics.FillEllipse(brush, thumb.X, thumb.Y, thumb.Width, diameter);
            e.Graphics.FillRectangle(brush, thumb.X, thumb.Y + diameter / 2, thumb.Width, thumb.Height - diameter);
            e.Graphics.FillEllipse(brush, thumb.X, thumb.Bottom - diameter, thumb.Width, diameter);
            return;
        }
        using var trackBrush = new SolidBrush(Theme.Field);
        using var thumbBrush = new SolidBrush(
            _draggingThumb ? Theme.Accent : _scrollBarHovered ? Theme.BorderHover : Theme.PanelHover);
        e.Graphics.FillRectangle(trackBrush, track);
        e.Graphics.FillRectangle(thumbBrush, thumb);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!ShowScrollBar || e.Button != MouseButtons.Left || MaximumScroll <= 0) return;

        var track = ScrollTrackBounds();
        if (UseDocumentScrollBar && e.X >= ClientSize.Width - ScrollRailWidth && (e.Y < track.Top || e.Y >= track.Bottom))
        {
            SetScrollPosition(_scrollOffset + (e.Y < track.Top ? -ScrollLineHeight : ScrollLineHeight));
            return;
        }
        if (!track.Contains(e.Location)) return;
        CancelWheelScroll();

        var thumb = ScrollThumbBounds(track);
        if (thumb.Contains(e.Location))
        {
            _draggingThumb = true;
            _dragOffset = e.Y - thumb.Top;
            Capture = true;
        }
        else
        {
            var page = Math.Max(ScrollLineHeight, _viewport.ClientSize.Height - ScrollLineHeight);
            SetScrollPosition(_scrollOffset + (e.Y < thumb.Top ? -page : page));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var track = ScrollTrackBounds();
        var hovered = ShowScrollBar && MaximumScroll > 0 && track.Contains(e.Location);
        if (_scrollBarHovered != hovered)
        {
            _scrollBarHovered = hovered;
            Invalidate(track);
        }

        if (!_draggingThumb) return;
        var thumb = ScrollThumbBounds(track);
        var travel = track.Height - thumb.Height;
        if (travel <= 0) return;
        var thumbTop = Math.Clamp(e.Y - _dragOffset, track.Top, track.Bottom - thumb.Height);
        var ratio = (thumbTop - track.Top) / (double)travel;
        SetScrollPosition((int)Math.Round(ratio * MaximumScroll));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        EndThumbDrag();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) EndThumbDrag();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_draggingThumb || !_scrollBarHovered) return;
        _scrollBarHovered = false;
        Invalidate(ScrollTrackBounds());
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var page = Math.Max(ScrollLineHeight, _viewport.ClientSize.Height - ScrollLineHeight);
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Up:
                SetScrollPosition(_scrollOffset - ScrollLineHeight);
                return true;
            case Keys.Down:
                SetScrollPosition(_scrollOffset + ScrollLineHeight);
                return true;
            case Keys.PageUp:
                SetScrollPosition(_scrollOffset - page);
                return true;
            case Keys.PageDown:
                SetScrollPosition(_scrollOffset + page);
                return true;
            case Keys.Home:
                SetScrollPosition(0);
                return true;
            case Keys.End:
                SetScrollPosition(MaximumScroll);
                return true;
            default:
                return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    // Owner-drawn lists can exceed the Win32 child window height limit. Keep their
    // surface viewport-sized and let the owner paint the rows at ScrollPosition.
    private int? _virtualHeight;
    internal event Action? VirtualScrollChanged;
    internal void SetVirtualHeight(int height)
    {
        if (_virtualHeight == height) return;
        _virtualHeight = height;
        SetScrollPosition(_scrollOffset);
        Invalidate();
    }

    private int MaximumScroll => Math.Max(0, (_virtualHeight ?? _content.Height) - _viewport.ClientSize.Height);

    private void ContentControlAdded(object? sender, ControlEventArgs e)
    {
        if (e.Control is { } control)
        {
            AttachMouseWheelHandler(control);
            control.SizeChanged += ContentGeometryChanged;
            control.VisibleChanged += ContentGeometryChanged;
            control.MarginChanged += ContentGeometryChanged;
        }
        UpdateScrollMetrics();
    }

    private void ContentControlRemoved(object? sender, ControlEventArgs e)
    {
        if (e.Control is { } control)
        {
            DetachMouseWheelHandler(control);
            control.SizeChanged -= ContentGeometryChanged;
            control.VisibleChanged -= ContentGeometryChanged;
            control.MarginChanged -= ContentGeometryChanged;
        }
        UpdateScrollMetrics();
    }

    private void ContentGeometryChanged(object? sender, EventArgs e) => UpdateScrollMetrics();

    private void AttachMouseWheelHandler(Control control)
    {
        control.MouseWheel += ContentMouseWheel;
        control.Enter += EnsureFocusedControlVisible;
        control.ControlAdded += DescendantControlAdded;
        control.ControlRemoved += DescendantControlRemoved;
        foreach (Control child in control.Controls) AttachMouseWheelHandler(child);
    }

    private void DetachMouseWheelHandler(Control control)
    {
        control.MouseWheel -= ContentMouseWheel;
        control.Enter -= EnsureFocusedControlVisible;
        control.ControlAdded -= DescendantControlAdded;
        control.ControlRemoved -= DescendantControlRemoved;
        foreach (Control child in control.Controls) DetachMouseWheelHandler(child);
    }

    private void DescendantControlAdded(object? sender, ControlEventArgs e)
    {
        if (e.Control is { } control) AttachMouseWheelHandler(control);
    }

    private void EnsureFocusedControlVisible(object? sender, EventArgs e)
    {
        if (_layingOutSection || _pointerFocusDepth > 0 || sender is not Control { Visible: true } control || !control.CanSelect
            || control.Height > _viewport.Height || !IsHandleCreated || !control.IsHandleCreated) return;
        var bounds = _viewport.RectangleToClient(control.RectangleToScreen(control.ClientRectangle));
        var position = _scrollOffset;
        if (bounds.Top < 0) position += bounds.Top - 8;
        else if (bounds.Bottom > _viewport.Height) position += bounds.Bottom - _viewport.Height + 8;
        if (position == _scrollOffset) return;
        if (AnimateFocusScroll) AnimateScrollTo(position);
        else SetScrollPosition(position);
    }

    private void DescendantControlRemoved(object? sender, ControlEventArgs e)
    {
        if (e.Control is { } control) DetachMouseWheelHandler(control);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelWheelScroll();
            _wheelTimer?.Dispose();
            _wheelTimer = null;
            foreach (Control child in _content.Controls)
            {
                DetachMouseWheelHandler(child);
                child.SizeChanged -= ContentGeometryChanged;
                child.VisibleChanged -= ContentGeometryChanged;
                child.MarginChanged -= ContentGeometryChanged;
            }
        }
        base.Dispose(disposing);
    }

    private void ContentMouseWheel(object? sender, MouseEventArgs e)
    {
        if (e is HandledMouseEventArgs { Handled: true }) return;
        if (sender is ComboBox combo)
        {
            if (!ScrollOverClosedSelectors || combo.DroppedDown || combo.DropDownStyle != ComboBoxStyle.DropDownList) return;
            if (e is HandledMouseEventArgs selectorWheel) selectorWheel.Handled = true;
        }
        if (sender is TextBoxBase or NumericUpDown or ListBox or ListView or TreeView) return;
        if (e.Delta == 0 || (MaximumScroll <= 0 && _scrollOffset == 0)) return;

        ScrollWheel(e.Delta);
        // Stop the gesture here: letting it bubble would scroll an outer scroll panel
        // at the same time and the wheel would appear to move the wrong list.
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
    }

    /// <summary>Scrolls by one wheel gesture. Hosts call this to forward wheel input
    /// that lands on controls outside this panel (e.g. overlay buttons).</summary>
    public void ScrollWheel(int delta)
    {
        if (delta == 0 || _draggingThumb || (MaximumScroll <= 0 && _scrollOffset == 0)) return;
        var lines = SystemInformation.MouseWheelScrollLines;
        if (lines == 0) return;
        if (_revealStarted != 0) CancelWheelScroll();
        var amount = lines == -1
            ? Math.Max(ScrollLineHeight, _viewport.ClientSize.Height - ScrollLineHeight)
            : lines * WheelLineHeight * (DeviceDpi / 96d);
        _wheelTarget = Math.Clamp(
            _wheelTarget - delta / (double)SystemInformation.MouseWheelScrollDelta * amount, 0, MaximumScroll);
        var target = (int)Math.Round(_wheelTarget);
        if (!UiMotion.AnimationsEnabled || !Visible || !IsHandleCreated || target == _scrollOffset)
        {
            StopScrollTimer();
            ApplyScrollPosition(target);
            return;
        }

        if (ScrollTimerRunning) return;
        _wheelAnimatedOffset = _scrollOffset;
        _lastWheelTick = Stopwatch.GetTimestamp();
        StartScrollTimer();
    }

    private void StartScrollTimer()
    {
        if (ScrollTimerRunning) return;
        _scrollTimerWindow = Handle;
        _scrollTimerGeneration++;
        _scrollTimerCallback ??= QueueScrollFrame;
        _scrollTimerId = timeSetEvent(ScrollFrameIntervalMilliseconds, 1, _scrollTimerCallback,
            _scrollTimerGeneration, TimePeriodic | TimeKillSynchronous);
        if (_scrollTimerId != 0) return;

        if (_wheelTimer is null)
        {
            _wheelTimer = new System.Windows.Forms.Timer { Interval = ScrollFrameIntervalMilliseconds };
            _wheelTimer.Tick += (_, _) => AnimateWheelScroll();
        }
        _wheelTimer.Start();
    }

    private bool ScrollTimerRunning => _scrollTimerId != 0 || _wheelTimer is { Enabled: true };

    private void QueueScrollFrame(uint timerId, uint message, nint generation, nint param1, nint param2)
    {
        // Keep at most one frame queued when the UI thread is busy. The next frame uses elapsed time.
        if (Interlocked.Exchange(ref _scrollFramePending, 1) != 0) return;
        if (!PostMessage(_scrollTimerWindow, ScrollFrameMessage, generation, 0))
            Interlocked.Exchange(ref _scrollFramePending, 0);
    }

    private void AnimateWheelScroll()
    {
        var target = (int)Math.Round(_wheelTarget);
        if (_revealStarted != 0)
        {
            var progress = Math.Min(1, Stopwatch.GetElapsedTime(_revealStarted).TotalMilliseconds / RevealDurationMilliseconds);
            var animationsEnabled = UiMotion.AnimationsEnabled;
            var eased = progress * progress * (3 - 2 * progress);
            var offset = !animationsEnabled ? target :
                (int)Math.Round(_revealStartOffset + (target - _revealStartOffset) * eased);
            ApplyScrollPosition(Math.Min(offset, MaximumScroll));
            if (progress >= 1 || !animationsEnabled) CancelWheelScroll();
            return;
        }
        var timeScale = UiMotion.GetTimeScale(ref _lastWheelTick, ScrollFrameIntervalMilliseconds);
        var blend = 1 - Math.Pow(0.5, timeScale);
        _wheelAnimatedOffset += (target - _wheelAnimatedOffset) * blend;
        if (Math.Abs(target - _wheelAnimatedOffset) < 0.5 || !UiMotion.AnimationsEnabled)
        {
            StopScrollTimer();
            ApplyScrollPosition(target);
            return;
        }

        ApplyScrollPosition((int)Math.Round(_wheelAnimatedOffset));
    }

    private void CancelWheelScroll()
    {
        _revealStarted = 0;
        StopScrollTimer();
        _wheelTarget = _scrollOffset;
    }

    private void StopScrollTimer()
    {
        _wheelTimer?.Stop();
        if (_scrollTimerId == 0) return;
        timeKillEvent(_scrollTimerId);
        _scrollTimerId = 0;
        Interlocked.Exchange(ref _scrollFramePending, 0);
    }

    private delegate void ScrollTimerCallback(uint timerId, uint message, nint generation, nint param1, nint param2);

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint timeSetEvent(uint delay, uint resolution, ScrollTimerCallback callback, nint user, uint flags);

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint timeKillEvent(uint timerId);

    [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    private void UpdateScrollMetrics()
    {
        if (_updatingLayout || IsDisposed) return;
        if (_contentLayoutDepth > 0)
        {
            _contentMetricsPending = true;
            return;
        }
        _contentMetricsPending = false;
        _updatingLayout = true;
        try
        {
            _viewport.Bounds = new Rectangle(0, 0, ContentViewportWidth, ClientSize.Height);
            var viewportSize = _viewport.ClientSize;
            if (viewportSize.Width <= 0 || viewportSize.Height <= 0) return;

            _content.Width = viewportSize.Width;
            var requiredHeight = RequiredContentHeight();
            _content.Height = Math.Max(viewportSize.Height, requiredHeight);
            _content.PerformLayout();

            // A layout pass can update an auto-sized child such as the material editor.
            var updatedRequiredHeight = Math.Max(viewportSize.Height, RequiredContentHeight());
            if (updatedRequiredHeight != _content.Height)
            {
                _content.Height = updatedRequiredHeight;
                _content.PerformLayout();
            }

            if (_revealStarted == 0) _wheelTarget = Math.Clamp(_wheelTarget, 0, MaximumScroll);
            // A collapse near the end can leave the current offset beyond the new
            // range. Keep the heading in place while animating back into range.
            if (!_layingOutSection && _revealStarted == 0 && !ScrollTimerRunning)
                ApplyScrollPosition(Math.Min(_scrollOffset, MaximumScroll), invalidate: false);
            Invalidate(ScrollTrackBounds());
        }
        finally
        {
            _updatingLayout = false;
        }
    }

    private int RequiredContentHeight()
    {
        var height = _content.Padding.Top + _content.Padding.Bottom;
        var absoluteBottom = _content.Padding.Top;
        var fillMinimumHeight = 0;
        foreach (Control child in _content.Controls)
        {
            if (!child.Visible) continue;
            if (child.Dock is DockStyle.Top or DockStyle.Bottom)
            {
                height += child.Height + child.Margin.Top + child.Margin.Bottom;
            }
            else if (child.Dock == DockStyle.None)
            {
                absoluteBottom = Math.Max(absoluteBottom, child.Bottom + child.Margin.Bottom);
            }
            else if (child.Dock == DockStyle.Fill)
            {
                fillMinimumHeight = Math.Max(
                    fillMinimumHeight,
                    child.MinimumSize.Height + child.Margin.Top + child.Margin.Bottom);
            }
        }

        return Math.Max(height + fillMinimumHeight, absoluteBottom + _content.Padding.Bottom);
    }

    private Rectangle ScrollTrackBounds()
    {
        var top = UseDocumentScrollBar ? LogicalToDeviceUnits(18) : ScrollRailInset;
        var height = Math.Max(0, ClientSize.Height - top * 2);
        return new Rectangle(ClientSize.Width - TrackWidth - TrackInset, top, TrackWidth, height);
    }

    private Rectangle ScrollThumbBounds(Rectangle track)
    {
        if (track.Height <= 0) return Rectangle.Empty;
        var contentHeight = Math.Max(1, _virtualHeight ?? _content.Height);
        var viewportHeight = Math.Max(1, _viewport.ClientSize.Height);
        var height = Math.Clamp(
            (int)Math.Round(track.Height * (viewportHeight / (double)contentHeight)),
            Math.Min(MinimumThumbHeight, track.Height),
            track.Height);
        var travel = track.Height - height;
        var top = MaximumScroll <= 0 || travel <= 0
            ? track.Top
            : track.Top + (int)Math.Round(travel * (Math.Min(_scrollOffset, MaximumScroll) / (double)MaximumScroll));
        return new Rectangle(track.Left, top, track.Width, height);
    }

    private void SetScrollPosition(int position)
    {
        ApplyScrollPosition(Math.Clamp(position, 0, MaximumScroll));
        CancelWheelScroll();
    }

    private void ApplyScrollPosition(int position, bool invalidate = true)
    {
        var changed = _scrollOffset != position;
        _scrollOffset = position;
        if (_virtualHeight.HasValue)
        {
            if (changed) VirtualScrollChanged?.Invoke();
        }
        else if (_content.Top != -position) _content.Top = -position;
        if (changed && invalidate && ShowScrollBar) Invalidate(ScrollTrackBounds());
    }

    private void EndThumbDrag()
    {
        if (!_draggingThumb) return;
        _draggingThumb = false;
        _dragOffset = 0;
        if (Capture) Capture = false;
        Invalidate(ScrollTrackBounds());
    }
}
