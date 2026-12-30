using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal readonly record struct ThemePalette(
    Color App,
    Color Top,
    Color Panel,
    Color PanelStrong,
    Color PanelHover,
    Color Field,
    Color FieldHover,
    Color FieldFocus,
    Color Stage,
    Color Border,
    Color BorderHover,
    Color Text,
    Color Muted,
    Color DisabledText,
    Color Accent,
    Color AccentSurface,
    Color AccentHoverSurface,
    Color AccentPressedSurface,
    Color DisabledSurface,
    Color AccentText,
    Color AccentLabel,
    Color Warning,
    Color Danger);

internal interface ITreeNodeTrailingColorSource
{
    IReadOnlyList<Color> TrailingColors { get; }
}

internal interface ITreeNodeLeadingIconSource
{
    SvgIconKind LeadingIcon { get; }
}

internal enum ButtonVisualRole
{
    Standard,
    Toolbar,
    Segmented,

    /// <summary>
    /// Top-level workspace page tab. Inactive tabs stay flat on the header surface so only
    /// the current page carries a filled surface; selection is not doubled with an underline.
    /// </summary>
    Tab,
    Primary,
    Danger
}

internal static partial class Theme
{
    internal static WindowCornerStyle CornerStyle { get; private set; } = WindowCornerStyle.Square;

    internal static void ConfigureCornerStyle(WindowCornerStyle style)
    {
        CornerStyle = Enum.IsDefined(style) ? style : WindowCornerStyle.Square;
        foreach (var entry in StyledButtons) entry.Key.Invalidate();
        foreach (var entry in FieldStates) entry.Key.Invalidate();
        foreach (var entry in RoundedControls) entry.Value.Refresh();
        foreach (Form form in Application.OpenForms)
        {
            if (form is MainForm or ModernDialogForm) ApplyWindowCorners(form);
            form.Invalidate(true);
        }
    }

