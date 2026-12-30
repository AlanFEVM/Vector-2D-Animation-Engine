namespace VectorAnimationEngine;

internal sealed class SymbolFiltersChangedEventArgs(Func<SymbolFilters, SymbolFilters> update) : EventArgs
{
    // Apply separately to every selected instance to preserve its unrelated parameters.
    public Func<SymbolFilters, SymbolFilters> Update { get; } = update;
}

internal sealed partial class SymbolFiltersPanel : Panel
{
    private enum FilterKind { Blur, Glow, Shadow, Bevel, GradientBevel, GradientGlow }
    private sealed record NumericField(Label Label, ModernNumericUpDown Input, FilterKind Kind,
        int Row, int Column, Func<SymbolFilters, float> Read,
        Func<SymbolFilters, float, SymbolFilters> Patch);

    private readonly List<NumericField> _fields = [];
    private readonly ModernToggleSwitch _blur = FilterToggle("Blur");
    private readonly ModernToggleSwitch _glow = FilterToggle("Glow");
    private readonly Label _glowAdditiveLabel = TextLabel("Additive light");
    private readonly ModernToggleSwitch _glowAdditive = new() { AccessibleName = "Additive light", AutoSize = false };
    private readonly ModernToggleSwitch _shadow = FilterToggle("Drop Shadow");
    private readonly ColorTargetButton _glowColor = new("Glow color");
    private readonly ColorTargetButton _shadowColor = new("Shadow color");
    private readonly Label _title = InspectorModuleStyle.CreateTitle("Symbol Filters");
    private readonly Label _order = TextLabel("Order: Blur → Glow → Drop Shadow");
    private readonly Label _selectionHint = TextLabel("Combine effects. Sizes are stage pixels.");
    private readonly ToolTip _toolTip = new();
    private SymbolFilters _filters;
    private SymbolFilters _interactionInitialFilters;
    private bool _mixed;
    private bool _interactionInitialMixed;
    private bool _updating;
    private bool _interactionActive;
    private bool _disposing;
    private ProfessionalColorPickerDialog? _activePicker;

