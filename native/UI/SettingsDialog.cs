namespace VectorAnimationEngine;

internal sealed partial class SettingsDialog : ModernDialogForm
{
    private readonly Button _englishLanguage = new SegmentedButton { Text = "English" };
    private readonly Button _chineseLanguage = new SegmentedButton { Text = "简体中文" };
    private readonly ColorAdjustmentControl _themeColorAdjustment;
    private readonly ColorAdjustmentControl _highlightColorAdjustment;
    private readonly ColorTargetButton _workspaceColorButton = new("Workspace color")
    {
        Anchor = AnchorStyles.Left,
        Size = new Size(144, Theme.ControlHeight),
        Margin = Padding.Empty,
        AccessibleName = "Workspace color", AccessibleDescription = "Choose a solid workspace color"
    };
    private readonly WorkspaceColorFlyout _workspaceColorFlyout = new();
    public Color SelectedWorkspaceColor => _workspaceColorButton.SwatchColor;
    internal event EventHandler? WorkspaceColorPreviewChanged;

    internal void SetWorkspaceColor(Color color)
    {
        color = Color.FromArgb(255, color.R, color.G, color.B);
        _workspaceColorButton.SwatchColor = color;
        _workspaceColorButton.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }
    private readonly ShortcutProfileEditorPanel _shortcutProfiles;
    private readonly OperationPreferencesPanel _operationPreferences;
    private readonly SelectionPreferencesPanel _selectionPreferences = new();
    public SelectionArrowSettings SelectionSettings => _selectionPreferences.SelectedSettings;
    internal void SetSelectionSettings(SelectionArrowSettings settings) => _selectionPreferences.Bind(settings);
    private readonly ModernToggleSwitch _ornateSelectionHighlight = new() { Text = "Ornate highlight", Dock = DockStyle.Fill, AutoSize = true, ForeColor = Theme.Text };
    private readonly Button _solidMarqueeBorder = new SegmentedButton { Text = "Solid line" };
    private readonly Button _dashedMarqueeBorder = new SegmentedButton { Text = "Dashed line" };
    private readonly Button _squareCorners = new SegmentedButton { Text = "Square corners" };
    private readonly Button _subtleRoundedCorners = new SegmentedButton { Text = "Rounded corners" };
    private WindowCornerStyle _selectedWindowCornerStyle;
    private readonly CodexIntegrationPanel _codexIntegration = new() { Dock = DockStyle.Fill, Visible = false };
    private UiLanguage _selectedLanguage;
    private readonly ModernToggleSwitch _navigationPreview = new() {
        Text = "Fast navigation preview", AccessibleName = "Fast navigation preview", Checked = true,
        AccessibleDescription = "Temporarily reuses pixels during navigation; full vector quality returns after 250 ms idle.",
        Dock = DockStyle.Bottom, AutoSize = true };
    public bool NavigationPreviewEnabled { get => _navigationPreview.Checked; set => _navigationPreview.Checked = value; }
    private readonly ModernToggleSwitch _experimentalLighting = new() { Text = "Enable experimental scene lighting", AccessibleName = "Enable experimental scene lighting", Dock = DockStyle.Bottom, AutoSize = true };
    public bool ExperimentalSceneLightingEnabled { get => _experimentalLighting.Checked; set => _experimentalLighting.Checked = value; }
    private readonly ModernToggleSwitch _experimental3D = new()
    {
        Text = "Enable experimental 3D features",
        AccessibleName = "Enable experimental 3D features",
        AccessibleDescription = "Off by default. Existing 3D data is preserved while 3D tools are disabled.",
        Dock = DockStyle.Fill,
        AutoSize = true,
        ForeColor = Theme.Text
    };
    private ApplicationColorTheme _selectedColorTheme;

    public SettingsDialog()
        : this(
            ShortcutProfiles.TraditionalFlashProfileId,
            [],
            UiLanguage.English,
            ApplicationSettings.DefaultThemeHueDegrees,
            ApplicationSettings.DefaultAccentHueDegrees)
    {
    }

    public SettingsDialog(
        string activeShortcutProfileId,
        IEnumerable<ShortcutProfileRecord>? customShortcutProfiles,
        UiLanguage selectedLanguage)
        : this(
            activeShortcutProfileId,
            customShortcutProfiles,
            selectedLanguage,
            ApplicationSettings.DefaultThemeHueDegrees,
            ApplicationSettings.DefaultAccentHueDegrees)
    {
    }