    internal static void ApplyWindowCorners(Form form)
    {
        if (!form.IsHandleCreated || form.IsDisposed) return;
        try
        {
            var preference = CornerStyle == WindowCornerStyle.Square ? 1 : 3;
            DwmSetWindowAttribute(form.Handle, 33, ref preference, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int valueSize);

    private readonly record struct RowInteractionProgress(float Hover, float Selection, float Pressed);

    public const int ControlHeightCompact = 28;
    public const int ControlHeight = 32;
    public const int IconButtonSize = 34;
    public const int ToolFlyoutButtonWidth = 196;
    public const int ToolFlyoutPanelWidth = 208;
    public const int GapXs = 4;
    public const int GapSm = 8;
    public const int GapMd = 12;
    public const int WorkbenchGap = 3; // Physical pixels between adjacent workbench surfaces.

    // Inspector density metrics. The right-hand inspector stacks several sections in one
    // scrollable column, so they share one geometry definition: a label/input row fits a
    // ControlHeightCompact editor plus a uniform margin, and section heights derive from
    // the same constants so a panel's PreferredHeight cannot drift from its built rows.
    public const int InspectorTitleHeight = 24;
    public const int InspectorMetaRowHeight = 24;
    public const int InspectorRowHeight = ControlHeightCompact + InspectorRowMarginVertical * 2;
    public const int InspectorRowHeightComfortable = 40;
    public const int InspectorRowMarginVertical = 2;
    public const int InspectorContentPaddingTop = 2;
    public const int InspectorSectionPaddingVertical = 6;
    public const int InspectorFieldLabelColumnWidth = 124;
    public const int InspectorFieldLabelColumnWidthNarrow = 96;

    public static Padding InspectorSectionPadding => new(0, InspectorSectionPaddingVertical, 0, InspectorSectionPaddingVertical);

    public static Padding InspectorFieldMargin(bool rightGap) =>
        new(0, InspectorRowMarginVertical, rightGap ? GapSm : 0, InspectorRowMarginVertical);

    private const double RowHoverDurationMs = 110d;
    private const double RowSelectionDurationMs = 160d;
    private const double RowPressedDurationMs = 70d;

    private static readonly ThemePalette DefaultPalette = new(
        Color.FromArgb(18, 20, 22),
        Color.FromArgb(24, 27, 30),
        Color.FromArgb(30, 34, 37),
        Color.FromArgb(42, 48, 53),
        Color.FromArgb(55, 63, 68),
        Color.FromArgb(37, 41, 43),
        Color.FromArgb(55, 61, 64),
        Color.FromArgb(38, 68, 65),
        Color.FromArgb(13, 15, 17),
        Color.FromArgb(82, 93, 100),
        Color.FromArgb(112, 126, 133),
        Color.FromArgb(242, 246, 245),
        Color.FromArgb(190, 202, 202),
        Color.FromArgb(160, 170, 173),
        Color.FromArgb(79, 179, 162),
        Color.FromArgb(39, 83, 77),
        Color.FromArgb(51, 107, 99),
        Color.FromArgb(31, 68, 63),
        Color.FromArgb(35, 39, 43),
        Color.FromArgb(5, 22, 20),
        Color.FromArgb(209, 247, 238),
        Color.FromArgb(232, 184, 92),
        Color.FromArgb(232, 104, 104));

    private static readonly ThemePalette WhitePalette = new(
        App: Color.FromArgb(241, 243, 244),
        Top: Color.FromArgb(248, 249, 250),
        Panel: Color.FromArgb(255, 255, 255),
        PanelStrong: Color.FromArgb(232, 234, 237),
        PanelHover: Color.FromArgb(224, 227, 231),
        Field: Color.FromArgb(248, 249, 250),
        FieldHover: Color.FromArgb(228, 233, 238),
        FieldFocus: Color.FromArgb(216, 232, 253),
        Stage: Color.FromArgb(184, 188, 194),
        Border: Color.FromArgb(189, 193, 198),
        BorderHover: Color.FromArgb(128, 134, 139),
        Text: Color.FromArgb(60, 64, 67),
        Muted: Color.FromArgb(70, 75, 80),
        DisabledText: Color.FromArgb(90, 95, 101),
        Accent: Color.FromArgb(26, 115, 232),
        AccentSurface: Color.FromArgb(232, 240, 254),
        AccentHoverSurface: Color.FromArgb(210, 227, 252),
        AccentPressedSurface: Color.FromArgb(192, 214, 250),
        DisabledSurface: Color.FromArgb(232, 234, 237),
        AccentText: Color.FromArgb(255, 255, 255),
        AccentLabel: Color.FromArgb(23, 78, 166),
        Warning: Color.FromArgb(146, 86, 10),
        Danger: Color.FromArgb(179, 47, 62));

    private static readonly ThemePalette CharcoalPalette = new(
        App: Color.FromArgb(24, 24, 24),
        Top: Color.FromArgb(37, 40, 43),
        Panel: Color.FromArgb(45, 48, 52),
        PanelStrong: Color.FromArgb(35, 38, 41),
        PanelHover: Color.FromArgb(55, 59, 64),
        Field: Color.FromArgb(41, 44, 48),
        FieldHover: Color.FromArgb(51, 55, 60),
        FieldFocus: Color.FromArgb(39, 69, 75),
        Stage: Color.FromArgb(24, 24, 24),
        Border: Color.FromArgb(68, 74, 82),
        BorderHover: Color.FromArgb(100, 113, 122),
        Text: Color.FromArgb(235, 238, 242),
        Muted: Color.FromArgb(174, 190, 207),
        DisabledText: Color.FromArgb(145, 154, 164),
        Accent: Color.FromArgb(73, 197, 205),
        AccentSurface: Color.FromArgb(40, 76, 81),
        AccentHoverSurface: Color.FromArgb(46, 94, 100),
        AccentPressedSurface: Color.FromArgb(33, 65, 70),
        DisabledSurface: Color.FromArgb(42, 45, 49),
        AccentText: Color.FromArgb(19, 38, 42),
        AccentLabel: Color.FromArgb(177, 231, 235),
        Warning: Color.FromArgb(214, 169, 106),
        Danger: Color.FromArgb(232, 126, 132));

    // ResolvePalette also measures contrast, so the exact byte lookup must be ready first.
    private static readonly double[] LinearChannels = BuildLinearChannels();
    private static ThemePalette _palette = ResolvePalette(DefaultPalette);

    public static ApplicationColorTheme ColorTheme { get; private set; } = ApplicationColorTheme.Dark;
    public static bool IsLight => ColorTheme == ApplicationColorTheme.White;
    public static int ThemeHueDegrees { get; private set; } = ApplicationSettings.DefaultThemeHueDegrees;
    public static int ThemeSaturationPercent { get; private set; } = ApplicationSettings.DefaultThemeSaturationPercent;
    public static int ThemeBrightnessPercent { get; private set; } = ApplicationSettings.DefaultThemeBrightnessPercent;
    public static int AccentHueDegrees { get; private set; } = ApplicationSettings.DefaultAccentHueDegrees;
    public static int AccentSaturationPercent { get; private set; } = ApplicationSettings.DefaultAccentSaturationPercent;
    public static int AccentBrightnessPercent { get; private set; } = ApplicationSettings.DefaultAccentBrightnessPercent;
    internal static ThemePalette CurrentPalette => _palette;
    public static Color App => _palette.App;
    public static Color Top => _palette.Top;
    public static Color Panel => _palette.Panel;
    public static Color PanelStrong => _palette.PanelStrong;
    public static Color PanelHover => _palette.PanelHover;
    public static Color Field => _palette.Field;
    public static Color FieldHover => _palette.FieldHover;
    public static Color FieldFocus => _palette.FieldFocus;
    public static Color Stage => _palette.Stage;
    public static Color Border => _palette.Border;
    public static Color BorderHover => _palette.BorderHover;
    public static Color Text => _palette.Text;
    public static Color Muted => _palette.Muted;
    public static Color DisabledText => _palette.DisabledText;
    public static Color Accent => _palette.Accent;
    public static Color AccentSurface => _palette.AccentSurface;
    public static Color AccentHoverSurface => _palette.AccentHoverSurface;
    public static Color AccentPressedSurface => _palette.AccentPressedSurface;
    public static Color DisabledSurface => _palette.DisabledSurface;
    public static Color AccentText => _palette.AccentText;
    public static Color AccentLabel => _palette.AccentLabel;
    public static Color Warning => _palette.Warning;
    public static Color Danger => _palette.Danger;
    public static Color DangerSurface => Mix(PanelStrong, Danger, IsLight ? 0.12f : 0.20f);
    public static Color DangerHoverSurface => Mix(PanelStrong, Danger, IsLight ? 0.20f : 0.30f);
    public static Color DangerPressedSurface => Mix(PanelStrong, Danger, IsLight ? 0.26f : 0.15f);
    public static Color DangerText => ReadableText(DangerSurface, IsLight ? Danger : Mix(Text, Danger, 0.18f));

    private static readonly ConditionalWeakTable<Control, FieldInteractionState> FieldStates = new();
    private static readonly ConditionalWeakTable<Button, ButtonThemeState> StyledButtons = new();
    private static readonly ConditionalWeakTable<ComboBox, object> StyledComboBoxes = new();
    private static readonly ConditionalWeakTable<ListBox, ListBoxInteractionState> StyledListBoxes = new();
    private static readonly ConditionalWeakTable<TreeView, TreeViewInteractionState> StyledTreeViews = new();
    private static readonly ConditionalWeakTable<ListView, ListViewInteractionState> StyledListViews = new();
    private static readonly ConditionalWeakTable<ToolTip, object> StyledToolTips = new();

    public static Font UiFont(float size = 9.5f, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style);

    public const float InspectorTitleFontSize = 10f;
    public const float InspectorSectionFontSize = 9f;
    public const float InspectorLabelFontSize = 8.5f;
    public const float InspectorDetailFontSize = 8f;

    public static void ConfigureHues(int themeHueDegrees, int accentHueDegrees)
    {
        ConfigureColorAdjustments(
            ColorTheme,
            themeHueDegrees,
            ThemeSaturationPercent,
            ThemeBrightnessPercent,
            accentHueDegrees,
            AccentSaturationPercent,
            AccentBrightnessPercent);
    }

    public static void Configure(
        ApplicationColorTheme colorTheme,
        int themeHueDegrees,
        int accentHueDegrees)
    {
        ConfigureColorAdjustments(
            colorTheme,
            themeHueDegrees,
            ApplicationSettings.DefaultThemeSaturationPercent,
            ApplicationSettings.DefaultThemeBrightnessPercent,
            accentHueDegrees,
            ApplicationSettings.DefaultAccentSaturationPercent,
            ApplicationSettings.DefaultAccentBrightnessPercent);
    }

    public static void ConfigureColorAdjustments(
        ApplicationColorTheme colorTheme,
        int themeHueDegrees,
        int themeSaturationPercent,
        int themeBrightnessPercent,
        int accentHueDegrees,
        int accentSaturationPercent,
        int accentBrightnessPercent)
    {
        ColorTheme = Enum.IsDefined(colorTheme) ? colorTheme : ApplicationColorTheme.Dark;
        ThemeHueDegrees = ApplicationSettingsStore.NormalizeHueDegrees(themeHueDegrees);
        ThemeSaturationPercent = ApplicationSettingsStore.NormalizeSaturationPercent(themeSaturationPercent);
        ThemeBrightnessPercent = ApplicationSettingsStore.NormalizeBrightnessPercent(themeBrightnessPercent);
        AccentHueDegrees = ApplicationSettingsStore.NormalizeHueDegrees(accentHueDegrees);
        AccentSaturationPercent = ApplicationSettingsStore.NormalizeSaturationPercent(accentSaturationPercent);
        AccentBrightnessPercent = ApplicationSettingsStore.NormalizeBrightnessPercent(accentBrightnessPercent);
        _palette = PaletteForAdjustments(
            ColorTheme,
            ThemeHueDegrees,
            ThemeSaturationPercent,
            ThemeBrightnessPercent,
            AccentHueDegrees,
            AccentSaturationPercent,
            AccentBrightnessPercent);
    }

    internal static void RefreshControlTree(Control root, ThemePalette previousPalette)
    {
        ArgumentNullException.ThrowIfNull(root);
        RegisterCornerStyles(root);
        root.SuspendLayout();
        try
        {
            var nativeThemeChanged = IsLightPalette(previousPalette) != IsLightPalette(_palette);
            RefreshControl(root, previousPalette, _palette, nativeThemeChanged);
        }
        finally
        {
            root.ResumeLayout(performLayout: false);
        }
        root.Invalidate(invalidateChildren: true);
    }

    private static void RefreshControl(
        Control control,
        ThemePalette previousPalette,
        ThemePalette nextPalette,
        bool nativeThemeChanged)
    {
        if (control is StageTextBox or StageTextBox.DraftFrame) return;
        if (control is not StageControl)
        {
            control.BackColor = IsFieldControl(control)
                ? RemapFieldColor(control.BackColor, previousPalette, nextPalette)
                : RemapBackgroundColor(control.BackColor, previousPalette, nextPalette);
        }
        control.ForeColor = RemapForegroundColor(control.ForeColor, previousPalette, nextPalette);

        if (control is Button button)
        {
            var dialogActionRefreshed = button.FindForm() is ModernDialogForm dialog
                && dialog.RefreshDialogActionTheme(button);
            if (!dialogActionRefreshed) ReapplyButtonStyle(button);
        }
        if (control is ModernNumericUpDown modernNumeric) modernNumeric.RefreshTheme();
        if (nativeThemeChanged && control is ListBox or TreeView or ListView) StyleNativeScrollBars(control);
        if (control is TreeView tree) RefreshTreeNodes(tree.Nodes, previousPalette, nextPalette);
        if (control is ListView list)
        {
            foreach (ListViewItem item in list.Items)
            {
                item.ForeColor = RemapForegroundColor(item.ForeColor, previousPalette, nextPalette);
            }
        }
        if (control is ToolStrip strip)
        {
            foreach (ToolStripItem item in strip.Items) RefreshToolStripItem(item, previousPalette, nextPalette);
        }

        foreach (Control child in control.Controls)
        {
            RefreshControl(child, previousPalette, nextPalette, nativeThemeChanged);
        }
    }

    private static bool IsLightPalette(ThemePalette palette)
    {
        return palette.App.GetBrightness() > palette.Text.GetBrightness();
    }

    private static void RefreshTreeNodes(
        TreeNodeCollection nodes,
        ThemePalette previousPalette,
        ThemePalette nextPalette)
    {
        foreach (TreeNode node in nodes)
        {
            node.ForeColor = RemapForegroundColor(node.ForeColor, previousPalette, nextPalette);
            RefreshTreeNodes(node.Nodes, previousPalette, nextPalette);
        }
    }

    private static void RefreshToolStripItem(
        ToolStripItem item,
        ThemePalette previousPalette,
        ThemePalette nextPalette)
    {
        item.BackColor = RemapBackgroundColor(item.BackColor, previousPalette, nextPalette);
        item.ForeColor = RemapForegroundColor(item.ForeColor, previousPalette, nextPalette);
        if (item is not ToolStripDropDownItem dropDown) return;
        foreach (ToolStripItem child in dropDown.DropDownItems)
        {
            RefreshToolStripItem(child, previousPalette, nextPalette);
        }
    }

    private static bool IsFieldControl(Control control)
    {
        return control is TextBoxBase or ModernTextInput or ComboBox or NumericUpDown or ModernNumericUpDown;
    }

    private static Color RemapFieldColor(Color color, ThemePalette from, ThemePalette to)
    {
        if (SameRgb(color, from.Field)) return WithAlpha(to.Field, color.A);
        if (SameRgb(color, from.FieldHover)) return WithAlpha(to.FieldHover, color.A);
        if (SameRgb(color, from.FieldFocus)) return WithAlpha(to.FieldFocus, color.A);
        if (SameRgb(color, from.DisabledSurface)) return WithAlpha(to.DisabledSurface, color.A);
        return RemapBackgroundColor(color, from, to);
    }

    private static Color RemapBackgroundColor(Color color, ThemePalette from, ThemePalette to)
    {
        if (color.IsEmpty || color.A == 0) return color;
        if (SameRgb(color, InspectorSectionSurface(from))) return WithAlpha(InspectorSectionSurface(to), color.A);
        if (SameRgb(color, from.App)) return WithAlpha(to.App, color.A);
        if (SameRgb(color, from.Top)) return WithAlpha(to.Top, color.A);
        if (SameRgb(color, from.Panel)) return WithAlpha(to.Panel, color.A);
        if (SameRgb(color, from.PanelStrong)) return WithAlpha(to.PanelStrong, color.A);
        if (SameRgb(color, from.PanelHover)) return WithAlpha(to.PanelHover, color.A);
        if (SameRgb(color, from.Field)) return WithAlpha(to.Field, color.A);
        if (SameRgb(color, from.FieldHover)) return WithAlpha(to.FieldHover, color.A);
        if (SameRgb(color, from.FieldFocus)) return WithAlpha(to.FieldFocus, color.A);
        if (SameRgb(color, from.Stage)) return WithAlpha(to.Stage, color.A);
        if (SameRgb(color, from.Border)) return WithAlpha(to.Border, color.A);
        if (SameRgb(color, from.BorderHover)) return WithAlpha(to.BorderHover, color.A);
        if (SameRgb(color, from.Accent)) return WithAlpha(to.Accent, color.A);
        if (SameRgb(color, from.AccentSurface)) return WithAlpha(to.AccentSurface, color.A);
        if (SameRgb(color, from.AccentHoverSurface)) return WithAlpha(to.AccentHoverSurface, color.A);
        if (SameRgb(color, from.AccentPressedSurface)) return WithAlpha(to.AccentPressedSurface, color.A);
        if (SameRgb(color, from.DisabledSurface)) return WithAlpha(to.DisabledSurface, color.A);
        return color;
    }

    private static Color RemapForegroundColor(Color color, ThemePalette from, ThemePalette to)
    {
        if (color.IsEmpty || color.A == 0) return color;
        if (SameRgb(color, from.Text)) return WithAlpha(to.Text, color.A);
        if (SameRgb(color, PanelSecondaryTextFor(from))) return WithAlpha(PanelSecondaryTextFor(to), color.A);
        if (SameRgb(color, PanelValueTextFor(from))) return WithAlpha(PanelValueTextFor(to), color.A);
        if (SameRgb(color, from.Muted)) return WithAlpha(to.Muted, color.A);
        if (SameRgb(color, from.DisabledText)) return WithAlpha(to.DisabledText, color.A);
        if (SameRgb(color, from.Accent)) return WithAlpha(to.Accent, color.A);
        if (SameRgb(color, from.AccentText)) return WithAlpha(to.AccentText, color.A);
        if (SameRgb(color, from.AccentLabel)) return WithAlpha(to.AccentLabel, color.A);
        if (SameRgb(color, from.Warning)) return WithAlpha(to.Warning, color.A);
        if (SameRgb(color, from.Danger)) return WithAlpha(to.Danger, color.A);
        if (SameRgb(color, from.Border)) return WithAlpha(to.Border, color.A);
        if (SameRgb(color, from.BorderHover)) return WithAlpha(to.BorderHover, color.A);
        return color;
    }

    private static bool SameRgb(Color left, Color right)
    {
        return left.R == right.R && left.G == right.G && left.B == right.B;
    }

    private static Color WithAlpha(Color color, int alpha)
    {
        if (color.A == alpha) return color;
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    internal static ThemePalette PaletteForHues(int themeHueDegrees, int accentHueDegrees)
    {
        return PaletteFor(ApplicationColorTheme.Dark, themeHueDegrees, accentHueDegrees);
    }

    internal static ThemePalette PaletteFor(
        ApplicationColorTheme colorTheme,
        int themeHueDegrees,
        int accentHueDegrees)
    {
        return PaletteForAdjustments(
            colorTheme,
            themeHueDegrees,
            ApplicationSettings.DefaultThemeSaturationPercent,
            ApplicationSettings.DefaultThemeBrightnessPercent,
            accentHueDegrees,
            ApplicationSettings.DefaultAccentSaturationPercent,
            ApplicationSettings.DefaultAccentBrightnessPercent);
    }

    internal static ThemePalette PaletteForAdjustments(
        ApplicationColorTheme colorTheme,
        int themeHueDegrees,
        int themeSaturationPercent,
        int themeBrightnessPercent,
        int accentHueDegrees,
        int accentSaturationPercent,
        int accentBrightnessPercent)
    {
        var basePalette = colorTheme switch
        {
            ApplicationColorTheme.White => WhitePalette,
            ApplicationColorTheme.Charcoal => CharcoalPalette,
            _ => DefaultPalette
        };
        var themeShift = ApplicationSettingsStore.NormalizeHueDegrees(themeHueDegrees)
            - ApplicationSettings.DefaultThemeHueDegrees;
        var accentShift = ApplicationSettingsStore.NormalizeHueDegrees(accentHueDegrees)
            - ApplicationSettings.DefaultAccentHueDegrees;
        themeSaturationPercent = ApplicationSettingsStore.NormalizeSaturationPercent(themeSaturationPercent);
        themeBrightnessPercent = ApplicationSettingsStore.NormalizeBrightnessPercent(themeBrightnessPercent);
        accentSaturationPercent = ApplicationSettingsStore.NormalizeSaturationPercent(accentSaturationPercent);
        accentBrightnessPercent = ApplicationSettingsStore.NormalizeBrightnessPercent(accentBrightnessPercent);
        if (themeShift == 0
            && accentShift == 0
            && themeSaturationPercent == ApplicationSettings.DefaultThemeSaturationPercent
            && themeBrightnessPercent == ApplicationSettings.DefaultThemeBrightnessPercent
            && accentSaturationPercent == ApplicationSettings.DefaultAccentSaturationPercent
            && accentBrightnessPercent == ApplicationSettings.DefaultAccentBrightnessPercent)
        {
            return ResolvePalette(basePalette);
        }

        Color Surface(Color color)
        {
            // Preserve headroom between near-white surfaces at the bright end of the slider.
            if (colorTheme == ApplicationColorTheme.White && themeBrightnessPercent > 100)
            {
                var shifted = AdjustColor(color, themeShift, themeSaturationPercent, 100);
                return Mix(shifted, Color.White, (themeBrightnessPercent - 100) / 100f);
            }
            return AdjustColor(color, themeShift, themeSaturationPercent, themeBrightnessPercent);
        }
        Color Highlight(Color color) => AdjustColor(color, accentShift, accentSaturationPercent, accentBrightnessPercent);

        return ResolvePalette(basePalette with
        {
            App = Surface(basePalette.App),
            Top = Surface(basePalette.Top),
            Panel = Surface(basePalette.Panel),
            PanelStrong = Surface(basePalette.PanelStrong),
            Field = Surface(basePalette.Field),
            Stage = Surface(basePalette.Stage),
            Text = Surface(basePalette.Text),
            Muted = Surface(basePalette.Muted),
            DisabledText = Surface(basePalette.DisabledText),
            Accent = Highlight(basePalette.Accent),
            AccentText = Highlight(basePalette.AccentText),
            AccentLabel = Highlight(basePalette.AccentLabel)
        });
    }

    private static ThemePalette ResolvePalette(ThemePalette palette)
    {
        var light = IsLightPalette(palette);
        var ink = light ? Color.Black : Color.White;
        Color SurfaceWithText(Color surface) => EnsureTextContrast(surface, 4.5d, ink);
        var panel = SurfaceWithText(palette.Panel);
        var accent = EnsureTextContrast(palette.Accent, 3d, panel);
        // State fills follow the adjusted surface and highlight, including grayscale presets.
        palette = palette with
        {
            App = SurfaceWithText(palette.App),
            Top = SurfaceWithText(palette.Top),
            Panel = panel,
            PanelStrong = SurfaceWithText(palette.PanelStrong),
            Field = SurfaceWithText(palette.Field),
            PanelHover = SurfaceWithText(Mix(panel, ink, 0.085f)),
            FieldHover = SurfaceWithText(Mix(palette.Field, ink, 0.065f)),
            FieldFocus = SurfaceWithText(Mix(palette.Field, accent, light ? 0.10f : 0.15f)),
            Border = Mix(panel, ink, 0.16f),
            BorderHover = Mix(panel, ink, 0.32f),
            DisabledSurface = SurfaceWithText(Mix(panel, palette.PanelStrong, 0.55f)),
            AccentSurface = SurfaceWithText(Mix(panel, accent, light ? 0.14f : 0.23f)),
            AccentHoverSurface = SurfaceWithText(Mix(panel, accent, light ? 0.20f : 0.31f)),
            AccentPressedSurface = SurfaceWithText(Mix(panel, accent, light ? 0.26f : 0.17f))
        };
        var textBackgrounds = new[]
        {
            palette.App,
            palette.Top,
            palette.Panel,
            palette.PanelStrong,
            palette.Field,
            palette.PanelHover,
            palette.FieldHover,
            palette.FieldFocus,
            palette.AccentSurface,
            palette.AccentHoverSurface,
            palette.AccentPressedSurface
        };
        var disabledBackgrounds = new[]
        {
            palette.App,
            palette.Top,
            palette.Panel,
            palette.PanelStrong,
            palette.Field,
            palette.DisabledSurface
        };
        return palette with
        {
            Text = EnsureTextContrast(palette.Text, 4.5d, textBackgrounds),
            Muted = EnsureTextContrast(Mix(panel, palette.Muted, 0.88f), 4.5d, textBackgrounds),
            DisabledText = EnsureTextContrast(palette.DisabledText, 4.5d, disabledBackgrounds),
            AccentText = EnsureTextContrast(palette.AccentText, 4.5d, palette.Accent),
            AccentLabel = EnsureTextContrast(palette.AccentLabel, 4.5d, palette.AccentSurface,
                palette.AccentHoverSurface, palette.AccentPressedSurface, palette.FieldFocus)
        };
    }

    private static Color EnsureTextContrast(Color preferred, double minimumRatio, params Color[] backgrounds)
    {
        if (backgrounds.Length == 0 || backgrounds.All(background => ContrastRatio(preferred, background) >= minimumRatio))
        {
            return preferred;
        }

        var light = Color.White;
        var dark = Color.Black;
        var lightRatio = backgrounds.Min(background => ContrastRatio(light, background));
        var darkRatio = backgrounds.Min(background => ContrastRatio(dark, background));
        var target = lightRatio >= darkRatio ? light : dark;
        if (Math.Max(lightRatio, darkRatio) < minimumRatio) return target;

        // Resolve once per palette, retaining as much of the preferred tint as possible.
        var low = 0f;
        var high = 1f;
        for (var step = 0; step < 8; step++)
        {
            var amount = (low + high) / 2f;
            var candidate = Mix(preferred, target, amount);
            if (backgrounds.All(background => ContrastRatio(candidate, background) >= minimumRatio))
                high = amount;
            else
                low = amount;
        }
        return Mix(preferred, target, high);
    }

    internal static Color HueSpectrumColor(float amount)
    {
        return ColorFromHsl(amount * 360f, 0.76f, 0.56f, 255);
    }

    internal static Color HslPreviewColor(float hue, float saturation, float lightness)
    {
        return ColorFromHsl(hue, saturation, lightness, 255);
    }

    private static Color AdjustColor(
        Color color,
        int shiftDegrees,
        int saturationPercent,
        int brightnessPercent)
    {
        if (ApplicationSettingsStore.NormalizeHueDegrees(shiftDegrees) == 0
            && saturationPercent == 100
            && brightnessPercent == 100)
        {
            return color;
        }
        return ColorFromHsl(
            color.GetHue() + shiftDegrees,
            color.GetSaturation() * saturationPercent / 100f,
            color.GetBrightness() * brightnessPercent / 100f,
            color.A);
    }

    private static Color ColorFromHsl(float hue, float saturation, float lightness, int alpha)
    {
        hue = ((hue % 360f) + 360f) % 360f;
        saturation = Math.Clamp(saturation, 0f, 1f);
        lightness = Math.Clamp(lightness, 0f, 1f);
        var chroma = (1f - MathF.Abs(2f * lightness - 1f)) * saturation;
        var secondary = chroma * (1f - MathF.Abs(hue / 60f % 2f - 1f));
        var offset = lightness - chroma / 2f;
        var (red, green, blue) = hue switch
        {
            < 60f => (chroma, secondary, 0f),
            < 120f => (secondary, chroma, 0f),
            < 180f => (0f, chroma, secondary),
            < 240f => (0f, secondary, chroma),
            < 300f => (secondary, 0f, chroma),
            _ => (chroma, 0f, secondary)
        };
        return Color.FromArgb(
            alpha,
            (int)Math.Clamp(MathF.Round((red + offset) * 255f), 0, 255),
            (int)Math.Clamp(MathF.Round((green + offset) * 255f), 0, 255),
            (int)Math.Clamp(MathF.Round((blue + offset) * 255f), 0, 255));
    }

    public static void StyleButton(Button button)
    {
        var state = ButtonThemeStateFor(button);
        ApplyButtonStyle(button, state.Role, active: false);
    }

    public static void StyleActiveButton(Button button)
    {
        var state = ButtonThemeStateFor(button);
        ApplyButtonStyle(button, state.Role, active: true);
    }

    public static void StyleStandardButton(Button button, bool active = false)
    {
        ApplyButtonStyle(button, ButtonVisualRole.Standard, active);
    }

    public static void StyleToolbarButton(Button button, bool active = false)
    {
        ApplyButtonStyle(button, ButtonVisualRole.Toolbar, active);
    }

    public static void StyleSegmentedButton(Button button, bool active = false)
    {
        ApplyButtonStyle(button, ButtonVisualRole.Segmented, active);
    }

    public static void StyleTabButton(Button button, bool active = false)
    {
        ApplyButtonStyle(button, ButtonVisualRole.Tab, active);
    }

    public static void StylePrimaryButton(Button button)
    {
        ApplyButtonStyle(button, ButtonVisualRole.Primary, active: false);
    }

    public static void StyleDangerButton(Button button)
    {
        ApplyButtonStyle(button, ButtonVisualRole.Danger, active: false);
    }

    internal static ButtonVisualRole ButtonRoleFor(Button button)
    {
        return ButtonThemeStateFor(button).Role;
    }

    public static Color Mix(Color from, Color to, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(from.A + (to.A - from.A) * amount),
            (int)Math.Round(from.R + (to.R - from.R) * amount),
            (int)Math.Round(from.G + (to.G - from.G) * amount),
            (int)Math.Round(from.B + (to.B - from.B) * amount));
    }

    internal static Color SecondaryText => SystemInformation.HighContrast
        ? SystemColors.ControlText : Mix(Top, Text, 0.58f);

    internal static Color PanelSecondaryText => SystemInformation.HighContrast
        ? SystemColors.ControlText : PanelSecondaryTextFor(_palette);

    internal static Color PanelValueText => SystemInformation.HighContrast
        ? SystemColors.ControlText : PanelValueTextFor(_palette);

    private static Color PanelValueTextFor(ThemePalette palette) =>
        ReadableText(palette.Panel, Mix(palette.Panel, palette.Text, 0.84f));

    private static Color PanelSecondaryTextFor(ThemePalette palette) =>
        ReadableText(palette.Panel, Mix(palette.Panel, palette.Text, 0.64f));

    internal static Color ControlOutline => SystemInformation.HighContrast
        ? SystemColors.WindowText : Mix(Panel, Border, 0.55f);

    internal static void PaintScrollBar(Graphics graphics, Rectangle track, Rectangle thumb,
        Color background, bool horizontal, bool hovered, bool dragging)
    {
        if (track.IsEmpty) return;
        var contrast = SystemInformation.HighContrast;
        var thickness = horizontal ? track.Height : track.Width;
        var inset = contrast ? 0 : Math.Max(0, (thickness - (hovered || dragging ? 6 : 4)) / 2);
        var dx = horizontal ? 0 : inset;
        var dy = horizontal ? inset : 0;
        var rail = Rectangle.Inflate(track, -dx, -dy);
        var grip = Rectangle.Intersect(rail, thumb);
        using var railBrush = new SolidBrush(contrast ? SystemColors.Window : Mix(background, Text, 0.055f));
        using var gripBrush = new SolidBrush(contrast ? SystemColors.WindowText
            : dragging ? Accent : Mix(background, Text, hovered ? 0.54f : 0.32f));
        FillUiRectangle(graphics, railBrush, rail);
        FillUiRectangle(graphics, gripBrush, grip);
    }

    internal static Pen? CreateFieldBorder(Control field, bool active, bool invalid = false)
    {
        if (!SystemInformation.HighContrast && !invalid && !active) return null;
        var color = SystemInformation.HighContrast
            ? active ? SystemColors.Highlight : SystemColors.WindowText
            : invalid ? Danger : ReadableUiColor(FieldFocus, Accent);
        return new Pen(color, Math.Max(1f, field.DeviceDpi / 96f));
    }

    internal static Color InspectorSectionSurface(ThemePalette palette) => SystemInformation.HighContrast
        ? SystemColors.Control : Mix(palette.Panel, palette.Text, IsLightPalette(palette) ? 0.032f : 0.045f);

    internal static Color MenuSelectionSurface => Mix(PanelStrong, Accent, 0.28f);

    internal static Color ReadableText(Color background, Color preferred)
    {
        return ReadableColor(background, preferred, 4.5d);
    }

    internal static Color ReadableUiColor(Color background, Color preferred)
    {
        return ReadableColor(background, preferred, 3d);
    }

    internal static double ContrastRatio(Color foreground, Color background)
    {
        var resolvedBackground = background.A < 255
            ? CompositeOver(background, App)
            : background;
        var resolvedForeground = foreground.A < 255
            ? CompositeOver(foreground, resolvedBackground)
            : foreground;
        var foregroundLuminance = RelativeLuminance(resolvedForeground);
        var backgroundLuminance = RelativeLuminance(resolvedBackground);
        var brighter = Math.Max(foregroundLuminance, backgroundLuminance);
        var darker = Math.Min(foregroundLuminance, backgroundLuminance);
        return (brighter + 0.05d) / (darker + 0.05d);
    }

    internal static Color EffectiveBackground(Control? control, Color? fallback = null)
    {
        var background = fallback ?? App;
        if (control is null) return background;

        var ancestors = new List<Control>();
        for (var current = control; current is not null; current = current.Parent)
        {
            ancestors.Add(current);
        }

        for (var index = ancestors.Count - 1; index >= 0; index--)
        {
            var color = ancestors[index].BackColor;
            if (color.IsEmpty || color.A == 0) continue;
            background = color.A >= 255 ? color : CompositeOver(color, background);
        }

        return background;
    }

    private static Color ReadableColor(Color background, Color preferred, double minimumRatio)
    {
        if (preferred.IsEmpty) preferred = Text;
        if (ContrastRatio(preferred, background) >= minimumRatio) return preferred;

        var light = Color.White;
        var dark = Color.Black;
        return ContrastRatio(light, background) >= ContrastRatio(dark, background) ? light : dark;
    }

    private static Color CompositeOver(Color foreground, Color background)
    {
        var alpha = foreground.A / 255d;
        return Color.FromArgb(
            255,
            (int)Math.Round(foreground.R * alpha + background.R * (1d - alpha)),
            (int)Math.Round(foreground.G * alpha + background.G * (1d - alpha)),
            (int)Math.Round(foreground.B * alpha + background.B * (1d - alpha)));
    }

    private static double[] BuildLinearChannels()
    {
        var channels = new double[256];
        for (var channel = 0; channel < channels.Length; channel++)
        {
            var normalized = channel / 255d;
            channels[channel] = normalized <= 0.03928d
                ? normalized / 12.92d
                : Math.Pow((normalized + 0.055d) / 1.055d, 2.4d);
        }
        return channels;
    }

    private static double RelativeLuminance(Color color) =>
        0.2126d * LinearChannels[color.R]
        + 0.7152d * LinearChannels[color.G]
        + 0.0722d * LinearChannels[color.B];

    internal static float AdvanceRowMotion(float from, float to, double elapsedMs, double durationMs)
    {
        if (durationMs <= 0d || elapsedMs >= durationMs) return to;
        if (elapsedMs <= 0d) return from;
        var linear = Math.Clamp((float)(elapsedMs / durationMs), 0f, 1f);
        var eased = 1f - MathF.Pow(1f - linear, 3f);
        return from + (to - from) * eased;
    }

    internal static Color AnimatedRowBackgroundColor(
        Color rowColor,
        float hoverProgress,
        float selectionProgress,
        float pressedProgress)
    {
        hoverProgress = Math.Clamp(hoverProgress, 0f, 1f);
        selectionProgress = Math.Clamp(selectionProgress, 0f, 1f);
        pressedProgress = Math.Clamp(pressedProgress, 0f, 1f);
        var hoverAmount = 0.68f * hoverProgress * (1f - selectionProgress);
        var result = Mix(rowColor, PanelHover, hoverAmount);
        result = Mix(result, AccentSurface, 0.72f * selectionProgress);
        return Mix(result, AccentPressedSurface, 0.32f * pressedProgress);
    }

    private static void ReapplyButtonStyle(Button button)
    {
        var state = ButtonThemeStateFor(button);
        ApplyButtonStyle(button, state.Role, state.Active);
    }

    private static ButtonThemeState ButtonThemeStateFor(Button button)
    {
        return StyledButtons.GetValue(
            button,
            static control => new ButtonThemeState(
                control,
                control is SvgIconButton ? ButtonVisualRole.Toolbar : ButtonVisualRole.Standard));
    }

    private static void ApplyButtonStyle(Button button, ButtonVisualRole role, bool active)
    {
        var state = ButtonThemeStateFor(button);
        state.Role = role;
        state.Active = active;

        // Workspace tabs sit directly on the header surface: an inactive tab must stay
        // indistinguishable from that surface so the pair does not read as two solid blocks.
        var tabSurface = button.Parent?.BackColor ?? Top;
        var normalColor = role switch
        {
            ButtonVisualRole.Toolbar => button.Parent?.BackColor ?? Top,
            ButtonVisualRole.Tab => active ? AccentSurface : tabSurface,
            ButtonVisualRole.Segmented => active ? AccentSurface : Mix(Panel, Text, 0.065f),
            ButtonVisualRole.Primary => Accent,
            ButtonVisualRole.Danger => DangerSurface,
            _ => active ? AccentSurface : PanelStrong
        };
        var hoverColor = role switch
        {
            ButtonVisualRole.Toolbar => active ? AccentHoverSurface : PanelStrong,
            ButtonVisualRole.Tab => active ? AccentHoverSurface : Mix(tabSurface, Text, 0.08f),
            ButtonVisualRole.Segmented => active ? AccentHoverSurface : Mix(Panel, Text, 0.10f),
            ButtonVisualRole.Primary => Mix(Accent, IsLight ? Color.Black : Color.White, 0.09f),
            ButtonVisualRole.Danger => DangerHoverSurface,
            _ => active ? AccentHoverSurface : PanelHover
        };
        var pressedColor = role switch
        {
            ButtonVisualRole.Toolbar => active ? AccentPressedSurface : Panel,
            ButtonVisualRole.Tab => active ? AccentPressedSurface : Mix(tabSurface, Text, 0.04f),
            ButtonVisualRole.Segmented => active ? AccentPressedSurface : Mix(Panel, Text, 0.045f),
            ButtonVisualRole.Primary => Mix(Accent, Color.Black, 0.18f),
            ButtonVisualRole.Danger => DangerPressedSurface,
            _ => active ? AccentPressedSurface : Panel
        };
        var foreColor = role switch
        {
            ButtonVisualRole.Primary => AccentText,
            ButtonVisualRole.Danger => DangerText,
            ButtonVisualRole.Tab => active ? AccentLabel : SecondaryText,
            _ => active ? AccentLabel : Text
        };
        var borderColor = ControlOutline;
        var borderSize = role is ButtonVisualRole.Toolbar or ButtonVisualRole.Segmented or ButtonVisualRole.Tab ? 0 : 1;

        if (SystemInformation.HighContrast)
        {
            var emphasized = active || role is ButtonVisualRole.Primary or ButtonVisualRole.Danger;
            normalColor = emphasized ? SystemColors.Highlight : SystemColors.Control;
            hoverColor = SystemColors.Highlight;
            pressedColor = SystemColors.Highlight;
            foreColor = emphasized ? SystemColors.HighlightText : SystemColors.ControlText;
            borderColor = emphasized ? SystemColors.HighlightText : SystemColors.ControlText;
            borderSize = (role is ButtonVisualRole.Toolbar or ButtonVisualRole.Tab) && !emphasized ? 0 : 1;
        }
        if (!button.Enabled)
        {
            foreColor = SystemInformation.HighContrast ? SystemColors.GrayText : DisabledText;
        }

        if (button.UseVisualStyleBackColor) button.UseVisualStyleBackColor = false;
        if (button.FlatStyle != FlatStyle.Flat) button.FlatStyle = FlatStyle.Flat;
        if (button.ForeColor != foreColor) button.ForeColor = foreColor;
        if (button.FlatAppearance.BorderColor != borderColor) button.FlatAppearance.BorderColor = borderColor;
        if (button.FlatAppearance.BorderSize != borderSize) button.FlatAppearance.BorderSize = borderSize;
        // Empty lets FlatButtonAdapter use the animated BackColor instead of replacing it with a native hot color.
        if (!button.FlatAppearance.MouseOverBackColor.IsEmpty) button.FlatAppearance.MouseOverBackColor = Color.Empty;
        if (!button.FlatAppearance.MouseDownBackColor.IsEmpty) button.FlatAppearance.MouseDownBackColor = Color.Empty;
        var disclosure = button is SvgIconButton { IsDisclosureHeader: true };
        var fontSize = button is SvgIconButton { IsInspectorPageHeader: true } ? InspectorModuleStyle.PageTitleFontSize : disclosure ? InspectorSectionFontSize
            : button is SegmentedButton { CompactText: true } ? InspectorLabelFontSize : 9.5f;
        var fontStyle = button is SvgIconButton { IsDisclosureHeader: true, UseInspectorSectionText: true }
            or SegmentedButton { BoldText: true }
            ? FontStyle.Bold : FontStyle.Regular;
        if (!string.Equals(button.Font.Name, "Segoe UI", StringComparison.Ordinal)
            || Math.Abs(button.Font.Size - fontSize) > 0.01f
            || button.Font.Style != fontStyle)
        {
            button.Font = UiFont(fontSize, fontStyle);
        }

        if (button.TextAlign != ContentAlignment.MiddleCenter) button.TextAlign = ContentAlignment.MiddleCenter;
        if (role == ButtonVisualRole.Segmented
            && button.AccessibleRole == AccessibleRole.RadioButton
            && button.TabStop != active)
        {
            button.TabStop = active;
        }
        UiMotion.ConfigureButton(
            button,
            normalColor,
            hoverColor,
            pressedColor,
            active);
    }

    private sealed class ButtonThemeState
    {
        public ButtonThemeState(Button owner, ButtonVisualRole role)
        {
            Role = role;
            owner.EnabledChanged += (_, _) => ReapplyButtonStyle(owner);
            owner.Resize += (_, _) => owner.Invalidate();
        }

        public ButtonVisualRole Role { get; set; }
        public bool Active { get; set; }
    }

    public static void StyleTextBox(ModernTextInput box)
    {
        box.Font = UiFont();
        box.Height = Math.Max(box.Height, box.PreferredFieldHeight);
        box.RefreshTheme();
    }
    public static void StyleTextBox(TextBox box)
    {
        box.BackColor = Field;
        box.ForeColor = Text;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.AutoSize = false;
        if (!box.Multiline) box.Height = Math.Max(box.Height, (int)Math.Round(ControlHeightCompact * box.DeviceDpi / 96f));
        box.Font = UiFont();
        StyleNativeFrame(box);
        ConfigureFieldInteraction(box);
    }

    public static void StyleComboBox(ComboBox box)
    {
        box.BackColor = SystemInformation.HighContrast ? SystemColors.Window : Field;
        box.ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Text;
        box.FlatStyle = FlatStyle.Flat;
        box.Font = UiFont();
        box.DrawMode = DrawMode.OwnerDrawFixed;
        box.ItemHeight = Math.Max(30 * box.DeviceDpi / 96, box.Font.Height + 8);
        box.IntegralHeight = false;
        box.MaxDropDownItems = 8;
        UpdateComboBoxDropDownHeight(box);
        if (StyledComboBoxes.TryGetValue(box, out var comboState))
        {
            if (comboState is ComboBoxSurfaceAdapter adapter) adapter.RefreshSelectionHeight();
            return;
        }
        StyledComboBoxes.Add(box, new ComboBoxSurfaceAdapter(box));
        box.DrawItem += DrawComboBoxItem;
        ConfigureFieldInteraction(box);
    }

    // Recompute after the item list changes; a combo styled before population
    // otherwise keeps a one-row dropdown height forever.
    internal static void UpdateComboBoxDropDownHeight(ComboBox box)
    {
        box.DropDownHeight = box.ItemHeight * Math.Min(8, Math.Max(1, box.Items.Count)) + 2;
    }

    public static void StyleNumeric(NumericUpDown input)
    {
        input.BackColor = Field;
        input.ForeColor = Text;
        input.BorderStyle = BorderStyle.FixedSingle;
        input.Font = UiFont();
        input.MinimumSize = new Size(0, ControlHeightCompact);
        ConfigureFieldInteraction(input);
    }

    public static void StyleNumeric(ModernNumericUpDown input)
    {
        input.BackColor = Field;
        input.ForeColor = Text;
        input.Font = UiFont();
        input.MinimumSize = new Size(0, ControlHeightCompact);
    }

    public static void StyleListBox(ListBox list, bool localizeItems = true)
    {
        list.BackColor = Panel;
        list.ForeColor = Text;
        list.BorderStyle = BorderStyle.FixedSingle;
        list.Font = UiFont(9.2f);
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = 28;
        list.IntegralHeight = false;
        StyleNativeFrame(list);
        StyleNativeScrollBars(list);
        if (StyledListBoxes.TryGetValue(list, out _)) return;
        var state = new ListBoxInteractionState(list) { LocalizeItems = localizeItems };
        StyledListBoxes.Add(list, state);
        list.DrawItem += DrawListBoxItem;
    }

    public static void StyleTreeView(
        TreeView tree,
        bool useCustomExpandButtons = false,
        bool animateRows = false,
        bool useSolidFocusCue = false,
        bool ownerDrawRows = false)
    {
        tree.BackColor = Panel;
        tree.ForeColor = Text;
        tree.BorderStyle = BorderStyle.None;
        tree.Font = UiFont(9.5f);
        tree.HideSelection = false;
        tree.FullRowSelect = true;
        tree.ShowLines = false;
        tree.ShowRootLines = false;
        tree.ShowPlusMinus = !useCustomExpandButtons;
        tree.ItemHeight = 28;
        tree.DrawMode = TreeViewDrawMode.OwnerDrawAll;
        tree.HotTracking = true;
        StyleNativeScrollBars(tree);
        if (StyledTreeViews.TryGetValue(tree, out var existingState))
        {
            existingState.ConfigureRowMotion(animateRows);
            existingState.UseSolidFocusCue = useSolidFocusCue;
            return;
        }
        EnableTreeViewDoubleBuffering(tree);
        var state = new TreeViewInteractionState(tree, useCustomExpandButtons, animateRows, useSolidFocusCue);
        StyledTreeViews.Add(tree, state);
        // Custom cards paint the whole row but still need the shared hit testing and focus tracking.
        if (!ownerDrawRows) tree.DrawNode += DrawTreeNode;
    }

    public static void StyleListView(ListView list, bool animateRows = false)
    {
        list.BackColor = Panel;
        list.ForeColor = Text;
        list.BorderStyle = BorderStyle.None;
        list.Font = UiFont(9.2f);
        list.View = View.Details;
        list.FullRowSelect = true;
        list.HideSelection = false;
        list.MultiSelect = false;
        list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        list.OwnerDraw = true;
        StyleNativeScrollBars(list);
        if (StyledListViews.TryGetValue(list, out var existingState))
        {
            existingState.ConfigureRowMotion(animateRows);
            return;
        }
        var state = new ListViewInteractionState(list, animateRows);
        StyledListViews.Add(list, state);
        list.DrawColumnHeader += DrawListViewHeader;
        list.DrawItem += DrawListViewItem;
        list.DrawSubItem += DrawListViewSubItem;
    }

    public static void StyleStatusStrip(StatusStrip strip)
    {
        strip.BackColor = Top;
        strip.ForeColor = Muted;
        strip.Font = UiFont(9);
        strip.RenderMode = ToolStripRenderMode.Professional;
        strip.Renderer = new ModernStatusStripRenderer();
    }

    /// <summary>
    /// Applies the dark Explorer theme to stock control scrollbars. Complex
    /// scrolling surfaces use <see cref="ThemedScrollPanel"/> for the fully
    /// custom accent treatment.
    /// </summary>
    private static void StyleNativeScrollBars(Control control)
    {
        void ApplyTheme()
        {
            if (control.IsDisposed || !control.IsHandleCreated) return;
            try
            {
                SetWindowTheme(control.Handle, IsLight ? "Explorer" : "DarkMode_Explorer", null);
            }
            catch (EntryPointNotFoundException)
            {
                // Older Windows versions keep their native scrollbar rendering.
            }
        }

        if (control.IsHandleCreated) ApplyTheme();
        else control.HandleCreated += (_, _) => ApplyTheme();
    }

    private static void EnableTreeViewDoubleBuffering(TreeView tree)
    {
        var doubleBuffered = typeof(Control).GetProperty(
            "DoubleBuffered",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        doubleBuffered?.SetValue(tree, true);
    }

    public const int ToolTipHoverDelay = 700;

    internal static Color PopupSurface => SystemInformation.HighContrast ? SystemColors.Window : Mix(App, Panel, 0.45f);
    internal static Color PopupOutline => SystemInformation.HighContrast ? SystemColors.WindowText : Mix(PopupSurface, Text, 0.24f);
    private const TextFormatFlags HintFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

    internal static Size MeasureHint(string text, Font font, int dpi, int availableWidth)
    {
        var scale = dpi / 96f;
        var padding = (int)Math.Round(24 * scale);
        var limit = Math.Max(1, Math.Min(availableWidth, (int)(380 * scale)) - padding);
        var size = TextRenderer.MeasureText(text, font, new Size(limit, 0), HintFlags);
        return new Size(Math.Min(limit, size.Width) + padding, size.Height + (int)Math.Round(14 * scale));
    }

    internal static void DrawHint(Graphics graphics, Rectangle bounds, string message, Font font, Color surface)
    {
        var padding = (int)Math.Round(10 * graphics.DpiX / 96f);
        var content = Rectangle.Inflate(bounds, -padding, 0);
        var ink = SystemInformation.HighContrast ? SystemColors.WindowText : ReadableText(surface, Text);
        var flags = HintFlags | TextFormatFlags.VerticalCenter;
        // Only split a trailing key chord when the whole hint fits on one line.
        var split = message.LastIndexOf(" (", StringComparison.Ordinal);
        if (split > 0 && message.EndsWith(')') && !message.Contains('\n'))
        {
            var key = message[(split + 2)..^1];
            var shortcut = key.Contains('+') || key.Length == 1 || key.StartsWith('F') && int.TryParse(key.AsSpan(1), out _);
            if (shortcut && TextRenderer.MeasureText(graphics, message, font, Size.Empty, HintFlags).Width <= content.Width)
            {
                var keyInk = SystemInformation.HighContrast ? ink : ReadableText(surface, Accent);
                TextRenderer.DrawText(graphics, key, font, content, keyInk, flags | TextFormatFlags.Right);
                message = message[..split];
            }
        }
        TextRenderer.DrawText(graphics, message, font, content, ink, flags);
    }

    public static void StyleToolTip(ToolTip toolTip)
    {
        toolTip.BackColor = PopupSurface;
        toolTip.ForeColor = Text;
        toolTip.AutoPopDelay = 6000;
        toolTip.InitialDelay = ToolTipHoverDelay;
        toolTip.ReshowDelay = ToolTipHoverDelay;
        toolTip.ShowAlways = true;
        toolTip.OwnerDraw = true;
        if (StyledToolTips.TryGetValue(toolTip, out _)) return;
        StyledToolTips.Add(toolTip, new object());
        toolTip.Popup += (_, e) =>
        {
            var text = e.AssociatedControl is null
                ? string.Empty
                : UiLocalization.T(toolTip.GetToolTip(e.AssociatedControl));
            using var font = UiFont(9);
            e.ToolTipSize = MeasureHint(text, font, e.AssociatedControl?.DeviceDpi ?? 96, int.MaxValue);
        };
        toolTip.Draw += (_, e) =>
        {
            using var background = new SolidBrush(PopupSurface);
            using var border = new Pen(PopupOutline);
            e.Graphics.FillRectangle(background, e.Bounds);
            e.Graphics.DrawRectangle(border, 0, 0, Math.Max(0, e.Bounds.Width - 1), Math.Max(0, e.Bounds.Height - 1));
            using var font = UiFont(9);
            DrawHint(e.Graphics, e.Bounds, UiLocalization.T(e.ToolTipText), font, PopupSurface);
        };
    }

    public static Label Label(string text, int left, int top, int width, Color color, Font? font = null)
    {
        return new Label
        {
            Text = text,
            Left = left,
            Top = top,
            Width = width,
            Height = 24,
            ForeColor = color,
            BackColor = Color.Transparent,
            Font = font ?? UiFont(),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
    }

    private static void ConfigureFieldInteraction(Control control)
    {
        if (FieldStates.TryGetValue(control, out _)) return;
        FieldStates.Add(control, new FieldInteractionState(control));
    }

    private static void DrawComboBoxItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox box) return;
        // The surface adapter owns the entire closed selector. Native selection
        // redraws must not paint a second text/background rectangle over it.
        if (box.DropDownStyle == ComboBoxStyle.DropDownList
            && (e.State & DrawItemState.ComboBoxEdit) != 0
            && StyledComboBoxes.TryGetValue(box, out var state)
            && state is ComboBoxSurfaceAdapter) return;
        var selected = (e.State & DrawItemState.Selected) != 0
            && (e.State & DrawItemState.ComboBoxEdit) == 0;
        var focused = (e.State & (DrawItemState.Focus | DrawItemState.NoFocusRect)) == DrawItemState.Focus
            && ComboBoxSurfaceAdapter.KeyboardFocusVisible(box);
        var highContrast = SystemInformation.HighContrast;
        var surface = highContrast ? SystemColors.Window : PopupSurface;
        var background = highContrast
            ? selected ? SystemColors.Highlight : SystemColors.Window
            : selected ? MenuSelectionSurface : surface;
        using var backgroundBrush = new SolidBrush(surface);
        e.Graphics.FillRectangle(backgroundBrush, e.Bounds);
        if (selected)
        {
            var scale = box.DeviceDpi / 96f;
            var bounds = new RectangleF(e.Bounds.Left + 4 * scale, e.Bounds.Top + 2 * scale,
                Math.Max(1, e.Bounds.Width - 8 * scale), Math.Max(1, e.Bounds.Height - 4 * scale));
            using var fill = new SolidBrush(background);
            FillUiRectangle(e.Graphics, fill, bounds);
        }

        var item = e.Index >= 0 && e.Index < box.Items.Count ? box.Items[e.Index] : null;
        var text = UiLocalization.T(item is null ? box.Text : box.GetItemText(item));
        using var itemFont = item is not null && StyledComboBoxes.TryGetValue(box, out var styled)
            && styled is ComboBoxSurfaceAdapter adapter
                ? adapter.CreateItemFont?.Invoke(item, box.Font.SizeInPoints)
                : null;
        var textBounds = Rectangle.Inflate(e.Bounds, -(int)Math.Round(12f * box.DeviceDpi / 96f), 0);
        TextRenderer.DrawText(
            e.Graphics,
            text,
            itemFont ?? box.Font,
            textBounds,
            highContrast
                ? box.Enabled ? selected ? SystemColors.HighlightText : SystemColors.WindowText : SystemColors.GrayText
                : box.Enabled
                    ? ReadableText(background, Text)
                    : ReadableText(background, DisabledText),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        if (focused && selected && e.Index >= 0)
        {
            var inset = Math.Max(1, (int)Math.Round(4f * box.DeviceDpi / 96f));
            DrawKeyboardFocus(e.Graphics, Rectangle.Inflate(e.Bounds, -inset, -inset),
                highContrast ? SystemColors.HighlightText : ReadableUiColor(background, Accent), background);
        }
    }

    private static void DrawListBoxItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ListBox list || e.Index < 0 || e.Index >= list.Items.Count) return;
        StyledListBoxes.TryGetValue(list, out var state);
        var selected = (e.State & DrawItemState.Selected) != 0;
        var hovered = state?.HoverIndex == e.Index;
        var background = selected ? AccentSurface : hovered ? PanelHover : Panel;
        using var backgroundBrush = new SolidBrush(background);
        e.Graphics.FillRectangle(backgroundBrush, e.Bounds);
        if (selected)
        {
            using var accent = new SolidBrush(Accent);
            e.Graphics.FillRectangle(accent, e.Bounds.Left, e.Bounds.Top, 3, e.Bounds.Height);
        }

        var textBounds = new Rectangle(e.Bounds.Left + 10, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height);
        TextRenderer.DrawText(
            e.Graphics,
            state?.LocalizeItems == false ? list.GetItemText(list.Items[e.Index]) : UiLocalization.T(list.GetItemText(list.Items[e.Index])),
            list.Font,
            textBounds,
            list.Enabled
                ? ReadableText(background, Text)
                : ReadableText(background, DisabledText),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        if ((e.State & DrawItemState.Focus) != 0 && list.Focused)
        {
            Theme.DrawKeyboardFocus(
                e.Graphics,
                Rectangle.Inflate(e.Bounds, -2, -2),
                SystemInformation.HighContrast ? SystemColors.HighlightText : ReadableUiColor(background, AccentLabel),
                background);
        }
    }

    private static void DrawTreeNode(object? sender, DrawTreeNodeEventArgs e)
    {
        if (sender is not TreeView tree || e.Node is null) return;
        StyledTreeViews.TryGetValue(tree, out var state);
        var multiSelected = state?.IsMultiSelected(e.Node) == true;
        var selected = multiSelected || tree.SelectedNode == e.Node;
        var hovered = state?.HoverNode == e.Node;
        var progress = state?.ProgressFor(e.Node, selected, hovered)
            ?? new RowInteractionProgress(hovered ? 1f : 0f, selected ? 1f : 0f, 0f);
        var row = new Rectangle(0, e.Bounds.Top, tree.ClientSize.Width, e.Bounds.Height);
        var nodeBackground = e.Node.BackColor.IsEmpty
            ? Panel
            : e.Node.BackColor;
        var backgroundColor = AnimatedRowBackgroundColor(
            nodeBackground,
            progress.Hover,
            progress.Selection,
            progress.Pressed);
        using var background = new SolidBrush(backgroundColor);
        e.Graphics.FillRectangle(background, row);
        DrawRowSelectionAccent(e.Graphics, row, progress.Selection);

        var customExpandButtons = state?.UseCustomExpandButtons == true;
        var indent = Math.Max(16, tree.Indent);
        var contentLeft = customExpandButtons
            ? Math.Max(e.Bounds.Left, 6 + e.Node.Level * indent)
            : Math.Max(e.Bounds.Left, 8 + e.Node.Level * Math.Max(12, tree.Indent));
        if (e.Node.Nodes.Count > 0)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (customExpandButtons)
            {
                var buttonBounds = TreeExpandGlyphBounds(tree, e.Node);
                var expandHovered = state?.HoverExpandNode == e.Node;
                var expandPressed = state?.PressedExpandNode == e.Node;
                var buttonColor = expandPressed
                    ? AccentPressedSurface
                    : expandHovered
                        ? AccentHoverSurface
                        : selected
                            ? AccentPressedSurface
                            : PanelStrong;
                var borderColor = ControlOutline;
                using (var button = new SolidBrush(buttonColor))
                using (var border = new Pen(borderColor))
                {
                    e.Graphics.FillRectangle(button, buttonBounds);
                    e.Graphics.DrawRectangle(border, buttonBounds.X, buttonBounds.Y, buttonBounds.Width - 1, buttonBounds.Height - 1);
                }

                var centerX = buttonBounds.Left + buttonBounds.Width / 2f;
                var centerY = buttonBounds.Top + buttonBounds.Height / 2f;
                PointF[] chevron = e.Node.IsExpanded
                    ? [new(centerX - 4, centerY - 2), new(centerX, centerY + 2), new(centerX + 4, centerY - 2)]
                    : [new(centerX - 2, centerY - 4), new(centerX + 2, centerY), new(centerX - 2, centerY + 4)];
                using var glyph = new Pen(
                    ReadableUiColor(buttonColor, selected || expandHovered ? AccentLabel : Muted),
                    1.6f)
                {
                    StartCap = System.Drawing.Drawing2D.LineCap.Round,
                    EndCap = System.Drawing.Drawing2D.LineCap.Round,
                    LineJoin = System.Drawing.Drawing2D.LineJoin.Round
                };
                e.Graphics.DrawLines(glyph, chevron);
                contentLeft = Math.Max(contentLeft, buttonBounds.Right + 6);
            }
            else
            {
                var centerX = Math.Max(8, contentLeft - 10);
                var centerY = e.Bounds.Top + e.Bounds.Height / 2f;
                PointF[] points = e.Node.IsExpanded
                    ? [new(centerX - 4, centerY - 2), new(centerX + 4, centerY - 2), new(centerX, centerY + 3)]
                    : [new(centerX - 2, centerY - 4), new(centerX - 2, centerY + 4), new(centerX + 3, centerY)];
                using var glyph = new SolidBrush(
                    ReadableUiColor(backgroundColor, selected ? AccentLabel : Muted));
                e.Graphics.FillPolygon(glyph, points);
            }
        }

        var preferredColor = e.Node.ForeColor.IsEmpty ? tree.ForeColor : e.Node.ForeColor;
        if (!tree.Enabled) preferredColor = DisabledText;
        var color = ReadableText(backgroundColor, preferredColor);
        if (e.Node.Tag is ITreeNodeLeadingIconSource iconSource)
        {
            var iconSize = Math.Min(22, Math.Max(12, e.Bounds.Height - 4));
            var iconBounds = new Rectangle(
                contentLeft,
                e.Bounds.Top + Math.Max(0, (e.Bounds.Height - iconSize) / 2),
                iconSize,
                iconSize);
            var iconColor = selected
                ? ReadableUiColor(backgroundColor, AccentLabel)
                : ReadableUiColor(backgroundColor, Mix(color, Muted, 0.36f));
            SvgIcons.Draw(e.Graphics, iconSource.LeadingIcon, iconBounds, iconColor);
            contentLeft = iconBounds.Right + 6;
        }
        var bounds = new Rectangle(contentLeft, e.Bounds.Top, Math.Max(0, tree.ClientSize.Width - contentLeft - 6), e.Bounds.Height);
        var markerColors = e.Node.Tag is ITreeNodeTrailingColorSource source
            ? source.TrailingColors
            : [];
        const int markerDiameter = 7;
        const int markerSpacing = 3;
        const int markerGap = 6;
        const int minimumTextWidth = 36;
        var availableMarkerWidth = Math.Max(0, bounds.Width - minimumTextWidth - markerGap);
        var markerCount = Math.Min(
            markerColors.Count,
            (availableMarkerWidth + markerSpacing) / (markerDiameter + markerSpacing));
        var markerWidth = markerCount > 0
            ? markerCount * markerDiameter + (markerCount - 1) * markerSpacing
            : 0;
        var textBounds = new Rectangle(
            bounds.Left,
            bounds.Top,
            Math.Max(0, bounds.Width - markerWidth - (markerCount > 0 ? markerGap : 0)),
            bounds.Height);
        var text = UiLocalization.T(e.Node.Text);
        TextRenderer.DrawText(
            e.Graphics,
            text,
            tree.Font,
            textBounds,
            color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        if (markerCount > 0)
        {
            var measuredTextWidth = TextRenderer.MeasureText(
                e.Graphics,
                text,
                tree.Font,
                new Size(int.MaxValue, bounds.Height),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
            var markerLeft = Math.Min(textBounds.Right, textBounds.Left + measuredTextWidth) + markerGap;
            markerLeft = Math.Min(markerLeft, bounds.Right - markerWidth);
            var markerTop = bounds.Top + Math.Max(0, (bounds.Height - markerDiameter) / 2);
            var markerBorderColor = SystemInformation.HighContrast
                ? SystemColors.WindowText
                : ReadableUiColor(backgroundColor, Mix(backgroundColor, Text, 0.42f));
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var markerBorder = new Pen(markerBorderColor);
            for (var index = 0; index < markerCount; index++)
            {
                var markerBounds = new Rectangle(
                    markerLeft + index * (markerDiameter + markerSpacing),
                    markerTop,
                    markerDiameter,
                    markerDiameter);
                using var marker = new SolidBrush(markerColors[index]);
                e.Graphics.FillEllipse(marker, markerBounds);
                e.Graphics.DrawEllipse(markerBorder, markerBounds);
            }
        }
        if ((e.State & TreeNodeStates.Focused) != 0)
        {
            var focusBounds = new Rectangle(4, row.Top + 1, Math.Max(0, row.Width - 8), Math.Max(0, row.Height - 2));
            if (state?.UseSolidFocusCue == true && !SystemInformation.HighContrast)
            {
                using var focus = new Pen(ReadableUiColor(backgroundColor, Mix(backgroundColor, Accent, 0.72f)));
                e.Graphics.DrawRectangle(
                    focus,
                    focusBounds.X,
                    focusBounds.Y,
                    Math.Max(0, focusBounds.Width - 1),
                    Math.Max(0, focusBounds.Height - 1));
            }
            else
            {
                Theme.DrawKeyboardFocus(e.Graphics, focusBounds, ReadableUiColor(backgroundColor, AccentLabel), background.Color);
            }
        }
    }

    internal static bool IsTreeExpandGlyphHit(TreeView tree, TreeNode node, Point location)
    {
        return node.Nodes.Count > 0 && TreeExpandGlyphBounds(tree, node).Contains(location);
    }

    internal static void RefreshTreeViewRowInteraction(TreeView tree)
    {
        if (StyledTreeViews.TryGetValue(tree, out var state)) state.RowsChanged();
    }

    /// <summary>
    /// Opts a styled tree into manual multi-selection. The owning control keeps the
    /// authoritative node set and reports it through <see cref="SetTreeViewMultiSelection"/>.
    /// </summary>
    internal static void EnableTreeViewMultiSelect(TreeView tree, bool enabled = true)
    {
        if (StyledTreeViews.TryGetValue(tree, out var state)) state.MultiSelectEnabled = enabled;
    }

    internal static void SetTreeViewMultiSelection(TreeView tree, IEnumerable<TreeNode> nodes)
    {
        if (StyledTreeViews.TryGetValue(tree, out var state)) state.SetMultiSelection(nodes);
    }

    internal static void RefreshListViewRowInteraction(ListView list)
    {
        if (StyledListViews.TryGetValue(list, out var state)) state.RowsChanged();
    }

    private static Rectangle TreeExpandGlyphBounds(TreeView tree, TreeNode node)
    {
        const int buttonSize = 16;
        var indent = Math.Max(16, tree.Indent);
        var x = 4 + node.Level * indent;
        var y = node.Bounds.Top + Math.Max(0, (node.Bounds.Height - buttonSize) / 2);
        return new Rectangle(x, y, buttonSize, buttonSize);
    }

    private static TreeNode? TreeNodeAtRow(TreeView tree, int y)
    {
        for (var node = tree.TopNode; node is not null; node = node.NextVisibleNode)
        {
            if (node.Bounds.Top > y) return null;
            if (y >= node.Bounds.Top && y < node.Bounds.Bottom) return node;
        }

        return null;
    }

    private static void DrawListViewHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        using var background = new SolidBrush(PanelStrong);
        using var border = new Pen(Border);
        e.Graphics.FillRectangle(background, e.Bounds);
        e.Graphics.DrawLine(border, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
        e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        var bounds = Rectangle.Inflate(e.Bounds, -8, 0);
        TextRenderer.DrawText(
            e.Graphics,
            UiLocalization.T(e.Header?.Text ?? string.Empty),
            e.Font ?? SystemFonts.MessageBoxFont,
            bounds,
            ReadableText(PanelStrong, Muted),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
    }

    private static void DrawListViewItem(object? sender, DrawListViewItemEventArgs e)
    {
        if (sender is not ListView list || e.Item is null) return;
        var item = e.Item;
        StyledListViews.TryGetValue(list, out var state);
        var selected = item.Selected;
        var hovered = ReferenceEquals(state?.HoverItem, item);
        var progress = state?.ProgressFor(item, selected, hovered)
            ?? new RowInteractionProgress(hovered ? 1f : 0f, selected ? 1f : 0f, 0f);
        var itemBackground = item.BackColor is { IsEmpty: false } customBackground
            ? customBackground
            : Panel;
        var backgroundColor = AnimatedRowBackgroundColor(
            itemBackground,
            progress.Hover,
            progress.Selection,
            progress.Pressed);
        using var background = new SolidBrush(backgroundColor);
        e.Graphics.FillRectangle(background, e.Bounds);
        DrawRowSelectionAccent(e.Graphics, e.Bounds, progress.Selection);
    }

    private static void DrawListViewSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (sender is not ListView list || e.Item is null) return;
        var item = e.Item;
        StyledListViews.TryGetValue(list, out var state);
        var selected = item.Selected;
        var hovered = ReferenceEquals(state?.HoverItem, item);
        var progress = state?.ProgressFor(item, selected, hovered)
            ?? new RowInteractionProgress(hovered ? 1f : 0f, selected ? 1f : 0f, 0f);
        var itemBackground = item.BackColor is { IsEmpty: false } customBackground
            ? customBackground
            : Panel;
        var backgroundColor = AnimatedRowBackgroundColor(
            itemBackground,
            progress.Hover,
            progress.Selection,
            progress.Pressed);
        using var background = new SolidBrush(backgroundColor);
        e.Graphics.FillRectangle(background, e.Bounds);
        if (e.ColumnIndex == 0) DrawRowSelectionAccent(e.Graphics, e.Bounds, progress.Selection);

        var bounds = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 12), e.Bounds.Height);
        TextRenderer.DrawText(
            e.Graphics,
            UiLocalization.T(e.SubItem?.Text ?? string.Empty),
            list.Font,
            bounds,
            list.Enabled
                ? ReadableText(backgroundColor, item.ForeColor.IsEmpty ? Text : item.ForeColor)
                : ReadableText(backgroundColor, DisabledText),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        if (e.ColumnIndex == list.Columns.Count - 1 && item.Focused && list.Focused)
        {
            var focusBounds = Rectangle.Inflate(item.Bounds, -4, -2);
            var graphicsState = e.Graphics.Save();
            e.Graphics.SetClip(list.ClientRectangle, System.Drawing.Drawing2D.CombineMode.Intersect);
            Theme.DrawKeyboardFocus(
                e.Graphics,
                focusBounds,
                ReadableUiColor(backgroundColor, AccentLabel),
                backgroundColor);
            e.Graphics.Restore(graphicsState);
        }
    }

    private static void DrawRowSelectionAccent(Graphics graphics, Rectangle row, float selectionProgress)
    {
        selectionProgress = Math.Clamp(selectionProgress, 0f, 1f);
        if (selectionProgress <= 0.001f || row.Width <= 0 || row.Height <= 0) return;
        var height = Math.Clamp((int)MathF.Ceiling(row.Height * selectionProgress), 1, row.Height);
        var top = row.Top + (row.Height - height) / 2;
        var alpha = Math.Clamp((int)MathF.Round(Accent.A * selectionProgress), 1, 255);
        using var accent = new SolidBrush(Color.FromArgb(alpha, Accent));
        graphics.FillRectangle(accent, row.Left, top, Math.Min(3, row.Width), height);
    }

    private sealed class FieldInteractionState
    {
        private readonly Control _control;

        private bool _hovered;

        public FieldInteractionState(Control control)
        {
            _control = control;
            control.MouseEnter += (_, _) =>
            {
                _hovered = true;
                Refresh();
            };
            control.MouseLeave += (_, _) =>
            {
                _hovered = false;
                Refresh();
            };
            control.Enter += (_, _) => Refresh();
            control.Leave += (_, _) => Refresh();
            control.EnabledChanged += (_, _) => Refresh();
        }

        private void Refresh()
        {
            if (_control is ComboBox { DropDownStyle: ComboBoxStyle.DropDownList })
            {
                _control.Invalidate();
                return;
            }
            var color = !_control.Enabled ? DisabledSurface : _control.ContainsFocus ? FieldFocus : _hovered ? FieldHover : Field;
            if (_control.BackColor != color) _control.BackColor = color;
            if (_control.ForeColor != (_control.Enabled ? Text : DisabledText)) _control.ForeColor = _control.Enabled ? Text : DisabledText;
            _control.Invalidate();
        }
    }

    private sealed class ListBoxInteractionState
    {
        private readonly ListBox _list;
        public bool LocalizeItems { get; init; }

        public ListBoxInteractionState(ListBox list)
        {
            _list = list;
            list.MouseMove += (_, e) => SetHover(list.IndexFromPoint(e.Location));
            list.MouseLeave += (_, _) => SetHover(-1);
        }

        public int HoverIndex { get; private set; } = -1;

        private void SetHover(int index)
        {
            if (HoverIndex == index) return;
            var previous = HoverIndex;
            HoverIndex = index;
            InvalidateItem(previous);
            InvalidateItem(HoverIndex);
        }

        private void InvalidateItem(int index)
        {
            if (index >= 0 && index < _list.Items.Count) _list.Invalidate(_list.GetItemRectangle(index));
        }
    }

    private sealed class TreeViewInteractionState
    {
        private readonly TreeView _tree;
        private readonly RowMotionTimeline<TreeNode> _rowMotion;
        private TreeNode? _selectedNode;
        private TreeNode? _pressedRowNode;
        private Point _lastPointerLocation;
        private bool _pointerInside;
        private bool _hoverReconcileQueued;

        public TreeViewInteractionState(
            TreeView tree,
            bool useCustomExpandButtons,
            bool animateRows,
            bool useSolidFocusCue)
        {
            _tree = tree;
            UseCustomExpandButtons = useCustomExpandButtons;
            UseSolidFocusCue = useSolidFocusCue;
            _selectedNode = tree.SelectedNode;
            _rowMotion = new RowMotionTimeline<TreeNode>(tree, InvalidateNode, animateRows);
            if (_selectedNode is not null)
            {
                _rowMotion.Set(_selectedNode, RowMotionChannel.Selection, active: true, immediate: true);
            }
            tree.MouseMove += (_, e) => UpdateHoverFromPointer(e.Location);
            tree.MouseLeave += (_, _) =>
            {
                _pointerInside = false;
                ReconcileHover();
            };
            tree.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Left || e.Clicks != 1) return;
                var node = TreeNodeAtRow(tree, e.Y);
                SetPressedRow(node);
                if (!UseCustomExpandButtons) return;
                if (node is null || !IsTreeExpandGlyphHit(tree, node, e.Location)) return;
                PressedExpandNode = node;
                InvalidateNode(node);
                if (node.IsExpanded) node.Collapse(ignoreChildren: true);
                else node.Expand();
            };
            tree.MouseUp += (_, _) => ClearPressedNodes();
            tree.MouseCaptureChanged += (_, _) => ClearPressedNodes();
            tree.AfterSelect += (_, e) =>
            {
                SetSelectedNode(e.Node);
                QueueHoverReconciliation();
            };
            tree.MouseWheel += (_, _) => QueueHoverReconciliation();
            tree.KeyDown += (_, _) => QueueHoverReconciliation();
            tree.AfterExpand += (_, _) => QueueHoverReconciliation();
            tree.AfterCollapse += (_, _) => QueueHoverReconciliation();
            tree.SizeChanged += (_, _) => ReconcileHover();
        }

        public TreeNode? HoverNode { get; private set; }
        public TreeNode? HoverExpandNode { get; private set; }
        public TreeNode? PressedExpandNode { get; private set; }
        public bool UseCustomExpandButtons { get; }
        public bool UseSolidFocusCue { get; set; }
        public bool MultiSelectEnabled { get; set; }

        private readonly HashSet<TreeNode> _multiSelection = new();

        /// <summary>
        /// Rows the owning control marked as selected in addition to
        /// <see cref="TreeView.SelectedNode"/>. They render with the same accent treatment.
        /// </summary>
        public bool IsMultiSelected(TreeNode node) => MultiSelectEnabled && _multiSelection.Contains(node);

        public void SetMultiSelection(IEnumerable<TreeNode> nodes)
        {
            var next = new HashSet<TreeNode>(nodes);
            if (!MultiSelectEnabled) next.Clear();
            var changed = new HashSet<TreeNode>(_multiSelection);
            changed.SymmetricExceptWith(next);
            _multiSelection.Clear();
            _multiSelection.UnionWith(next);
            foreach (var node in changed) InvalidateNode(node);
        }

        public void ConfigureRowMotion(bool animateRows)
        {
            _rowMotion.Configure(animateRows);
            if (_selectedNode is not null)
            {
                _rowMotion.Set(_selectedNode, RowMotionChannel.Selection, active: true, immediate: true);
            }
        }

        public RowInteractionProgress ProgressFor(TreeNode node, bool selected, bool hovered)
        {
            return _rowMotion.ProgressFor(
                node,
                hovered,
                selected,
                ReferenceEquals(_pressedRowNode, node));
        }

        public void RowsChanged()
        {
            SetSelectedNode(_tree.SelectedNode);
            if (_pressedRowNode is not null && !ReferenceEquals(_pressedRowNode.TreeView, _tree))
            {
                SetPressedRow(null);
            }
            if (PressedExpandNode is not null && !ReferenceEquals(PressedExpandNode.TreeView, _tree))
            {
                PressedExpandNode = null;
            }
            ReconcileHover();
        }

        private void UpdateHoverFromPointer(Point location)
        {
            _lastPointerLocation = location;
            _pointerInside = _tree.ClientRectangle.Contains(location);
            ReconcileHover();
        }

        private void ReconcileHover()
        {
            var node = _pointerInside
                ? TreeNodeAtRow(_tree, _lastPointerLocation.Y)
                : null;
            SetHover(node, _lastPointerLocation);
        }

        private void QueueHoverReconciliation()
        {
            if (_hoverReconcileQueued || _tree.IsDisposed || !_tree.IsHandleCreated) return;
            _hoverReconcileQueued = true;
            try
            {
                _tree.BeginInvoke((Action)(() =>
                {
                    _hoverReconcileQueued = false;
                    if (!_tree.IsDisposed) ReconcileHover();
                }));
            }
            catch (InvalidOperationException)
            {
                _hoverReconcileQueued = false;
            }
        }

        private void SetHover(TreeNode? node, Point location)
        {
            var expandNode = UseCustomExpandButtons
                && node is not null
                && IsTreeExpandGlyphHit(_tree, node, location)
                    ? node
                    : null;
            if (HoverNode == node && HoverExpandNode == expandNode) return;
            var previousNode = HoverNode;
            var previousExpandNode = HoverExpandNode;
            HoverNode = node;
            HoverExpandNode = expandNode;
            if (previousNode is not null)
            {
                _rowMotion.Set(previousNode, RowMotionChannel.Hover, active: false);
            }
            if (HoverNode is not null)
            {
                _rowMotion.Set(HoverNode, RowMotionChannel.Hover, active: true);
            }
            if (ReferenceEquals(previousNode, HoverNode)
                && !ReferenceEquals(previousExpandNode, HoverExpandNode)
                && HoverNode is not null)
            {
                InvalidateNode(HoverNode);
            }
        }

        private void SetSelectedNode(TreeNode? node)
        {
            if (ReferenceEquals(_selectedNode, node)) return;
            var previous = _selectedNode;
            _selectedNode = node;
            if (previous is not null)
            {
                _rowMotion.Set(previous, RowMotionChannel.Selection, active: false);
            }
            if (_selectedNode is not null)
            {
                _rowMotion.Set(_selectedNode, RowMotionChannel.Selection, active: true);
            }
        }

        private void SetPressedRow(TreeNode? node)
        {
            if (ReferenceEquals(_pressedRowNode, node)) return;
            var previous = _pressedRowNode;
            _pressedRowNode = node;
            if (previous is not null)
            {
                _rowMotion.Set(previous, RowMotionChannel.Pressed, active: false);
            }
            if (_pressedRowNode is not null)
            {
                _rowMotion.Set(_pressedRowNode, RowMotionChannel.Pressed, active: true);
            }
        }

        private void ClearPressedNodes()
        {
            SetPressedRow(null);
            var previousExpandNode = PressedExpandNode;
            PressedExpandNode = null;
            if (previousExpandNode is not null) InvalidateNode(previousExpandNode);
        }

        private void InvalidateNode(TreeNode node)
        {
            if (_tree.IsDisposed || !ReferenceEquals(node.TreeView, _tree)) return;
            var bounds = node.Bounds;
            if (bounds.Height <= 0) return;
            _tree.Invalidate(new Rectangle(0, bounds.Top, _tree.ClientSize.Width, bounds.Height));
        }
    }

