namespace VectorAnimationEngine;

internal sealed class DrawSnappingStrip : UserControl
{
    public const int PreferredStripWidth = 372;
    public const int CompactStripWidth = 212;
    /// <summary>Width used when the header folds every snapping control into one menu button.</summary>
    public const int OverflowStripWidth = 40;
    private readonly DrawSettings _settings;
    private readonly ToolTip _toolTip = new();
    private readonly SvgToggleButton _snap = Toggle("Snap", SvgIconKind.Snap);
    private readonly SvgToggleButton _snapGrid = Toggle("Grid snap", SvgIconKind.Grid);
    private readonly SvgToggleButton _snapObjects = Toggle("Object snap", SvgIconKind.Objects);
    private readonly SvgToggleButton _adhesion = Toggle("Tight fit", SvgIconKind.TightFit);
    private readonly SvgToggleButton _alignment = Toggle("Align", SvgIconKind.Align);
    private readonly SvgToggleButton _angleSnap = Toggle("Angle snap", SvgIconKind.Angle);
    private readonly ModernNumericUpDown _gridSize = new()
    {
        Minimum = 1,
        Maximum = 10000,
        DecimalPlaces = 0,
        Increment = 8,
        Width = 76,
        Suffix = "vu",
        UseSecondaryText = true,
        AccessibleName = "Grid vu"
    };
    private readonly ModernNumericUpDown _angleStep = new()
    {
        Minimum = 1,
        Maximum = 90,
        DecimalPlaces = 0,
        Increment = 1,
        Width = 68,
        Suffix = "°",
        UseSecondaryText = true,
        AccessibleName = "Angle snap degrees"
    };
    private readonly ModernNumericUpDown _menuGridSize = new()
    {
        Minimum = 1,
        Maximum = 10000,
        DecimalPlaces = 0,
        Increment = 8,
        Width = 120,
        Suffix = "vu",
        UseSecondaryText = true,
        AccessibleName = "Grid vu"
    };
    private readonly ModernNumericUpDown _menuAngleStep = new()
    {
        Minimum = 1,
        Maximum = 90,
        DecimalPlaces = 0,
        Increment = 1,
        Width = 120,
        Suffix = "°",
        UseSecondaryText = true,
        AccessibleName = "Angle snap degrees"
    };
    private bool _updating;
    private readonly AnimatedContextMenuStrip _snapOptions = new();
    private readonly SvgIconButton _overflowButton = new(SvgIconKind.Snap)
    {
        AccessibleName = "Snap",
        Visible = false
    };
    private bool _overflowMode;
    private UiLanguage? _helpLanguage;