    public SymbolFiltersPanel()
    {
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = Theme.UiFont();
        Height = PreferredPanelHeight;
        MinimumSize = new Size(248, PreferredPanelHeight);
        AccessibleName = "Symbol Filters";
        _title.Dock = DockStyle.None;
        Theme.StyleToolTip(_toolTip);
        Controls.AddRange([_title, _order, _selectionHint, _blur, _glow, _shadow, _shadowColor]);

        AddField(FilterKind.Blur, 114, 0, "Blur X", "Blur horizontal radius", 128, "px",
            f => f.Blur.BlurX, (f, v) => f with { Blur = f.Blur with { BlurX = v } });
        AddField(FilterKind.Blur, 114, 1, "Blur Y", "Blur vertical radius", 128, "px",
            f => f.Blur.BlurY, (f, v) => f with { Blur = f.Blur with { BlurY = v } });
        AddQualityField(FilterKind.Blur, 162, "Blur quality",
            f => f.Blur.Quality, (f, v) => f with { Blur = f.Blur with { Quality = v } });
        AddField(FilterKind.Glow, 196, 0, "Spread", "Glow spread", 128, "px",
            f => f.Glow.Spread, (f, v) => f.Glow.Enabled ? f with { Glow = f.Glow.WithSpread(v) } : f,
            toolTip: "Shows the larger of the two radii. Editing sets both to the same value.");
        AddField(FilterKind.Glow, 244, 0, "Intensity", "Glow intensity", 10, "×",
            f => f.Glow.Strength, (f, v) => f.Glow.Enabled ? f with { Glow = f.Glow.WithStrength(v) } : f,
            increment: 0.1m, toolTip: "Higher intensity makes the glow brighter and wider. For Flash glows, edit Spread first to link the two.");
        AddField(FilterKind.Glow, 244, 1, "Opacity", "Glow opacity", 100, "%",
            f => f.Glow.Opacity * 100, (f, v) => f with { Glow = f.Glow with { Opacity = v / 100 } });
        AddField(FilterKind.Glow, 268, 0, "Gamma", "Glow gamma", 4, "",
            f => f.Glow.EffectiveGamma, (f, v) => f.Glow.Enabled ? f with { Glow = f.Glow with { Gamma = v } } : f,
            minimum: 0.1m, increment: 0.1m,
            toolTip: "Above 1, the glow fades more slowly. Below 1, light stays closer to the edge.");
        AddQualityField(FilterKind.Glow, 292, "Glow quality",
            f => f.Glow.Quality, (f, v) => f with { Glow = f.Glow with { Quality = v } });
        Controls.AddRange([_glowAdditiveLabel, _glowAdditive, _glowColor]);
        AddField(FilterKind.Shadow, 368, 0, "Blur X", "Shadow horizontal radius", 128, "px",
            f => f.Shadow.BlurX, (f, v) => f with { Shadow = f.Shadow with { BlurX = v } });
        AddField(FilterKind.Shadow, 368, 1, "Blur Y", "Shadow vertical radius", 128, "px",
            f => f.Shadow.BlurY, (f, v) => f with { Shadow = f.Shadow with { BlurY = v } });
        AddField(FilterKind.Shadow, 416, 0, "Intensity", "Shadow intensity", 10, "×",
            f => f.Shadow.Strength, (f, v) => f with { Shadow = f.Shadow with { Strength = v } }, increment: 0.1m);
        AddField(FilterKind.Shadow, 416, 1, "Opacity", "Shadow opacity", 100, "%",
            f => f.Shadow.Opacity * 100, (f, v) => f with { Shadow = f.Shadow with { Opacity = v / 100 } });
        AddField(FilterKind.Shadow, 464, 0, "Angle", "Shadow angle", 360, "°",
            f => f.Shadow.Angle, (f, v) => f with { Shadow = f.Shadow with { Angle = v } }, minimum: -360);
        AddField(FilterKind.Shadow, 464, 1, "Distance", "Shadow distance", 256, "px",
            f => f.Shadow.Distance, (f, v) => f with { Shadow = f.Shadow with { Distance = v } });
        AddQualityField(FilterKind.Shadow, 512, "Shadow quality",
            f => f.Shadow.Quality, (f, v) => f with { Shadow = f.Shadow with { Quality = v } });

        BuildEffectSelector();
        BuildOrderAndGradientEditors();
        _blur.CheckedChanged += (_, _) => ToggleFilter(FilterKind.Blur, _blur.Checked);
        _glow.CheckedChanged += (_, _) => ToggleFilter(FilterKind.Glow, _glow.Checked);
        _glowAdditive.CheckedChanged += (_, _) =>
        {
            if (_updating || _disposing) return;
            var additive = _glowAdditive.Checked;
            ApplyPatch(f => CanMixLight(f.Glow) ? f with { Glow = f.Glow with { Additive = additive } } : f);
        };
        _shadow.CheckedChanged += (_, _) => ToggleFilter(FilterKind.Shadow, _shadow.Checked);
        _glowColor.Click += (_, _) => ChooseColor(FilterKind.Glow);
        _shadowColor.Click += (_, _) => ChooseColor(FilterKind.Shadow);
        _toolTip.SetToolTip(_order, UiLocalization.T("Move built-in effects up or down. Disabled effects keep their place. Imported effects retain their source order."));
        _toolTip.SetToolTip(_selectionHint, "With multiple symbols selected, only the edited parameter changes.");
        UiLocalization.Watch(this);
        SetFilters(default);
        LayoutFields();
    }

    public event EventHandler<SymbolFiltersChangedEventArgs>? FiltersChanged;
    public event EventHandler? InteractionStarted;
    public event EventHandler? InteractionCompleted;
    public event EventHandler? InteractionCanceled;
    public int PreferredPanelHeight
    {
        get
        {
            var kind = (FilterKind)Math.Max(0, _selector.SelectedIndex);
            var extraHeight = kind switch
            {
                FilterKind.Blur => 0,
                FilterKind.Shadow => 40,
                FilterKind.Glow or FilterKind.Bevel => 80,
                _ => 264
            };
            return ScaleLogical(468 + _fields.Count(field => field.Kind == kind) * 40 + extraHeight);
        }
    }

    public void SetFilters(SymbolFilters filters, bool mixed = false)
    {
        // Older projects remain unchanged until the user actually edits a value.
        _filters = filters.ToEditableEffects();
        _mixed = mixed;
        RefreshFields();
    }