    private sealed class ListViewInteractionState
    {
        private readonly ListView _list;
        private readonly ImageList? _rowHeightImages;
        private readonly RowMotionTimeline<ListViewItem> _rowMotion;
        private ListViewItem? _selectedItem;
        private ListViewItem? _pressedItem;
        private Point _lastPointerLocation;
        private bool _pointerInside;
        private bool _hoverReconcileQueued;

        public ListViewInteractionState(ListView list, bool animateRows)
        {
            _list = list;
            if (list.SmallImageList is null)
            {
                _rowHeightImages = new ImageList
                {
                    ColorDepth = ColorDepth.Depth32Bit,
                    ImageSize = new Size(1, 28)
                };
                list.SmallImageList = _rowHeightImages;
            }
            _selectedItem = SelectedItem();
            _rowMotion = new RowMotionTimeline<ListViewItem>(list, InvalidateItem, animateRows);
            if (_selectedItem is not null)
            {
                _rowMotion.Set(_selectedItem, RowMotionChannel.Selection, active: true, immediate: true);
            }
            list.MouseMove += (_, e) => UpdateHoverFromPointer(e.Location);
            list.MouseLeave += (_, _) =>
            {
                _pointerInside = false;
                ReconcileHover();
            };
            list.MouseDown += (_, e) =>
            {
                if (e.Button == MouseButtons.Left && e.Clicks == 1)
                {
                    SetPressed(list.GetItemAt(e.X, e.Y));
                }
            };
            list.MouseUp += (_, _) => SetPressed(null);
            list.MouseCaptureChanged += (_, _) => SetPressed(null);
            list.SelectedIndexChanged += (_, _) => SetSelected(SelectedItem());
            list.MouseWheel += (_, _) => QueueHoverReconciliation();
            list.KeyDown += (_, _) => QueueHoverReconciliation();
            list.SizeChanged += (_, _) => ReconcileHover();
            list.Disposed += (_, _) => _rowHeightImages?.Dispose();
        }

