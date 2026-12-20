using System.Runtime.InteropServices;
using static VectorAnimationEngine.DubbingTimeline;

namespace VectorAnimationEngine;

internal sealed partial class DubbingTrackView : Control
{
    private readonly HScrollBar _time = new() { TabStop = false };
    private readonly VScrollBar _rows = new() { TabStop = false };
    private readonly Dictionary<Guid, short[]> _peaks = [];
    private readonly Dictionary<Guid, DubbingSource> _sources = [];
    private DubbingTimeline _timeline = Empty;
    private decimal _fps = 30;
    private int _duration, _cursor, _zoom = 80;
    private Guid? _selectedTrack, _selectedClip, _hover;
    private enum Gesture { Move, Left, Right }
    private sealed record Drag(DubbingClip Clip, int X, Gesture Mode, DubbingTrack Track);
    private Drag? _drag;
    private DubbingClip? _preview;
    private Guid? _target;
    private int ScalePx(int n) => LogicalToDeviceUnits(n);
    // In the scene strip the frame ruler, scroll offset and playhead all belong to TimelineStrip.
    private int _gutter, _frameWidth, _firstFrame, _frame, _frameCount;
    private bool _seeking;
    private bool Embedded => _frameWidth > 0;
    private int Header => Embedded ? _gutter : ScalePx(PostScene is null ? 176 : 196);
    private int Ruler => Embedded ? 0 : ScalePx(30);
    internal const int CompactHeight = 36;
    private int Row => PostScene is not null ? ScalePx(66) : Embedded ? Math.Min(Math.Max(1, Height), ScalePx(CompactHeight)) : ScalePx(70);
    private bool _needsRows = true, _needsTime = true;
    private int RightEdge => Embedded ? Width : Math.Max(Header + 1, ClientSize.Width - (_needsRows ? _rows.Width : 0));
    private int BottomEdge => Embedded ? Height : Math.Max(Ruler + 1, ClientSize.Height - (_needsTime ? _time.Height : 0));
    private double Pixels => (Embedded ? _frameWidth * (double)_fps : ScalePx(_zoom)) / Rate;
    private int X(int sample) => Header + (int)Math.Round(sample * Pixels - (Embedded ? (double)_firstFrame * _frameWidth : _time.Value));
    private int CursorX(int frame) => Header + (frame - _firstFrame) * _frameWidth + _frameWidth / 2;
    private int FrameAtX(int x) => _firstFrame + Math.Max(0, x - Header) / _frameWidth;
    private int Snap(int sample) => FrameSample(SampleFrame(Math.Clamp(sample, 0, MaxSamples), _fps), _fps);
    private int AudioTop => Ruler + PostHeight - _rows.Value;
    private int RowAt(int y) => y < Ruler || y < AudioTop ? -1 : (y - AudioTop) / Row;

    internal event Action<Guid?, Guid?, int?>? Selected;
    internal event Action<Guid, DubbingClip, Guid>? ClipEdited;
    internal event Action<string[], Guid?, int>? AudioFilesDropped;
    internal event Action<int>? FrameRequested;
    internal event Action? SeekCompleted;
    internal event Action? EditorRequested;
    internal bool IsSeeking => _seeking;
    internal event Action<int>? ScrollRequested;
    internal event Action<bool>? TrackSwitchRequested;

    internal void SetFrameWindow(int gutter, int frameWidth, int first, int frame, int count, decimal fps)
    {
        if ((_gutter, _frameWidth, _firstFrame, _frameCount, _fps) != (gutter, frameWidth, first, count, fps))
        {
            (_gutter, _frameWidth, _firstFrame, _frameCount, _fps) = (gutter, frameWidth, first, count, fps);
            _frame = frame;
            _time.Visible = false;
            LayoutScrollBars();
            Invalidate();
        }
        else if (_frame != frame)
        {
            var pad = ScalePx(4);
            Invalidate(new Rectangle(CursorX(_frame) - pad, 0, pad * 2 + 1, Height));
            _frame = frame;
            Invalidate(new Rectangle(CursorX(_frame) - pad, 0, pad * 2 + 1, Height));
        }
    }