    public SettingsDialog(
        string activeShortcutProfileId,
        IEnumerable<ShortcutProfileRecord>? customShortcutProfiles,
        UiLanguage selectedLanguage,
        int selectedThemeHueDegrees,
        int selectedAccentHueDegrees)
        : this(
            activeShortcutProfileId,
            customShortcutProfiles,
            selectedLanguage,
            Theme.ColorTheme,
            selectedThemeHueDegrees,
            selectedAccentHueDegrees)
    {
    }

    public SettingsDialog(
        string activeShortcutProfileId,
        IEnumerable<ShortcutProfileRecord>? customShortcutProfiles,
        UiLanguage selectedLanguage,
        ApplicationColorTheme selectedColorTheme,
        int selectedThemeHueDegrees,
        int selectedAccentHueDegrees)
        : this(
            activeShortcutProfileId,
            customShortcutProfiles,
            selectedLanguage,
            selectedColorTheme,
            selectedThemeHueDegrees,
            ApplicationSettings.DefaultThemeSaturationPercent,
            ApplicationSettings.DefaultThemeBrightnessPercent,
            selectedAccentHueDegrees,
            ApplicationSettings.DefaultAccentSaturationPercent,
            ApplicationSettings.DefaultAccentBrightnessPercent)
    {
    }

    public SettingsDialog(
        string activeShortcutProfileId,
        IEnumerable<ShortcutProfileRecord>? customShortcutProfiles,
        UiLanguage selectedLanguage,
        ApplicationColorTheme selectedColorTheme,
        int selectedThemeHueDegrees,
        int selectedThemeSaturationPercent,
        int selectedThemeBrightnessPercent,
        int selectedAccentHueDegrees,
        int selectedAccentSaturationPercent,
        int selectedAccentBrightnessPercent,
        bool freeTransformShiftProportionalEnabled = true,
        bool simpleSelectionHighlightEnabled = false,
        WindowCornerStyle windowCornerStyle = WindowCornerStyle.Square,
        bool experimental3DEnabled = false)
        : base("Settings", SettingsDialogSize)
    {
        _shortcutProfiles = new ShortcutProfileEditorPanel(activeShortcutProfileId, customShortcutProfiles)
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        _operationPreferences = new OperationPreferencesPanel(freeTransformShiftProportionalEnabled);
        ImageImportAutoPlaceLimit = ApplicationSettings.DefaultImageImportAutoPlaceLimit;
        _ornateSelectionHighlight.Checked = !simpleSelectionHighlightEnabled;
        _experimental3D.Checked = experimental3DEnabled;
        _selectedWindowCornerStyle = Enum.IsDefined(windowCornerStyle) ? windowCornerStyle : WindowCornerStyle.Square;
        _ornateSelectionHighlight.AccessibleName = _ornateSelectionHighlight.Text;
        _selectedLanguage = selectedLanguage;
        _selectedColorTheme = Enum.IsDefined(selectedColorTheme)
            ? selectedColorTheme
            : ApplicationColorTheme.Dark;
        _themeColorAdjustment = new ColorAdjustmentControl(
            "Theme color",
            "Application theme color",
            selectedThemeHueDegrees,
            selectedThemeSaturationPercent,
            selectedThemeBrightnessPercent);
        _highlightColorAdjustment = new ColorAdjustmentControl(
            "Highlight color",
            "Application highlight color",
            selectedAccentHueDegrees,
            selectedAccentSaturationPercent,
            selectedAccentBrightnessPercent);
        _themeColorAdjustment.ValueChanged += (_, _) => PreviewColorChanges();
        _highlightColorAdjustment.ValueChanged += (_, _) => PreviewColorChanges();
        AccessibleName = "Application settings";
        MinimumSize = new Size(700, 324);
        DialogContent.Padding = Padding.Empty;

        BuildPageLayout(
            ("General", SvgIconKind.Settings, BuildGeneralPage()),
            ("Appearance", SvgIconKind.InspectorColor, BuildAppearancePage()),
            ("Editing", SvgIconKind.InspectorTools, BuildEditingPage()),
            ("Shortcuts", SvgIconKind.Shortcuts, BuildShortcutsPage()),
            ("Codex / MCP", SvgIconKind.Mcp, _codexIntegration));

        var save = AddDialogAction("Save", DialogResult.OK, DialogActionStyle.Primary,
            () => SaveRequested?.Invoke(this) ?? true);
        var cancel = AddDialogAction("Cancel", DialogResult.Cancel);
        AcceptButton = save;
        CancelButton = cancel;

        UpdateColorPreviews();
        SelectWindowCornerStyle(_selectedWindowCornerStyle);
        SelectLanguage(_selectedLanguage);
        AutoScaleDimensions = new SizeF(96, 96);
        UiLocalization.Watch(this);
    }

