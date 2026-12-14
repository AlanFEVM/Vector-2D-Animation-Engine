namespace VectorAnimationEngine;

internal sealed class MinecraftEnvironmentPanel : UserControl
{
    private sealed record Row(Label? Caption, Control Editor, Action Refresh, Func<bool>? Enabled);
    private sealed record Section(InspectorModuleStyle.Section Group, Row[] Rows);

    private static readonly SceneEnvironmentSettings Defaults = new();
    private readonly Label _title = new() { Text = "MC Environment", UseMnemonic = false };
    private readonly ThemedScrollPanel _scroll = new() { IsInspectorPage = true, ScrollOverClosedSelectors = true };
    private readonly Button _enable = new() { Text = "Enable MC environment", AutoEllipsis = true };
    private readonly Section[] _sections;
    private readonly Section _clock;
    private SceneEnvironmentSettings _settings = Defaults;
    private int _frame;
    private int _minutes;
    private bool _active;
    private bool _canEdit;
    private bool _updating;
    private bool _layingOut;
    private ModernNumericUpDown? _editing;

    internal event Action? EnableRequested;
    internal event Action<SceneEnvironmentSettings>? SettingsChanged;
    internal event Action<SceneEnvironmentSettings?>? PreviewChanged;

    internal MinecraftEnvironmentPanel()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Panel;
        AccessibleName = _title.Text;
        SetStyle(ControlStyles.ResizeRedraw, true);
        InspectorModuleStyle.StylePageTitle(_title);
        _scroll.ContentPadding = new Padding(0, 0, 2, 4);
        _scroll.Visible = false;
        Theme.StyleStandardButton(_enable, active: true);
        _enable.Enabled = false;
        _enable.Click += (_, _) => EnableRequested?.Invoke();
        _sections =
        [
            Group("World", true,
                Choice("Dimension", ["Overworld", "Nether", "The End"], () => (int)_settings.Dimension,
                    index => _settings with { Dimension = (EnvironmentDimension)index }),
                Choice("Weather", ["Clear skies", "Rain", "Snow", "Thunderstorm"], () => (int)_settings.Weather,
                    index => _settings with { Weather = (EnvironmentWeather)index }, Overworld),
                Command("Reset environment", () => Defaults, () => _settings != Defaults)),
            _clock = Group("Time of day", true,
                Choice("Time preset", ["Custom", "Sunrise", "Noon", "Sunset", "Midnight"],
                    () => _minutes switch { 360 => 1, 720 => 2, 1080 => 3, 0 => 4, _ => 0 },
                    index => index == 0 ? _settings : SetTime(index * 360 % 1440)),
                Number("Hour", 0, 23, () => _minutes / 60, value => SetTime((int)value * 60 + _minutes % 60)),
                Number("Minute", 0, 59, () => _minutes % 60, value => SetTime(_minutes / 60 * 60 + (int)value)),
                Toggle("Time keyframe", () => _settings.TimeKeys.ContainsKey(_frame), ToggleTimeKey),
                Command("Clear time keys", () => _settings with { Minutes = _minutes, TimeKeys = _settings.TimeKeys.Clear() },
                    () => !_settings.TimeKeys.IsEmpty),
                Toggle("Day cycle", () => _settings.AutoCycle && _settings.TimeKeys.IsEmpty,
                    value => _settings with { Minutes = _minutes, AutoCycle = value }, () => _settings.TimeKeys.IsEmpty),
                Number("Time scale", 0.1m, 1000, () => (decimal)_settings.TimeScale,
                    value => _settings with { TimeScale = (float)value }, "×", decimals: 1,
                    enabled: () => _settings.AutoCycle && _settings.TimeKeys.IsEmpty)),
            Group("Sky", false,
                Number("Horizon", 0, 100, () => _settings.Horizon, value => _settings with { Horizon = (int)value }, "%"),
                Toggle("Stars", () => _settings.Stars, value => _settings with { Stars = value },
                    () => _settings.Dimension != EnvironmentDimension.Nether),
                Toggle("Twilight glow", () => _settings.Glow, value => _settings with { Glow = value }, Overworld)),
            Group("Celestial Bodies", false,
                Toggle("Sun", () => _settings.Sun, value => _settings with { Sun = value }, Overworld),
                Number("Sun size", 10, 300, () => _settings.SunSize, value => _settings with { SunSize = (int)value }, "%",
                    enabled: () => Overworld() && _settings.Sun),
                Toggle("Moon", () => _settings.Moon, value => _settings with { Moon = value }, Overworld),
                Number("Moon size", 10, 300, () => _settings.MoonSize, value => _settings with { MoonSize = (int)value }, "%",
                    enabled: () => Overworld() && _settings.Moon),
                Choice("Moon phase", ["Full moon", "Waning gibbous", "Last quarter", "Waning crescent",
                        "New moon", "Waxing crescent", "First quarter", "Waxing gibbous"],
                    () => _settings.MoonPhase, value => _settings with { MoonPhase = value }, () => Overworld() && _settings.Moon)),
            Group("Clouds", false,
                Toggle("Show clouds", () => _settings.Clouds, value => _settings with { Clouds = value }, Overworld),
                Number("Cloud position", 0, 100, () => _settings.CloudHeight,
                    value => _settings with { CloudHeight = (int)value }, "%", enabled: CloudsEnabled),
                Number("Size", 25, 400, () => _settings.CloudSize,
                    value => _settings with { CloudSize = (int)value }, "%", enabled: CloudsEnabled),
                Number("Thickness", 0, 300, () => _settings.CloudThickness,
                    value => _settings with { CloudThickness = (int)value }, "%", enabled: CloudsEnabled),
                Number("Opacity", 0, 100, () => _settings.CloudOpacity,
                    value => _settings with { CloudOpacity = (int)value }, "%", enabled: CloudsEnabled),
                Number("Speed", -20, 20, () => (decimal)_settings.CloudSpeed,
                    value => _settings with { CloudSpeed = (float)value }, "×", decimals: 1, enabled: CloudsEnabled),
                Number("Pitch", 0, 90, () => _settings.Pitch,
                    value => _settings with { Pitch = (int)value }, "°", enabled: CloudsEnabled),
                Number("Yaw", -180, 180, () => _settings.Yaw,
                    value => _settings with { Yaw = (int)value }, "°", enabled: CloudsEnabled),
                Number("Cloud parallax", 0, 100, () => _settings.Parallax,
                    value => _settings with { Parallax = (int)value }, "%", enabled: CloudsEnabled))
        ];
        Controls.AddRange([_title, _enable, _scroll]);
        _scroll.Content.SizeChanged += (_, _) => LayoutInspector();
        UiLocalization.Watch(this);
    }

    internal void Bind(SceneEnvironmentSettings settings, bool active, bool canEdit, int frame, int minutes)
    {
        var changed = _settings != settings || _active != active || _canEdit != canEdit;
        if (!changed && _minutes == minutes && (_frame == frame || _editing is null
            && settings.TimeKeys.ContainsKey(_frame) == settings.TimeKeys.ContainsKey(frame)))
        {
            _frame = frame;
            return;
        }
        _updating = true;
        try
        {
            if (_editing is not null)
            {
                EndPreview();
                changed = true;
            }
            _settings = settings;
            _active = active;
            _canEdit = canEdit;
            _frame = frame;
            _minutes = minutes;
            _enable.Visible = !active;
            _enable.Enabled = canEdit;
            _scroll.Visible = active;
            if (!active) return;
            // Scrubbing the timeline only changes the clock and the key at this frame.
            if (!changed)
            {
                RefreshSection(_clock);
                return;
            }
            foreach (var section in _sections) RefreshSection(section);
        }
        finally { _updating = false; }
    }

    private void RefreshSection(Section section)
    {
        foreach (var row in section.Rows)
        {
            row.Refresh();
            row.Editor.Enabled = _canEdit && (section != _clock || Overworld()) && (row.Enabled?.Invoke() ?? true);
        }
    }

    private bool Overworld() => _settings.Dimension == EnvironmentDimension.Overworld;
    private bool CloudsEnabled() => Overworld() && _settings.Clouds;

    private SceneEnvironmentSettings SetTime(int minutes) => _settings.TimeKeys.IsEmpty
        ? _settings with { Minutes = minutes, AutoCycle = false }
        : _settings with { TimeKeys = _settings.TimeKeys.SetItem(_frame, minutes) };

    private SceneEnvironmentSettings ToggleTimeKey(bool add)
    {
        var keys = add ? _settings.TimeKeys.SetItem(_frame, _minutes) : _settings.TimeKeys.Remove(_frame);
        return _settings with { TimeKeys = keys, AutoCycle = false, Minutes = keys.IsEmpty ? _minutes : _settings.Minutes };
    }

    private void Commit(SceneEnvironmentSettings next)
    {
        if (!_updating && _active && _canEdit && next != _settings) SettingsChanged?.Invoke(next);
    }

    private void EndPreview()
    {
        _editing = null;
        PreviewChanged?.Invoke(null);
    }

    private Row Number(string caption, decimal minimum, decimal maximum, Func<decimal> read,
        Func<decimal, SceneEnvironmentSettings> change, string suffix = "", int decimals = 0, Func<bool>? enabled = null)
    {
        var input = new ModernNumericUpDown
        {
            DecimalPlaces = decimals, Minimum = minimum, Maximum = maximum,
            Increment = decimals == 0 ? 1 : 0.1m, MouseWheelChangesValue = false,
            Suffix = suffix, ShowSuffix = suffix.Length > 0, AccessibleName = caption
        };
        InspectorModuleStyle.StyleField(input);
        input.Font = Theme.UiFont(11f);
        input.InteractionStarted += (_, _) =>
        {
            if (!_updating && _active && _canEdit) _editing = input;
        };
        input.ValueChanged += (_, _) =>
        {
            if (!_updating && _editing == input) PreviewChanged?.Invoke(change(input.Value));
        };
        input.InteractionCompleted += (_, args) =>
        {
            if (_editing != input) return;
            EndPreview();
            if (args.Changed) Commit(change(args.Value));
        };
        input.InteractionCanceled += (_, _) =>
        {
            if (_editing == input) EndPreview();
        };
        return Field(caption, input, () => input.Value = read(), enabled);
    }

    private Row Toggle(string caption, Func<bool> read, Func<bool, SceneEnvironmentSettings> change, Func<bool>? enabled = null)
    {
        var toggle = new ModernToggleSwitch { AutoSize = false, AccessibleName = caption };
        toggle.CheckedChanged += (_, _) =>
        {
            if (!_updating) Commit(change(toggle.Checked));
        };
        return Field(caption, toggle, () => toggle.Checked = read(), enabled);
    }

    private Row Choice(string caption, string[] items, Func<int> read, Func<int, SceneEnvironmentSettings> change,
        Func<bool>? enabled = null)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = caption };
        box.Items.AddRange(items);
        InspectorModuleStyle.StyleField(box);
        box.SelectionChangeCommitted += (_, _) =>
        {
            if (!_updating && box.SelectedIndex >= 0) Commit(change(box.SelectedIndex));
        };
        return Field(caption, box, () => box.SelectedIndex = read(), enabled);
    }

    private Row Command(string text, Func<SceneEnvironmentSettings> change, Func<bool> enabled)
    {
        var button = new Button { Text = text, AutoEllipsis = true, AccessibleName = text };
        Theme.StyleStandardButton(button);
        button.Click += (_, _) => Commit(change());
        return new Row(null, button, () => { }, enabled);
    }

    private static Row Field(string caption, Control editor, Action refresh, Func<bool>? enabled)
    {
        var label = InspectorModuleStyle.CreateFieldLabel(caption);
        label.Dock = DockStyle.None;
        return new Row(label, editor, refresh, enabled);
    }

    private Section Group(string title, bool expanded, params Row[] rows)
    {
        var group = new InspectorModuleStyle.Section(title, LayoutInspector, expanded);
        foreach (var row in rows)
        {
            if (row.Caption is not null) group.Body.Controls.Add(row.Caption);
            group.Body.Controls.Add(row.Editor);
        }
        _scroll.Content.Controls.Add(group);
        return new Section(group, rows);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        SvgIcons.Draw(e.Graphics, SvgIconKind.MinecraftEnvironment,
            new Rectangle(LogicalToDeviceUnits(InspectorModuleStyle.SectionInset), LogicalToDeviceUnits(21),
                LogicalToDeviceUnits(18), LogicalToDeviceUnits(18)), Theme.PanelSecondaryText);
        InspectorModuleStyle.DrawDivider(this, e.Graphics, LogicalToDeviceUnits(InspectorModuleStyle.PageHeaderHeight));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        LayoutInspector();
    }

    private void LayoutInspector()
    {
        if (_layingOut || IsDisposed || _sections is null) return;
        _layingOut = true;
        _scroll.SuspendContentLayout();
        try
        {
            var inset = LogicalToDeviceUnits(InspectorModuleStyle.SectionInset);
            var headerHeight = LogicalToDeviceUnits(InspectorModuleStyle.PageHeaderHeight);
            var fieldHeight = LogicalToDeviceUnits(Theme.ControlHeight);
            var gap = LogicalToDeviceUnits(8);
            var titleLeft = inset + LogicalToDeviceUnits(24);
            _title.SetBounds(titleLeft, LogicalToDeviceUnits(16), Math.Max(1, Width - titleLeft - inset), LogicalToDeviceUnits(28));
            _enable.SetBounds(inset, headerHeight + gap, Math.Max(1, Width - inset * 2), fieldHeight);
            _scroll.SetBounds(0, headerHeight, ClientSize.Width, Math.Max(1, ClientSize.Height - headerHeight));
            var columnWidth = Math.Max(1, _scroll.ContentViewportWidth - _scroll.ContentPadding.Horizontal);
            var width = Math.Max(1, columnWidth - inset * 2);
            var split = (int)Math.Floor(width * 0.48f);
            var top = LogicalToDeviceUnits(4);
            foreach (var section in _sections)
            {
                var y = 0;
                foreach (var row in section.Rows)
                {
                    row.Caption?.SetBounds(0, y, Math.Max(1, split - gap), fieldHeight);
                    var left = row.Caption is null ? 0 : split;
                    row.Editor.SetBounds(left, y, width - left, fieldHeight);
                    y += fieldHeight + gap;
                }
                top = section.Group.Arrange(top, columnWidth, y);
            }
        }
        finally
        {
            try { _scroll.ResumeContentLayout(performLayout: true); }
            finally { _layingOut = false; }
        }
    }
}
