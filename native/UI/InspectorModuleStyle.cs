namespace VectorAnimationEngine;

/// <summary>Shared presentation for inspector modules, independent of editor state.</summary>
internal static class InspectorModuleStyle
{
    public const int PageHeaderHeight = 54;
    public const int SectionInset = 10;
    public const float PageTitleFontSize = 10f;
    /// <summary>Numeric and selectable inspector values stay one step above field captions.</summary>
    public const float InspectorValueFontSize = 9.5f;

    public static void StylePageTitle(Label title)
    {
        title.Font = Theme.UiFont(PageTitleFontSize, FontStyle.Bold);
        title.TextAlign = ContentAlignment.MiddleLeft;
        title.AutoEllipsis = true;
        title.ForeColor = Theme.Text;
    }

    public static Label CreateTitle(string text, bool primary = false) => new ModuleTitleLabel
    {
        Primary = primary,
        Text = text,
        Dock = DockStyle.Fill,
        Height = Theme.InspectorTitleHeight,
        BackColor = Color.Transparent,
        Font = Theme.UiFont(8.5f),
        ForeColor = primary ? Theme.Text : TitleColor,
        TextAlign = ContentAlignment.TopLeft,
        Margin = Padding.Empty,
        Padding = Padding.Empty,
        AutoEllipsis = true,
        UseMnemonic = false
    };

    private static Color TitleColor => SystemInformation.HighContrast ? SystemColors.ControlText
        : Theme.ReadableUiColor(Theme.Panel, Theme.Mix(Theme.Panel, Theme.Text, 0.5f));

    public static Label CreateTextLabel() => new InspectorTextLabel
    {
        Font = Theme.UiFont(),
        ForeColor = Theme.PanelValueText,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true,
        UseMnemonic = false
    };

    public static Label CreateReadOnlyValueLabel()
    {
        var label = CreateTextLabel();
        label.ForeColor = Theme.PanelValueText;
        label.Font = Theme.UiFont(Theme.InspectorLabelFontSize);
        label.BackColor = Color.Transparent;
        label.BorderStyle = BorderStyle.None;
        return label;
    }

    public static Label CreateFieldLabel(string text)
    {
        var label = CreateTextLabel();
        label.Text = text;
        label.Dock = DockStyle.Fill;
        label.BackColor = Color.Transparent;
        label.Font = Theme.UiFont(Theme.InspectorLabelFontSize);
        label.ForeColor = Theme.PanelSecondaryText;
        label.Margin = new Padding(0, Theme.GapXs, Theme.GapSm, Theme.GapXs);
        return label;
    }

    public static void StyleField(Control input)
    {
        var scale = input.DeviceDpi / 96f;
        var gap = (int)Math.Round(Theme.GapXs * scale);
        var height = (int)Math.Round(Theme.ControlHeight * scale);
        input.Margin = new Padding(0, gap, 0, gap);
        if (input is ModernNumericUpDown numeric)
        {
            Theme.StyleNumeric(numeric);
            numeric.Font = Theme.UiFont(InspectorValueFontSize);
        }
        else if (input is ComboBox combo)
        {
            Theme.StyleComboBox(combo);
            Theme.StyleComboBoxSelection(combo, InspectorValueFontSize, Theme.ControlHeight);
        }
        else if (input is ModernTextInput text)
        {
            Theme.StyleTextBox(text);
        }
        input.MinimumSize = new Size(input.MinimumSize.Width, Math.Max(input.MinimumSize.Height, height));
        input.Height = Math.Max(input.Height, height);
    }

    public static Control CreateSectionHeader(
        string text, ShotDirectorPanel.CameraSectionToggle toggle, Action layout)
    {
        toggle.Text = text;
        toggle.UseInspectorSectionText = true;
        Theme.StyleToolbarButton(toggle);
        toggle.Dock = DockStyle.Fill;
        toggle.Margin = Padding.Empty;
        toggle.Click += (_, _) => layout();
        return toggle;
    }

    public static Color SectionSurface => Theme.InspectorSectionSurface(Theme.CurrentPalette);

