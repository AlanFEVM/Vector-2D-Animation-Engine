namespace VectorAnimationEngine;

internal sealed class SelectionPreferencesPanel : TableLayoutPanel
{
    private readonly ToolTip _help = new();
    private readonly ComboBox _blackArrow = CreateBehaviorSelector();
    private readonly ComboBox _whiteArrow = CreateBehaviorSelector();
    private readonly ComboBox _symbolOutline = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, AccessibleName = "Symbol selection outline" };
    private readonly ModernToggleSwitch _enterSymbols = new() { Text = "Double-click to enter symbol editing" };
    private readonly ModernToggleSwitch _corners = new() { Text = "Show group corner marks" };
    private readonly ModernToggleSwitch _label = new() { Text = "Show group selection label" };
    private readonly ModernNumericUpDown _width = new() { Minimum = 0.75m, Maximum = 3, Increment = 0.25m, DecimalPlaces = 2 };
    private readonly ModernNumericUpDown _tolerance = new() { Minimum = 4, Maximum = 20, Increment = 1, DecimalPlaces = 0 };

    public SelectionPreferencesPanel()
    {
        Dock = DockStyle.Fill;
        ColumnCount = 2;
        BackColor = Theme.Panel;
        Margin = Padding.Empty;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        Theme.StyleToolTip(_help);
        AddField("Black arrow", _blackArrow, SettingsPageLayout.ChoiceFieldWidth);
        AddField("White arrow", _whiteArrow, SettingsPageLayout.ChoiceFieldWidth);
        _symbolOutline.Items.AddRange([UiLocalization.T("Rectangular outline"), UiLocalization.T("Path outline")]);
        AddField("Symbol selection outline", _symbolOutline, SettingsPageLayout.ChoiceFieldWidth);
        AddField("Group outline width (px)", _width, SettingsPageLayout.NumericFieldWidth);
        AddField("Selection hit tolerance (px)", _tolerance, SettingsPageLayout.NumericFieldWidth);
        const string arrowHelp = "Selection stipples fills and strokes, including broken-apart images. Marquee and lasso cut raw fills. Intact images and groups stay whole. Path editing shows handles. Shared symbols require entering their editor.";
        SettingsPageLayout.SetHelp(_help, _blackArrow, arrowHelp);
        SettingsPageLayout.SetHelp(_help, _whiteArrow, arrowHelp);
        foreach (var toggle in new[] { _enterSymbols, _corners, _label })
        {
            var row = RowCount++;
            toggle.Dock = DockStyle.Fill;
            toggle.ForeColor = Theme.Text;
            toggle.AccessibleName = toggle.Text;
            toggle.Margin = new Padding(0, 6, 0, 6);
            RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            Controls.Add(toggle, 0, row);
            SetColumnSpan(toggle, 2);
        }
        var reset = new Button
        {
            Text = "Restore recommended selection settings", Anchor = AnchorStyles.Left,
            Size = new Size(280, Theme.ControlHeight), Margin = Padding.Empty
        };
        Theme.StyleStandardButton(reset);
        reset.Click += (_, _) => Bind(new SelectionArrowSettings());
        RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        Controls.Add(reset, 0, RowCount++);
        SetColumnSpan(reset, 2);
        Bind(new SelectionArrowSettings());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _help.Dispose();
        base.Dispose(disposing);
    }

    public SelectionArrowSettings SelectedSettings => new SelectionArrowSettings
    {
        BlackArrow = (SelectionArrowBehavior)_blackArrow.SelectedIndex,
        WhiteArrow = (SelectionArrowBehavior)_whiteArrow.SelectedIndex,
        SymbolSelectionUsesPaths = _symbolOutline.SelectedIndex == 1,
        DoubleClickEntersSymbols = _enterSymbols.Checked,
        ShowCornerMarks = _corners.Checked,
        ShowSelectionLabel = _label.Checked,
        OutlineWidth = (float)_width.Value,
        HitTolerancePixels = (int)_tolerance.Value
    }.Normalized();

    internal void Bind(SelectionArrowSettings settings)
    {
        settings = settings.Normalized();
        _blackArrow.SelectedIndex = (int)settings.BlackArrow;
        _whiteArrow.SelectedIndex = (int)settings.WhiteArrow;
        _symbolOutline.SelectedIndex = settings.SymbolSelectionUsesPaths ? 1 : 0;
        _enterSymbols.Checked = settings.DoubleClickEntersSymbols;
        _corners.Checked = settings.ShowCornerMarks;
        _label.Checked = settings.ShowSelectionLabel;
        _width.Value = (decimal)settings.OutlineWidth;
        _tolerance.Value = settings.HitTolerancePixels;
    }

    private static ComboBox CreateBehaviorSelector()
    {
        var selector = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        selector.Items.AddRange([UiLocalization.T("Fill / stroke selection"), UiLocalization.T("Path editing")]);
        return selector;
    }

    private void AddField(string caption, Control editor, int width)
    {
        var row = RowCount++;
        RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        if (editor is ModernNumericUpDown numeric) numeric.MouseWheelChangesValue = false;
        SettingsPageLayout.AddField(this, row, InspectorModuleStyle.CreateFieldLabel(caption), editor, width);
    }
}
