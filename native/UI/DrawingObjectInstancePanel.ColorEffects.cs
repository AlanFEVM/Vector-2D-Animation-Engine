namespace VectorAnimationEngine;

internal sealed partial class DrawingObjectInstancePanel
{
    private sealed record ColorEffectItem(SymbolColorEffectMode Mode, string Name)
    {
        public override string ToString() => UiLocalization.T(Name);
    }

    private sealed record ColorEffectField(int LabelIndex, SymbolColorEffectMode Mode, ModernNumericUpDown Input,
        Func<SymbolFlashColorTransform, float> Read);

    private static readonly ColorEffectItem[] ColorEffectModes =
    [
        new(SymbolColorEffectMode.None, "None"),
        new(SymbolColorEffectMode.Brightness, "Brightness"),
        new(SymbolColorEffectMode.Tint, "Tint"),
        new(SymbolColorEffectMode.Alpha, "Alpha"),
        new(SymbolColorEffectMode.Advanced, "Advanced Color Effect")
    ];

    private readonly ComboBox _colorEffect = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ColorTargetButton _effectTint = new("Tint Color");
    private readonly List<ColorEffectField> _colorEffectFields = [];
    private int _colorEffectLabelIndex;
    private int _effectTintLabelIndex;
    private bool _changingColorEffectMode;

    public event EventHandler<SymbolFiltersChangedEventArgs>? ColorEffectChanged;

    internal bool IsColorEffectParameter(Control control) =>
        _colorEffectFields.Any(field => ReferenceEquals(field.Input, control)
            || ReferenceEquals(_fieldLabels[field.LabelIndex].Label, control));

    private void BuildColorEffects()
    {
        _colorEffectLabelIndex = _fieldLabels.Count;
        AddFieldLabel("Color Effect", 0);
        _colorEffect.AccessibleName = UiLocalization.T("Color Effect");
        _colorEffect.Items.AddRange(ColorEffectModes);
        _colorEffect.SelectedIndex = 0;
        InspectorModuleStyle.StyleField(_colorEffect);
        Controls.Add(_colorEffect);
        _colorEffect.SelectedIndexChanged += (_, _) =>
        {
            if (_updating || _colorEffect.SelectedItem is not ColorEffectItem item) return;
            _changingColorEffectMode = true;
            try
            {
                AppearanceInteractionStarted?.Invoke(this, EventArgs.Empty);
                ChangeColorEffect(effect => effect.WithMode(item.Mode));
                AppearanceInteractionCompleted?.Invoke(this, EventArgs.Empty);
            }
            finally
            {
                _changingColorEffectMode = false;
                var scrollPanel = Parent?.Parent?.Parent as ThemedScrollPanel;
                scrollPanel?.SuspendContentLayout();
                try { LayoutFields(); }
                finally { scrollPanel?.ResumeContentLayout(performLayout: true); }
            }
        };

        _effectTintLabelIndex = _fieldLabels.Count;
        AddFieldLabel("Tint Color", 0);
        _effectTint.Text = "";
        _effectTint.AccessibleName = UiLocalization.T("Tint Color");
        _effectTint.Click += (_, _) => ChooseEffectTint();
        Controls.Add(_effectTint);

        AddColorEffectNumber("Brightness", SymbolColorEffectMode.Brightness, -100, 100, 100, "%",
            effect => effect.Brightness, (_, value) => SymbolFlashColorTransform.FromBrightness(value));
        AddColorEffectNumber("Tint Strength", SymbolColorEffectMode.Tint, 0, 100, 100, "%",
            effect => effect.TintStrength, (effect, value) => SymbolFlashColorTransform.FromTint(effect.TintColorArgb, value));
        AddColorEffectNumber("Effect Alpha", SymbolColorEffectMode.Alpha, 0, 100, 100, "%",
            effect => effect.AlphaMultiplier ?? 1, (effect, value) => effect with { AlphaMultiplier = value });

        var advanced = SymbolColorEffectMode.Advanced;
        AddColorEffectNumber("Red Multiplier", advanced, -100, 100, 100, "%",
            effect => effect.RedMultiplier, (effect, value) => effect with { RedMultiplier = value });
        AddColorEffectNumber("Green Multiplier", advanced, -100, 100, 100, "%",
            effect => effect.GreenMultiplier, (effect, value) => effect with { GreenMultiplier = value });
        AddColorEffectNumber("Blue Multiplier", advanced, -100, 100, 100, "%",
            effect => effect.BlueMultiplier, (effect, value) => effect with { BlueMultiplier = value });
        AddColorEffectNumber("Alpha Multiplier", advanced, 0, 100, 100, "%",
            effect => effect.AlphaMultiplier ?? 1, (effect, value) => effect with { AlphaMultiplier = value });
        AddColorEffectNumber("Red Offset", advanced, -255, 255, 255, "",
            effect => effect.RedOffset, (effect, value) => effect with { RedOffset = value });
        AddColorEffectNumber("Green Offset", advanced, -255, 255, 255, "",
            effect => effect.GreenOffset, (effect, value) => effect with { GreenOffset = value });
        AddColorEffectNumber("Blue Offset", advanced, -255, 255, 255, "",
            effect => effect.BlueOffset, (effect, value) => effect with { BlueOffset = value });
    }

