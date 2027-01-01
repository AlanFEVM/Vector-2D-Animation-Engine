using System.Text.Json;

namespace VectorAnimationEngine;

internal enum ToolShortcutPreset
{
    TraditionalFlash,
    NumberKeys
}

internal enum ToolbarPosition
{
    // Keep the persisted values of the former positions readable.
    Left,
    Top,
    Bottom
}

internal enum StartupArtwork { Random, Dusk, Coast, Snow, Tips }

internal enum ApplicationColorTheme
{
    Dark,
    White,
    Charcoal
}

internal enum WindowCornerStyle
{
    Square,
    SubtleRounded
}

internal enum TimelineFrameHeightPreset
{
    Low,
    Medium,
    High
}

internal enum TimelineExposureColorMode
{
    Default,
    ThemeHighlight,
    Custom
}

internal sealed record ApplicationSettings
{
    public const int DefaultThemeHueDegrees = 210;
    public const int DefaultThemeSaturationPercent = 100;
    public const int DefaultThemeBrightnessPercent = 100;
    public const int DefaultAccentHueDegrees = 170;
    public const int DefaultAccentSaturationPercent = 100;
    public const int DefaultAccentBrightnessPercent = 100;
    public const int MinimumSaturationPercent = 0;
    public const int MaximumSaturationPercent = 200;
    public const int MinimumBrightnessPercent = 50;
    public const int MaximumBrightnessPercent = 150;
    public const int DefaultWorkspaceColorArgb = unchecked((int)0xFF111315);
    public const int DefaultTimelineExposureColorArgb = unchecked((int)0xFF4FB3A2);

    public ToolShortcutPreset ToolShortcutPreset { get; init; } = ToolShortcutPreset.TraditionalFlash;
    public bool AutoConfigureAnimateClipboard { get; init; } = true;
    public string ActiveShortcutProfileId { get; init; } = "";
    public ShortcutProfileRecord[] CustomShortcutProfiles { get; init; } = [];
    public decimal[] BrushSizePresets { get; init; } = [];
    public BrushPreset[] BrushPresets { get; init; } = [];
    public const decimal MinimumBrushSizePoints = 0.1m;
    public const decimal MaximumBrushSizePoints = 128m;
    public StartupArtwork StartupScreen { get; init; }
    public const int RecentProjectLimit = 4;
    public string[] RecentProjectPaths { get; init; } = [];
    public UiLanguage Language { get; init; } = UiLanguage.English;
    public bool? ExtensionsMenuVisible { get; init; }
    public ToolbarPosition ToolbarPosition { get; init; } = ToolbarPosition.Bottom;
    public ApplicationColorTheme ColorTheme { get; init; } = ApplicationColorTheme.Dark;
    public int ThemeHueDegrees { get; init; } = DefaultThemeHueDegrees;
    public int ThemeSaturationPercent { get; init; } = DefaultThemeSaturationPercent;
    public int ThemeBrightnessPercent { get; init; } = DefaultThemeBrightnessPercent;
    public int AccentHueDegrees { get; init; } = DefaultAccentHueDegrees;
    public int AccentSaturationPercent { get; init; } = DefaultAccentSaturationPercent;
    public int AccentBrightnessPercent { get; init; } = DefaultAccentBrightnessPercent;
    public int TimelineFrameWidth { get; init; } = 14;
    public TimelineFrameHeightPreset TimelineFrameHeight { get; init; } = TimelineFrameHeightPreset.Medium;
    public TimelineExposureColorMode TimelineExposureColorMode { get; init; } = TimelineExposureColorMode.ThemeHighlight;
    public int TimelineExposureColorArgb { get; init; } = DefaultTimelineExposureColorArgb;
    public bool TimelineExposureOutlineVisible { get; init; } = true;
    public bool TimelineAutoKeyframeEnabled { get; init; } = false;
    /// <summary>
    /// Operation preference. When enabled, holding Shift while dragging a Free Transform scale handle
    /// keeps the selection's aspect ratio and releasing Shift allows free scaling. This mode is the
    /// default. When disabled, scaling is proportional and Shift temporarily allows free scaling.
    /// </summary>
    public bool FreeTransformShiftProportionalEnabled { get; init; } = true;
    public bool SimpleSelectionHighlightEnabled { get; init; } = false;
    public bool MarqueeBorderDashed { get; init; } = true;
    public const int DefaultImageImportAutoPlaceLimit = 50;
    public int ImageImportAutoPlaceLimit { get; init; } = DefaultImageImportAutoPlaceLimit;
    public SelectionArrowSettings SelectionArrows { get; init; } = new();
    public bool ExperimentalSceneLightingEnabled { get; init; } = false;
    // The former experimental key is intentionally ignored on upgrade, so
    // existing installations adopt the core feature's enabled default once.
    public bool NavigationPreviewEnabled { get; init; } = true;
    public bool Experimental3DEnabled { get; init; } = false;
    public bool SimpleCameraStyleEnabled { get; init; } = true;
    public EnterPlaybackViewSettings EnterPlaybackView { get; init; } = new();
    public WindowCornerStyle WindowCornerStyle { get; init; } = WindowCornerStyle.Square;
    public int WorkspaceColorArgb { get; init; } = DefaultWorkspaceColorArgb;
    public const int DefaultSymbolEditingVeilOpacityPercent = 85;
    public int SymbolEditingVeilOpacityPercent { get; init; } = DefaultSymbolEditingVeilOpacityPercent;
    /// <summary>Enables the loopback JSON-RPC bridge used by Codex and MCP clients.</summary>
    public bool CodexIntegrationEnabled { get; init; } = false;
    public bool CodexIntegrationAllowChanges { get; init; } = false;
    /// <summary>TCP port for the loopback Codex bridge. Port zero is not persisted.</summary>
    public int CodexIntegrationPort { get; init; } = 43521;
    /// <summary>Optional bearer token. An empty value keeps the bridge local-only without a token.</summary>
    public string CodexIntegrationAuthToken { get; init; } = "";
}

