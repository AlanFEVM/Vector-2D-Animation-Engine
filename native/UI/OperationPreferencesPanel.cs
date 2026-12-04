namespace VectorAnimationEngine;

internal sealed class OperationPreferencesPanel : TableLayoutPanel
{
    private readonly Button _leftToolbar = new SegmentedButton { Text = "Left" };
    private readonly Button _topToolbar = new SegmentedButton { Text = "Top" };
    private readonly ModernNumericUpDown _imageAutoPlaceLimit = new()
    {
        Minimum = 0, Maximum = 1000, DecimalPlaces = 0, Increment = 1,
        MouseWheelChangesValue = false
    };
    public ToolbarPosition SelectedToolbarPosition { get; private set; }
    private readonly ToolTip _help = new();
    private readonly ModernToggleSwitch _freeTransformShiftProportional = new()
    {
        Text = "Use Shift for proportional scaling",
        Dock = DockStyle.Fill,
        AutoSize = false,
        Margin = Padding.Empty
    };

    public OperationPreferencesPanel(bool shiftProportional, ToolbarPosition toolbarPosition)
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Panel;
        Margin = Padding.Empty;
        ColumnCount = 2;
        RowCount = 3;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        for (var row = 0; row < RowCount; row++)
            RowStyles.Add(new RowStyle(SizeType.Percent, 100f / RowCount));
        Theme.StyleToolTip(_help);

        var toolbarRow = SettingsPageLayout.CreateChoiceField(_leftToolbar, _topToolbar);
        var toolbarLabel = InspectorModuleStyle.CreateFieldLabel("Toolbar position");
        Controls.Add(toolbarLabel, 0, 0);
        _leftToolbar.Click += (_, _) => SelectToolbarPosition(ToolbarPosition.Left);
        _topToolbar.Click += (_, _) => SelectToolbarPosition(ToolbarPosition.Top);
        SelectToolbarPosition(toolbarPosition);
        Controls.Add(toolbarRow, 1, 0);
        const string toolbarHelp = "Left: vertical toolbar. Top: horizontal toolbar with tool groups opening as a grid.";
        SettingsPageLayout.SetHelp(_help, toolbarLabel, toolbarHelp);
        SettingsPageLayout.SetHelp(_help, _leftToolbar, toolbarHelp);
        SettingsPageLayout.SetHelp(_help, _topToolbar, toolbarHelp);

        _freeTransformShiftProportional.Checked = shiftProportional;
        _freeTransformShiftProportional.AccessibleName = _freeTransformShiftProportional.Text;
        SettingsPageLayout.SetHelp(_help, _freeTransformShiftProportional,
            "On (default): scale freely; hold Shift to keep the aspect ratio. Off: scale proportionally; hold Shift to scale freely.");
        Controls.Add(_freeTransformShiftProportional, 0, 1);
        SetColumnSpan(_freeTransformShiftProportional, 2);

        var importLabel = InspectorModuleStyle.CreateFieldLabel("Image import auto-place limit");
        SettingsPageLayout.AddField(this, 2, importLabel, _imageAutoPlaceLimit, SettingsPageLayout.NumericFieldWidth);
        const string importHelp = "Batches above this number stay in the library. Drag selected assets onto the stage to place them. Set 0 to always import into the library only.";
        SettingsPageLayout.SetHelp(_help, importLabel, importHelp);
        _imageAutoPlaceLimit.AccessibleDescription = importHelp;
    }

    public bool FreeTransformShiftProportionalEnabled => _freeTransformShiftProportional.Checked;
    public int ImageImportAutoPlaceLimit
    {
        get => (int)_imageAutoPlaceLimit.Value;
        set => _imageAutoPlaceLimit.Value = Math.Clamp(value, 0, 1000);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _help.Dispose();
        base.Dispose(disposing);
    }

    private void SelectToolbarPosition(ToolbarPosition position)
    {
        SelectedToolbarPosition = position;
        Theme.StyleSegmentedButton(_leftToolbar, active: position == ToolbarPosition.Left);
        Theme.StyleSegmentedButton(_topToolbar, active: position == ToolbarPosition.Top);
    }
}