        public ListViewItem? HoverItem { get; private set; }

        public void ConfigureRowMotion(bool animateRows)
        {
            _rowMotion.Configure(animateRows);
            if (_selectedItem is not null)
            {
                _rowMotion.Set(_selectedItem, RowMotionChannel.Selection, active: true, immediate: true);
            }
        }

        public RowInteractionProgress ProgressFor(ListViewItem item, bool selected, bool hovered)
        {
            return _rowMotion.ProgressFor(item, hovered, selected, ReferenceEquals(_pressedItem, item));
        }

        public void RowsChanged()
        {
            SetSelected(SelectedItem());
            if (_pressedItem is not null && !ReferenceEquals(_pressedItem.ListView, _list)) SetPressed(null);
            ReconcileHover();
        }

        private void UpdateHoverFromPointer(Point location)
        {
            _lastPointerLocation = location;
            _pointerInside = _list.ClientRectangle.Contains(location);
            ReconcileHover();
        }

        private void ReconcileHover()
        {
            SetHover(_pointerInside ? _list.GetItemAt(_lastPointerLocation.X, _lastPointerLocation.Y) : null);
        }

        private void QueueHoverReconciliation()
        {
            if (_hoverReconcileQueued || _list.IsDisposed || !_list.IsHandleCreated) return;
            _hoverReconcileQueued = true;
            try
            {
                _list.BeginInvoke((Action)(() =>
                {
                    _hoverReconcileQueued = false;
                    if (!_list.IsDisposed) ReconcileHover();
                }));
            }
            catch (InvalidOperationException)
            {
                _hoverReconcileQueued = false;
            }
        }