    // Keep full-size editors in a clipped body so native text and dropdowns never
    // have to shrink to a fraction of a row during a disclosure transition.
    internal sealed class Section : Panel
    {
        private readonly CollapseMotion _motion;
        public ShotDirectorPanel.CameraSectionToggle Heading { get; }
        public Panel Body { get; } = new() { BackColor = SectionSurface, TabStop = false };

        public Section(string title, Action layout, bool expanded = true)
        {
            BackColor = Theme.Panel;
            Margin = Padding.Empty;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Heading = new(title, expanded) { Text = title, UseInspectorSectionText = true, TabIndex = 0 };
            Theme.StyleToolbarButton(Heading);
            Body.TabIndex = 1;
            Controls.AddRange([Heading, Body]);
            _motion = new CollapseMotion(this, layout);
            _motion.SetExpanded(Heading, expanded);
            Heading.Click += (_, _) => _motion.Toggle(Heading, Heading.Expanded);
        }

        public int Arrange(int top, int width, int contentHeight)
        {
            var inset = LogicalToDeviceUnits(SectionInset);
            var innerWidth = Math.Max(1, width - inset * 2);
            var reveal = _motion.Progress(Heading);
            var revealed = (int)Math.Round(reveal * contentHeight);
            var spacing = (int)Math.Round(reveal * LogicalToDeviceUnits(8));
            SetBounds(0, top, width, LogicalToDeviceUnits(36) + spacing + revealed);
            Heading.SetBounds(inset, LogicalToDeviceUnits(4), innerWidth, LogicalToDeviceUnits(28));
            var bodyTop = LogicalToDeviceUnits(40);
            var bodyHeight = Math.Max(0, Height - bodyTop - LogicalToDeviceUnits(4));
            Body.SetBounds(inset, bodyTop, innerWidth, bodyHeight);
            Body.Visible = bodyHeight > 0;
            return Bottom;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            DrawSection(e.Graphics, Heading, Height - LogicalToDeviceUnits(2));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _motion.Dispose();
            base.Dispose(disposing);
        }
    }

    public static void StyleSectionTable(Control host, TableLayoutPanel table, params Control[] headings)
    {
        table.BackColor = Color.Transparent;
        var firstSection = table.GetRow(headings[0]);
        foreach (Control row in table.Controls)
            if (table.GetRow(row) > firstSection && row is TableLayoutPanel) row.BackColor = SectionSurface;

        void ApplyMargins()
        {
            var scale = host.DeviceDpi / 96f;
            var inset = (int)Math.Round(SectionInset * scale);
            host.Padding = new Padding(inset, host.Padding.Top, inset, host.Padding.Bottom);
            foreach (var heading in headings)
                heading.Margin = new Padding(0, (int)Math.Round(6 * scale), 0, (int)Math.Round(2 * scale));
        }
        ApplyMargins();
        host.DpiChangedAfterParent += (_, _) => ApplyMargins();
        table.Layout += (_, _) => host.Invalidate();
        host.Paint += (_, e) =>
        {
            var bottom = table.Bottom;
            for (var index = headings.Length - 1; index >= 0; index--)
            {
                var heading = headings[index];
                if (!heading.Visible) continue;
                DrawSection(e.Graphics, heading, bottom, offset: table.Location);
                bottom = table.Top + heading.Top - heading.Margin.Top;
            }
        };
    }

