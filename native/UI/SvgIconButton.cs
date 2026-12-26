namespace VectorAnimationEngine;

internal sealed class SegmentedButton : Button
{
    public bool CompactText { get; set; }
    public bool BoldText { get; init; }
    public bool ShowSelectionIndicator { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!ShowSelectionIndicator || !UiMotion.IsActive(this)) return;
        var scale = DeviceDpi / 96f;
        var width = Math.Min(Width - 12f * scale,
            TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width);
        if (width <= 0) return;
        using var indicator = new SolidBrush(SystemInformation.HighContrast
            ? SystemColors.HighlightText : Enabled ? Theme.Accent : Theme.DisabledText);
        e.Graphics.FillRectangle(indicator, (Width - width) / 2f,
            Height - 2f * scale, width, Math.Max(1f, scale));
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new ButtonStateAccessibleObject(this);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (SegmentedButtonNavigation.TryMove(this, e)) return;
        base.OnKeyDown(e);
    }
}

internal class SvgIconButton : Button
{
    private const int WmLeftButtonDoubleClick = 0x0203;
    private readonly SvgIconBitmapCache _iconCache = new();
    private SvgIconBitmapCache? _outlineCache;
    private Font? _belowIconLabelFont;

    public SvgIconButton(SvgIconKind icon)
    {
        Icon = icon;
        Text = string.Empty;
        Width = Theme.IconButtonSize;
        Height = Theme.IconButtonSize;
        AccessibleRole = AccessibleRole.PushButton;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    public SvgIconKind Icon { get; set; }

    public bool ShowsToolGroupIndicator { get; set; }
    public bool ShowsLabelBelowIcon { get; set; }
    public string? CompactLabel { get; init; }
    public bool IsInspectorSubpage { get; set; }

    // Keep the button interactive so it can explain the workspace requirement.
    public bool IsContextUnavailable { get; set; }

    // Inspector headers keep a stable surface while the chevron shows the expansion state.
    public bool IsDisclosureHeader { get; set; }
    public bool UseInspectorSectionText { get; set; }
    private Color _lastSectionSurface;

    internal Color SectionHeaderSurface
    {
        get
        {
            var surface = InspectorModuleStyle.SectionSurface;
            return !Enabled || IsContextUnavailable || SystemInformation.HighContrast
                ? surface
                : Theme.Mix(surface, Theme.Text, Capture ? 0.08f : UiMotion.HoverProgress(this) * 0.045f);
        }
    }

    protected override void OnInvalidated(InvalidateEventArgs e)
    {
        base.OnInvalidated(e);
        if (!IsDisclosureHeader || !UseInspectorSectionText || !Visible || Parent is not { } host) return;
        var surface = SectionHeaderSurface;
        if (_lastSectionSurface == surface) return;
        _lastSectionSurface = surface;

        // The card is painted behind the button, sometimes through a transparent layout panel.
        var top = Top;
        while (host.BackColor.A == 0 && host.Parent is { } outer)
        {
            top += host.Top;
            host = outer;
        }
        var inset = ScaleLogical(InspectorModuleStyle.SectionInset);
        host.Invalidate(new Rectangle(0, top - inset, host.ClientSize.Width, Height + 2 * inset));
    }

    public bool IsInspectorPageHeader { get; set; }

    internal bool IsHeaderAction { get; set; }
    internal int LogicalIconSize { get; init; }
    public bool IsOverlayIcon { get; set; }

    protected override AccessibleObject CreateAccessibilityInstance() => new ButtonStateAccessibleObject(this);

    protected override void OnClick(EventArgs e)
    {
        if (!IsContextUnavailable) base.OnClick(e);
    }

    protected override void WndProc(ref Message m)
    {
        // WinForms Button treats a native double-click as two clicks.
        if (IsContextUnavailable && m.Msg == WmLeftButtonDoubleClick)
        {
            var position = unchecked((int)m.LParam.ToInt64());
            OnMouseDoubleClick(new MouseEventArgs(MouseButtons.Left, 2,
                unchecked((short)position), (short)(position >> 16), 0));
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (SegmentedButtonNavigation.TryMove(this, e)) return;
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var iconScale = UiMotion.IconScale(this);
        if (IsOverlayIcon && Parent is { } parent)
        {
            var state = e.Graphics.Save();
            try
            {
                e.Graphics.TranslateTransform(-Left, -Top);
                var parentArgs = new PaintEventArgs(e.Graphics, Bounds);
                InvokePaintBackground(parent, parentArgs);
                InvokePaint(parent, parentArgs);
            }
            finally { e.Graphics.Restore(state); }
            var hovered = UiMotion.HoverProgress(this) > 0.05f || Capture;
            var color = !Enabled ? Theme.DisabledText : hovered ? Theme.AccentLabel : Color.FromArgb(235, 35, 35, 35);
            var outline = ClientRectangle;
            outline.Offset(ScaleLogical(1), ScaleLogical(1));
            _outlineCache ??= new SvgIconBitmapCache();
            _outlineCache.Draw(e.Graphics, Icon, outline, Color.FromArgb(220, Color.White), iconScale);
            _iconCache.Draw(e.Graphics, Icon, ClientRectangle, color, iconScale);
            if (Focused && ShowFocusCues)
                Theme.DrawKeyboardFocus(e.Graphics, Rectangle.Inflate(ClientRectangle, -ScaleLogical(2), -ScaleLogical(2)));
            return;
        }
        var active = UiMotion.IsActive(this);
        var available = Enabled && !IsContextUnavailable;
        var hover = UiMotion.HoverProgress(this);
        var role = Theme.ButtonRoleFor(this);
        var toolbar = role == ButtonVisualRole.Toolbar;
        var borderless = role is ButtonVisualRole.Toolbar or ButtonVisualRole.Segmented;
        var parentBack = ShowsLabelBelowIcon && IsHeaderAction ? Theme.PanelStrong : Parent?.BackColor ?? Theme.Top;
        var fillsButton = !borderless || active || hover > 0.01f || Capture;
        var section = IsDisclosureHeader && UseInspectorSectionText;
        var actualBackground = section ? SectionHeaderSurface
            : IsDisclosureHeader || !fillsButton ? parentBack : BackColor;
        var leftPalette = IsHeaderAction && Parent is FlowLayoutPanel { FlowDirection: FlowDirection.TopDown, AccessibleRole: AccessibleRole.ToolBar };
        var paletteButton = leftPalette || (IsHeaderAction && ShowsLabelBelowIcon);
        if (paletteButton && available && !active && !SystemInformation.HighContrast)
            actualBackground = Capture ? Theme.AccentPressedSurface : Theme.Mix(parentBack, Theme.PanelHover, hover);
        if (IsHeaderAction && active && !SystemInformation.HighContrast)
            actualBackground = Capture ? Theme.AccentPressedSurface : Theme.Mix(Theme.AccentSurface, Theme.AccentHoverSurface, hover);
        var disclosureEmphasized = IsDisclosureHeader && ((!section && !IsInspectorPageHeader && active) || hover > 0.01f || Capture);
        var disclosureText = section ? Theme.Text : Theme.PanelSecondaryText;
        var foreground = SystemInformation.HighContrast
            ? IsDisclosureHeader
                ? !available ? SystemColors.GrayText : disclosureEmphasized ? SystemColors.HotTrack : SystemColors.ControlText
                : available ? ForeColor : SystemColors.GrayText
            : available
                ? Theme.ReadableText(actualBackground, IsDisclosureHeader ? disclosureEmphasized ? Theme.AccentLabel : disclosureText : ForeColor)
                : Theme.ReadableText(actualBackground, Theme.DisabledText);
        if (IsHeaderAction && available && !active && !SystemInformation.HighContrast)
            foreground = Theme.ReadableText(actualBackground, hover > 0.05f ? Theme.Text : Theme.PanelSecondaryText);
        else if (!IsDisclosureHeader && toolbar && Theme.IsLight && !active && available && !SystemInformation.HighContrast)
        {
            foreground = Theme.ReadableUiColor(actualBackground, Theme.Muted);
        }
        var borderColor = SystemInformation.HighContrast
            ? active ? SystemColors.HighlightText : SystemColors.ControlText
            : Theme.ControlOutline;
        var borderWidth = Math.Max(1f, DeviceDpi / 96f);
        using var border = new Pen(borderColor, borderWidth);
        e.Graphics.Clear(section ? actualBackground : parentBack);
        var drawsBorder = section && SystemInformation.HighContrast
            || !IsDisclosureHeader && (!IsHeaderAction || SystemInformation.HighContrast) && (!borderless || active || hover > 0.05f || Focused);
        using var surface = new SolidBrush(actualBackground);
        Theme.PaintUiSurface(e.Graphics, surface, drawsBorder ? border : null, ClientRectangle);
        if (paletteButton && active)
        {
            using var marker = new SolidBrush(SystemInformation.HighContrast ? SystemColors.HighlightText : foreground);
            var bounds = leftPalette
                ? new Rectangle(ScaleLogical(1), Height / 4, ScaleLogical(2), Height / 2)
                : new Rectangle(Width / 4, Height - ScaleLogical(3), Width / 2, ScaleLogical(2));
            Theme.FillUiRectangle(e.Graphics, marker, bounds);
        }
        else if (!IsDisclosureHeader && toolbar && active && !IsHeaderAction)
        {
            using var activeBar = new SolidBrush(SystemInformation.HighContrast ? SystemColors.HighlightText : Theme.Accent);
            var barInset = ScaleLogical(4);
            e.Graphics.FillRectangle(
                activeBar,
                ScaleLogical(1),
                barInset,
                ScaleLogical(2),
                Math.Max(0, Height - barInset * 2));
        }

        var hasLabel = !string.IsNullOrWhiteSpace(Text);
        var iconSlot = IsDisclosureHeader ? ScaleLogical(22) : hasLabel ? Math.Min(ScaleLogical(Theme.IconButtonSize), Height) : Width;
        var chevronSize = ScaleLogical(16);
        var iconBounds = IsDisclosureHeader
            ? new Rectangle(ScaleLogical(3), (Height - chevronSize) / 2, chevronSize, chevronSize)
            : hasLabel
            ? new Rectangle(ScaleLogical(2), 0, iconSlot, Height)
            : ClientRectangle;
        if (!hasLabel && Parent?.AccessibleRole == AccessibleRole.ToolBar)
        {
            // Keep toolbar glyphs square when the horizontal hit area grows.
            var side = Math.Min(Width, Height);
            iconBounds = new Rectangle((Width - side) / 2, (Height - side) / 2, side, side);
        }
        if (ShowsLabelBelowIcon)
        {
            var iconSize = Math.Min(Math.Max(1, Width), Math.Min(ScaleLogical(30), Math.Max(1, Height - ScaleLogical(22))));
            iconBounds = new Rectangle((Width - iconSize) / 2, ScaleLogical(2), iconSize, iconSize);
        }
        if (IsInspectorSubpage || LogicalIconSize > 0)
        {
            var iconSize = Math.Min(ScaleLogical(LogicalIconSize > 0 ? LogicalIconSize : 20), Math.Min(Width, Height));
            iconBounds = new Rectangle((Width - iconSize) / 2, (Height - iconSize) / 2, iconSize, iconSize);
        }
        var iconPadding = ShowsLabelBelowIcon
            ? Math.Min(ScaleLogical(1), Math.Max(0, (iconBounds.Width - 1) / 2)) : 0;
        var iconColor = section && available && Icon == SvgIconKind.ChevronDown && !SystemInformation.HighContrast
            ? Theme.ReadableUiColor(actualBackground, Theme.AccentLabel) : foreground;
        _iconCache.Draw(e.Graphics, Icon, Rectangle.Inflate(iconBounds, -iconPadding, -iconPadding), iconColor, iconScale);
        if (hasLabel)
        {
            var labelFont = ShowsLabelBelowIcon ? _belowIconLabelFont ??= Theme.UiFont(8f) : Font;
            var textBounds = new Rectangle(
                iconSlot + ScaleLogical(IsDisclosureHeader ? 2 : 8),
                ScaleLogical(1),
                Math.Max(0, Width - iconSlot - ScaleLogical(IsDisclosureHeader ? 8 : 14)),
                Math.Max(0, Height - ScaleLogical(2)));
            if (ShowsLabelBelowIcon)
                textBounds = new Rectangle(
                    ScaleLogical(2), iconBounds.Bottom + ScaleLogical(1), Math.Max(0, Width - ScaleLogical(4)),
                    Math.Max(0, Math.Min(labelFont.Height + ScaleLogical(2), Height - iconBounds.Bottom - ScaleLogical(3))));
            var label = Text;
            if (ShowsLabelBelowIcon && CompactLabel is { } compact
                && TextRenderer.MeasureText(e.Graphics, label, labelFont, Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width > textBounds.Width)
                label = UiLocalization.T(compact);
            TextRenderer.DrawText(
                e.Graphics,
                label,
                labelFont,
                textBounds,
                foreground,
                (ShowsLabelBelowIcon ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }
        if (ShowsToolGroupIndicator)
        {
            using var indicator = new SolidBrush(
                SystemInformation.HighContrast
                    ? active ? SystemColors.HighlightText : foreground
                    : active ? Theme.Accent : Color.FromArgb(220, foreground));
            var far = ScaleLogical(4);
            var near = ScaleLogical(10);
            e.Graphics.FillPolygon(indicator, new Point[]
            {
                new Point(Width - near, Height - far),
                new Point(Width - far, Height - far),
                new Point(Width - far, Height - near)
            });
        }
        if (Focused && ShowFocusCues)
        {
            var focusInset = ScaleLogical(3);
            Theme.DrawKeyboardFocus(
                e.Graphics,
                Rectangle.Inflate(ClientRectangle, -focusInset, -focusInset),
                SystemInformation.HighContrast
                    ? IsDisclosureHeader ? SystemColors.ControlText : SystemColors.HighlightText
                    : Theme.ReadableUiColor(actualBackground, Theme.AccentLabel),
                actualBackground);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _iconCache.Dispose();
            _outlineCache?.Dispose();
            _belowIconLabelFont?.Dispose();
        }
        base.Dispose(disposing);
    }

    private int ScaleLogical(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96f));
}

internal sealed class SvgIconBitmapCache : IDisposable
{
    private Bitmap? _bitmap;
    private Bitmap? _hoverBitmap;
    private SvgIconKind _icon;
    private Size _size;
    private int _colorArgb;
    private float _dpiX;
    private float _dpiY;

    public void Draw(Graphics graphics, SvgIconKind icon, Rectangle bounds, Color color, float scale = 1f)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var size = bounds.Size;
        var colorArgb = color.ToArgb();
        var dpiX = NormalizeDpi(graphics.DpiX);
        var dpiY = NormalizeDpi(graphics.DpiY);
        if (_icon != icon
            || _size != size
            || _colorArgb != colorArgb
            || Math.Abs(_dpiX - dpiX) > 0.01f
            || Math.Abs(_dpiY - dpiY) > 0.01f)
        {
            Clear();
            _icon = icon;
            _size = size;
            _colorArgb = colorArgb;
            _dpiX = dpiX;
            _dpiY = dpiY;
        }

        // Only the two resting sizes need a sharp vector raster. Never cache tween sizes.
        if (scale == UiMotion.HoverScale)
        {
            _hoverBitmap ??= Rasterize(color, scale);
            graphics.DrawImageUnscaled(_hoverBitmap, bounds.Location);
            return;
        }

        _bitmap ??= Rasterize(color, 1f);
        if (scale == 1f)
        {
            graphics.DrawImageUnscaled(_bitmap, bounds.Location);
            return;
        }

        var destination = RectangleF.Inflate(bounds, bounds.Width * (scale - 1f) / 2f, bounds.Height * (scale - 1f) / 2f);
        var offset = graphics.PixelOffsetMode;
        try
        {
            graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            graphics.DrawImage(_bitmap, destination, new RectangleF(Point.Empty, size), GraphicsUnit.Pixel);
        }
        finally { graphics.PixelOffsetMode = offset; }
    }

    private Bitmap Rasterize(Color color, float scale)
    {
        var bitmap = new Bitmap(_size.Width, _size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            bitmap.SetResolution(_dpiX, _dpiY);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(Color.Transparent);
            if (scale != 1f)
            {
                graphics.TranslateTransform(_size.Width * (1f - scale) / 2f, _size.Height * (1f - scale) / 2f);
                graphics.ScaleTransform(scale, scale);
            }
            SvgIcons.Draw(graphics, _icon, new Rectangle(Point.Empty, _size), color);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    public void Dispose() => Clear();

    private void Clear()
    {
        _bitmap?.Dispose();
        _bitmap = null;
        _hoverBitmap?.Dispose();
        _hoverBitmap = null;
    }

    private static float NormalizeDpi(float dpi) =>
        float.IsFinite(dpi) && dpi > 0f ? Math.Clamp(dpi, 48f, 960f) : 96f;
}

internal sealed class ButtonStateAccessibleObject(Button owner) : Control.ControlAccessibleObject(owner)
{
    public override AccessibleStates State
    {
        get
        {
            var state = base.State;
            if (!UiMotion.IsActive(owner)) return state;
            return owner.AccessibleRole switch
            {
                AccessibleRole.PageTab => state | AccessibleStates.Selected,
                AccessibleRole.RadioButton or AccessibleRole.CheckButton => state | AccessibleStates.Checked,
                _ => state
            };
        }
    }
}

internal static class SegmentedButtonNavigation
{
    public static bool TryMove(Button current, KeyEventArgs e)
    {
        if (current.AccessibleRole != AccessibleRole.RadioButton
            || e.Modifiers != Keys.None
            || current.Parent is null)
        {
            return false;
        }

        var candidates = current.Parent.Controls
            .OfType<Button>()
            .Where(button => button.Visible && button.Enabled && button.AccessibleRole == AccessibleRole.RadioButton);
        if (current.Parent is TableLayoutPanel table)
        {
            var row = table.GetRow(current);
            candidates = candidates.Where(button => table.GetRow(button) == row);
        }

        var buttons = candidates
            .OrderBy(button => button.Top)
            .ThenBy(button => button.Left)
            .ToArray();
        var index = Array.IndexOf(buttons, current);
        if (index < 0 || buttons.Length < 2) return false;

        var targetIndex = e.KeyCode switch
        {
            Keys.Left or Keys.Up => (index - 1 + buttons.Length) % buttons.Length,
            Keys.Right or Keys.Down => (index + 1) % buttons.Length,
            Keys.Home => 0,
            Keys.End => buttons.Length - 1,
            _ => -1
        };
        if (targetIndex < 0) return false;

        buttons[targetIndex].Focus();
        buttons[targetIndex].PerformClick();
        e.Handled = true;
        e.SuppressKeyPress = true;
        return true;
    }
}

internal sealed class SvgToggleButton : CheckBox
{
    private readonly SvgIconBitmapCache _iconCache = new();

    public SvgToggleButton(SvgIconKind icon, string name)
    {
        Icon = icon;
        Text = string.Empty;
        AccessibleName = name;
        Width = 32;
        Height = 32;
        Appearance = Appearance.Button;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Color.Empty;
        FlatAppearance.MouseDownBackColor = Color.Empty;
        UseVisualStyleBackColor = false;
        AccessibleRole = AccessibleRole.CheckButton;
        Margin = new Padding(0, 0, 6, 0);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        UiMotion.ConfigureToggle(this);
    }

    public SvgIconKind Icon { get; set; }

    public bool IconOnly { get; set; }

    public bool ShowCheckedBackground { get; set; }

    internal bool OnInspectorSection { get; init; }

    public int IconSize { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var hover = UiMotion.HoverProgress(this);
        var iconScale = UiMotion.IconScale(this);
        var parentBack = OnInspectorSection ? InspectorModuleStyle.SectionSurface : Parent?.BackColor ?? Theme.Panel;
        if (IconOnly)
        {
            if (Parent is TimelineStrip) parentBack = Theme.Panel;
            e.Graphics.Clear(parentBack);
            var playback = Icon is SvgIconKind.TimelinePlay or SvgIconKind.TimelinePause;
            var iconBackground = parentBack;
            if (ShowCheckedBackground && (playback || Checked || Capture || hover > 0.01f || Focused))
            {
                var emphasis = Checked ? Theme.IsLight ? 0.16f : 0.22f : hover * 0.08f;
                if (Capture && Enabled) emphasis += 0.04f;
                iconBackground = SystemInformation.HighContrast
                    ? Checked ? SystemColors.Highlight : SystemColors.Control
                    : playback && Enabled
                        ? Capture ? Theme.AccentPressedSurface : hover > 0.05f ? Theme.AccentHoverSurface : Theme.AccentSurface
                        : Theme.Mix(parentBack, Theme.Text, Enabled ? emphasis : emphasis * 0.5f);
                var inset = Math.Max(1, (int)Math.Round(DeviceDpi / 96f));
                var side = Math.Max(1, Math.Min(Width, Height) - inset * 2);
                var surfaceBounds = new RectangleF((Width - side) / 2f, (Height - side) / 2f, side, side);
                using var surfaceBrush = new SolidBrush(iconBackground);
                using var surfacePath = new System.Drawing.Drawing2D.GraphicsPath();
                var diameter = Math.Min(side, 10f * DeviceDpi / 96f);
                if (SystemInformation.HighContrast) surfacePath.AddRectangle(surfaceBounds);
                else
                {
                    surfacePath.AddArc(surfaceBounds.Left, surfaceBounds.Top, diameter, diameter, 180, 90);
                    surfacePath.AddArc(surfaceBounds.Right - diameter, surfaceBounds.Top, diameter, diameter, 270, 90);
                    surfacePath.AddArc(surfaceBounds.Right - diameter, surfaceBounds.Bottom - diameter, diameter, diameter, 0, 90);
                    surfacePath.AddArc(surfaceBounds.Left, surfaceBounds.Bottom - diameter, diameter, diameter, 90, 90);
                    surfacePath.CloseFigure();
                }
                var state = e.Graphics.Save();
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.FillPath(surfaceBrush, surfacePath);
                e.Graphics.Restore(state);
            }
            var color = SystemInformation.HighContrast
                ? !Enabled ? SystemColors.GrayText : Checked
                    ? ShowCheckedBackground ? SystemColors.HighlightText : SystemColors.Highlight
                    : SystemColors.ControlText
                : Theme.ReadableText(iconBackground, !Enabled ? Theme.DisabledText
                    : playback ? Theme.AccentLabel
                    : Checked || Capture || hover > 0.05f
                        ? ShowCheckedBackground ? Theme.Text : Theme.AccentLabel
                        : Theme.Muted);
            var size = Math.Min(Math.Min(Width, Height), Math.Max(1, (int)Math.Round(IconSize * DeviceDpi / 96f)));
            var bounds = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
            _iconCache.Draw(e.Graphics, Icon, bounds, color, iconScale);
            if (Focused && ShowFocusCues)
                Theme.DrawKeyboardFocus(e.Graphics, Rectangle.Inflate(ClientRectangle, -3, -3), color, parentBack);
            return;
        }
        var baseBack = Checked ? Theme.AccentSurface : parentBack;
        var hoverBack = Checked ? Theme.AccentHoverSurface : Theme.PanelStrong;
        var back = Enabled
            ? Theme.Mix(baseBack, hoverBack, hover)
            : Theme.DisabledSurface;
        if (Capture && Enabled) back = Checked ? Theme.AccentPressedSurface : Theme.Panel;
        if (SystemInformation.HighContrast)
        {
            back = Enabled && Checked ? SystemColors.Highlight : SystemColors.Control;
        }
        var fillsButton = Checked || hover > 0.01f || Capture;
        var actualBackground = fillsButton ? back : parentBack;
        var fore = SystemInformation.HighContrast
            ? Enabled ? Checked ? SystemColors.HighlightText : SystemColors.ControlText : SystemColors.GrayText
            : Enabled
                ? Theme.ReadableText(actualBackground, Checked ? Theme.AccentLabel : Theme.Text)
                : Theme.ReadableText(actualBackground, Theme.DisabledText);
        var borderColor = SystemInformation.HighContrast
            ? Checked ? SystemColors.HighlightText : SystemColors.ControlText
            : Theme.ControlOutline;
        using var border = new Pen(borderColor);
        e.Graphics.Clear(parentBack);
        using var surface = new SolidBrush(actualBackground);
        Theme.PaintUiSurface(e.Graphics, surface, Checked || hover > 0.05f || Focused ? border : null, ClientRectangle);
        if (Checked)
        {
            using var activeBar = new SolidBrush(SystemInformation.HighContrast ? SystemColors.HighlightText : Theme.Accent);
            e.Graphics.FillRectangle(activeBar, 2, Math.Max(0, Height - 3), Math.Max(0, Width - 4), 2);
        }
        _iconCache.Draw(e.Graphics, Icon, ClientRectangle, fore, iconScale);
        if (Focused && ShowFocusCues)
        {
            Theme.DrawKeyboardFocus(
                e.Graphics,
                Rectangle.Inflate(ClientRectangle, -3, -3),
                SystemInformation.HighContrast
                    ? SystemColors.HighlightText
                    : Theme.ReadableUiColor(actualBackground, Theme.AccentLabel),
                actualBackground);
        }
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _iconCache.Dispose();
        base.Dispose(disposing);
    }
}