internal static class ApplicationSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private const string SettingsPathEnvironmentVariable = "V2D_APPLICATION_SETTINGS_PATH";

    private static string SettingsPath
    {
        get
        {
            var configuredPath = Environment.GetEnvironmentVariable(SettingsPathEnvironmentVariable);
            return string.IsNullOrWhiteSpace(configuredPath)
                ? DefaultSettingsPath
                : Path.GetFullPath(configuredPath);
        }
    }

    private static string DefaultSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Vector2DAnimationEngine",
        "settings.json");

    public static ApplicationSettings Load()
    {
        try
        {
            var path = SettingsPath;
            // A development workspace starts with the existing user preferences.
            // Its first save writes the new location without changing the original file.
            if (!File.Exists(path)) path = DefaultSettingsPath;
            if (!File.Exists(path)) return Normalize(new ApplicationSettings());
            var settings = JsonSerializer.Deserialize<ApplicationSettings>(File.ReadAllText(path));
            if (settings is null)
            {
                AppLog.Warn("Application settings were empty; using defaults.");
                return Normalize(new ApplicationSettings());
            }

            return Normalize(settings);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not load application settings; using defaults.", ex);
            return Normalize(new ApplicationSettings());
        }
    }

    public static bool TrySave(ApplicationSettings settings)
    {
        string? temporaryPath = null;
        try
        {
            var path = SettingsPath;
            temporaryPath = path + ".tmp";
            var directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(Normalize(settings), JsonOptions));
            File.Move(temporaryPath, path, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not save application settings.", ex);
            try
            {
                if (temporaryPath is not null && File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            catch
            {
                // Preserve the original save failure as the actionable error.
            }

            return false;
        }
    }

    internal static ApplicationSettings Normalize(ApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var preset = Enum.IsDefined(settings.ToolShortcutPreset)
            ? settings.ToolShortcutPreset
            : ToolShortcutPreset.TraditionalFlash;
        var language = Enum.IsDefined(settings.Language) ? settings.Language : UiLanguage.English;
        var colorTheme = Enum.IsDefined(settings.ColorTheme)
            ? settings.ColorTheme
            : ApplicationColorTheme.Dark;
        var cornerStyle = Enum.IsDefined(settings.WindowCornerStyle)
            ? settings.WindowCornerStyle
            : WindowCornerStyle.Square;
        var frameHeight = Enum.IsDefined(settings.TimelineFrameHeight)
            ? settings.TimelineFrameHeight
            : TimelineFrameHeightPreset.Medium;
        var shortcutProfiles = ShortcutProfiles.Normalize(
            settings.ActiveShortcutProfileId,
            settings.CustomShortcutProfiles,
            ShortcutProfiles.BuiltInProfileId(preset));
        foreach (var warning in shortcutProfiles.Warnings) AppLog.Warn(warning);

        return settings with
        {
            ToolShortcutPreset = preset,
            SelectionArrows = (settings.SelectionArrows ?? new()).Normalized(),
            ImageImportAutoPlaceLimit = Math.Clamp(settings.ImageImportAutoPlaceLimit, 0, 1000),
            SymbolEditingVeilOpacityPercent = Math.Clamp(settings.SymbolEditingVeilOpacityPercent, 0, 100),
            ActiveShortcutProfileId = shortcutProfiles.ActiveProfileId,
            CustomShortcutProfiles = shortcutProfiles.CustomProfiles,
            BrushSizePresets = [],
            BrushPresets = NormalizeBrushPresets(settings),
            Language = language,
            StartupScreen = Enum.IsDefined(settings.StartupScreen) ? settings.StartupScreen : StartupArtwork.Random,
            RecentProjectPaths = (settings.RecentProjectPaths ?? [])
                .Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
                    && (ProjectPackageStore.IsPackagePath(path)
                        || path.EndsWith(ProjectVaultStore.ProjectExtension, StringComparison.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(ApplicationSettings.RecentProjectLimit).ToArray(),
            ToolbarPosition = ToolbarPosition.Bottom,
            ColorTheme = colorTheme,
            ThemeHueDegrees = NormalizeHueDegrees(settings.ThemeHueDegrees),
            ThemeSaturationPercent = NormalizeSaturationPercent(settings.ThemeSaturationPercent),
            ThemeBrightnessPercent = NormalizeBrightnessPercent(settings.ThemeBrightnessPercent),
            AccentHueDegrees = NormalizeHueDegrees(settings.AccentHueDegrees),
            AccentSaturationPercent = NormalizeSaturationPercent(settings.AccentSaturationPercent),
            AccentBrightnessPercent = NormalizeBrightnessPercent(settings.AccentBrightnessPercent),
            TimelineFrameWidth = Math.Clamp(settings.TimelineFrameWidth, 8, 32),
            WindowCornerStyle = cornerStyle,
            TimelineFrameHeight = frameHeight,
            TimelineExposureColorMode = settings.TimelineExposureColorMode == TimelineExposureColorMode.Custom
                ? TimelineExposureColorMode.Custom : TimelineExposureColorMode.ThemeHighlight,
            TimelineExposureColorArgb = OpaqueArgb(settings.TimelineExposureColorArgb),
            EnterPlaybackView = (settings.EnterPlaybackView ?? new()).Normalized(),
            WorkspaceColorArgb = OpaqueArgb(settings.WorkspaceColorArgb),
            CodexIntegrationPort = Math.Clamp(settings.CodexIntegrationPort, 1024, 65535),
            CodexIntegrationAuthToken = NormalizeAuthToken(settings.CodexIntegrationAuthToken)
        };
    }

    private static BrushPreset[] NormalizeBrushPresets(ApplicationSettings settings)
    {
        var presets = (settings.BrushPresets ?? [])
            .Concat((settings.BrushSizePresets ?? []).Order().Select(size => new BrushPreset(null, size)))
            .Where(preset => preset is not null && preset.SizePoints is
                >= ApplicationSettings.MinimumBrushSizePoints and <= ApplicationSettings.MaximumBrushSizePoints)
            .Select(preset => preset with { SizePoints = decimal.Round(preset.SizePoints, 1) });
        return presets.DistinctBy(preset => (preset.Settings?.Tool, preset.Name, preset.Name is null ? preset.SizePoints : 0)).ToArray();
    }

    private static string NormalizeAuthToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return "";
        var normalized = token.Trim();
        return normalized.Length <= 256 ? normalized : normalized[..256];
    }

    internal static int NormalizeHueDegrees(int hueDegrees)
    {
        var normalized = hueDegrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }

    internal static int NormalizeSaturationPercent(int saturationPercent)
    {
        return Math.Clamp(
            saturationPercent,
            ApplicationSettings.MinimumSaturationPercent,
            ApplicationSettings.MaximumSaturationPercent);
    }

    internal static int NormalizeBrightnessPercent(int brightnessPercent)
    {
        return Math.Clamp(
            brightnessPercent,
            ApplicationSettings.MinimumBrightnessPercent,
            ApplicationSettings.MaximumBrightnessPercent);
    }

    private static int OpaqueArgb(int argb)
    {
        return unchecked((int)(0xFF000000u | ((uint)argb & 0x00FFFFFFu)));
    }
}