    // Keep the section in the same coordinate system as its fields and scroll host.
    // The trailing edge follows the animated layout, including partially revealed rows.
    public static void DrawSection(Graphics graphics, Control header, int bottom, int? right = null, Point offset = default)
    {
        if (!header.Visible) return;
        var scale = header.DeviceDpi / 96f;
        var padding = (int)Math.Round((SectionInset - 1) * scale);
        var edge = (int)Math.Round(2 * scale);
        var separatorY = offset.Y + header.Bottom + (int)Math.Round(scale);
        var bounds = Rectangle.FromLTRB(offset.X + header.Left - padding, offset.Y + header.Top - edge,
            offset.X + (right ?? header.Right) + padding, Math.Max(separatorY, bottom));
        var surface = SectionSurface;
        var outline = SystemInformation.HighContrast ? SystemColors.ControlText
            : Theme.Mix(surface, Theme.Text, 0.055f);
        var hasBody = bounds.Bottom > separatorY + padding;
        var headingSurface = header is SvgIconButton { IsDisclosureHeader: true, UseInspectorSectionText: true } button
            ? button.SectionHeaderSurface : surface;
        using var brush = new SolidBrush(hasBody ? surface : headingSurface);
        using var border = new Pen(outline, Math.Max(1f, scale));
        Theme.PaintUiSurface(graphics, brush, border, bounds);
        if (hasBody && headingSurface != surface)
        {
            // Clip the same card outline so the highlight follows the top corners and stops at the divider.
            var state = graphics.Save();
            graphics.IntersectClip(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, separatorY));
            brush.Color = headingSurface;
            Theme.PaintUiSurface(graphics, brush, border, bounds);
            graphics.Restore(state);
        }
        if (hasBody)
        {
            border.Color = SystemInformation.HighContrast ? SystemColors.ControlText : Theme.Mix(surface, Theme.Text, 0.105f);
            graphics.DrawLine(border, bounds.Left + 1, separatorY, bounds.Right - 2, separatorY);
        }
    }

    public static Color DividerColor => SystemInformation.HighContrast ? SystemColors.ControlText
        : Theme.Mix(Theme.Panel, Theme.Text, 0.12f);

    public static void DrawBottomDivider(Control host, Graphics graphics) =>
        DrawDivider(host, graphics, host.ClientSize.Height);

    public static void DrawDivider(Control host, Graphics graphics, float bottom)
    {
        var thickness = Math.Max(1f, host.DeviceDpi / 96f);
        var y = Math.Max(0, bottom - thickness / 2f);
        using var line = new Pen(DividerColor, thickness);
        var state = graphics.Save();
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.DrawLine(line, 0, y, host.ClientSize.Width, y);
        graphics.Restore(state);
    }

    private sealed class ModuleTitleLabel : InspectorTextLabel
    {
        public bool Primary { get; init; }

        protected override Color TextColor => Primary ? Theme.PanelSecondaryText : TitleColor;
    }

    private class InspectorTextLabel : Label
    {
        public InspectorTextLabel()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected virtual Color TextColor => ForeColor;

        protected override void OnPaint(PaintEventArgs e)
        {
            var background = Parent?.BackColor ?? Theme.Panel;
            var color = SystemInformation.HighContrast
                ? Enabled ? SystemColors.ControlText : SystemColors.GrayText
                : !Enabled ? Theme.ReadableUiColor(background, Theme.DisabledText)
                : TextColor;
            var bounds = Rectangle.FromLTRB(Padding.Left, Padding.Top,
                Math.Max(Padding.Left, Width - Padding.Right), Math.Max(Padding.Top, Height - Padding.Bottom));
            var flags = TextFormatFlags.SingleLine
                | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping
                | TextFormatFlags.PreserveGraphicsTranslateTransform;
            flags |= TextAlign switch
            {
                ContentAlignment.TopCenter or ContentAlignment.MiddleCenter or ContentAlignment.BottomCenter
                    => TextFormatFlags.HorizontalCenter,
                ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight
                    => TextFormatFlags.Right,
                _ => TextFormatFlags.Left
            };
            flags |= TextAlign switch
            {
                ContentAlignment.MiddleLeft or ContentAlignment.MiddleCenter or ContentAlignment.MiddleRight
                    => TextFormatFlags.VerticalCenter,
                ContentAlignment.BottomLeft or ContentAlignment.BottomCenter or ContentAlignment.BottomRight
                    => TextFormatFlags.Bottom,
                _ => TextFormatFlags.Top
            };
            if (AutoEllipsis) flags |= TextFormatFlags.EndEllipsis;
            if (!UseMnemonic) flags |= TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, Text, Font, bounds, color, flags);
        }
    }
}
