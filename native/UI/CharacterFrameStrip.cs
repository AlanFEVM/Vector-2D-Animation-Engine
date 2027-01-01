using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed class CharacterFrameStrip : Control
{
    private IReadOnlyList<string> _labels = [];
    private Func<int, int, Image?>? _preview;
    private int _selected = -1;
    private int _first;
    private int _wheelDelta;
    private const int Previous = -2, Next = -3;
    private int _hover = -1;

    internal event Action<int>? Picked;
    internal sealed record ReviewOptions(Func<int, bool> Selected, Func<int, (string Caption, int Layers)> Describe,
        Action<int, Keys> Pick, Action SelectAll);
    internal ReviewOptions? Review { get; init; }

    internal CharacterFrameStrip()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        AccessibleRole = AccessibleRole.List;
        TabStop = true;
    }

    protected override Size DefaultSize => new(330, 82);

    internal void Bind(IReadOnlyList<string> labels, int selected, Func<int, int, Image?>? preview)
    {
        _labels = labels;
        _preview = preview;
        _selected = (uint)selected < (uint)labels.Count ? selected : -1;
        AccessibleName = UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
            ? "角色帧缩略图" : "Character frame thumbnails";
        AccessibleDescription = _selected >= 0 ? labels[_selected] : null;
        RevealSelection();
    }

    private int Px(int logical) => Math.Max(1, (int)Math.Round(logical * DeviceDpi / 96f));
    private int MinimumCell => Review != null ? Px(90) : Px(_labels.Count <= 6 ? 32 : 48);
    private int Gutter => _labels.Count > Math.Max(1, Width / MinimumCell) ? Math.Min(Width / 5, Px(18)) : 0;
    private int PageSize => Math.Max(1, (Width - 2 * Gutter) / MinimumCell);
    private int CellWidth => Math.Min(Px(Review != null ? 180 : 82), (Width - 2 * Gutter) / Math.Min(PageSize, Math.Max(1, _labels.Count)));

    private void RevealSelection()
    {
        var count = PageSize;
        _first = Math.Clamp(_first, 0, Math.Max(0, _labels.Count - count));
        if (_selected >= 0) _first = Math.Clamp(_first, _selected - count + 1, _selected);
        _hover = -1;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RevealSelection();
    }

    private void ScrollBy(int amount)
    {
        _first = Math.Clamp(_first + amount, 0, Math.Max(0, _labels.Count - PageSize));
        _hover = -1;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var width = CellWidth;
        if (width < Px(12) || Height < Px(10)) return;
        var g = e.Graphics;
        var gutter = Gutter;
        var count = PageSize;
        var background = Theme.EffectiveBackground(this);
        var accent = !Enabled ? Theme.DisabledText : SystemInformation.HighContrast
            ? SystemColors.Highlight : Theme.ReadableUiColor(background, Theme.Accent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(Theme.Field);
        using var border = new Pen(Theme.Border, Px(1));
        for (var i = _first; i < Math.Min(_first + count, _labels.Count); ++i)
        {
            var rect = new Rectangle(gutter + width * (i - _first), 0, width, Height);
            rect.Inflate(-Px(2), -Px(3));
            if (!rect.IntersectsWith(e.ClipRectangle)) continue;
            var selected = Review?.Selected(i) ?? i == _selected;
            var hot = i == _hover && Enabled;
            fill.Color = !Enabled ? Theme.DisabledSurface : selected ? Theme.AccentSurface
                : hot ? Theme.FieldHover : Theme.Field;
            border.Color = selected ? accent : hot ? Theme.BorderHover : Theme.Border;
            border.Width = Px(selected ? 2 : 1);
            Theme.PaintUiSurface(g, fill, border, rect);
            rect.Inflate(-Px(1), -Px(4));
            var caption = new Rectangle(rect.Left, rect.Bottom - Font.Height, rect.Width, Font.Height);
            if (caption.Top < rect.Top) continue;
            if (Review is { } review)
            {
                var (name, layers) = review.Describe(i);
                var ink = Theme.ReadableText(fill.Color, selected ? Theme.AccentLabel : Theme.SecondaryText);
                var info = new Rectangle(rect.Left + Px(5), rect.Top, rect.Width - Px(10), Font.Height);
                if (layers > 1)
                {
                    var layerCount = layers.ToString();
                    var widthNeeded = TextRenderer.MeasureText(g, layerCount, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                    var badge = new Rectangle(info.Right - widthNeeded - Font.Height, info.Top, Font.Height, Font.Height);
                    SvgIcons.Draw(g, SvgIconKind.Objects, badge, ink);
                    TextRenderer.DrawText(g, layerCount, Font, new Rectangle(badge.Right, info.Top, widthNeeded, info.Height),
                        ink, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                    info.Width = Math.Max(0, badge.Left - info.Left - Px(3));
                }
                TextRenderer.DrawText(g, name, Font, info, ink, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
                    | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                rect.Y += Font.Height + Px(4);
                rect.X += Px(6);
                rect.Width -= Px(12);
            }
            var imageBounds = new Rectangle(rect.Left, rect.Top, rect.Width, caption.Top - rect.Top - Px(2));
            if (imageBounds.Height > 0 && _preview?.Invoke(i, Math.Max(imageBounds.Width, imageBounds.Height)) is { } preview)
                DrawFitted(g, preview, imageBounds);
            var color = !Enabled ? Theme.DisabledText : Theme.ReadableText(fill.Color,
                selected ? Theme.AccentLabel : hot ? Theme.Text : Theme.SecondaryText);
            TextRenderer.DrawText(g, _labels[i], Font, caption, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        if (gutter >= Px(10))
        {
            DrawChevron(Previous, gutter / 2f, -1, _first > 0);
            DrawChevron(Next, Width - gutter / 2f, 1, _first + count < _labels.Count);
        }
        if (Focused && ShowFocusCues) Theme.DrawKeyboardFocus(g, ClientRectangle, accent, background);

        void DrawChevron(int target, float x, int sign, bool available)
        {
            var y = Height / 2f;
            var color = !available || !Enabled ? Theme.DisabledText : _hover == target ? accent : Theme.Text;
            using var pen = new Pen(color, Px(2)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(pen, new PointF[] { new(x - sign * Px(2), y - Px(5)),
                new(x + sign * Px(2), y), new(x - sign * Px(2), y + Px(5)) });
        }
    }

    // Both controls borrow images from the panel's preview cache.
    internal static void DrawFitted(Graphics graphics, Image image, Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var scale = Math.Min((float)bounds.Width / image.Width, (float)bounds.Height / image.Height);
        var w = image.Width * scale;
        var h = image.Height * scale;
        var target = new RectangleF(bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h);
        var previous = graphics.Save();
        try
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(image, target);
        }
        finally { graphics.Restore(previous); }
    }

    internal bool HitsFrame(Point pt) => Hit(pt) >= 0;

    private int Hit(Point pt)
    {
        if (!ClientRectangle.Contains(pt) || CellWidth <= 0) return -1;
        if (pt.X < Gutter) return _first > 0 ? Previous : -1;
        if (pt.X >= Width - Gutter) return _first + PageSize < _labels.Count ? Next : -1;
        var column = (pt.X - Gutter) / CellWidth;
        return column < PageSize && _first + column < _labels.Count ? _first + column : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hover = Hit(e.Location);
        if (_hover == hover) return;
        _hover = hover;
        Cursor = _hover == -1 ? Cursors.Default : Cursors.Hand;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        var hit = Hit(e.Location);
        if (hit is Previous or Next) ScrollBy(hit == Previous ? -PageSize : PageSize);
        else if (hit >= 0) SelectFrame(hit);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_labels.Count > PageSize)
        {
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
            _wheelDelta += e.Delta;
            ScrollBy(-_wheelDelta / SystemInformation.MouseWheelScrollDelta);
            _wheelDelta %= SystemInformation.MouseWheelScrollDelta;
        }
        base.OnMouseWheel(e);
    }

    private void SelectFrame(int index)
    {
        if (Review != null)
        {
            Review.Pick(index, ModifierKeys);
            return;
        }
        if (_selected == index) return;
        _selected = index;
        RevealSelection();
        Picked?.Invoke(index);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (Review != null && keyData == (Keys.Control | Keys.A))
        {
            Review.SelectAll();
            return true;
        }
        var next = (Review != null ? keyData & ~Keys.Shift : keyData) switch
        {
            Keys.Left => _selected - 1,
            Keys.Right => _selected + 1,
            Keys.PageUp => _selected - PageSize,
            Keys.PageDown => _selected + PageSize,
            Keys.Home => 0,
            Keys.End => _labels.Count - 1,
            _ => (int?)null
        };
        if (next is null || _labels.Count == 0) return base.ProcessCmdKey(ref msg, keyData);
        SelectFrame(Math.Clamp(next.Value, 0, _labels.Count - 1));
        return true;
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }
}
