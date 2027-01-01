using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed class CharacterDirectionDial : Control
{
    private IReadOnlyList<string> _labels = [];
    private IReadOnlyList<int?> _angles = [];
    private Func<int, int, Image?>? _preview;
    private bool _directional;
    private bool _dragging;
    private int _selected = -1;
    private int _hover = -1;
    private int _wheelDelta;
    private Point? _artworkStart;
    internal event Action? DragArtwork;
    internal bool CanDragArtwork { get; set; }

    internal event Action<int>? Picked;
    internal event Action? Started;
    internal event Action? Completed;
    internal event Action? Canceled;

    internal CharacterDirectionDial()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        AccessibleRole = AccessibleRole.Slider;
        TabStop = true;
    }

    protected override Size DefaultSize => new(330, 210);

    // The host owns the preview and rebinds it as the selection changes.
    internal void Bind(IReadOnlyList<string> labels, IReadOnlyList<int?> angles, int selected,
        Func<int, int, Image?>? preview)
    {
        if (_dragging && labels.Count != _labels.Count) EndDrag(cancel: true);
        _labels = labels;
        _angles = angles;
        _directional = angles.Count == labels.Count && HasUniqueDirections(angles);
        _selected = (uint)selected < (uint)labels.Count ? selected : -1;
        _preview = preview;
        if (!_dragging) _hover = -1;
        AccessibleName = UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
            ? "角色朝向与帧选择" : "Character direction and frame";
        AccessibleDescription = _selected >= 0 ? labels[_selected] : null;
        Invalidate();
    }

    private static bool HasUniqueDirections(IReadOnlyList<int?> angles)
    {
        if (angles.Count is 0 or > 360) return false;
        Span<bool> used = stackalloc bool[360];
        used.Clear();
        foreach (var angle in angles)
        {
            if (!angle.HasValue) return false;
            var value = (angle.Value % 360 + 360) % 360;
            if (used[value]) return false;
            used[value] = true;
        }
        return true;
    }

    private float Unit => DeviceDpi / 96f;
    private PointF Center => new(ClientSize.Width / 2f, ClientSize.Height / 2f);
    private bool ShowDirections => _directional && _labels.Count <= 8
        && ClientSize.Height >= 155 * Unit && ClientSize.Width >= 188 * Unit;
    private float Radius => ShowDirections
        ? Math.Min(Center.X - 46 * Unit, Center.Y - Font.Height - 10 * Unit)
        : Math.Min(Center.X, Center.Y) - 11 * Unit;
    private float Degrees(int index) => _directional ? _angles[index].GetValueOrDefault() % 360
        : index * 360f / _labels.Count;

    private PointF Position(float degrees, float radius)
    {
        var angle = degrees * MathF.PI / 180;
        return new(Center.X + radius * MathF.Sin(angle), Center.Y + radius * MathF.Cos(angle));
    }

    private static RectangleF Circle(PointF center, float radius) =>
        new(center.X - radius, center.Y - radius, radius * 2, radius * 2);

    private Rectangle LabelBounds(int index)
    {
        if (!ShowDirections || Radius < 34 * Unit) return Rectangle.Empty;
        var degrees = Degrees(index);
        if (degrees % 45 != 0) return Rectangle.Empty;
        var pos = Position(degrees, Radius + Font.Height / 2f + 9 * Unit);
        if (degrees % 180 != 0)
        {
            // Side captions sit entirely outside the rail, even at ±90°.
            var sign = Math.Sign(pos.X - Center.X);
            var edge = Position(degrees, Radius).X + sign * 12 * Unit;
            var space = Math.Min(64 * Unit, sign > 0 ? Width - edge : edge);
            if (space < 32 * Unit) return Rectangle.Empty;
            pos.X = edge + sign * space / 2;
        }
        var width = Math.Min(64 * Unit, Math.Min(pos.X, Width - pos.X) * 2 - 2 * Unit);
        if (width < 32 * Unit) return Rectangle.Empty;
        return Rectangle.Round(new RectangleF(pos.X - width / 2, pos.Y - Font.Height / 2f, width, Font.Height));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var r = Radius;
        var u = Unit;
        if (r < 16 * u) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var background = Theme.EffectiveBackground(this);
        var accent = !Enabled ? Theme.DisabledText : SystemInformation.HighContrast
            ? SystemColors.Highlight : Theme.ReadableUiColor(background, Theme.Accent);
        var outline = Theme.Mix(background, Theme.Text, Enabled ? 0.30f : 0.15f);
        using var field = new SolidBrush(background);
        using var track = new Pen(outline, 1.5f * u);
        using var mark = new Pen(outline, u);
        using var dot = new SolidBrush(Enabled ? Theme.SecondaryText : Theme.DisabledText);
        using var active = new SolidBrush(accent);
        using var halo = new SolidBrush(Color.FromArgb(48, accent));
        g.DrawEllipse(track, Circle(Center, r));
        if (r >= 48 * u)
        {
            for (var angle = 0; angle < 360; angle += 5)
                g.DrawLine(mark, Position(angle, r - (angle % 15 == 0 ? 7 : 4) * u), Position(angle, r - 2 * u));
        }

        var radius = r - 10 * u;
        if (_selected >= 0 && _preview?.Invoke(_selected, (int)Math.Ceiling(2 * radius)) is { } image)
        {
            // Fit the diagonal inside the ticks without clipping the artwork's corners.
            var aspect = (float)Math.Min(image.Width, image.Height) / Math.Max(image.Width, image.Height);
            var extent = radius / MathF.Sqrt(1 + aspect * aspect);
            CharacterFrameStrip.DrawFitted(g, image, Rectangle.Round(Circle(Center, extent)));
        }
        else if (_selected >= 0)
            DrawCaption(_labels[_selected], Rectangle.Round(Circle(Center, r * 0.65f)), dot.Color);
        else
        {
            using var add = new Pen(Theme.Accent, 2.5f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(add, Position(0, 11 * u), Position(180, 11 * u));
            g.DrawLine(add, Position(-90, 11 * u), Position(90, 11 * u));
        }

        // Avoid drawing thousands of indistinguishable dots on long symbol timelines.
        if (_labels.Count <= 48)
        {
            for (var i = 0; i < _labels.Count; ++i)
            {
                var point = Position(Degrees(i), r);
                var hot = i == _hover;
                if (hot) g.FillEllipse(halo, Circle(point, 8 * u));
                if (i != _selected)
                    g.FillEllipse(hot ? active : dot, Circle(point, (hot ? 4 : _labels.Count > 24 ? 2 : 3) * u));
                var bounds = LabelBounds(i);
                if (!bounds.IsEmpty)
                    DrawCaption(_labels[i], bounds, i == _selected || hot ? accent : dot.Color);
            }
        }
        if (_selected >= 0)
        {
            var angle = Degrees(_selected);
            var point = Position(angle, r);
            var arc = Math.Min(32, 270f / _labels.Count);
            using var highlight = new Pen(accent, 3 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(highlight, Circle(Center, r), 90 - angle - arc / 2, arc);
            g.FillEllipse(halo, Circle(point, (_dragging ? 11 : 9) * u));
            g.FillEllipse(active, Circle(point, 6 * u));
            g.FillEllipse(field, Circle(point, 2.5f * u));
        }
        if (Focused && ShowFocusCues) Theme.DrawKeyboardFocus(g, ClientRectangle, accent, background);

        void DrawCaption(string text, Rectangle bounds, Color color) =>
            TextRenderer.DrawText(g, text, Font, bounds, color, TextFormatFlags.HorizontalCenter
                | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private int Hit(Point pt)
    {
        if (_labels.Count == 0 || Radius < 16 * Unit) return -1;
        var dx = pt.X - Center.X;
        var dy = pt.Y - Center.Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        if (distance < (_dragging ? 0.2f : 0.65f) * Radius) return -1;
        var angle = MathF.Atan2(dx, dy) * 180 / MathF.PI;
        var nearest = -1;
        var best = float.MaxValue;
        if (_directional)
        {
            for (var i = 0; i < _labels.Count; ++i)
            {
                if (LabelBounds(i).Contains(pt)) return i;
                var delta = Math.Abs(MathF.IEEERemainder(angle - Degrees(i), 360));
                if (delta >= best) continue;
                nearest = i;
                best = delta;
            }
        }
        else nearest = (int)Math.Round((angle + 360) / 360 * _labels.Count) % _labels.Count;
        return !_dragging && distance > Radius + 12 * Unit ? -1 : nearest;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _dragging) return;
        if (CanDragArtwork && OnArtwork(e.Location))
        {
            _artworkStart = e.Location;
            Capture = true;
            return;
        }
        if (Hit(e.Location) < 0) return;
        Focus();
        Capture = true;
        _dragging = true;
        Started?.Invoke();
        if (_dragging) Pick(Hit(e.Location));
        Invalidate();
    }

    private bool OnArtwork(Point location) =>
        MathF.Pow(location.X - Center.X, 2) + MathF.Pow(location.Y - Center.Y, 2) < MathF.Pow(Radius * 0.65f, 2);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_artworkStart is { } start && e.Button == MouseButtons.Left)
        {
            if (Math.Abs(e.X - start.X) + Math.Abs(e.Y - start.Y) < SystemInformation.DragSize.Width) return;
            _artworkStart = null;
            Capture = false;
            DragArtwork?.Invoke();
            return;
        }
        var next = Hit(e.Location);
        Cursor = CanDragArtwork && OnArtwork(e.Location) && !_dragging ? Cursors.SizeAll
            : next >= 0 ? Cursors.Hand : Cursors.Default;
        if (_hover != next)
        {
            _hover = next;
            Invalidate();
        }
        if (_dragging) Pick(next);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) EndDrag(cancel: false);
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) _artworkStart = null;
        if (!Capture) EndDrag(cancel: true);
        base.OnMouseCaptureChanged(e);
    }

    private void EndDrag(bool cancel)
    {
        if (!_dragging) return;
        _dragging = false;
        if (Capture) Capture = false;
        if (cancel) Canceled?.Invoke();
        else Completed?.Invoke();
        Invalidate();
    }

    private void Pick(int index)
    {
        if ((uint)index >= (uint)_labels.Count || _selected == index) return;
        _selected = index;
        Picked?.Invoke(index);
        Invalidate();
    }

    private void Step(int delta)
    {
        if (_dragging || _labels.Count == 0 || delta == 0) return;
        var index = _selected < 0 ? 0 : (_selected + delta % _labels.Count + _labels.Count) % _labels.Count;
        if (index == _selected) return;
        Started?.Invoke();
        Pick(index);
        Completed?.Invoke();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Enabled && !_dragging && _labels.Count > 1)
        {
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
            _wheelDelta += e.Delta;
            Step(_wheelDelta / SystemInformation.MouseWheelScrollDelta);
            _wheelDelta %= SystemInformation.MouseWheelScrollDelta;
        }
        base.OnMouseWheel(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _dragging)
        {
            EndDrag(cancel: true);
            return true;
        }
        if (keyData is Keys.Left or Keys.Down or Keys.Right or Keys.Up)
        {
            Step(keyData is Keys.Left or Keys.Down ? -1 : 1);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        EndDrag(cancel: true);
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        if (!Enabled) EndDrag(cancel: true);
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) EndDrag(cancel: true);
        base.Dispose(disposing);
    }
}