        private void SetHover(ListViewItem? item)
        {
            if (ReferenceEquals(HoverItem, item)) return;
            var previous = HoverItem;
            HoverItem = item;
            if (previous is not null) _rowMotion.Set(previous, RowMotionChannel.Hover, active: false);
            if (HoverItem is not null) _rowMotion.Set(HoverItem, RowMotionChannel.Hover, active: true);
        }

        private void SetSelected(ListViewItem? item)
        {
            if (ReferenceEquals(_selectedItem, item)) return;
            var previous = _selectedItem;
            _selectedItem = item;
            if (previous is not null) _rowMotion.Set(previous, RowMotionChannel.Selection, active: false);
            if (_selectedItem is not null) _rowMotion.Set(_selectedItem, RowMotionChannel.Selection, active: true);
        }

        private void SetPressed(ListViewItem? item)
        {
            if (ReferenceEquals(_pressedItem, item)) return;
            var previous = _pressedItem;
            _pressedItem = item;
            if (previous is not null) _rowMotion.Set(previous, RowMotionChannel.Pressed, active: false);
            if (_pressedItem is not null) _rowMotion.Set(_pressedItem, RowMotionChannel.Pressed, active: true);
        }

        private ListViewItem? SelectedItem()
        {
            return _list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : null;
        }