    private void AddColorEffectNumber(string label, SymbolColorEffectMode mode, int min, int max, int scale,
        string unit, Func<SymbolFlashColorTransform, float> read,
        Func<SymbolFlashColorTransform, float, SymbolFlashColorTransform> update)
    {
        var index = _fieldLabels.Count;
        AddFieldLabel(label, 0);
        var input = new ModernNumericUpDown
        {
            Minimum = min, Maximum = max, DecimalPlaces = 2, Increment = 1,
            Suffix = unit, ShowSuffix = unit.Length > 0, AccessibleName = UiLocalization.T(label)
        };
        InspectorModuleStyle.StyleField(input);
        _colorEffectFields.Add(new(index, mode, input, effect => read(effect) * scale));
        Controls.Add(input);
        input.InteractionStarted += (_, _) => { if (!_updating) AppearanceInteractionStarted?.Invoke(this, EventArgs.Empty); };
        input.InteractionCompleted += (_, _) => { if (!_updating) AppearanceInteractionCompleted?.Invoke(this, EventArgs.Empty); };
        input.InteractionCanceled += (_, _) => { if (!_updating) AppearanceInteractionCanceled?.Invoke(this, EventArgs.Empty); };
        input.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            var value = (float)input.Value / scale;
            input.MixedValue = false;
            ChangeColorEffect(effect => update(effect.WithMode(mode), value));
        };
    }

    private void ChangeColorEffect(Func<SymbolFlashColorTransform, SymbolFlashColorTransform> update) =>
        ColorEffectChanged?.Invoke(this, new(filters => filters with { ColorTransform = update(filters.ColorTransform) }));

    private void BindColorEffect(SymbolFlashColorTransform effect, IReadOnlyList<SymbolFlashColorTransform> selection)
    {
        var mode = effect.EffectMode;
        if (_colorEffect.Items.Count > ColorEffectModes.Length) _colorEffect.Items.RemoveAt(ColorEffectModes.Length);
        _colorEffect.SelectedIndex = selection.Any(other => other.EffectMode != mode)
            ? _colorEffect.Items.Add(UiLocalization.T("Mixed"))
            : Array.FindIndex(ColorEffectModes, item => item.Mode == mode);
        foreach (var field in _colorEffectFields)
        {
            if (field.Mode != mode) continue;
            var value = Math.Round((decimal)field.Read(effect), field.Input.DecimalPlaces);
            field.Input.Value = Math.Clamp(value, field.Input.Minimum, field.Input.Maximum);
            field.Input.MixedValue = selection.Any(other => other.EffectMode == mode
                && Math.Round((decimal)field.Read(other), field.Input.DecimalPlaces) != value);
        }
        SetEffectTintSwatch(Color.FromArgb(effect.TintColorArgb),
            selection.Any(other => other.EffectMode == mode && other.TintColorArgb != effect.TintColorArgb));
    }

    private void LayoutColorEffects(Action<int, Control, bool> field, bool expanded)
    {
        var mode = (_colorEffect.SelectedItem as ColorEffectItem)?.Mode;
        field(_colorEffectLabelIndex, _colorEffect, expanded);
        field(_effectTintLabelIndex, _effectTint, expanded && mode == SymbolColorEffectMode.Tint);
        foreach (var number in _colorEffectFields)
            field(number.LabelIndex, number.Input, expanded && mode == number.Mode);
    }

    private void ChooseEffectTint()
    {
        using var picker = new ProfessionalColorPickerDialog(_effectTint.SwatchColor, "Tint Color");
        AppearanceInteractionStarted?.Invoke(this, EventArgs.Empty);
        picker.ColorChanged += (_, _) =>
        {
            var color = Opaque(picker.Color);
            SetEffectTintSwatch(color, mixed: false);
            ChangeColorEffect(effect => SymbolFlashColorTransform.FromTint(color.ToArgb(), effect.WithMode(SymbolColorEffectMode.Tint).TintStrength));
        };
        if (picker.ShowDialog(FindForm()) == DialogResult.OK)
            AppearanceInteractionCompleted?.Invoke(this, EventArgs.Empty);
        else
            AppearanceInteractionCanceled?.Invoke(this, EventArgs.Empty);
    }

    private void SetEffectTintSwatch(Color color, bool mixed)
    {
        _effectTint.SwatchColor = Opaque(color);
        _effectTint.DetailText = mixed ? "Mixed" : $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }
}
