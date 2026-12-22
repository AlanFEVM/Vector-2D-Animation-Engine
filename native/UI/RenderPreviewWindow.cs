using System.Diagnostics;

namespace VectorAnimationEngine;

internal sealed class RenderPreviewWindow : Form
{
    private readonly AnimationExportSettings _settings;
    private Func<int, Task<Bitmap>>? _read;
    private readonly Icon _film = new(typeof(RenderPreviewWindow), "Player.ico");
    private readonly Bitmap _filmArtwork;
    private readonly Label _status = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Text,
        BackColor = Theme.Panel, Font = Theme.UiFont(11, FontStyle.Bold), AccessibleRole = AccessibleRole.StatusBar,
        Text = UiLocalization.T("Preparing animation…")
    };
    private int _completed;
    private bool _startOnRestore;
    private readonly PreviewFrameView _image = new() { Dock = DockStyle.Fill };
    private readonly ModernSlider _seek = new()
    {
        Dock = DockStyle.Fill, TickFrequency = 0, OnInspectorSection = true, Margin = new Padding(8, 0, 8, 0)
    };
    private readonly SvgToggleButton _loop = new(SvgIconKind.TimelineLoop, UiLocalization.T("Loop"))
        { IconOnly = true, IconSize = 22, ShowCheckedBackground = true, Checked = true, Margin = Padding.Empty };
    private readonly SvgToggleButton _play = new(SvgIconKind.TimelinePlay, UiLocalization.T("Play preview"))
        { IconOnly = true, IconSize = 22, ShowCheckedBackground = true, AutoCheck = false, Margin = Padding.Empty };
    private readonly AnimatedToolTip _tip = new();
    private readonly WindowChromeButton _minimize = new(WindowChromeButtonKind.Minimize);
    private readonly WindowChromeButton _maximize = new(WindowChromeButtonKind.Maximize);
    private readonly WindowChromeButton _close = new(WindowChromeButtonKind.Close);
    private readonly Font _titleFont = Theme.UiFont(10, FontStyle.Bold);
    private readonly string _details;
    private bool _fullScreen;
    private readonly Label _counter = Readout(102, Theme.Text);
    private readonly Label _measured = Readout(140, Theme.ReadableText(Theme.Top, Theme.Accent));
    private bool _updatingSeek;
    private readonly TableLayoutPanel _bar = new()
    {
        Dock = DockStyle.Bottom, Height = Theme.ControlHeight + 16,
        BackColor = Theme.Top, Padding = new Padding(12, 8, 12, 8), ColumnCount = 7, RowCount = 1,
        AccessibleRole = AccessibleRole.ToolBar
    };
    private readonly System.Threading.Timer _timer;
    private bool _ticking;
    private bool _highResolution;
    private int _posted;
    private readonly Stopwatch _clock = new();
    private readonly DubbingAudioPlayer _audio = new();
    private byte[]? _mix;
    private int _anchor;
    private int _shown = -1;
    private int _lastPainted = -1;
    private long _measurementStart;
    private int _paintCount;
    private int _pendingFrame;
    private Task<Bitmap>? _pending;
    private bool _playing;
    private Rectangle _windowBounds;
    private FormWindowState _windowState;

    internal static byte[]? Mix(DubbingTimeline? dubbing, AnimationExportSettings settings, CancellationToken token)
    {
        if (dubbing is null) return null;
        var start = DubbingTimeline.FrameSample(settings.FirstFrame, settings.TimelineFps);
        var end = Math.Min(dubbing.End, DubbingTimeline.FrameSample(settings.LastFrame + 1, settings.TimelineFps));
        end = Math.Min(end, start + DubbingTimeline.FrameSample(settings.FrameCount, settings.Fps));
        return dubbing.IsAudible(start, end) ? dubbing.Mix(start, end, token) : null;
    }

    internal RenderPreviewWindow(AnimationExportSettings settings, bool preRender)
    {
        _settings = settings;
        Icon = _film;
        using var artwork = new Icon(_film, 128, 128);
        _filmArtwork = artwork.ToBitmap();
        // A separate thumbnail in the editor's default taskbar group.
        ShowInTaskbar = true;
        var mode = UiLocalization.T(preRender ? "Pre-render frames" : "Quick preview");
        _details = $"{mode}   ·   {settings.Size.Width} × {settings.Size.Height}";
        Text = $"V2D Player   ·   {_details}";
        SuspendLayout();
        Font = Theme.UiFont();
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None;
        HandleCreated += (_, _) => Theme.ApplyWindowCorners(this);
        DoubleBuffered = true;
        ResizeRedraw = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Top;
        ForeColor = Theme.Text;
        MinimumSize = new Size(620, 300);
        ClientSize = new Size(968, 632);
        Padding = new Padding(4, 40, 4, 4);
        _minimize.AccessibleName = UiLocalization.T("Minimize");
        _close.AccessibleName = UiLocalization.T("Close");
        _minimize.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _maximize.Click += (_, _) => ToggleMaximized();
        _close.Click += (_, _) => Close();
        _seek.Maximum = settings.FrameCount - 1;
        _seek.AccessibleName = UiLocalization.T("Preview frame");
        _counter.Text = $"0 / {settings.FrameCount}";
        _measured.Text = UiLocalization.T("Preparing animation…");
        var target = Readout(120, Theme.SecondaryText);
        target.Text = string.Format(UiLocalization.T("Target {0:0.##} FPS"), settings.Fps);
        var full = new SvgIconButton(SvgIconKind.FullScreen)
        {
            Size = new Size(32, 32), LogicalIconSize = 23, IsHeaderAction = true,
            AccessibleName = UiLocalization.T("Full screen"), Margin = new Padding(6, 0, 0, 0)
        };
        Theme.StyleToolbarButton(full);
        foreach (var button in new Control[] { _play, _loop, full })
        {
            button.MouseEnter += (_, _) => _tip.ShowFor(button, button.AccessibleName!);
            button.MouseLeave += (_, _) => _tip.HideTip();
        }
        full.Click += (_, _) => ToggleFullScreen();
        _bar.ColumnStyles.Add(new(SizeType.AutoSize));
        _bar.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (var i = 0; i < 5; i++) _bar.ColumnStyles.Add(new(SizeType.AutoSize));
        _bar.RowStyles.Add(new(SizeType.Percent, 100));
        _bar.Controls.Add(_play, 0, 0);
        _bar.Controls.Add(_seek, 1, 0);
        _bar.Controls.Add(_counter, 2, 0);
        _bar.Controls.Add(_measured, 3, 0);
        _bar.Controls.Add(target, 4, 0);
        _bar.Controls.Add(_loop, 5, 0);
        _bar.Controls.Add(full, 6, 0);
        _bar.Visible = _image.Visible = false;
        var cancel = new Button { Text = UiLocalization.T("Cancel"), Size = new Size(110, Theme.ControlHeight) };
        Theme.StyleStandardButton(cancel);
        cancel.Click += (_, _) => Close();
        _status.Controls.Add(cancel);
        _status.SizeChanged += (_, _) => cancel.Location = new Point((_status.Width - cancel.Width) / 2,
            _status.Height / 2 + LogicalToDeviceUnits(52));
        _status.Paint += (_, e) =>
        {
            var side = LogicalToDeviceUnits(48);
            DrawFilm(e.Graphics, new Rectangle((_status.Width - side) / 2,
                _status.Height / 2 - side - LogicalToDeviceUnits(24), side, side));
            if (!preRender) return;
            var width = LogicalToDeviceUnits(320);
            var track = new Rectangle((_status.Width - width) / 2, _status.Height / 2 + LogicalToDeviceUnits(26),
                width, LogicalToDeviceUnits(5));
            using var rail = new SolidBrush(Theme.PanelStrong);
            using var fill = new SolidBrush(Theme.Accent);
            Theme.FillUiRectangle(e.Graphics, rail, track);
            track.Width = (int)Math.Round(width * (double)_completed / settings.FrameCount);
            if (track.Width > 0) Theme.FillUiRectangle(e.Graphics, fill, track);
        };
        Controls.Add(_status);
        Controls.Add(_image);
        Controls.Add(_bar);
        Controls.AddRange([_minimize, _maximize, _close]);
        Resize += (_, _) =>
        {
            ArrangeCaption();
            if (!_startOnRestore || WindowState == FormWindowState.Minimized) return;
            _startOnRestore = false;
            Start(0);
        };
        AutoScaleDimensions = new SizeF(96, 96);
        ResumeLayout(true);
        ArrangeCaption();
        _image.DoubleClick += (_, _) => ToggleFullScreen();
        _image.Paint += (_, _) =>
        {
            // Device creation can take several frame intervals on the first paint.
            if (_playing && !_clock.IsRunning && _shown == _seek.Value) StartClock();
            MeasurePlayback();
        };
        _play.Click += (_, _) => Toggle();
        _seek.InteractionStarted += (_, _) => Pause();
        _seek.ValueChanged += (_, _) => { if (!_updatingSeek) Seek(_seek.Value); };
        _timer = new System.Threading.Timer(PostTick);
    }

    internal void ReportProgress(int done)
    {
        if (IsDisposed || Disposing || _read is not null) return;
        _completed = done;
        _status.Text = string.Format(UiLocalization.T("Rendering frame {0} of {1}…"), done, _settings.FrameCount);
        Text = $"V2D Player   ·   {done} / {_settings.FrameCount}";
    }

    internal void BeginPlayback(byte[]? mix, Func<int, Task<Bitmap>>? read, string? directory)
    {
        if (directory is not null)
        {
            var cache = new PreviewFrameCache(directory, _settings.Size);
            _read = index => cache.ReadAsync(index, _image.Image);
        }
        else _read = read ?? throw new ArgumentNullException(nameof(read));
        _mix = mix;
        Text = $"V2D Player   ·   {_details}";
        _status.Hide();
        _bar.Show();
        _image.Show();
        _startOnRestore = WindowState == FormWindowState.Minimized;
        if (!_startOnRestore) Start(0);
    }

    // Keep the custom caption while allowing the shell to minimize this borderless window.
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.Style |= 0x00080000 | 0x00020000 | 0x00010000; // WS_SYSMENU, WS_MINIMIZEBOX, WS_MAXIMIZEBOX
            return parameters;
        }
    }

    private static Label Readout(int width, Color color) => new()
    {
        Width = width, Height = Theme.ControlHeight, Anchor = AnchorStyles.Left,
        TextAlign = ContentAlignment.MiddleCenter, Margin = Padding.Empty, ForeColor = color,
        AutoEllipsis = true, UseMnemonic = false
    };

    private void SetPlayhead(int index)
    {
        _updatingSeek = true;
        try { _seek.Value = index; }
        finally { _updatingSeek = false; }
    }

    private void SetPlaying(bool playing)
    {
        _playing = playing;
        _play.Icon = playing ? SvgIconKind.TimelinePause : SvgIconKind.TimelinePlay;
        _play.AccessibleName = UiLocalization.T(playing ? "Pause preview" : "Play preview");
        _play.Checked = playing;
        _play.Invalidate();
    }

    // A Forms timer with an 8 ms interval still often fires every 15.6 ms.
    // Keep at most one callback outstanding and use elapsed time for the playhead.
    private void StartTicks()
    {
        if (_ticking) return;
        _ticking = true;
        _highResolution = MainForm.TryRequestPlaybackResolution();
        _timer.Change(0, 4);
    }

    private void StopTicks()
    {
        if (!_ticking) return;
        _ticking = false;
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        if (_highResolution) MainForm.ReleasePlaybackResolution();
        _highResolution = false;
    }

    private void PostTick(object? state)
    {
        if (Interlocked.Exchange(ref _posted, 1) != 0) return;
        try
        {
            BeginInvoke((Action)(() =>
            {
                try { if (_ticking) TickPlayback(); }
                finally { Volatile.Write(ref _posted, 0); }
            }));
        }
        catch (InvalidOperationException) { Volatile.Write(ref _posted, 0); }
    }

    private void ArrangeCaption()
    {
        if (_fullScreen || WindowState == FormWindowState.Minimized) return;
        var maximized = WindowState == FormWindowState.Maximized;
        _maximize.Kind = maximized ? WindowChromeButtonKind.Restore : WindowChromeButtonKind.Maximize;
        _maximize.AccessibleName = UiLocalization.T(maximized ? "Restore" : "Maximize");
        _maximize.Invalidate();
        var width = LogicalToDeviceUnits(42);
        var top = Padding.Left;
        var right = ClientSize.Width - Padding.Right;
        _close.SetBounds(right - width, top, width, Padding.Top - top);
        _maximize.SetBounds(right - 2 * width, top, width, Padding.Top - top);
        _minimize.SetBounds(right - 3 * width, top, width, Padding.Top - top);
    }

    private void DrawFilm(Graphics graphics, Rectangle bounds)
    {
        var state = graphics.Save();
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        graphics.DrawImage(_filmArtwork, bounds);
        graphics.Restore(state);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_fullScreen) return;
        var g = e.Graphics;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        var side = LogicalToDeviceUnits(22);
        var icon = new Rectangle(LogicalToDeviceUnits(12), (Padding.Top - side) / 2, side, side);
        DrawFilm(g, icon);
        var x = icon.Right + LogicalToDeviceUnits(6);
        var width = TextRenderer.MeasureText(g, "V2D Player", _titleFont, Size.Empty, flags).Width;
        TextRenderer.DrawText(g, "V2D Player", _titleFont, new Rectangle(x, 0, width, Padding.Top), Theme.Text, flags);
        x += width + LogicalToDeviceUnits(18);
        TextRenderer.DrawText(g, _details, Font, new Rectangle(x, 0, Math.Max(0, _minimize.Left - x), Padding.Top),
            Theme.PanelSecondaryText, flags | TextFormatFlags.EndEllipsis);
        using var border = new Pen(Theme.ControlOutline);
        g.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void ToggleMaximized()
    {
        MaximizedBounds = Screen.FromControl(this).WorkingArea;
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    protected override void WndProc(ref Message message)
    {
        const int hitTest = 0x84, caption = 2, doubleClick = 0xA3;
        if (!_fullScreen && message.Msg == doubleClick && message.WParam == caption)
        {
            ToggleMaximized();
            return;
        }
        base.WndProc(ref message);
        if (_fullScreen || message.Msg != hitTest) return;
        var point = PointToClient(new Point(unchecked((int)message.LParam)));
        var grip = WindowState == FormWindowState.Normal ? Padding.Left : 0;
        var left = point.X < grip;
        var right = point.X >= ClientSize.Width - grip;
        if (point.Y < grip) message.Result = left ? 13 : right ? 14 : 12;
        else if (point.Y >= ClientSize.Height - grip) message.Result = left ? 16 : right ? 17 : 15;
        else if (left || right) message.Result = left ? 10 : 11;
        else if (point.Y < Padding.Top) message.Result = caption;
    }

    private void ToggleFullScreen()
    {
        _tip.HideTip();
        _fullScreen = !_fullScreen;
        SuspendLayout();
        _minimize.Visible = _maximize.Visible = _close.Visible = _bar.Visible = !_fullScreen;
        if (_fullScreen)
        {
            var screen = Screen.FromControl(this);
            _windowState = WindowState;
            _windowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            WindowState = FormWindowState.Normal;
            Padding = Padding.Empty;
            Bounds = screen.Bounds;
        }
        else
        {
            var grip = LogicalToDeviceUnits(4);
            Padding = new Padding(grip, LogicalToDeviceUnits(40), grip, grip);
            Bounds = _windowBounds;
            WindowState = _windowState;
        }
        ResumeLayout(true);
        ArrangeCaption();
        Invalidate();
    }

    // One in-flight sample at most. A scrub replaces the desired index, never queues a backlog.
    private void Queue(int index)
    {
        if (_pending is not null || _read is null) return;
        _pendingFrame = index;
        _pending = _read(index);
        StartTicks();
    }

    internal async Task FinishAsync()
    {
        // A modeless close disposes the controls immediately. Drain the last read
        // before its backing session or cache directory is released.
        if (_pending is not { } pending) return;
        _pending = null;
        using var unused = await pending;
    }

    private void Pause()
    {
        SetPlaying(false);
        _clock.Reset();
        _audio.Stop();
        if (_pending is null) StopTicks();
    }

    private void MeasurePlayback()
    {
        if (!_playing || _shown < 0 || _shown == _lastPainted) return;
        _lastPainted = _shown;
        var now = Stopwatch.GetTimestamp();
        if (_measurementStart == 0)
        {
            _measurementStart = now;
            return;
        }
        _paintCount++;
        var seconds = Stopwatch.GetElapsedTime(_measurementStart, now).TotalSeconds;
        if (seconds < 1) return;
        _measured.Text = string.Format(UiLocalization.T("Measured {0:0.0} FPS"), _paintCount / seconds);
        _measurementStart = now;
        _paintCount = 0;
    }

    private void Start(int index, bool looping = false)
    {
        Pause();
        if (!looping)
        {
            _lastPainted = -1;
            _measurementStart = 0;
            _paintCount = 0;
            if (_shown >= 0) _measured.Text = "— FPS";
        }
        SetPlaying(true);
        SetPlayhead(index);
        if (_shown == index && (_pending is null || _pendingFrame == index + 1)) StartClock();
        else Queue(index);
    }

    private void StartClock()
    {
        _anchor = _shown;
        if (_mix is not null)
        {
            var offset = DubbingTimeline.FrameSample(_anchor, _settings.Fps);
            try { _audio.Play(_mix, Math.Min(_mix.Length, offset * 2)); }
            catch (IOException ex)
            {
                _mix = null;
                StopTicks();
                ModernMessageDialog.Show(this, ex.Message, Text, icon: MessageBoxIcon.Warning);
            }
        }
        _clock.Restart();
        StartTicks();
        if (_anchor < _seek.Maximum) Queue(_anchor + 1);
    }

    private void TickPlayback()
    {
        var target = _clock.IsRunning
            ? _anchor + (int)(_clock.Elapsed.TotalSeconds * (double)_settings.Fps)
            : _seek.Value;
        if (_clock.IsRunning && target > _seek.Maximum)
        {
            // A short loop can take longer to draw than its duration. Let at least
            // one new sample reach the screen before jumping back to its start.
            if (_loop.Checked && _shown == _anchor && _pending is not null) target = _seek.Maximum;
            else
            {
                if (_loop.Checked && _seek.Maximum > 0) Start(0, looping: true);
                else Seek(_seek.Maximum);
                return;
            }
        }
        if (_pending is not { IsCompleted: true } pending) return;
        if (_clock.IsRunning && target < _pendingFrame) return;
        if (!pending.IsCompletedSuccessfully)
        {
            // FinishAsync observes the failure and the editor reports it once.
            StopTicks();
            Close();
            return;
        }
        _pending = null;
        var frame = pending.Result;
        if (!_clock.IsRunning && _pendingFrame != target)
        {
            frame.Dispose();
            if (_shown != target) Queue(target);
            else if (_playing) StartClock();
            else StopTicks();
            return;
        }
        var old = _image.Image;
        _image.Image = frame;
        old?.Dispose();
        _shown = _pendingFrame;
        SetPlayhead(_shown);
        _counter.Text = $"{_shown + 1} / {_settings.FrameCount}";
        if (!_playing) StopTicks();
        else if (_clock.IsRunning && _shown < _seek.Maximum)
        {
            // Present completed work even on slow hardware, then catch up to the audio clock.
            Queue(Math.Max(target, _shown + 1));
        }
    }

    private void Toggle()
    {
        if (_playing) Pause();
        else Start(_seek.Value == _seek.Maximum ? 0 : _seek.Value);
    }

    private void Seek(int index)
    {
        Pause();
        SetPlayhead(Math.Clamp(index, 0, _seek.Maximum));
        if (_seek.Value != _shown) Queue(_seek.Value);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_read is null && keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
        switch (keyData)
        {
            case Keys.Space: Toggle(); return true;
            case Keys.Left: Seek(_seek.Value - 1); return true;
            case Keys.Right: Seek(_seek.Value + 1); return true;
            case Keys.F11: ToggleFullScreen(); return true;
            case Keys.Escape:
                if (!_fullScreen) Close();
                else ToggleFullScreen();
                return true;
            default: return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            StopTicks();
            _film.Dispose();
            _filmArtwork.Dispose();
            _timer.Dispose();
            _tip.Dispose();
            _titleFont.Dispose();
            _audio.Dispose();
            _image.Image?.Dispose();
        }
        base.Dispose(disposing);
    }
}