        private void InvalidateItem(ListViewItem item)
        {
            if (_list.IsDisposed || !ReferenceEquals(item.ListView, _list)) return;
            _list.Invalidate(item.Bounds);
        }
    }

    private enum RowMotionChannel
    {
        Hover,
        Selection,
        Pressed
    }

    private sealed class RowMotionTimeline<TKey> : IDisposable where TKey : notnull
    {
        private readonly Control _owner;
        private readonly Action<TKey> _invalidate;
        private readonly List<RowMotionEntry<TKey>> _entries = [];
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
        private bool _requested;
        private bool _enabled;
        private bool _disposed;

        public RowMotionTimeline(Control owner, Action<TKey> invalidate, bool enabled)
        {
            _owner = owner;
            _invalidate = invalidate;
            _timer.Tick += (_, _) => Tick();
            _owner.Disposed += (_, _) => Dispose();
            Configure(enabled);
        }

        public void Configure(bool enabled)
        {
            if (_disposed) return;
            _requested = enabled;
            var next = enabled && UiMotion.AnimationsEnabled;
            if (_enabled == next) return;
            _enabled = next;
            _timer.Stop();
            _entries.Clear();
            if (!_owner.IsDisposed) _owner.Invalidate();
        }

        public void Set(TKey key, RowMotionChannel channel, bool active, bool immediate = false)
        {
            if (_disposed) return;
            if (!_enabled)
            {
                _invalidate(key);
                return;
            }

            var entry = FindEntry(key) ?? AddEntry(key);
            var value = entry.ValueFor(channel);
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (immediate) value.SetImmediate(active ? 1f : 0f);
            else value.Retarget(active ? 1f : 0f, now, DurationFor(channel));
            _invalidate(key);
            if (entry.IsAnimating && !_timer.Enabled) _timer.Start();
        }