    // Retained for callers that still construct settings from the legacy preset enum.
    public SettingsDialog(
        ToolShortcutPreset selectedPreset,
        UiLanguage selectedLanguage,
        int selectedThemeHueDegrees,
        int selectedAccentHueDegrees)
        : this(
            ShortcutProfiles.BuiltInProfileId(selectedPreset),
            [],
            selectedLanguage,
            selectedThemeHueDegrees,
            selectedAccentHueDegrees)
    {
    }

    public string SelectedShortcutProfileId => _shortcutProfiles.ActiveProfileId;
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _workspaceColorFlyout.Dispose();
            _timelineExposureColorFlyout?.Dispose();
        }
        base.Dispose(disposing);
    }

    internal void SetCodexSettings(ApplicationSettings settings, string status) => _codexIntegration.SetSettings(settings, status);
    internal ApplicationSettings ApplyCodexSettingsTo(ApplicationSettings settings) => _codexIntegration.ApplyTo(settings);
    public ShortcutProfileRecord[] CustomShortcutProfiles => _shortcutProfiles.CustomProfiles;
    public UiLanguage SelectedLanguage => _selectedLanguage;
    public ApplicationColorTheme SelectedColorTheme => _selectedColorTheme;
    public int SelectedThemeHueDegrees => _themeColorAdjustment.Channels.Hue;
    public int SelectedThemeSaturationPercent => _themeColorAdjustment.Channels.Saturation;
    public int SelectedThemeBrightnessPercent => _themeColorAdjustment.Channels.Brightness;
    public int SelectedAccentHueDegrees => _highlightColorAdjustment.Channels.Hue;
    public int SelectedAccentSaturationPercent => _highlightColorAdjustment.Channels.Saturation;
    public int SelectedAccentBrightnessPercent => _highlightColorAdjustment.Channels.Brightness;
    public bool SimpleSelectionHighlightEnabled => !_ornateSelectionHighlight.Checked;
    public bool MarqueeBorderDashed { get; private set; }

    internal void SetMarqueeBorder(bool dashed)
    {
        MarqueeBorderDashed = dashed;
        Theme.StyleSegmentedButton(_solidMarqueeBorder, !dashed);
        Theme.StyleSegmentedButton(_dashedMarqueeBorder, dashed);
    }
    public bool Experimental3DEnabled => _experimental3D.Checked;
    public WindowCornerStyle SelectedWindowCornerStyle => _selectedWindowCornerStyle;
    public bool FreeTransformShiftProportionalEnabled => _operationPreferences.FreeTransformShiftProportionalEnabled;
    public int ImageImportAutoPlaceLimit
    {
        get => _operationPreferences.ImageImportAutoPlaceLimit;
        set => _operationPreferences.ImageImportAutoPlaceLimit = value;
    }
    internal event EventHandler? ThemePreviewChanged;
    internal event EventHandler? CornerPreviewChanged;
    internal Func<SettingsDialog, bool>? SaveRequested { get; set; }
    public ToolShortcutPreset SelectedPreset => ShortcutProfiles.LegacyPresetForProfile(
        SelectedShortcutProfileId,
        CustomShortcutProfiles);

    private readonly Dictionary<StartupArtwork, Button> _startupButtons = [];
    private StartupArtwork _startupScreen;
    internal StartupArtwork SelectedStartupScreen
    {
        get => _startupScreen;
        set
        {
            _startupScreen = Enum.IsDefined(value) ? value : StartupArtwork.Random;
            foreach (var (key, button) in _startupButtons)
                Theme.StyleSegmentedButton(button, active: key == _startupScreen);
        }
    }

    private Control BuildGeneralPage()
    {
        var content = SettingsPageLayout.CreateContent(28, 40, 40, 36, 40, 36, 36, 40, 42);
        SettingsPageLayout.AddHeading(content, 0, "Language");
        var languageSelector = CreateSegmentedSelector();
        ConfigureSelectionButton(_englishLanguage, "Use the English interface");
        ConfigureSelectionButton(_chineseLanguage, "使用简体中文界面");
        UiLocalization.SetDataText(_englishLanguage, _englishLanguage.Text);
        UiLocalization.SetDataText(_chineseLanguage, _chineseLanguage.Text);
        _englishLanguage.Margin = new Padding(0, 0, 2, 0);
        _chineseLanguage.Margin = new Padding(2, 0, 0, 0);
        _englishLanguage.Click += (_, _) => SelectLanguage(UiLanguage.English);
        _chineseLanguage.Click += (_, _) => SelectLanguage(UiLanguage.SimplifiedChinese);
        languageSelector.Controls.Add(_englishLanguage, 0, 0);
        languageSelector.Controls.Add(_chineseLanguage, 1, 0);
        content.Controls.Add(languageSelector, 0, 1);

        SettingsPageLayout.AddHeading(content, 2, "Preview");
        _navigationPreview.Dock = DockStyle.Fill;
        content.Controls.Add(_navigationPreview, 0, 3);

        SettingsPageLayout.AddHeading(content, 4, "Experimental features");
        content.Controls.Add(_experimental3D, 0, 5);
        _experimentalLighting.Dock = DockStyle.Fill;
        content.Controls.Add(_experimentalLighting, 0, 6);
        SettingsPageLayout.AddHeading(content, 7, "Startup screen");
        var selector = CreateSegmentedSelector(5);
        foreach (var (key, label) in new[]
        {
            (StartupArtwork.Random, "Random"), (StartupArtwork.Dusk, "Dusk"),
            (StartupArtwork.Coast, "Coast"), (StartupArtwork.Snow, "Lighthouse"),
            (StartupArtwork.Tips, "Tips")
        })
        {
            var button = new SegmentedButton { Text = label, Margin = new Padding(1, 0, 1, 0) };
            ConfigureSelectionButton(button, label);
            button.Click += (_, _) => SelectedStartupScreen = key;
            selector.Controls.Add(button, _startupButtons.Count, 0);
            _startupButtons.Add(key, button);
        }
        SelectedStartupScreen = StartupArtwork.Random;
        content.Controls.Add(selector, 0, 8);
        return CreateSettingsScroll("General", content);
    }

    private Control BuildAppearancePage()
    {
        var content = SettingsPageLayout.CreateContent(28, 168, 40, 0, 0, 0, 40, 40);
        content.RowStyles[3] = new RowStyle(SizeType.AutoSize);
        content.RowStyles[4] = new RowStyle(SizeType.AutoSize);
        content.RowStyles[5] = new RowStyle(SizeType.AutoSize);
        SettingsPageLayout.AddHeading(content, 0, "Theme presets");
        content.Controls.Add(CreateThemePresetLayout(), 0, 1);
        SettingsPageLayout.AddHeading(content, 2, "Custom");
        content.Controls.Add(_themeColorAdjustment, 0, 3);
        content.Controls.Add(_highlightColorAdjustment, 0, 4);

        SetWorkspaceColor(Theme.Stage);
        _workspaceColorButton.Click += (_, _) => _workspaceColorFlyout.ShowFor(_workspaceColorButton, SelectedWorkspaceColor);
        _workspaceColorFlyout.ColorPreviewChanged += (_, _) =>
        {
            SetWorkspaceColor(_workspaceColorFlyout.Color);
            WorkspaceColorPreviewChanged?.Invoke(this, EventArgs.Empty);
        };
        content.Controls.Add(CreateAppearanceColorControls(), 0, 5);

        SettingsPageLayout.AddHeading(content, 6, "Personalization");
        var cornerSelector = CreateSegmentedSelector();
        ConfigureSelectionButton(_squareCorners, "Use square interface corners");
        ConfigureSelectionButton(_subtleRoundedCorners, "Use subtle rounded interface corners");
        _squareCorners.Margin = new Padding(0, 0, 2, 0);
        _subtleRoundedCorners.Margin = new Padding(2, 0, 0, 0);
        _squareCorners.Click += (_, _) => SelectWindowCornerStyle(WindowCornerStyle.Square);
        _subtleRoundedCorners.Click += (_, _) => SelectWindowCornerStyle(WindowCornerStyle.SubtleRounded);
        cornerSelector.Controls.Add(_squareCorners, 0, 0);
        cornerSelector.Controls.Add(_subtleRoundedCorners, 1, 0);
        content.Controls.Add(cornerSelector, 0, 7);
        return CreateSettingsScroll("Appearance", content);
    }

    private Control BuildEditingPage()
    {
        var content = SettingsPageLayout.CreateContent(28, 80, 40, 36, 40, 308);
        SettingsPageLayout.AddHeading(content, 0, "Operation preferences");
        content.Controls.Add(_operationPreferences, 0, 1);

        SettingsPageLayout.AddHeading(content, 2, "Selection and editing");
        content.Controls.Add(_ornateSelectionHighlight, 0, 3);
        var borderRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            ColumnCount = 2,
            RowCount = 1
        };
        borderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        borderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        borderRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        borderRow.Controls.Add(InspectorModuleStyle.CreateFieldLabel("Marquee border"), 0, 0);
        borderRow.Controls.Add(SettingsPageLayout.CreateChoiceField(_solidMarqueeBorder, _dashedMarqueeBorder), 1, 0);
        content.Controls.Add(borderRow, 0, 4);
        _solidMarqueeBorder.Click += (_, _) => SetMarqueeBorder(dashed: false);
        _dashedMarqueeBorder.Click += (_, _) => SetMarqueeBorder(dashed: true);
        SetMarqueeBorder(dashed: true);
        content.Controls.Add(_selectionPreferences, 0, 5);

        return CreateSettingsScroll("Editing", content);
    }

    private Control BuildShortcutsPage()
    {
        var content = SettingsPageLayout.CreateContent(0);
        content.AutoSize = false;
        content.Dock = DockStyle.Fill;
        content.MinimumSize = new Size(0, 332);
        content.RowStyles[0] = new RowStyle(SizeType.Percent, 100);
        content.Controls.Add(_shortcutProfiles, 0, 0);
        return CreateSettingsScroll("Shortcuts", content);
    }

    private static ThemedScrollPanel CreateSettingsScroll(string title, Control content)
    {
        var scroll = new ThemedScrollPanel { Dock = DockStyle.Fill, AccessibleName = title };
        scroll.Content.Controls.Add(content);
        KeepSettingsEditorsVisible(content, scroll);
        return scroll;
    }

    private void BuildPageLayout(params (string Title, SvgIconKind Icon, Control Content)[] sections)
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            ColumnCount = 2,
            RowCount = 1
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 172));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var navigation = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Top,
            Padding = new Padding(12, 16, 13, 0),
            Margin = Padding.Empty,
            ColumnCount = 1,
            RowCount = sections.Length + 1,
            AccessibleRole = AccessibleRole.PageTabList
        };
        navigation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        navigation.Paint += (_, e) =>
        {
            using var border = new Pen(Theme.Border);
            e.Graphics.DrawLine(border, navigation.Width - 1, 0, navigation.Width - 1, navigation.Height);
        };

        var pageColumn = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Panel,
            Margin = Padding.Empty,
            ColumnCount = 1,
            RowCount = 2,
            TabIndex = 1
        };
        pageColumn.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pageColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.ControlHeight + Theme.GapMd));
        pageColumn.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var pageTitle = new Label
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = new Padding(SettingsPageLayout.ContentInset, 0, SettingsPageLayout.ContentInset, 0),
            UseMnemonic = false
        };
        InspectorModuleStyle.StylePageTitle(pageTitle);
        pageTitle.ForeColor = Theme.Text;
        pageTitle.Paint += (_, e) => InspectorModuleStyle.DrawDivider(pageTitle, e.Graphics, pageTitle.ClientSize.Height);
        var pages = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, TabIndex = 1 };
        pageColumn.Controls.Add(pageTitle, 0, 0);
        pageColumn.Controls.Add(pages, 0, 1);
        var buttons = new SvgIconButton[sections.Length];
        var currentIndex = 0;
        for (var index = 0; index < sections.Length; index++)
        {
            var (title, icon, page) = sections[index];
            LimitToggleHitAreas(page);
            var button = CreatePageButton(title, icon);
            var pageIndex = index;
            button.Click += (_, _) => SelectPage(pageIndex);
            buttons[index] = button;
            navigation.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.ControlHeight + 8));
            navigation.Controls.Add(button, 0, index);
            pages.Controls.Add(page);
        }
        navigation.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(navigation, 0, 0);
        layout.Controls.Add(pageColumn, 1, 0);
        UiLocalization.SetDataText(pageTitle, () => UiLocalization.T(sections[currentIndex].Title));
        DialogContent.Controls.Add(layout);
        SelectPage(0);

        void SelectPage(int selectedIndex)
        {
            if (currentIndex != selectedIndex && !CommitNumericDrafts(sections[currentIndex].Content)) return;
            currentIndex = selectedIndex;
            pageTitle.Text = UiLocalization.T(sections[selectedIndex].Title);
            for (var index = 0; index < sections.Length; index++)
            {
                var selected = index == selectedIndex;
                sections[index].Content.Visible = selected;
                if (selected) Theme.StyleTabButton(buttons[index], active: true);
                else Theme.StyleToolbarButton(buttons[index]);
            }
        }
    }

    private static SvgIconButton CreatePageButton(string title, SvgIconKind icon) => new(icon)
    {
        Text = title,
        AccessibleName = title,
        AccessibleRole = AccessibleRole.PageTab,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 0, 0, 6)
    };

    private static void LimitToggleHitAreas(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is ModernToggleSwitch toggle) toggle.TrackOnlyMouse = true;
            else LimitToggleHitAreas(child);
        }
    }

    private static void KeepSettingsEditorsVisible(Control parent, ThemedScrollPanel scroll)
    {
        foreach (Control child in parent.Controls)
        {
            child.Enter += (_, _) =>
            {
                if (child.Height > scroll.ClientSize.Height) return;
                var bounds = scroll.RectangleToClient(child.RectangleToScreen(child.ClientRectangle));
                if (bounds.Top < 0) scroll.RestoreScrollPosition(scroll.ScrollPosition + bounds.Top);
                else if (bounds.Bottom > scroll.ClientSize.Height)
                    scroll.RestoreScrollPosition(scroll.ScrollPosition + bounds.Bottom - scroll.ClientSize.Height);
            };
            KeepSettingsEditorsVisible(child, scroll);
        }
    }

    private static TableLayoutPanel CreateSegmentedSelector(int columns = 2)
    {
        var selector = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Panel,
            ColumnCount = columns,
            RowCount = 1,
            Margin = new Padding(0, 2, 0, 6)
        };
        for (var index = 0; index < columns; index++)
            selector.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        selector.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return selector;
    }

    private static void ConfigureSelectionButton(Button button, string accessibleDescription)
    {
        button.Dock = DockStyle.Fill;
        button.AccessibleName = button.Text;
        button.AccessibleDescription = accessibleDescription;
        button.AccessibleRole = AccessibleRole.RadioButton;
        Theme.StyleSegmentedButton(button);
    }

    private void SelectWindowCornerStyle(WindowCornerStyle style)
    {
        var changed = _selectedWindowCornerStyle != style;
        _selectedWindowCornerStyle = style;
        Theme.StyleSegmentedButton(_squareCorners, style == WindowCornerStyle.Square);
        Theme.StyleSegmentedButton(_subtleRoundedCorners, style == WindowCornerStyle.SubtleRounded);
        if (changed) CornerPreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SelectLanguage(UiLanguage language)
    {
        _selectedLanguage = language;
        if (language == UiLanguage.English)
        {
            Theme.StyleSegmentedButton(_englishLanguage, active: true);
            Theme.StyleSegmentedButton(_chineseLanguage);
        }
        else
        {
            Theme.StyleSegmentedButton(_englishLanguage);
            Theme.StyleSegmentedButton(_chineseLanguage, active: true);
        }
    }

    private sealed class ColorAdjustmentControl : TableLayoutPanel
    {
        private enum Channel
        {
            Hue,
            Saturation,
            Brightness
        }

        private readonly ColorComponentSlider _hueSlider = new();
        private readonly ColorComponentSlider _saturationSlider = new();
        private readonly ColorComponentSlider _brightnessSlider = new();
        private readonly ModernNumericUpDown _hueInput = new();
        private readonly ModernNumericUpDown _saturationInput = new();
        private readonly ModernNumericUpDown _brightnessInput = new();
        private readonly ColorAdjustmentHeader _header;
        private int _hue;
        private int _saturation;
        private int _brightness;
        private bool _updating;
        private readonly TableLayoutPanel _content;
        private readonly CollapseMotion _collapse;

        public ColorAdjustmentControl(
            string title,
            string accessiblePrefix,
            int hue,
            int saturation,
            int brightness)
        {
            _hue = ApplicationSettingsStore.NormalizeHueDegrees(hue);
            _saturation = ApplicationSettingsStore.NormalizeSaturationPercent(saturation);
            _brightness = ApplicationSettingsStore.NormalizeBrightnessPercent(brightness);
            Dock = DockStyle.Top;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Margin = new Padding(0, 0, 0, Theme.GapXs);
            BackColor = Theme.Panel;
            ColumnCount = 1;
            RowCount = 2;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            RowStyles.Add(new RowStyle(SizeType.Absolute, 0));

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.PanelStrong,
                ColumnCount = 1,
                RowCount = 3,
                Margin = Padding.Empty,
                Padding = new Padding(12, 4, 12, 4),
                Visible = false
            };
            _content = layout;
            _collapse = new CollapseMotion(this, ApplyCollapse);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (var index = 0; index < 3; index++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            _header = new ColorAdjustmentHeader(title);
            _header.Click += (_, _) =>
            {
                if (_header.Expanded && !CommitNumericDrafts(layout)) return;
                _header.SetExpanded(!_header.Expanded);
                _collapse.Toggle(_header, _header.Expanded);
            };
            Controls.Add(_header, 0, 0);
            Controls.Add(layout, 0, 1);

            ConfigureSlider(
                _hueSlider,
                0,
                359,
                _hue,
                $"{accessiblePrefix} hue in degrees",
                "Adjust hue",
                Theme.HueSpectrumColor);
            ConfigureSlider(
                _saturationSlider,
                ApplicationSettings.MinimumSaturationPercent,
                ApplicationSettings.MaximumSaturationPercent,
                _saturation,
                $"{accessiblePrefix} saturation in percent",
                "Adjust saturation",
                amount => Theme.HslPreviewColor(
                    _hue,
                    amount,
                    Math.Clamp(_brightness / 200f, 0.18f, 0.82f)));
            ConfigureSlider(
                _brightnessSlider,
                ApplicationSettings.MinimumBrightnessPercent,
                ApplicationSettings.MaximumBrightnessPercent,
                _brightness,
                $"{accessiblePrefix} brightness in percent",
                "Adjust brightness",
                amount => Theme.HslPreviewColor(
                    _hue,
                    Math.Clamp(_saturation / 100f, 0f, 1f),
                    0.08f + amount * 0.84f));
            ConfigureInput(_hueInput, 0, 359, _hue, "°", $"{accessiblePrefix} hue in degrees", "Adjust hue");
            ConfigureInput(
                _saturationInput,
                ApplicationSettings.MinimumSaturationPercent,
                ApplicationSettings.MaximumSaturationPercent,
                _saturation,
                "%",
                $"{accessiblePrefix} saturation in percent",
                "Adjust saturation");
            ConfigureInput(
                _brightnessInput,
                ApplicationSettings.MinimumBrightnessPercent,
                ApplicationSettings.MaximumBrightnessPercent,
                _brightness,
                "%",
                $"{accessiblePrefix} brightness in percent",
                "Adjust brightness");
            layout.Controls.Add(CreateChannelRow("H", "Hue", _hueSlider, _hueInput), 0, 0);
            layout.Controls.Add(CreateChannelRow("S", "Saturation", _saturationSlider, _saturationInput), 0, 1);
            layout.Controls.Add(CreateChannelRow("B", "Brightness", _brightnessSlider, _brightnessInput), 0, 2);

            _hueSlider.ValueChanged += (_, _) => SetChannel(Channel.Hue, _hueSlider.Value);
            _saturationSlider.ValueChanged += (_, _) => SetChannel(Channel.Saturation, _saturationSlider.Value);
            _brightnessSlider.ValueChanged += (_, _) => SetChannel(Channel.Brightness, _brightnessSlider.Value);
            _hueInput.ValueChanged += (_, _) => SetChannel(Channel.Hue, (int)_hueInput.Value);
            _saturationInput.ValueChanged += (_, _) => SetChannel(Channel.Saturation, (int)_saturationInput.Value);
            _brightnessInput.ValueChanged += (_, _) => SetChannel(Channel.Brightness, (int)_brightnessInput.Value);
            _collapse.SetExpanded(_header, _header.Expanded);
        }

        private void ApplyCollapse()
        {
            var progress = _collapse.Progress(_header);
            _content.Visible = progress > 0.0005f;
            var height = (float)(128 * DeviceDpi / 96d) * progress;
            if (Math.Abs(RowStyles[1].Height - height) > 0.01f) RowStyles[1].Height = height;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _collapse.Dispose();
            base.Dispose(disposing);
        }

        public event EventHandler? ValueChanged;
        public ColorChannels Channels => new(_hue, _saturation, _brightness);
        public Color PreviewColor { set => _header.PreviewColor = value; }

        private static TableLayoutPanel CreateChannelRow(
            string symbol,
            string channelName,
            ColorComponentSlider slider,
            ModernNumericUpDown input)
        {
            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.PanelStrong,
                ColumnCount = 3,
                RowCount = 1,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 22));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            row.Controls.Add(new Label
            {
                Text = symbol,
                AccessibleName = channelName,
                Dock = DockStyle.Fill,
                ForeColor = Theme.Muted,
                BackColor = Theme.PanelStrong,
                Font = Theme.UiFont(8.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = Padding.Empty
            }, 0, 0);
            row.Controls.Add(slider, 1, 0);
            row.Controls.Add(input, 2, 0);
            return row;
        }

        private static void ConfigureSlider(
            ColorComponentSlider slider,
            int minimum,
            int maximum,
            int value,
            string accessibleName,
            string accessibleDescription,
            Func<float, Color> gradient)
        {
            slider.Minimum = minimum;
            slider.Maximum = maximum;
            slider.Value = value;
            slider.GradientColor = gradient;
            slider.Dock = DockStyle.Fill;
            slider.Margin = new Padding(3, 1, 3, 1);
            slider.AccessibleName = accessibleName;
            slider.AccessibleDescription = accessibleDescription;
        }

        private static void ConfigureInput(
            ModernNumericUpDown input,
            int minimum,
            int maximum,
            int value,
            string suffix,
            string accessibleName,
            string accessibleDescription)
        {
            input.Minimum = minimum;
            input.Maximum = maximum;
            input.Value = value;
            input.DecimalPlaces = 0;
            input.Increment = 1;
            input.Suffix = suffix;
            input.ShowSuffix = !string.IsNullOrEmpty(suffix);
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(3, 4, 0, 4);
            input.AccessibleName = accessibleName;
            input.AccessibleDescription = accessibleDescription;
            Theme.StyleNumeric(input);
            ModernSlider.StyleReadout(input);
        }

        private void SetChannel(Channel channel, int value)
        {
            if (_updating) return;
            var next = channel switch
            {
                Channel.Hue => ApplicationSettingsStore.NormalizeHueDegrees(value),
                Channel.Saturation => ApplicationSettingsStore.NormalizeSaturationPercent(value),
                _ => ApplicationSettingsStore.NormalizeBrightnessPercent(value)
            };
            var channels = channel switch
            {
                Channel.Hue => Channels with { Hue = next },
                Channel.Saturation => Channels with { Saturation = next },
                _ => Channels with { Brightness = next }
            };
            if (channels == Channels) return;
            SetChannels(channels);
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SetChannels(ColorChannels channels)
        {
            _hue = channels.Hue;
            _saturation = channels.Saturation;
            _brightness = channels.Brightness;
            _updating = true;
            try
            {
                _hueSlider.Value = _hue;
                _hueInput.Value = _hue;
                _saturationSlider.Value = _saturation;
                _saturationInput.Value = _saturation;
                _brightnessSlider.Value = _brightness;
                _brightnessInput.Value = _brightness;
            }
            finally
            {
                _updating = false;
            }
            _saturationSlider.RefreshGradient();
            _brightnessSlider.RefreshGradient();
        }
    }
}