    internal DubbingTrackView()
    {
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.List;
        AccessibleName = UiLocalization.T("Audio timeline");
        Controls.AddRange([_time, _rows]);
        _fileDrop = new(this, AudioTargetAt, (files, track, at) => AudioFilesDropped?.Invoke(files, track, at));
        _time.ValueChanged += (_, _) => Invalidate();
        _rows.ValueChanged += (_, _) => Invalidate();
    }

    internal void Bind(DubbingTimeline timeline, decimal fps, int duration, Guid? trackId, Guid? clipId)
    {
        if (!ReferenceEquals(_timeline, timeline))
        {
            CancelDrag();
            foreach (var source in timeline.Sources)
                if (!_sources.TryGetValue(source.Id, out var previous) || previous != source) _peaks.Remove(source.Id);
            _sources.Clear();
            foreach (var source in timeline.Sources) _sources.Add(source.Id, source);
            foreach (var id in _peaks.Keys.Where(id => !_sources.ContainsKey(id)).ToArray()) _peaks.Remove(id);
        }
        _timeline = timeline;
        _fps = fps;
        _duration = Math.Max(duration, timeline.End);
        _selectedClip = clipId;
        _selectedTrack = trackId;
        LayoutScrollBars();
        AccessibleDescription = null;
        var track = timeline.Tracks.FirstOrDefault(track => track.Id == trackId);
        if (track is not null && SelectedPostClip == null)
        {
            var row = PostHeight + timeline.Tracks.IndexOf(track) * Row;
            if (PostScene is null || _rows.Value > 0 || row >= _rows.LargeChange)
                Reveal(_rows, row, row + Row);
            AccessibleDescription = $"{track.Name} · {track.Volume}%"
                + (track.Muted ? " · " + UiLocalization.T("Mute") : "")
                + (track.Solo ? " · " + UiLocalization.T("Solo track") : "");
        }
        Invalidate();
    }

    internal void SetCursor(int sample, bool follow)
    {
        _cursor = sample;
        if (follow)
        {
            if (_cursor > _duration)
            {
                _duration = Math.Min(MaxSamples, _cursor + 5 * Rate);
                LayoutScrollBars();
            }
            Reveal(_time, X(sample) - Header + _time.Value, X(sample) - Header + _time.Value + ScalePx(30));
        }
        Invalidate();
    }

    internal void Zoom(bool increase)
    {
        if (PostScene != null)
        {
            PostZoom += increase ? 20 : -20;
            return;
        }
        _zoom = Math.Clamp(increase ? _zoom * 2 : _zoom / 2, 10, 640);
        LayoutScrollBars();
        ScrollTo(_time, (int)(_cursor * Pixels) - _time.LargeChange / 3);
    }

    private static void Reveal(ScrollBar bar, int start, int end)
    {
        if (start < bar.Value) ScrollTo(bar, start);
        else if (end > bar.Value + bar.LargeChange) ScrollTo(bar, end - bar.LargeChange);
    }

