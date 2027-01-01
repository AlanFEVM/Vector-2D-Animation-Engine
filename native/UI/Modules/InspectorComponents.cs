namespace VectorAnimationEngine;

// Called once per window. Moving or showing a component never wires a second set of handlers.
internal static class InspectorComponents
{
    public static UiSection Hidden(Control panel, int height)
    {
        panel.Visible = false;
        return new(panel, height);
    }

#if !EXCLUDE_BENCHMARKS
    public static InspectorRegistry.Page Diagnostics(FlaDiagnosticsPanel panel, EventHandler run)
    {
        panel.StartRequested += run;
        panel.Disposed += (_, _) => panel.StartRequested -= run;
        return new(InspectorCategory.FlaDiagnostics, "FLA performance", SvgIconKind.FlaDiagnostics, panel);
    }
#endif

    public static UiSection Image(ImageInspectorPanel panel, Action<string> edit, Action<string, ImageFilterMode> setMode)
    {
        void Edit(object? sender, ImageSettingsRequestedEventArgs e) => edit(e.AssetId);
        panel.SettingsRequested += Edit;
        panel.DisplayModeChanged += setMode;
        panel.Disposed += (_, _) =>
        {
            panel.SettingsRequested -= Edit;
            panel.DisplayModeChanged -= setMode;
        };
        return Hidden(panel, panel.PreferredHeight);
    }

    public static UiSection Shape(ShapeSettingsPanel panel, Action<ShapeSettingsState> apply)
    {
        void Change(object? sender, ShapeSettingsChangedEventArgs e) => apply(e.State);
        panel.SettingsChanged += Change;
        panel.Disposed += (_, _) => panel.SettingsChanged -= Change;
        return Hidden(panel, panel.PreferredHeight);
    }
}