    public DrawSnappingStrip(DrawSettings settings)
    {
        _settings = settings;
        Width = PreferredStripWidth;
        Height = 36;
        MinimumSize = new Size(0, 36);
        BackColor = Theme.Top;
        ForeColor = Theme.Text;
        Font = Theme.UiFont();
        AccessibleName = "Snap";
        AccessibleRole = AccessibleRole.ToolBar;
        TabStop = false;
        Theme.StyleToolTip(_toolTip);

        BuildUi();
        BuildSnapOptions();
        BuildOverflowButton();
        foreach (var control in new Control[] { _snap, _snapGrid, _snapObjects, _adhesion, _alignment, _angleSnap, _gridSize, _angleStep })
        {
            control.MouseEnter += (_, _) => RefreshHelp();
            control.Enter += (_, _) => RefreshHelp();
        }
        ReadSettings();
        _settings.Changed += HandleSettingsChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _settings.Changed -= HandleSettingsChanged;
            _toolTip.Dispose();
            _snapOptions.Dispose();
        }
        base.Dispose(disposing);
    }

    private void BuildOverflowButton()
    {
        Theme.StyleToolbarButton(_overflowButton);
        _overflowButton.Size = new Size(ScaleLogical(28), ScaleLogical(28));
        _overflowButton.TabIndex = 0;
        _overflowButton.Click += (_, _) =>
        {
            RefreshHelp();
            _snapOptions.Show(_overflowButton, new Point(0, _overflowButton.Height + 2));
        };
        _toolTip.SetToolTip(_overflowButton, UiLocalization.T("Snap"));
        Controls.Add(_overflowButton);
        PositionOverflowButton();
        Resize += (_, _) =>
        {
            if (_overflowMode) PositionOverflowButton();
        };
    }

    private void PositionOverflowButton()
    {
        _overflowButton.SetBounds(
            Math.Max(1, (ClientSize.Width - _overflowButton.Width) / 2),
            Math.Max(1, (ClientSize.Height - _overflowButton.Height) / 2),
            _overflowButton.Width,
            _overflowButton.Height);
    }

    public void SetCompact(bool compact)
    {
        _gridSize.Visible = !compact;
        _angleStep.Visible = !compact;
        foreach (var separator in Controls[0].Controls.OfType<Panel>())
            separator.Visible = !compact;
    }

    /// <summary>
    /// Folds the whole snapping bar into a single menu button when the header row has no room
    /// for the toggles. Every toggle and numeric value stays available in the menu.
    /// </summary>
    public void SetOverflowMode(bool overflow)
    {
        if (_overflowMode == overflow)
        {
            if (overflow) PositionOverflowButton();
            return;
        }

        _overflowMode = overflow;
        Controls[0].Visible = !overflow;
        _overflowButton.Visible = overflow;
        if (overflow)
        {
            PositionOverflowButton();
            _overflowButton.BringToFront();
        }
    }

    private void BuildUi()
    {
        var strip = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Top,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(6, 4, 6, 4),
            Margin = Padding.Empty
        };
        Controls.Add(strip);

        AddToggle(strip, _snap);
        AddToggle(strip, _snapGrid);
        AddToggle(strip, _snapObjects);
        AddToggle(strip, _adhesion);
        AddToggle(strip, _alignment);
        AddSeparator(strip);

        Theme.StyleNumeric(_gridSize);
        _gridSize.Height = 28;
        _gridSize.Margin = new Padding(0, 0, 4, 0);
        _gridSize.TabIndex = strip.Controls.Count;
        _gridSize.ValueChanged += (_, _) => UpdateSettings();
        _toolTip.SetToolTip(_gridSize, "Grid vu");
        strip.Controls.Add(_gridSize);

        AddToggle(strip, _angleSnap);
        Theme.StyleNumeric(_angleStep);
        _angleStep.Height = 28;
        _angleStep.Margin = Padding.Empty;
        _angleStep.TabIndex = strip.Controls.Count;
        _angleStep.ValueChanged += (_, _) => UpdateSettings();
        _toolTip.SetToolTip(_angleStep, "Angle snap degrees");
        strip.Controls.Add(_angleStep);
    }

    private void ReadSettings()
    {
        _updating = true;
        try
        {
            _snap.Checked = _settings.SnapEnabled;
            _snapGrid.Checked = _settings.SnapToGrid;
            _snapObjects.Checked = _settings.SnapToObjects;
            _adhesion.Checked = _settings.AdhesionEnabled;
            _alignment.Checked = _settings.AlignmentEnabled;
            _angleSnap.Checked = _settings.AngleSnapEnabled;
            _gridSize.Value = (decimal)_settings.GridSize;
            _angleStep.Value = (decimal)_settings.AngleSnapDegrees;
            if (_menuGridSize.Value != (decimal)_settings.GridSize)
                _menuGridSize.Value = (decimal)_settings.GridSize;
            if (_menuAngleStep.Value != (decimal)_settings.AngleSnapDegrees)
                _menuAngleStep.Value = (decimal)_settings.AngleSnapDegrees;
            RefreshHelp();
        }
        finally
        {
            _updating = false;
        }
    }

    private void UpdateSettings()
    {
        if (_updating) return;
        _settings.SnapEnabled = _snap.Checked;
        _settings.SnapToGrid = _snapGrid.Checked;
        _settings.SnapToObjects = _snapObjects.Checked;
        _settings.AdhesionEnabled = _adhesion.Checked;
        _settings.AlignmentEnabled = _alignment.Checked;
        _settings.AngleSnapEnabled = _angleSnap.Checked;
        _settings.GridSize = (float)_gridSize.Value;
        _settings.AngleSnapDegrees = (float)_angleStep.Value;
        _settings.NotifyChanged();
    }

    private void AddToggle(FlowLayoutPanel parent, SvgToggleButton toggle)
    {
        toggle.Width = 30;
        toggle.Height = 28;
        toggle.Margin = new Padding(0, 0, 3, 0);
        toggle.FlatAppearance.BorderSize = 0;
        toggle.TabIndex = parent.Controls.Count;
        toggle.CheckedChanged += (_, _) => UpdateSettings();
        _toolTip.SetToolTip(toggle, toggle.AccessibleName);
        parent.Controls.Add(toggle);
    }

    private static void AddSeparator(FlowLayoutPanel parent)
    {
        parent.Controls.Add(new Panel
        {
            Width = 1,
            Height = 18,
            BackColor = Theme.Border,
            Margin = new Padding(3, 5, 4, 5)
        });
    }

    private void HandleSettingsChanged(object? sender, EventArgs e) => ReadSettings();

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_helpLanguage != UiLocalization.CurrentLanguage) RefreshHelp();
    }

    private void RefreshHelp()
    {
        _helpLanguage = UiLocalization.CurrentLanguage;
        SetToggleHelp(_snap, "Enable or pause snapping. Your individual snap options are kept.", false);
        SetToggleHelp(_snapGrid, "Place points on the grid. Set the spacing with the vu field.", true);
        SetToggleHelp(_snapObjects, "Snap to nearby object points while drawing or moving.", true);
        SetToggleHelp(_adhesion, "Snap object edges together while moving. Right-click Snap for options.", true);
        SetToggleHelp(_alignment, "Use alignment guides while drawing.", true);
        SetToggleHelp(_angleSnap, "Constrain angles to the step in the degrees field.", true);
        SetHelp(_gridSize, UiLocalization.T("Grid spacing in vector units (vu). Smaller values give a finer grid."));
        SetHelp(_angleStep, UiLocalization.T("Angle step in degrees. For example, 15 gives 15, 30, 45 degrees."));
    }

    private void BuildSnapOptions()
    {
        _snap.ContextMenuStrip = _snapOptions;
        _adhesion.ContextMenuStrip = _snapOptions;
        _alignment.ContextMenuStrip = _snapOptions;
        // The overflow button hides the toggles, so the menu carries the full state as well.
        AddOption("Snap", () => _settings.SnapEnabled, value => _settings.SnapEnabled = value);
        AddOption("Grid snap", () => _settings.SnapToGrid, value => _settings.SnapToGrid = value);
        AddOption("Object snap", () => _settings.SnapToObjects, value => _settings.SnapToObjects = value);
        AddOption("Tight fit", () => _settings.AdhesionEnabled, value => _settings.AdhesionEnabled = value);
        AddOption("Align", () => _settings.AlignmentEnabled, value => _settings.AlignmentEnabled = value);
        AddOption("Angle snap", () => _settings.AngleSnapEnabled, value => _settings.AngleSnapEnabled = value);
        _snapOptions.Items.Add(new ToolStripSeparator());
        AddOption("Snap to ruler guides", () => _settings.SnapToGuides, value => _settings.SnapToGuides = value);
        AddOption("Snap to canvas edges and center", () => _settings.SnapToCanvas, value => _settings.SnapToCanvas = value);
        AddOption("Equal spacing guides", () => _settings.SnapToGaps, value => _settings.SnapToGaps = value);
        _snapOptions.Items.Add(new ToolStripSeparator());
        // The inline header keeps the toggles visible but the vu/degree editors only fit in
        // the full-width row. Mirror them here so the compact header loses no control.
        _snapOptions.Items.Add(BuildNumericRow("Grid vu", _menuGridSize,
            value => _settings.GridSize = value));
        _snapOptions.Items.Add(BuildNumericRow("Angle snap degrees", _menuAngleStep,
            value => _settings.AngleSnapDegrees = value));
        _snapOptions.Items.Add(new ToolStripSeparator());
        foreach (var pixels in new[] { 4, 8, 12, 16 })
        {
            var item = new ToolStripMenuItem($"{pixels} px");
            item.Click += (_, _) => { _settings.SnapTolerancePixels = pixels; _settings.NotifyChanged(); };
            _snapOptions.Opening += (_, _) => item.Checked = _settings.SnapTolerancePixels == pixels;
            _snapOptions.Items.Add(item);
        }
        _snapOptions.Opening += (_, _) => SyncMenuNumbers();
        UiLocalization.Watch(_snapOptions);

        void AddOption(string label, Func<bool> read, Action<bool> write)
        {
            var item = new ToolStripMenuItem(label);
            item.Click += (_, _) => { write(!read()); _settings.NotifyChanged(); };
            _snapOptions.Opening += (_, _) => item.Checked = read();
            _snapOptions.Items.Add(item);
        }
    }

    private ToolStripControlHost BuildNumericRow(string label, ModernNumericUpDown numeric, Action<float> write)
    {
        Theme.StyleNumeric(numeric);
        numeric.Height = ScaleLogical(28);
        numeric.Width = ScaleLogical(112);
        numeric.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            write((float)numeric.Value);
            _settings.NotifyChanged();
        };

        var row = new FlowLayoutPanel
        {
            AutoSize = false,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Panel,
            Margin = Padding.Empty,
            Padding = new Padding(ScaleLogical(6), ScaleLogical(2), ScaleLogical(6), ScaleLogical(2))
        };
        var caption = new Label
        {
            Text = label,
            AutoSize = true,
            ForeColor = Theme.SecondaryText,
            Font = Theme.UiFont(),
            Margin = new Padding(0, 0, ScaleLogical(8), 0),
            TextAlign = ContentAlignment.MiddleLeft
        };
        row.Controls.Add(caption);
        row.Controls.Add(numeric);
        UiLocalization.Watch(row);
        return new ToolStripControlHost(row)
        {
            AutoSize = false,
            Size = new Size(ScaleLogical(216), ScaleLogical(34)),
            Margin = Padding.Empty
        };
    }

    private void SyncMenuNumbers()
    {
        var previous = _updating;
        _updating = true;
        try
        {
            if (_menuGridSize.Value != (decimal)_settings.GridSize)
                _menuGridSize.Value = (decimal)_settings.GridSize;
            if (_menuAngleStep.Value != (decimal)_settings.AngleSnapDegrees)
                _menuAngleStep.Value = (decimal)_settings.AngleSnapDegrees;
        }
        finally
        {
            _updating = previous;
        }
    }

    private int ScaleLogical(int value) => value == 0
        ? 0
        : Math.Max(1, (int)Math.Round(value * DeviceDpi / 96f));

    private void SetToggleHelp(SvgToggleButton control, string purpose, bool requiresSnap)
    {
        var message = UiLocalization.T(purpose) + Environment.NewLine
            + UiLocalization.T(control.Checked ? "On" : "Off");
        if (requiresSnap && !_settings.SnapEnabled)
            message += Environment.NewLine + UiLocalization.T("Turn on Snap first to use this option.");
        SetHelp(control, message);
    }

    private void SetHelp(Control control, string description)
    {
        if (control.AccessibleDescription != description) control.AccessibleDescription = description;
        if (_toolTip.GetToolTip(control) != description) _toolTip.SetToolTip(control, description);
    }

    private static SvgToggleButton Toggle(string name, SvgIconKind icon) => new(icon, name)
    {
        IconOnly = true,
        ShowCheckedBackground = true,
        IconSize = 28,
        AutoSize = false
    };
}
