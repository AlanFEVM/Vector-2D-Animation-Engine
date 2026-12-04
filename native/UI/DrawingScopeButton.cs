namespace VectorAnimationEngine;

internal sealed class DrawingScopeButton : Button
{
    private bool _current = true;
    private bool _hover;
    private bool _pressed;

    public DrawingScopeButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.UiFont(8.5f, FontStyle.Bold);
        AccessibleRole = AccessibleRole.ButtonDropDown;
        MouseEnter += (_, _) => { _hover = true; Invalidate(); };
        MouseLeave += (_, _) => { _hover = false; Invalidate(); };
        MouseDown += (_, eventArgs) => { _pressed = eventArgs.Button == MouseButtons.Left; Invalidate(); };
        MouseUp += (_, _) => { _pressed = false; Invalidate(); };
        MouseCaptureChanged += (_, _) => { _pressed = false; Invalidate(); };
    }

    public int PreferredScopeWidth
    {
        get
        {
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            var textWidth = new[] { UiLocalization.T("Symbol Canvas"), UiLocalization.T("Free Canvas") }
                .Max(label => TextRenderer.MeasureText(label, Font, Size.Empty, flags).Width);
            return textWidth + (int)Math.Ceiling(54 * DeviceDpi / 96f);
        }
    }

    public bool CurrentScope
    {
        get => _current;
        set
        {
            _current = value;
            AccessibleName = UiLocalization.T(_current ? "Symbol Canvas" : "Free Canvas");
            Invalidate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down)
        {
            PerformClick();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var scale = DeviceDpi / 96f;
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Top);
        var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var surface = SystemInformation.HighContrast ? SystemColors.Control
            : Theme.Mix(Theme.PanelStrong, Theme.Accent, _pressed ? 0.18f : _hover ? 0.12f : 0.04f);
        var foreground = !Enabled ? Theme.DisabledText
            : SystemInformation.HighContrast ? SystemColors.ControlText : Theme.Text;
        using var fill = new SolidBrush(surface);
        using var border = new Pen(SystemInformation.HighContrast ? SystemColors.ControlText
            : _hover && Enabled ? Theme.Accent : Theme.ControlOutline, Math.Max(1, scale));
        Theme.FillUiRectangle(e.Graphics, fill, bounds);
        Theme.DrawUiRectangle(e.Graphics, border, bounds);
        var iconSize = (int)Math.Round(16 * scale);
        SvgIcons.Draw(e.Graphics, _current ? SvgIconKind.Objects : SvgIconKind.Pencil,
            new Rectangle((int)(8 * scale), (Height - iconSize) / 2, iconSize, iconSize), foreground);
        var labelBounds = Rectangle.FromLTRB((int)(30 * scale), 0, Width - (int)(22 * scale), Height);
        TextRenderer.DrawText(e.Graphics, UiLocalization.T(_current ? "Symbol Canvas" : "Free Canvas"),
            Font, labelBounds, foreground, TextFormatFlags.Left | TextFormatFlags.VerticalCenter
            | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix
            | TextFormatFlags.NoPadding);
        using var arrow = new Pen(foreground, Math.Max(1, scale));
        var centerX = Width - 12 * scale;
        var centerY = Height / 2f;
        e.Graphics.DrawLines(arrow, new[] {
            new PointF(centerX - 3 * scale, centerY - scale),
            new PointF(centerX, centerY + 2 * scale),
            new PointF(centerX + 3 * scale, centerY - scale) });
        if (Focused && ShowFocusCues) Theme.DrawKeyboardFocus(e.Graphics, Rectangle.Inflate(bounds, -3, -3));
    }
}