    private void AddField(FilterKind kind, int row, int column, string label, string accessibleName,
        decimal maximum, string suffix, Func<SymbolFilters, float> read,
        Func<SymbolFilters, float, SymbolFilters> patch, decimal minimum = 0, decimal increment = 1,
        int decimalPlaces = 1, string? toolTip = null)
    {
        var caption = TextLabel(label);
        var input = new ModernNumericUpDown
        {
            Minimum = minimum, Maximum = maximum, DecimalPlaces = decimalPlaces, Increment = increment,
            Suffix = suffix, ShowSuffix = !string.IsNullOrEmpty(suffix), AccessibleName = accessibleName, WheelAdjustsHoveredDigit = true
        };
        InspectorModuleStyle.StyleField(input);
        var field = new NumericField(caption, input, kind, row, column, read, patch);
        _fields.Add(field);
        Controls.Add(caption);
        Controls.Add(input);
        input.InteractionStarted += (_, _) => BeginInteraction();
        input.InteractionCompleted += (_, _) => CompleteInteraction();
        input.InteractionCanceled += (_, _) => CancelInteraction();
        input.ValueChanged += (_, _) =>
        {
            if (_updating || _disposing) return;
            // Capture now: deferred application must not read a different selection.
            var value = (float)input.Value;
            ApplyPatch(f => field.Patch(f, value));
        };
        _toolTip.SetToolTip(input, toolTip ?? accessibleName);
    }

    private void AddQualityField(FilterKind kind, int row, string accessibleName,
        Func<SymbolFilters, int?> read, Func<SymbolFilters, int, SymbolFilters> patch)
    {
        AddField(kind, row, 0, "Quality", accessibleName, 15, "",
            f => read(f) ?? 3, (f, v) => patch(f, (int)v), minimum: 1, increment: 1, decimalPlaces: 0,
            toolTip: "Quality controls the number of filter blur passes (1–15).");
    }

    private void ToggleFilter(FilterKind kind, bool enabled)
    {
        if (_updating || _disposing) return;
        ApplyPatch(f => kind switch
        {
            FilterKind.Blur => f with { Blur = enabled && f.Blur == default
                ? SymbolBlurFilter.Default : f.Blur with { Enabled = enabled } },
            FilterKind.Glow => f with { Glow = enabled && f.Glow == default
                ? SymbolGlowFilter.NewLight : f.Glow with { Enabled = enabled } },
            FilterKind.Shadow => f with { Shadow = enabled && f.Shadow == default
                ? SymbolShadowFilter.Default : f.Shadow with { Enabled = enabled } },
            _ => PatchEdge(f, kind, e => enabled && e == default ? SymbolEdgeFilter.Default : e with { Enabled = enabled })
        });
    }

    private void ApplyPatch(Func<SymbolFilters, SymbolFilters> update)
    {
        if (_updating || _disposing) return;
        var oneShot = !_interactionActive;
        if (oneShot) BeginInteraction();
        try
        {
            _filters = update(_filters);
            RefreshFields();
            FiltersChanged?.Invoke(this, new SymbolFiltersChangedEventArgs(f => update(f.ToEditableEffects())));
        }
        catch
        {
            CancelInteraction();
            throw;
        }
        finally
        {
            if (oneShot) CompleteInteraction();
        }
    }

    private void BeginInteraction()
    {
        if (_updating || _disposing || _interactionActive) return;
        _interactionInitialFilters = _filters;
        _interactionInitialMixed = _mixed;
        _interactionActive = true;
        InteractionStarted?.Invoke(this, EventArgs.Empty);
    }

