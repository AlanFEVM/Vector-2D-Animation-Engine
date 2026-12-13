namespace VectorAnimationEngine;

internal sealed class DrawSnappingStrip : UserControl
{
    internal const int LogicalHeight = 30;
    private const int ToggleWidth = 28;
    private const int GridSizeWidth = 72;
    private const int AngleStepWidth = 62;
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
        GroupedAppearance = true,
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
        GroupedAppearance = true,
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
    private readonly FlowLayoutPanel _strip = new();
    private readonly Panel _separator = new();
    private readonly AnimatedContextMenuStrip _snapOptions = new();
    private readonly SvgIconButton _overflowButton = new(SvgIconKind.Snap)
    {
        AccessibleName = "Snap",
        Visible = false
    };
    private UiLanguage? _helpLanguage;

    public DrawSnappingStrip(DrawSettings settings, MainForm? historyOwner = null)
    {
        _settings = settings;
        Height = LogicalHeight;
        DoubleBuffered = true;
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
        Width = LayoutHeaderControls(int.MaxValue);
        foreach (var grid in new[] { _gridSize, _menuGridSize })
            TrackSetting(grid, () => _settings.GridSize, value => _settings.GridSize = value);
        foreach (var angle in new[] { _angleStep, _menuAngleStep })
            TrackSetting(angle, () => _settings.AngleSnapDegrees, value => _settings.AngleSnapDegrees = value);
        foreach (var control in new Control[] { _snap, _snapGrid, _snapObjects, _adhesion, _alignment, _angleSnap, _gridSize, _angleStep })
        {
            control.MouseEnter += (_, _) => RefreshHelp();
            control.Enter += (_, _) => RefreshHelp();
        }
        ReadSettings();
        _settings.Changed += HandleSettingsChanged;

        void TrackSetting(ModernNumericUpDown editor, Func<float> read, Action<float> write)
        {
            if (historyOwner is null) return;
            editor.HistoryOwner = historyOwner;
            float initialValue = 0;
            editor.InteractionStarted += (_, _) => initialValue = read();
            editor.InteractionCompleted += (_, _) =>
            {
                var previous = initialValue;
                var current = read();
                if (previous != current)
                    historyOwner.RecordSnappingSettingEdit(() => Apply(previous), () => Apply(current));
            };

            void Apply(float value)
            {
                write(value);
                _settings.NotifyChanged();
            }
        }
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
    }

    public int LayoutHeaderControls(int availableWidth)
    {
        var side = ScaleLogical(ToggleWidth);
        var gap = ScaleLogical(4);
        var inset = ScaleLogical(6);
        var controlHeight = ScaleLogical(26);
        var top = Math.Max(0, (ClientSize.Height - controlHeight) / 2);
        var toggleWidth = 6 * (side + gap) + 2 * inset;
        var expandedWidth = toggleWidth + ScaleLogical(GridSizeWidth) + ScaleLogical(AngleStepWidth)
            + ScaleLogical(1) + 3 * gap;
        var expanded = availableWidth >= expandedWidth;
        var overflow = availableWidth < toggleWidth;
        var width = expanded ? expandedWidth : overflow ? side + 2 * inset : toggleWidth;

        _strip.SuspendLayout();
        try
        {
            Padding = new Padding(inset, top, inset, Math.Max(0, ClientSize.Height - top - controlHeight));
            foreach (var toggle in _strip.Controls.OfType<SvgToggleButton>())
            {
                toggle.Size = new Size(side, controlHeight);
                toggle.Margin = new Padding(0, 0, gap, 0);
            }
            _gridSize.MinimumSize = new Size(0, controlHeight);
            _gridSize.Size = new Size(ScaleLogical(GridSizeWidth), controlHeight);
            _gridSize.Margin = new Padding(0, 0, gap, 0);
            _angleStep.MinimumSize = new Size(0, controlHeight);
            _angleStep.Size = new Size(ScaleLogical(AngleStepWidth), controlHeight);
            _separator.Size = new Size(ScaleLogical(1), ScaleLogical(16));
            _separator.Margin = new Padding(gap, (controlHeight - _separator.Height) / 2, gap, 0);
            _gridSize.Visible = expanded;
            _angleStep.Visible = expanded;
            _separator.Visible = expanded;
        }
        finally { _strip.ResumeLayout(true); }
        _strip.Visible = !overflow;
        _overflowButton.SetBounds(inset, top, side, controlHeight);
        _overflowButton.Visible = overflow;
        return width;
    }

    private static Color GroupSurface => SystemInformation.HighContrast
        ? SystemColors.Control : Theme.Mix(Theme.Top, Theme.Text, 0.065f);

    private void BuildUi()
    {
        var strip = _strip;
        strip.Dock = DockStyle.Fill;
        strip.BackColor = GroupSurface;
        strip.WrapContents = false;
        strip.Margin = Padding.Empty;
        Controls.Add(strip);

        AddToggle(strip, _snap);
        AddToggle(strip, _snapGrid);
        AddToggle(strip, _snapObjects);
        AddToggle(strip, _adhesion);
        AddToggle(strip, _alignment);
        _separator.BackColor = Theme.Border;
        strip.Controls.Add(_separator);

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

    private void HandleSettingsChanged(object? sender, EventArgs e) => ReadSettings();

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var surface = GroupSurface;
        if (_strip.BackColor != surface) _strip.BackColor = surface;
        using var fill = new SolidBrush(surface);
        using var border = new Pen(SystemInformation.HighContrast ? SystemColors.ControlText : Theme.ControlOutline);
        Theme.PaintUiSurface(e.Graphics, fill, border, ClientRectangle);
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
        IconSize = 24,
        AutoSize = false
    };
}