    private static void ScrollTo(ScrollBar bar, int value) =>
        bar.Value = Math.Clamp(value, 0, Math.Max(0, bar.Maximum - bar.LargeChange + 1));

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutScrollBars();
    }

    private void LayoutScrollBars()
    {
        if (Width <= Header || Height <= Ruler) return;
        var rowCount = PostScene is null ? _timeline.Tracks.Length : Math.Max(1, _timeline.Tracks.Length);
        var contentHeight = PostHeight + Row * rowCount;
        var contentWidth = (int)(Math.Min(MaxSamples, _duration + 4 * Rate) * Pixels);
        if (!Embedded)
        {
            var vertical = contentHeight > Height - Ruler;
            _needsTime = PostScene == null || contentWidth > Width - Header - (vertical ? _rows.Width : 0);
            _needsRows = PostScene == null || contentHeight > Height - Ruler - (_needsTime ? _time.Height : 0);
            _rows.Visible = _needsRows;
            _time.Visible = _needsTime;
        }
        else _rows.Visible = contentHeight > Height - Ruler;
        var width = RightEdge - Header;
        var height = BottomEdge - Ruler;
        if (!Embedded)
        {
            _time.SetBounds(Header, BottomEdge, width, _time.Height);
            _time.Maximum = Math.Max(width, contentWidth) - 1;
            _time.LargeChange = width;
            _time.SmallChange = ScalePx(40);
        }
        _rows.SetBounds(Embedded ? Header - _rows.Width : RightEdge, Ruler, _rows.Width, height);
        _rows.Maximum = Math.Max(height, contentHeight) - 1;
        _rows.LargeChange = height;
        _rows.SmallChange = Row;
        ScrollTo(_time, _time.Value);
        ScrollTo(_rows, _rows.Value);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (PostScene != null && !ModifierKeys.HasFlag(Keys.Control))
        {
            if (e is HandledMouseEventArgs postWheel) postWheel.Handled = true;
            var scroll = ModifierKeys.HasFlag(Keys.Shift) ? (ScrollBar)_time : _rows;
            ScrollTo(scroll, scroll.Value - Math.Sign(e.Delta) * scroll.SmallChange);
        }
        else if (Embedded)
        {
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
            if (ModifierKeys.HasFlag(Keys.Shift)) ScrollRequested?.Invoke(-Math.Sign(e.Delta) * 3);
            else ScrollTo(_rows, _rows.Value - Math.Sign(e.Delta) * Row);
        }
        else if (ModifierKeys.HasFlag(Keys.Control)) Zoom(e.Delta > 0);
        else
        {
            var bar = e.X < Header || ModifierKeys.HasFlag(Keys.Shift) ? (ScrollBar)_rows : _time;
            ScrollTo(bar, bar.Value - Math.Sign(e.Delta) * bar.SmallChange);
        }
        base.OnMouseWheel(e);
    }

    private DubbingClip? Hit(Point p, out DubbingTrack? track, out Gesture mode)
    {
        var row = RowAt(p.Y);
        track = (uint)row < _timeline.Tracks.Length ? _timeline.Tracks[row] : null;
        mode = Gesture.Move;
        if (track is null || p.X < Header) return null;
        foreach (var clip in track.Clips)
        {
            var left = X(clip.Start);
            var right = X(clip.End);
            if (p.X < left || p.X >= Math.Max(left + 1, right)) continue;
            var grip = Math.Min((right - left) / 3, ScalePx(7));
            if (p.X - left < grip) mode = Gesture.Left;
            else if (right - p.X <= grip) mode = Gesture.Right;
            return clip;
        }
        return null;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        if (PostScene is not null && HandlePostMouseDown(e.Location)) return;
        var clip = Hit(e.Location, out var track, out var mode);
        var sample = Embedded || e.X < Header ? (int?)null : Snap((int)((e.X - Header + _time.Value) / Pixels));
        if (Embedded || PostScene != null && e.X < Header)
        {
            var button = TrackSwitchAt(e.Location);
            Selected?.Invoke(track?.Id ?? _selectedTrack, button.HasValue && track?.Id == _selectedTrack ? _selectedClip : clip?.Id, null);
            if (button.HasValue) { TrackSwitchRequested?.Invoke(button.Value); return; }
            if (e.X >= Header)
            {
                if (clip is null)
                {
                    _seeking = true;
                    Capture = true;
                }
                FrameRequested?.Invoke(FrameAtX(e.X));
            }
        }
        else Selected?.Invoke(track?.Id ?? _selectedTrack, e.Y < Ruler ? _selectedClip : clip?.Id, sample);
        if (clip is null || track is null) return;
        _drag = new(clip, e.X, mode, track);
        Capture = true;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (!Embedded || e.Button != MouseButtons.Left || TrackSwitchAt(e.Location).HasValue) return;
        CancelDrag();
        EditorRequested?.Invoke();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (PostScene != null && HandlePostMouseMove(e.Location)) return;
        if (_seeking)
        {
            FrameRequested?.Invoke(Embedded ? FrameAtX(e.X) : PostFrameAt(e.X));
            return;
        }
        var hit = Hit(e.Location, out var track, out var mode);
        if (_drag is not { } drag)
        {
            var button = TrackSwitchAt(e.Location);
            Cursor = button.HasValue ? Cursors.Hand : hit is null ? Cursors.Default : mode == Gesture.Move ? Cursors.SizeAll : Cursors.SizeWE;
            if (Embedded || PostScene != null) SetHoverHint(button, track, hit);
            if (_hover != hit?.Id) { _hover = hit?.Id; Invalidate(); }
            return;
        }
        var clip = drag.Clip;
        if (_preview is null && (Embedded || PostScene != null) && Math.Abs(e.X - drag.X) < SystemInformation.DragSize.Width / 2
            && track?.Id == drag.Track.Id) return;
        var delta = (int)Math.Round((e.X - drag.X) / Pixels);
        _target = drag.Track.Id;
        if (drag.Mode == Gesture.Left)
        {
            var start = Math.Clamp(Snap(clip.Start + delta), Math.Max(0, clip.Start - clip.Offset), clip.End - 1);
            _preview = clip with { Start = start, Offset = clip.Offset + start - clip.Start, Length = clip.End - start };
        }
        else if (drag.Mode == Gesture.Right)
        {
            var remaining = _sources[clip.SourceId].Pcm.Length / 2 - clip.Offset;
            _preview = clip with { Length = Math.Clamp(Snap(clip.End + delta) - clip.Start, 1,
                Math.Min(remaining, MaxSamples - clip.Start)) };
        }
        else
        {
            _target = track?.Id ?? drag.Track.Id;
            _preview = delta == 0 ? clip : clip with { Start = Math.Min(Snap(clip.Start + delta), MaxSamples - clip.Length) };
        }
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_postDrag != null)
        {
            var changed = _postPreview;
            CancelDrag();
            if (changed != null && changed != SelectedPostClip) ReplacePostClip(changed);
            return;
        }
        var (drag, preview, target) = (_drag, _preview, _target);
        CancelDrag();
        if (drag is not null && preview is not null && target.HasValue &&
            (preview != drag.Clip || target != drag.Track.Id))
            ClipEdited?.Invoke(drag.Track.Id, preview, target.Value);
    }

    internal bool CancelDrag()
    {
        _fileDrop.Clear();
        if (_drag is null && !_seeking && _postDrag is null) return false;
        _postDrag = null;
        _postPreview = null;
        var wasSeeking = _seeking;
        _seeking = false;
        _drag = null;
        _preview = null;
        _target = null;
        Capture = false;
        Invalidate();
        if (wasSeeking) SeekCompleted?.Invoke();
        return true;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) CancelDrag();
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = null;
        SetHoverHint(null, null, null);
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); CancelDrag(); Invalidate(); }

    private ToolTip? _audioTip;
    private bool? _switchHover;
    private Guid? _switchTrack;
    private int SwitchSize => Math.Min(Row - 2, ScalePx(26));
    private Rectangle SwitchBounds(int y, bool solo) => new(
        Header - (Embedded && _rows.Visible ? _rows.Width : 0) - ScalePx(5) - SwitchSize * (solo ? 1 : 2),
        y + (Row - SwitchSize) / 2, SwitchSize, SwitchSize);

    private bool? TrackSwitchAt(Point point)
    {
        if ((!Embedded && PostScene == null) || point.X >= Header) return null;
        var index = RowAt(point.Y);
        if ((uint)index >= _timeline.Tracks.Length) return null;
        var y = AudioTop + index * Row;
        if (SwitchBounds(y, false).Contains(point)) return false;
        return SwitchBounds(y, true).Contains(point) ? true : null;
    }

    private void SetHoverHint(bool? solo, DubbingTrack? track, DubbingClip? clip)
    {
        var id = solo.HasValue ? track?.Id : null;
        var hint = solo.HasValue ? UiLocalization.T(solo.Value ? "Solo track" : "Mute")
            : clip is not null ? _sources[clip.SourceId].Name : track?.Name ?? "";
        if ((_audioTip?.GetToolTip(this) ?? "") != hint)
            (_audioTip ??= new ToolTip { InitialDelay = Theme.ToolTipHoverDelay }).SetToolTip(this, hint);
        if (_switchHover == solo && _switchTrack == id) return;
        _switchHover = solo;
        _switchTrack = id;
        Invalidate(new Rectangle(0, 0, Header, Height));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _audioTip?.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.App);
        if (Height <= Ruler || Width <= Header) return;
        void Fill(Color color, Rectangle bounds)
        {
            using var brush = new SolidBrush(color);
            g.FillRectangle(brush, bounds);
        }
        void Label(string text, Rectangle bounds, Color color) =>
            TextRenderer.DrawText(g, text, Font, bounds, color, TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
        var gap = ScalePx(8);
        using var border = new Pen(Theme.Border);
        using var accent = new Pen(Theme.Accent, ScalePx(2));
        if (Embedded)
        {
            using var minor = new Pen(Theme.Mix(Theme.Border, Theme.App, .6f));
            for (var x = Header; x < RightEdge; x += _frameWidth)
                g.DrawLine(FrameAtX(x) % 5 == 0 ? border : minor, x, 0, x, BottomEdge);
        }
        else
        {
            Fill(Theme.Top, new(0, 0, Width, Ruler));
            var title = PostScene is null ? $"{_timeline.Tracks.Length}  " + UiLocalization.T("Tracks")
                : $"{UiLocalization.T("Frame")}  {_frame}   ·   {_fps:0.##} fps";
            Label(title, new(gap, 0, Header - gap, Ruler), Theme.SecondaryText);
            var grid = g.Save();
            g.SetClip(new Rectangle(Header, 0, RightEdge - Header, BottomEdge));
            var step = _zoom switch { < 16 => 10, < 40 => 5, < 80 => 2, _ => 1 };
            var first = _time.Value / ScalePx(_zoom) / step * step;
            for (var second = first; second <= MaxSamples / Rate && X(second * Rate) < RightEdge; second += step)
            {
                var x = X(second * Rate);
                if (PostScene == null) g.DrawLine(border, x, 0, x, BottomEdge);
                else
                {
                    g.DrawLine(border, x, Ruler - ScalePx(11), x, Ruler);
                    var divisions = Math.Max(5, ScalePx(_zoom) * step / ScalePx(14));
                    for (var tick = 1; tick < divisions; tick++)
                    {
                        var minorX = x + tick * ScalePx(_zoom) * step / divisions;
                        g.DrawLine(border, minorX, Ruler - ScalePx(4), minorX, Ruler);
                    }
                }
                if (x + ScalePx(56) < RightEdge)
                    Label($"{second / 60:00}:{second % 60:00}", new(x + gap, 0, ScalePx(75), Ruler), Theme.SecondaryText);
            }
            g.Restore(grid);
        }
        var rows = g.Save();
        g.SetClip(new Rectangle(0, Ruler, RightEdge, BottomEdge - Ruler));
        var solo = _timeline.Tracks.Any(track => track.Solo);
        if (PostScene is not null) DrawPostTracks(g, Label, Fill);
        for (var i = Math.Max(0, (_rows.Value - PostHeight) / Row); i < _timeline.Tracks.Length; i++)
        {
            var y = AudioTop + i * Row;
            if (y >= BottomEdge) break;
            var track = _timeline.Tracks[i];
            var selected = SelectedPostClip == null && track.Id == _selectedTrack;
            var quiet = track.Muted || track.Volume == 0 || solo && !track.Solo;
            if (e.ClipRectangle.Left < Header)
            {
                Fill(selected ? Theme.AccentSurface : Theme.PanelStrong, new(0, y, Header, Row - 1));
                if (selected) Fill(Theme.Accent, new(0, y, ScalePx(3), Row - 1));
                if (Embedded || PostScene != null)
                {
                    var left = SwitchBounds(y, false).Left;
                    if (PostScene != null)
                    {
                        var titleX = ScalePx(44);
                        Label($"A{i + 1}", new(gap, y, titleX - gap, Row), Theme.AccentLabel);
                        Label(track.Name, new(titleX, y + gap, left - titleX, Row / 2 - gap), Theme.Text);
                        Label($"{track.Volume}%", new(titleX, y + Row / 2, left - titleX, Row / 2 - gap), Theme.SecondaryText);
                    }
                    else
                    {
                        var volumeWidth = left > ScalePx(145) ? ScalePx(48) : 0;
                        var start = gap;
                        if (left > ScalePx(88))
                        {
                            SvgIcons.Draw(g, SvgIconKind.AudioWave, new Rectangle(gap, y + (Row - ScalePx(22)) / 2,
                                ScalePx(22), ScalePx(22)), quiet ? Theme.Muted : Theme.AccentLabel);
                            start += ScalePx(28);
                        }
                        Label(track.Name, new(start, y, Math.Max(1, left - volumeWidth - start - gap), Row), Theme.Text);
                        if (volumeWidth > 0) Label($"{track.Volume}%", new(left - volumeWidth, y, volumeWidth, Row), Theme.SecondaryText);
                    }
                    DrawSwitch(false, track.Muted, track.Muted ? SvgIconKind.AudioMuted : SvgIconKind.AudioSpeaker);
                    DrawSwitch(true, track.Solo, SvgIconKind.AudioSolo);
                    void DrawSwitch(bool isSolo, bool on, SvgIconKind icon)
                    {
                        var bounds = SwitchBounds(y, isSolo);
                        var hovered = _switchHover == isSolo && _switchTrack == track.Id;
                        if (on || hovered) Fill(on ? Theme.Accent : Theme.AccentHoverSurface, bounds);
                        SvgIcons.Draw(g, icon, bounds, on ? Theme.ReadableText(Theme.Accent, Theme.Text) : Theme.SecondaryText);
                    }
                }
                else
                {
                    Label(track.Name, new(gap * 2, y + gap, Header - gap * 3, ScalePx(26)), Theme.Text);
                    var detail = $"{track.Volume}%" + (track.Muted ? "   " + UiLocalization.T("Mute") : "")
                        + (track.Solo ? "   " + UiLocalization.T("Solo track") : "");
                    Label(detail, new(gap * 2, y + Row / 2, Header - gap * 3, ScalePx(24)), quiet ? Theme.Muted : Theme.SecondaryText);
                }
            }
            g.DrawLine(border, 0, y + Row - 1, RightEdge, y + Row - 1);
            var area = g.Save();
            g.SetClip(new Rectangle(Header, y, RightEdge - Header, Row), System.Drawing.Drawing2D.CombineMode.Intersect);
            foreach (var clip in track.Clips)
                if (_preview?.Id != clip.Id) DrawClip(clip);
            if (_target == track.Id && _preview is not null) DrawClip(_preview);
            g.Restore(area);

            void DrawClip(DubbingClip clip)
            {
                var left = X(clip.Start);
                var right = Math.Max(left + 2, X(clip.End));
                if (left >= Math.Min(e.ClipRectangle.Right + 2, RightEdge) || right <= Math.Max(e.ClipRectangle.Left - 2, Header)) return;
                var source = _sources[clip.SourceId];
                var active = clip.Id == _selectedClip;
                var tint = quiet ? Theme.Muted : Theme.Accent;
                var box = new Rectangle(left, y + ScalePx(4), right - left - 1, Row - gap);
                Fill(Theme.Mix(Theme.Panel, tint, active ? .32f : clip.Id == _hover ? .23f : .14f), box);
                if (PostScene != null)
                {
                    Fill(Theme.Mix(Theme.Panel, tint, .38f), new(left, box.Top, box.Width, ScalePx(21)));
                    var titleLeft = Math.Max(Header, left) + gap;
                    if (right > titleLeft + gap)
                        Label(source.Name, new(titleLeft, box.Top, right - titleLeft - gap, ScalePx(21)), Theme.Text);
                }
                g.DrawRectangle(active ? accent : border, box);
                if (!Embedded && PostScene is null && box.Width >= gap * 2)
                    Label(source.Name, new(left + gap, box.Top, box.Width - gap * 2, ScalePx(24)), Theme.Text);
                var middle = box.Top + (Embedded ? box.Height / 2 : ScalePx(41));
                var amplitude = Embedded ? Math.Max(1, box.Height / 2 - ScalePx(2)) : ScalePx(16);
                using var pen = new Pen(tint);
                var peaks = Peaks(source);
                var until = Math.Min(Math.Min(right - 2, RightEdge), e.ClipRectangle.Right);
                for (var x = Math.Max(Math.Max(left + 2, Header), e.ClipRectangle.Left); x < until; x++)
                {
                    var from = clip.Offset + (int)((x - left) / Pixels);
                    var to = Math.Min(clip.Offset + clip.Length, clip.Offset + (int)((x + 1 - left) / Pixels));
                    var peak = 0;
                    for (var j = from / 64; j <= (to - 1) / 64 && j < peaks.Length; j++) peak = Math.Max(peak, peaks[j]);
                    var half = Math.Max(1, peak * amplitude / 32768);
                    if (PostScene != null) g.DrawLine(pen, x, box.Bottom - 2, x, box.Bottom - 2 - half * 2);
                    else g.DrawLine(pen, x, middle - half, x, middle + half);
                }
            }
        }
        g.Restore(rows);
        if (Embedded)
        {
            g.DrawLine(border, 0, 0, Width, 0);
            g.DrawLine(border, Header - 1, 0, Header - 1, Height);
            var end = Header + ((long)_frameCount - _firstFrame) * _frameWidth;
            if (end < Width)
            {
                var x = (int)Math.Max(Header, end);
                Fill(Color.FromArgb(105, Theme.App), new(x, 0, Width - x, Height));
                if (end >= Header) g.DrawLine(border, x, 0, x, Height);
            }
            if (_timeline.Tracks.IsEmpty && !_fileDrop.Covers(0, Row))
                Label(UiLocalization.T("Drop audio here"), new(gap * 2, 0, Header - gap * 3, Row), Theme.SecondaryText);
        }
        else if (PostScene is null && _timeline.Tracks.IsEmpty && !_fileDrop.Covers(Ruler, Ruler + Row))
            Label(UiLocalization.T("Drop audio here, import a file or record to create your first track."),
                new(Header + gap * 2, Ruler + gap, RightEdge - Header - gap * 2, Row), Theme.SecondaryText);
        var cursor = Embedded ? CursorX(_frame) + (_frameWidth % 2) * .5f : X(_cursor);
        if (cursor >= Header && cursor <= RightEdge)
        {
            using var needle = new Pen(Embedded ? Theme.Accent : Theme.Warning, ScalePx(2));
            g.DrawLine(needle, cursor, 0, cursor, BottomEdge);
            if (!Embedded) Fill(Theme.Warning, new((int)cursor - ScalePx(4), 0, ScalePx(9), ScalePx(6)));
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, Theme.Accent, Theme.App);
        _fileDrop.Draw(g);
    }

    private short[] Peaks(DubbingSource source)
    {
        if (_peaks.TryGetValue(source.Id, out var result)) return result;
        var pcm = MemoryMarshal.Cast<byte, short>(source.Pcm.Span);
        result = new short[(pcm.Length + 63) / 64];
        for (var i = 0; i < pcm.Length; i++)
        {
            var magnitude = Math.Min(short.MaxValue, Math.Abs((int)pcm[i]));
            if (magnitude > result[i / 64]) result[i / 64] = (short)magnitude;
        }
        return _peaks[source.Id] = result;
    }
}