    private void CompleteInteraction()
    {
        if (_updating || !_interactionActive) return;
        _interactionActive = false;
        InteractionCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void CancelInteraction()
    {
        if (!_interactionActive) return;
        _interactionActive = false;
        _filters = _interactionInitialFilters;
        _mixed = _interactionInitialMixed;
        if (!_disposing) RefreshFields();
        InteractionCanceled?.Invoke(this, EventArgs.Empty);
    }

    private void ChooseColor(FilterKind kind)
    {
        if (_updating || _disposing || !Enabled) return;
        CompleteInteraction();
        var argb = kind == FilterKind.Glow ? _filters.Glow.ColorArgb : _filters.Shadow.ColorArgb;
        using var picker = new ProfessionalColorPickerDialog(Color.FromArgb(argb),
            kind == FilterKind.Glow ? "Glow color" : "Shadow color");
        _activePicker = picker;
        BeginInteraction();
        picker.ColorChanged += (_, _) =>
        {
            if (_interactionActive && !_disposing) ApplyColor(kind, picker.Color);
        };
        var accepted = false;
        try
        {
            accepted = picker.ShowDialog(FindForm()) == DialogResult.OK;
        }
        finally
        {
            _activePicker = null;
            if (accepted) CompleteInteraction();
            else CancelInteraction();
        }
    }

    private void ApplyColor(FilterKind kind, Color color)
    {
        var argb = Color.FromArgb(255, color.R, color.G, color.B).ToArgb();
        ApplyPatch(f => kind == FilterKind.Glow
            ? f with { Glow = f.Glow with { ColorArgb = argb } }
            : f with { Shadow = f.Shadow with { ColorArgb = argb } });
    }

    private static bool CanMixLight(SymbolGlowFilter glow) => glow.Enabled && !glow.Inner && !glow.Knockout;

    private void RefreshFields()
    {
        if (_disposing) return;
        var updating = _updating;
        _updating = true;
        try
        {
            _blur.Checked = _filters.Blur.Enabled;
            _glow.Checked = _filters.Glow.Enabled;
            _glowAdditive.Checked = _filters.Glow.Additive;
            var canMix = CanMixLight(_filters.Glow);
            _glowAdditive.Enabled = canMix;
            _glowAdditiveLabel.ForeColor = canMix ? Theme.Muted : Theme.Mix(Theme.Muted, Theme.Panel, 0.55f);
            var lightHint = _filters.Glow.Inner || _filters.Glow.Knockout
                ? "Additive light is unavailable for inner or knockout glows."
                : "Mix overlapping glows as light. Red, green and blue can combine to make white.";
            if (_toolTip.GetToolTip(_glowAdditive) != lightHint)
            {
                _toolTip.SetToolTip(_glowAdditiveLabel, lightHint);
                _toolTip.SetToolTip(_glowAdditive, lightHint);
            }
            _shadow.Checked = _filters.Shadow.Enabled;
            foreach (var field in _fields)
            {
                var value = field.Read(_filters);
                field.Input.Value = float.IsFinite(value)
                    ? (decimal)Math.Clamp(value, (float)field.Input.Minimum, (float)field.Input.Maximum)
                    : field.Input.Minimum;
                field.Input.MixedValue = _mixed;
                var enabled = IsFilterEnabled(field.Kind);
                field.Input.Enabled = enabled;
                field.Label.ForeColor = enabled ? Theme.Muted : Theme.Mix(Theme.Muted, Theme.Panel, 0.55f);
            }
            RefreshEffectSelector();
            UpdateColor(_glowColor, _filters.Glow.ColorArgb, _filters.Glow.Enabled);
            UpdateColor(_shadowColor, _filters.Shadow.ColorArgb, _filters.Shadow.Enabled);
            _selectionHint.Text = _mixed
                ? "Mixed values. Edit one parameter at a time."
                : (FilterKind)Math.Max(0, _selector.SelectedIndex) is FilterKind.GradientBevel or FilterKind.GradientGlow
                    ? "Edit gradient stops, position, color and alpha. Sizes are stage pixels."
                    : "Combine effects. Sizes are stage pixels.";
            var enabledNames = (_filters.Order ?? SymbolFilterOrder.Default).Items.Select(item => (FilterKind)item).Where(IsFilterEnabled)
                .Select(kind => UiLocalization.T(kind switch
                {
                    FilterKind.Shadow => "Drop Shadow", FilterKind.GradientBevel => "Gradient Bevel",
                    FilterKind.GradientGlow => "Gradient Glow", _ => kind.ToString()
                })).ToList();
            if (_filters.ColorTransform.Enabled) enabledNames.Insert(0, UiLocalization.T("Color transform"));
            if (_filters.AdditionalBlurs?.HasEnabled == true || _filters.FlashFilters?.HasEnabled == true)
                enabledNames.Add(UiLocalization.T("Imported effects"));
            var summary = string.Join(" → ", enabledNames);
            _order.Text = UiLocalization.T("Enabled effects") + ": "
                + (_mixed ? UiLocalization.T("Mixed") : summary.Length > 0 ? summary : UiLocalization.T("No effects"));
            _toolTip.SetToolTip(_order, _order.Text + "\n" + UiLocalization.T("Move built-in effects up or down. Disabled effects keep their place. Imported effects retain their source order."));
            RefreshOrderAndGradientEditors();
        }
        finally { _updating = updating; }
    }

    private bool IsFilterEnabled(FilterKind kind) => kind switch
    {
        FilterKind.Blur => _filters.Blur.Enabled,
        FilterKind.Glow => _filters.Glow.Enabled,
        FilterKind.Shadow => _filters.Shadow.Enabled,
        _ => ReadEdge(_filters, kind).Enabled
    };

    private static void UpdateColor(ColorTargetButton button, int argb, bool enabled)
    {
        var color = Color.FromArgb(argb);
        button.SwatchColor = Color.FromArgb(255, color.R, color.G, color.B);
        button.DetailText = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        button.Enabled = enabled;
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        LayoutFields();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        MinimumSize = new Size(ScaleLogical(248), PreferredPanelHeight);
        Height = PreferredPanelHeight;
        LayoutFields();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        if (!Enabled) CancelPendingInteraction();
        base.OnEnabledChanged(e);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible) CancelPendingInteraction();
        base.OnVisibleChanged(e);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        CancelPendingInteraction();
        base.OnHandleDestroyed(e);
    }