        public RowInteractionProgress ProgressFor(TKey key, bool hovered, bool selected, bool pressed)
        {
            if (!_enabled)
            {
                return new RowInteractionProgress(
                    hovered ? 1f : 0f,
                    selected ? 1f : 0f,
                    _requested && pressed ? 1f : 0f);
            }

            var entry = FindEntry(key);
            if (entry is null)
            {
                return new RowInteractionProgress(hovered ? 1f : 0f, selected ? 1f : 0f, pressed ? 1f : 0f);
            }

            return new RowInteractionProgress(
                entry.Hover.ResolveCurrent(hovered),
                entry.Selection.ResolveCurrent(selected),
                entry.Pressed.ResolveCurrent(pressed));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Stop();
            _timer.Dispose();
            _entries.Clear();
        }

        private void Tick()
        {
            if (_disposed) return;
            if (_owner.IsDisposed)
            {
                Dispose();
                return;
            }

            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            var anyAnimating = false;
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                var entry = _entries[i];
                if (entry.Advance(now)) _invalidate(entry.Key);
                if (entry.IsAnimating) anyAnimating = true;
                else if (entry.IsDormant) _entries.RemoveAt(i);
            }

            if (!anyAnimating) _timer.Stop();
        }

        private RowMotionEntry<TKey>? FindEntry(TKey key)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (EqualityComparer<TKey>.Default.Equals(_entries[i].Key, key)) return _entries[i];
            }
            return null;
        }

        private RowMotionEntry<TKey> AddEntry(TKey key)
        {
            var entry = new RowMotionEntry<TKey>(key);
            _entries.Add(entry);
            return entry;
        }

        private static double DurationFor(RowMotionChannel channel)
        {
            return channel switch
            {
                RowMotionChannel.Hover => RowHoverDurationMs,
                RowMotionChannel.Selection => RowSelectionDurationMs,
                _ => RowPressedDurationMs
            };
        }
    }

    private sealed class RowMotionEntry<TKey>(TKey key) where TKey : notnull
    {
        public TKey Key { get; } = key;
        public AnimatedRowValue Hover { get; } = new();
        public AnimatedRowValue Selection { get; } = new();
        public AnimatedRowValue Pressed { get; } = new();
        public bool IsAnimating => Hover.IsAnimating || Selection.IsAnimating || Pressed.IsAnimating;
        public bool IsDormant => Hover.IsDormant && Selection.IsDormant && Pressed.IsDormant;

        public AnimatedRowValue ValueFor(RowMotionChannel channel)
        {
            return channel switch
            {
                RowMotionChannel.Hover => Hover,
                RowMotionChannel.Selection => Selection,
                _ => Pressed
            };
        }

        public bool Advance(long timestamp)
        {
            return Hover.Advance(timestamp) | Selection.Advance(timestamp) | Pressed.Advance(timestamp);
        }
    }

    private sealed class AnimatedRowValue
    {
        private float _start;
        private long _startedAt;
        private double _durationMs;

        public float Current { get; private set; }
        public float Target { get; private set; }
        public bool IsAnimating => Math.Abs(Current - Target) > 0.0001f;
        public bool IsDormant => !IsAnimating && Target <= 0.0001f;

        public void SetImmediate(float value)
        {
            Current = Math.Clamp(value, 0f, 1f);
            Target = Current;
            _start = Current;
            _durationMs = 0d;
        }

        public void Retarget(float target, long timestamp, double durationMs)
        {
            Advance(timestamp);
            target = Math.Clamp(target, 0f, 1f);
            if (Math.Abs(Target - target) <= 0.0001f) return;
            _start = Current;
            Target = target;
            _startedAt = timestamp;
            _durationMs = durationMs;
        }

        public bool Advance(long timestamp)
        {
            if (!IsAnimating) return false;
            var previous = Current;
            var elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(_startedAt, timestamp).TotalMilliseconds;
            Current = AdvanceRowMotion(_start, Target, elapsedMs, _durationMs);
            if (Math.Abs(Current - Target) <= 0.0001f) Current = Target;
            return Math.Abs(Current - previous) > 0.0001f;
        }

        public float ResolveCurrent(bool active)
        {
            var expected = active ? 1f : 0f;
            return Math.Abs(Target - expected) <= 0.0001f ? Current : expected;
        }
    }

    private sealed class ModernStatusStripRenderer : ToolStripProfessionalRenderer
    {
        public ModernStatusStripRenderer()
            : base(new ModernStatusColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var x = e.Item.Width / 2;
            var inset = e.Item.Height / 4;
            using var pen = new Pen(Mix(Top, Text, 0.22f));
            e.Graphics.DrawLine(pen, x, inset, x, e.Item.Height - inset - 1);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var border = new Pen(Mix(Top, Border, 0.55f));
            e.Graphics.DrawLine(border, 0, 0, e.ToolStrip.Width, 0);
        }
    }

    private sealed class ModernStatusColorTable : ProfessionalColorTable
    {
        public override Color ToolStripGradientBegin => Top;
        public override Color ToolStripGradientMiddle => Top;
        public override Color ToolStripGradientEnd => Top;
        public override Color StatusStripGradientBegin => Top;
        public override Color StatusStripGradientEnd => Top;
        public override Color ToolStripBorder => Border;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => PanelStrong;
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? pszSubAppName, string? pszSubIdList);
}
