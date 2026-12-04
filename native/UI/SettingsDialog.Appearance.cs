using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed partial class SettingsDialog
{
    private readonly record struct ColorChannels(int Hue, int Saturation = 100, int Brightness = 100);

    private readonly record struct ThemePreset(
        string Name, ApplicationColorTheme BaseTheme, ColorChannels Surface, ColorChannels Accent);

    private static readonly ThemePreset[] ThemePresets =
    [
        new("Ice Blue", ApplicationColorTheme.White, new(210), new(170)),
        new("Graphite", ApplicationColorTheme.Charcoal, new(210, 0, 88), new(170, 0, 112)),
        new("Midnight Blue", ApplicationColorTheme.Dark, new(227, 185, 90), new(217, 115, 110)),
        new("Night Violet", ApplicationColorTheme.Dark, new(274, 170, 98), new(276, 105, 117)),
        new("Sea Mist", ApplicationColorTheme.Dark, new(210), new(170)),
        new("Charcoal", ApplicationColorTheme.Charcoal,
            new(ApplicationSettings.DefaultThemeHueDegrees), new(ApplicationSettings.DefaultAccentHueDegrees)),
        new("Meadow", ApplicationColorTheme.White, new(106, 155, 96), new(57, 63, 74)),
        new("Pine Green", ApplicationColorTheme.Dark, new(146, 160, 92), new(138, 90, 110)),
        new("Honey", ApplicationColorTheme.White, new(45, 165, 97), new(357, 78, 80)),
        new("Apricot", ApplicationColorTheme.White, new(23, 145, 97), new(334, 78, 88)),
        new("Dark Copper", ApplicationColorTheme.Dark, new(30, 180, 103), new(25, 115, 113)),
        new("Rose", ApplicationColorTheme.White, new(345, 150, 97), new(298, 64, 86)),
        new("Wine Red", ApplicationColorTheme.Dark, new(350, 170, 96), new(345, 110, 116)),
        new("Orchid Pink", ApplicationColorTheme.White, new(313, 150, 97), new(271, 66, 86)),
        new("Lavender", ApplicationColorTheme.White, new(271, 140, 97), new(217, 68, 89))
    ];

    private readonly List<ThemePresetButton> _themePresetButtons = [];

    private readonly Button _themeExposureOption = new SegmentedButton { Text = "Theme accent" };
    private readonly Button _customExposureOption = new SegmentedButton { Text = "Custom" };
    private readonly ColorTargetButton _exposureColorButton = new("Custom exposure color")
    {
        Anchor = AnchorStyles.Left,
        Size = new Size(144, Theme.ControlHeight),
        Margin = new Padding(0, 4, 0, 4)
    };
    private readonly Label _exposureCustomLabel = InspectorModuleStyle.CreateFieldLabel("Custom exposure color");
    private WorkspaceColorFlyout? _timelineExposureColorFlyout;
    private readonly ModernToggleSwitch _exposureOutlineToggle = new()
    {
        Text = "Show exposure band outline",
        AccessibleName = "Show exposure band outline",
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 4, 0, 4),
        Checked = true
    };

    private readonly ModernNumericUpDown _symbolEditingVeilOpacity = new()
    {
        Minimum = 0, Maximum = 100, DecimalPlaces = 0, Suffix = "%", ShowSuffix = true,
        Value = ApplicationSettings.DefaultSymbolEditingVeilOpacityPercent,
        AccessibleName = "Symbol editing veil opacity", Dock = DockStyle.Fill,
        MouseWheelChangesValue = false, Margin = new Padding(0, 4, 0, 4)
    };

    internal int SymbolEditingVeilOpacityPercent
    {
        get => (int)_symbolEditingVeilOpacity.Value;
        set => _symbolEditingVeilOpacity.Value = value;
    }

    internal TimelineExposureColorMode SelectedExposureColorMode { get; private set; }
    internal Color SelectedExposureColor => _exposureColorButton.SwatchColor;
    internal bool ShowExposureOutline
    {
        get => _exposureOutlineToggle.Checked;
        set => _exposureOutlineToggle.Checked = value;
    }
    internal event EventHandler? TimelineExposurePreviewChanged;

    internal void SetTimelineExposureColor(TimelineExposureColorMode mode, Color color)
    {
        SelectedExposureColorMode = mode;
        Theme.StyleSegmentedButton(_themeExposureOption, active: mode == TimelineExposureColorMode.ThemeHighlight);
        Theme.StyleSegmentedButton(_customExposureOption, active: mode == TimelineExposureColorMode.Custom);
        _exposureCustomLabel.Visible = mode == TimelineExposureColorMode.Custom;
        _exposureColorButton.Visible = mode == TimelineExposureColorMode.Custom;
        UpdateExposureColorSwatch(color);
    }

    private void UpdateExposureColorSwatch(Color color)
    {
        _exposureColorButton.SwatchColor = color;
        _exposureColorButton.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private Control CreateAppearanceColorControls()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 5,
            Margin = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.ControlHeight + 8));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.ControlHeight + 8));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var selector = SettingsPageLayout.CreateChoiceField(_themeExposureOption, _customExposureOption);
        selector.AccessibleName = "Timeline exposure color";
        selector.AccessibleRole = AccessibleRole.Grouping;
        _themeExposureOption.Click += (_, _) => SelectExposureMode(TimelineExposureColorMode.ThemeHighlight);
        _customExposureOption.Click += (_, _) => SelectExposureMode(TimelineExposureColorMode.Custom);

        void SelectExposureMode(TimelineExposureColorMode mode)
        {
            if (mode == SelectedExposureColorMode) return;
            SetTimelineExposureColor(mode, SelectedExposureColor);
            TimelineExposurePreviewChanged?.Invoke(this, EventArgs.Empty);
        }

        _exposureColorButton.Click += (_, _) =>
        {
            if (_timelineExposureColorFlyout is null)
            {
                _timelineExposureColorFlyout = new WorkspaceColorFlyout
                {
                    AccessibleName = UiLocalization.T("Custom exposure color")
                };
                _timelineExposureColorFlyout.ColorPreviewChanged += (_, _) =>
                {
                    UpdateExposureColorSwatch(_timelineExposureColorFlyout.Color);
                    TimelineExposurePreviewChanged?.Invoke(this, EventArgs.Empty);
                };
            }
            _timelineExposureColorFlyout.ShowFor(_exposureColorButton, SelectedExposureColor);
        };

        layout.Controls.Add(InspectorModuleStyle.CreateFieldLabel("Workspace color"), 0, 0);
        layout.Controls.Add(_workspaceColorButton, 1, 0);
        layout.Controls.Add(InspectorModuleStyle.CreateFieldLabel("Timeline exposure color"), 0, 1);
        layout.Controls.Add(selector, 1, 1);
        layout.Controls.Add(_exposureCustomLabel, 0, 2);
        layout.Controls.Add(_exposureColorButton, 1, 2);
        _exposureOutlineToggle.CheckedChanged += (_, _) => TimelineExposurePreviewChanged?.Invoke(this, EventArgs.Empty);
        layout.Controls.Add(_exposureOutlineToggle, 1, 3);
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.ControlHeight + 8));
        layout.Controls.Add(InspectorModuleStyle.CreateFieldLabel("Symbol editing veil opacity"), 0, 4);
        layout.Controls.Add(_symbolEditingVeilOpacity, 1, 4);
        SetTimelineExposureColor(TimelineExposureColorMode.ThemeHighlight, Color.FromArgb(ApplicationSettings.DefaultTimelineExposureColorArgb));
        return layout;
    }

    private TableLayoutPanel CreateThemePresetLayout()
    {
        const int columns = 5;
        var rows = (ThemePresets.Length + columns - 1) / columns;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            BackColor = Theme.Panel,
            ColumnCount = columns,
            RowCount = rows,
            AccessibleName = "Theme presets",
            AccessibleRole = AccessibleRole.Grouping
        };
        for (var column = 0; column < columns; column++)
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        for (var row = 0; row < rows; row++)
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));

        for (var index = 0; index < ThemePresets.Length; index++)
        {
            var preset = ThemePresets[index];
            var lastColumn = index % columns == columns - 1;
            var button = new ThemePresetButton(preset)
            {
                Margin = new Padding(0, 0, lastColumn ? 0 : Theme.GapXs * 2, Theme.GapXs * 2)
            };
            button.Click += (_, _) => ApplyThemePreset(preset);
            _themePresetButtons.Add(button);
            layout.Controls.Add(button, index % columns, index / columns);
        }
        return layout;
    }

    private bool MatchesThemePreset(ThemePreset preset) =>
        preset.BaseTheme == _selectedColorTheme
        && preset.Surface == _themeColorAdjustment.Channels
        && preset.Accent == _highlightColorAdjustment.Channels;

    private void ApplyThemePreset(ThemePreset preset)
    {
        if (!CommitNumericDrafts(_themeColorAdjustment) || !CommitNumericDrafts(_highlightColorAdjustment)) return;
        if (MatchesThemePreset(preset)) return;
        _selectedColorTheme = preset.BaseTheme;
        _themeColorAdjustment.SetChannels(preset.Surface);
        _highlightColorAdjustment.SetChannels(preset.Accent);
        PreviewColorChanges();
    }

    private void PreviewColorChanges()
    {
        UpdateColorPreviews();
        ThemePreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateColorPreviews()
    {
        foreach (var button in _themePresetButtons)
            button.SetSelected(MatchesThemePreset(button.Preset));
        var palette = GetThemePalette(_selectedColorTheme, _themeColorAdjustment.Channels, _highlightColorAdjustment.Channels);
        _themeColorAdjustment.PreviewColor = palette.PanelStrong;
        _highlightColorAdjustment.PreviewColor = palette.Accent;
    }

    private static ThemePalette GetThemePalette(ApplicationColorTheme colorTheme, ColorChannels surface, ColorChannels accent) =>
        Theme.PaletteForAdjustments(colorTheme, surface.Hue, surface.Saturation, surface.Brightness,
            accent.Hue, accent.Saturation, accent.Brightness);

    private const TextFormatFlags AppearanceButtonTextFlags = TextFormatFlags.VerticalCenter
        | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
        | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping
        | TextFormatFlags.PreserveGraphicsTranslateTransform;

    private sealed class ThemePresetButton : SvgIconButton
    {
        private readonly ThemePalette _palette;

        public ThemePresetButton(ThemePreset preset) : base(SvgIconKind.Settings)
        {
            Preset = preset;
            _palette = GetThemePalette(preset.BaseTheme, preset.Surface, preset.Accent);
            Text = AccessibleName = preset.Name;
            AccessibleRole = AccessibleRole.RadioButton;
            Dock = DockStyle.Fill;
            Theme.StyleStandardButton(this);
        }

        public ThemePreset Preset { get; }

        public void SetSelected(bool selected)
        {
            if (UiMotion.IsActive(this) == selected) return;
            Theme.StyleStandardButton(this, selected);
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var scale = DeviceDpi / 96f;
            var active = UiMotion.IsActive(this);
            var background = Enabled ? BackColor : Theme.DisabledSurface;
            var foreground = Theme.ReadableText(background, Enabled ? ForeColor : Theme.DisabledText);
            var outline = active ? Theme.ReadableUiColor(background, Theme.Accent) : Theme.ControlOutline;
            if (SystemInformation.HighContrast) outline = foreground;
            using var fill = new SolidBrush(background);
            using var border = new Pen(outline, Math.Max(1f, (active ? 2f : 1f) * scale));
            e.Graphics.Clear(Parent?.BackColor ?? Theme.Panel);
            Theme.PaintUiSurface(e.Graphics, fill, border, ClientRectangle);
            if (active && !Theme.UsesRoundedCorners)
                e.Graphics.DrawRectangle(border, 1, 1, Width - 3, Height - 3);

            var inset = (int)Math.Round(7 * scale);
            var previewHeight = (int)Math.Round(16 * scale);
            var preview = new Rectangle(inset, inset, Math.Max(0, Width - inset * 2), previewHeight);
            using var surface = new SolidBrush(Enabled ? _palette.PanelStrong : Theme.DisabledSurface);
            using var accentSurface = new SolidBrush(Enabled ? _palette.AccentSurface : Theme.Field);
            using var accent = new SolidBrush(Enabled ? _palette.Accent : Theme.DisabledText);
            Theme.PaintUiSurface(e.Graphics, surface, null, preview);
            var chip = new RectangleF(preview.X + preview.Width * 0.42f, preview.Y + 2 * scale,
                preview.Width * 0.54f, preview.Height - 4 * scale);
            Theme.FillUiRectangle(e.Graphics, accentSurface, chip);
            Theme.FillUiRectangle(e.Graphics, accent,
                new RectangleF(chip.X + chip.Width * 0.17f, chip.Y + chip.Height * 0.29f, chip.Width * 0.66f, chip.Height * 0.42f));

            var labelInset = (int)Math.Round(3 * scale);
            var label = Rectangle.FromLTRB(labelInset, preview.Bottom, Width - labelInset, Height - labelInset);
            var mutedLabel = Theme.Mix(foreground, background, 0.22f);
            var labelColor = Enabled && !SystemInformation.HighContrast
                && Theme.ContrastRatio(mutedLabel, background) >= 4.5d ? mutedLabel : foreground;
            using var labelFont = Theme.UiFont(Theme.InspectorDetailFontSize);
            TextRenderer.DrawText(e.Graphics, Text, labelFont, label, labelColor,
                AppearanceButtonTextFlags | TextFormatFlags.HorizontalCenter);
            if (Focused && ShowFocusCues) Theme.DrawKeyboardFocus(e.Graphics, label, foreground, background);
        }
    }

    private sealed class ColorAdjustmentHeader : SvgIconButton
    {
        private Color _previewColor;

        public ColorAdjustmentHeader(string title) : base(SvgIconKind.ChevronRight)
        {
            Text = AccessibleName = title;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            Theme.StyleStandardButton(this);
        }

        public bool Expanded { get; private set; }

        public Color PreviewColor
        {
            set
            {
                if (_previewColor == value) return;
                _previewColor = value;
                Invalidate();
            }
        }

        public void SetExpanded(bool expanded)
        {
            Expanded = expanded;
            Theme.StyleStandardButton(this, expanded);
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
            Invalidate();
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new HeaderAccessibleObject(this);

        private sealed class HeaderAccessibleObject(ColorAdjustmentHeader owner) : ControlAccessibleObject(owner)
        {
            public override AccessibleStates State => base.State
                | (owner.Expanded ? AccessibleStates.Expanded : AccessibleStates.Collapsed);

            public override void DoDefaultAction() => owner.PerformClick();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var scale = DeviceDpi / 96f;
            var background = Enabled ? BackColor : Theme.DisabledSurface;
            var foreground = Theme.ReadableText(background, Enabled ? ForeColor : Theme.DisabledText);
            var outline = SystemInformation.HighContrast ? foreground : Theme.ControlOutline;
            using var fill = new SolidBrush(background);
            using var border = new Pen(outline);
            e.Graphics.Clear(Parent?.BackColor ?? Theme.Panel);
            Theme.PaintUiSurface(e.Graphics, fill, border, ClientRectangle);

            var inset = (int)Math.Round(12 * scale);
            var swatchHeight = (int)Math.Round(18 * scale);
            var swatchRight = Width - inset * 3;
            var swatchWidth = Math.Min(Width / 3, (int)Math.Round(160 * scale));
            var swatch = new Rectangle(swatchRight - swatchWidth, (Height - swatchHeight) / 2, swatchWidth, swatchHeight);
            var showColor = Expanded && Enabled;
            using var swatchFill = new SolidBrush(showColor ? _previewColor : background);
            using var swatchBorder = new Pen(showColor ? foreground : outline);
            Theme.PaintUiSurface(e.Graphics, swatchFill, swatchBorder, swatch);

            var label = Rectangle.FromLTRB(inset, 0, swatch.Left - inset, Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, label, foreground, AppearanceButtonTextFlags);
            if (Focused && ShowFocusCues) Theme.DrawKeyboardFocus(e.Graphics, Rectangle.Inflate(label, 0, -4), foreground, background);

            var center = new PointF(Width - inset * 1.5f, Height / 2f);
            var half = 3.5f * scale;
            PointF[] points = Expanded
                ? [new(center.X - half, center.Y - half / 2), new(center.X, center.Y + half / 2), new(center.X + half, center.Y - half / 2)]
                : [new(center.X - half / 2, center.Y - half), new(center.X + half / 2, center.Y), new(center.X - half / 2, center.Y + half)];
            using var chevron = new Pen(foreground, 1.3f * scale);
            var state = e.Graphics.Save();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawLines(chevron, points);
            e.Graphics.Restore(state);
        }
    }
}