    private void CancelPendingInteraction()
    {
        if (_activePicker is { IsDisposed: false } picker)
        {
            CancelInteraction();
            picker.Close();
        }
        else CancelInteraction();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposing)
        {
            _disposing = true;
            CancelPendingInteraction();
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private void LayoutFields()
    {
        if (_selector.Items.Count == 0) return;
        var kind = (FilterKind)Math.Max(0, _selector.SelectedIndex);
        int left = ScaleLogical(16), width = Math.Max(0, ClientSize.Width - left * 2);
        _title.SetBounds(left, ScaleLogical(8), width, ScaleLogical(24));
        _order.Visible = true;
        _order.SetBounds(left, ScaleLogical(36), width, ScaleLogical(48));
        LayoutOrderEditors(left, width);
        _selectionHint.SetBounds(left, ScaleLogical(324), width, ScaleLogical(40));
        _selector.SetBounds(left, ScaleLogical(372), Math.Max(1, width - ScaleLogical(80)), ScaleLogical(32));
        _add.SetBounds(left + width - ScaleLogical(72), ScaleLogical(372), ScaleLogical(32), ScaleLogical(32));
        _remove.SetBounds(left + width - ScaleLogical(32), ScaleLogical(372), ScaleLogical(32), ScaleLogical(32));
        var toggles = new[] { _blur, _glow, _shadow };
        for (int i = 0; i < toggles.Length; i++)
        {
            toggles[i].Visible = (int)kind == i;
            toggles[i].SetBounds(left, ScaleLogical(412), width, ScaleLogical(32));
        }
        var selected = _fields.Where(f => f.Kind == kind).OrderBy(field => field.Row).ThenBy(field => field.Column).ToArray();
        var split = left + (int)Math.Floor(width * 0.48f);
        void LayoutField(Label label, Control input, int y)
        {
            label.SetBounds(left, ScaleLogical(y), Math.Max(1, split - left - ScaleLogical(8)), ScaleLogical(32));
            input.SetBounds(split, ScaleLogical(y), Math.Max(1, left + width - split), ScaleLogical(32));
        }
        foreach (var field in _fields)
        {
            bool visible = field.Kind == kind;
            field.Label.Visible = field.Input.Visible = visible;
            if (!visible) continue;
            LayoutField(field.Label, field.Input, 452 + Array.IndexOf(selected, field) * 40);
        }
        _glowAdditiveLabel.Visible = _glowAdditive.Visible = _glowColor.Visible = kind == FilterKind.Glow;
        _shadowColor.Visible = kind == FilterKind.Shadow;
        int colorsY = 452 + selected.Length * 40;
        if (kind == FilterKind.Glow)
        {
            LayoutField(_glowAdditiveLabel, _glowAdditive, colorsY);
            colorsY += 40;
        }
        _glowColor.SetBounds(left, ScaleLogical(colorsY), width, ScaleLogical(32));
        _shadowColor.SetBounds(left, ScaleLogical(colorsY), width, ScaleLogical(32));
        bool edge = (int)kind >= 3;
        _startColor.Visible = _endColor.Visible = kind == FilterKind.Bevel;
        _effectStatus.Visible = edge;
        _effectStatus.SetBounds(left, ScaleLogical(412), width, ScaleLogical(32));
        _startColor.SetBounds(left, ScaleLogical(colorsY), width, ScaleLogical(32));
        _endColor.SetBounds(left, ScaleLogical(colorsY + 40), width, ScaleLogical(32));
        LayoutGradientEditors(left, width, colorsY, kind is FilterKind.GradientBevel or FilterKind.GradientGlow);
        MinimumSize = new Size(ScaleLogical(248), PreferredPanelHeight);
        Height = PreferredPanelHeight;
    }

    private int ScaleLogical(int value) => (int)Math.Round(value * DeviceDpi / 96f);
    private static ModernToggleSwitch FilterToggle(string text) => new()
    {
        Text = text, AccessibleName = text, AutoSize = false, TabStop = true
    };
    private static Label TextLabel(string text, bool bold = false)
    {
        var label = InspectorModuleStyle.CreateTextLabel();
        label.Text = text;
        label.ForeColor = bold ? Theme.Text : Theme.PanelSecondaryText;
        label.Font = Theme.UiFont(Theme.InspectorLabelFontSize);
        label.BackColor = Color.Transparent;
        return label;
    }
}
