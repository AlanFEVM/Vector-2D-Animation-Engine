using System.ComponentModel;

namespace VectorAnimationEngine;

internal enum WorkspaceView
{
    BasicDrawing,
    SceneEditor,
    Animation,

    /// <summary>Camera list, independent camera tracks and continuous scene timeline presentation.</summary>
    ShotDirector,
    PostProduction
}

internal enum WorkspaceTabPlacement
{
    Top,
    Left
}

internal sealed class WorkspaceViewChangedEventArgs : EventArgs
{
    public WorkspaceViewChangedEventArgs(WorkspaceView previousView, WorkspaceView selectedView)
    {
        PreviousView = previousView;
        SelectedView = selectedView;
    }

    public WorkspaceView PreviousView { get; }
    public WorkspaceView SelectedView { get; }
}

internal sealed class WorkspaceTabs : UserControl
{
    internal const int TopNavigationHeight = 34;
    private const int PreferredWorkspaceButtonWidth = 100;
    private const int MaximumWorkspaceButtonWidth = 168;
    private const int TabLabelHorizontalPadding = 12;
    private const int ExpandedGridControlsWidth = 144;
    private const int CompactGridControlsWidth = 40;
    private const int RulerButtonWidth = 28;
    private const int ExpandedGridBreakpoint = 450;

    private readonly FlowLayoutPanel _tabStrip = new();
    private readonly Dictionary<WorkspaceView, Button> _buttons = new();
    private readonly Dictionary<WorkspaceView, string> _buttonLabels = new();
    private readonly Dictionary<WorkspaceView, string> _buttonDescriptions = new();
    private readonly ToolTip _toolTip = new();
    private readonly TableLayoutPanel _gridControls = new();
    private readonly SvgIconButton _gridTypeButton = new(SvgIconKind.Grid)
    {
        IsHeaderAction = true,
        AccessibleName = "Grid type"
    };
    private readonly SvgIconButton _rulerButton = new(SvgIconKind.Ruler) { IsHeaderAction = true };
    private readonly AnimatedContextMenuStrip _gridTypeMenu = new();
    private readonly ToolStripMenuItem _cartesianGridItem = new("Cartesian Grid");
    private readonly ToolStripMenuItem _goldenSpiralGridItem = new("Golden Spiral");
    private readonly ToolStripMenuItem _polarGridItem = new("Polar Grid");
    private readonly ModernSlider _gridOpacity = new()
    {
        Minimum = 0,
        Maximum = 100,
        SmallChange = 1,
        LargeChange = 10,
        // The readout already carries the exact value; tick marks only add noise to a header slider.
        TickFrequency = 0,
        CompactWidth = true,
        Value = 10,
        AccessibleName = "World grid opacity"
    };
    private readonly ModernNumericUpDown _gridOpacityValue = new();
    private WorkspaceView _selectedView = WorkspaceView.BasicDrawing;
    private WorkspaceTabPlacement _placement = WorkspaceTabPlacement.Top;
    private WorldGridType _worldGridType;
    private bool _compactGridControls;
    private bool _showRulerButton;
    private bool _layingOutTabs;
    private UiLanguage? _accessibilityLanguage;
    private (UiLanguage Language, int Dpi, int Count, int Width) _tabMeasurement;

    public WorkspaceTabs()
    {
        SuspendLayout();
        _tabStrip.SuspendLayout();
        _gridControls.SuspendLayout();
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Top;
        Height = TopNavigationHeight;
        MinimumSize = new Size(48, TopNavigationHeight);
        TabStop = false;
        Theme.StyleToolTip(_toolTip);

        _tabStrip.Dock = DockStyle.Fill;
        _tabStrip.BackColor = Theme.Top;
        _tabStrip.Padding = new Padding(8, 3, 8, 3);
        _tabStrip.Margin = Padding.Empty;
        _tabStrip.WrapContents = false;
        _tabStrip.AutoScroll = false;
        _tabStrip.TabIndex = 0;
        _tabStrip.TabStop = false;
        _tabStrip.AccessibleName = "Workspace views";
        _tabStrip.AccessibleRole = AccessibleRole.PageTabList;
        _tabStrip.SizeChanged += (_, _) => LayoutButtons();
        Controls.Add(_tabStrip);

        _gridControls.Dock = DockStyle.Right;
        _gridControls.Width = ExpandedGridControlsWidth;
        _gridControls.BackColor = Theme.Top;
        _gridControls.ColumnCount = 5;
        _gridControls.RowCount = 1;
        _gridControls.Padding = new Padding(0, 3, 8, 3);
        _gridControls.Margin = Padding.Empty;
        _gridControls.TabIndex = 1;
        _gridControls.TabStop = false;
        _gridControls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        _gridControls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
        _gridControls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _gridControls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
        _gridControls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        _gridControls.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        Theme.StyleToolbarButton(_rulerButton);
        _rulerButton.Dock = DockStyle.Fill;
        _rulerButton.Margin = Padding.Empty;
        _rulerButton.Click += (_, _) => RulerMenuRequested?.Invoke(_rulerButton, EventArgs.Empty);
        _gridControls.Controls.Add(_rulerButton, 4, 0);

        Theme.StyleToolbarButton(_gridTypeButton);
        _gridTypeButton.Dock = DockStyle.Fill;
        _gridTypeButton.Margin = new Padding(1, 0, 1, 0);
        _gridTypeButton.TabIndex = 0;
        _gridTypeButton.Click += (_, _) =>
        {
            RefreshGridTypePresentation();
            DropDownToggle.Toggle(_gridTypeMenu,
                () => _gridTypeMenu.Show(_gridTypeButton, new Point(0, _gridTypeButton.Height + 2)));
        };

        _cartesianGridItem.Click += (_, _) => WorldGridType = VectorAnimationEngine.WorldGridType.Cartesian;
        _goldenSpiralGridItem.Click += (_, _) => WorldGridType = VectorAnimationEngine.WorldGridType.GoldenSpiral;
        _polarGridItem.Click += (_, _) => WorldGridType = VectorAnimationEngine.WorldGridType.Polar;
        _gridTypeMenu.Items.AddRange(new ToolStripItem[] { _cartesianGridItem, _polarGridItem, _goldenSpiralGridItem });
        _gridTypeMenu.Opening += (_, _) => RefreshGridTypePresentation();
        UiLocalization.Watch(_gridTypeMenu);
        _gridControls.Controls.Add(_gridTypeButton, 1, 0);

        _gridOpacity.Dock = DockStyle.Fill;
        _gridOpacity.Margin = new Padding(2, 0, 0, 0);
        _gridOpacity.TabIndex = 1;
        _gridOpacity.BindIntegerReadout(_gridOpacityValue, "World grid opacity value", "%");
        _gridOpacity.ValueChanged += (_, _) => WorldGridOpacityChanged?.Invoke(this, EventArgs.Empty);

        _gridControls.Controls.Add(_gridOpacity, 2, 0);

        _gridOpacityValue.Dock = DockStyle.Fill;
        _gridOpacityValue.Font = Theme.UiFont(9f);
        _gridOpacityValue.Margin = Padding.Empty;
        _gridOpacityValue.TabIndex = 2;
        _gridControls.Controls.Add(_gridOpacityValue, 3, 0);
        Controls.Add(_gridControls);

        AddWorkspaceButton(WorkspaceView.BasicDrawing, "Basic Drawing", "Start here: draw and edit a reusable symbol.");
        AddWorkspaceButton(WorkspaceView.SceneEditor, "Scene & Animation", "Arrange symbols in a scene, then animate them with keyframes.");
        AddWorkspaceButton(WorkspaceView.PostProduction, "Post", "Review camera tracks and edit scene audio.");

        RefreshGridTypePresentation();
        ApplyPlacement();
        RefreshButtons();
        ResumeLayout(performLayout: true);
        _tabStrip.ResumeLayout(performLayout: true);
        _gridControls.ResumeLayout(performLayout: true);
        UiLocalization.LanguageChanged += EnsureLocalizedAccessibility;
    }

    public event EventHandler<WorkspaceViewChangedEventArgs>? SelectedViewChanged;
    internal event Action<bool>? PostModeChanged;
    public event EventHandler? ShotPageRequested;
    public event EventHandler? WorldGridOpacityChanged;
    public event EventHandler? RulerMenuRequested;
    public event EventHandler? WorldGridTypeChanged;

    [DefaultValue(WorkspaceView.BasicDrawing)]
    public WorkspaceView SelectedView
    {
        // Post shares the scene editing context, including its stage and playhead.
        get => _selectedView == WorkspaceView.PostProduction ? WorkspaceView.SceneEditor : _selectedView;
        set => SelectView(value, raiseEvent: true);
    }

    [DefaultValue(WorkspaceTabPlacement.Top)]
    public WorkspaceTabPlacement Placement
    {
        get => _placement;
        set
        {
            if (_placement == value) return;
            _placement = value;
            ApplyPlacement();
            RefreshButtons();
            Invalidate();
        }
    }

    public IReadOnlyCollection<WorkspaceView> Views => _buttons.Keys;

    internal int PreferredNavigationWidth => _tabStrip.Padding.Horizontal
        + _buttons.Count * MeasureWorkspaceButtonWidth()
        + Math.Max(0, _buttons.Count - 1) * ScaleLogical(Theme.GapSm);

    internal bool NavigationInTitle => _tabStrip.Parent != this;

    internal bool PositionNavigation(Control? title, Rectangle bounds)
    {
        var host = title ?? this;
        var moved = _tabStrip.Parent != host;
        if (moved)
        {
            var focused = _buttons.Values.FirstOrDefault(button => button.Focused);
            _tabStrip.Dock = title is null ? DockStyle.Fill : DockStyle.None;
            _tabStrip.BackColor = host.BackColor;
            host.Controls.Add(_tabStrip);
            // Dock the grid controls before the returning strip fills the remaining space.
            if (title is null) _tabStrip.BringToFront();
            focused?.Focus();
        }
        if (title is not null) _tabStrip.Bounds = bounds;
        return moved;
    }

    internal int GridControlsWidth => _gridControls.Width;

    internal void SetRulerButtonVisible(bool visible)
    {
        if (_showRulerButton == visible) return;
        _showRulerButton = visible;
        UpdateResponsiveLayout(force: true);
    }

    [DefaultValue(10)]
    public int WorldGridOpacity
    {
        get => _gridOpacity.Value;
        set => _gridOpacity.Value = Math.Clamp(value, _gridOpacity.Minimum, _gridOpacity.Maximum);
    }

    [DefaultValue(VectorAnimationEngine.WorldGridType.Cartesian)]
    public WorldGridType WorldGridType
    {
        get => _worldGridType;
        set
        {
            var next = Enum.IsDefined(value) ? value : VectorAnimationEngine.WorldGridType.Cartesian;
            if (_worldGridType == next)
            {
                RefreshGridTypePresentation();
                return;
            }

            _worldGridType = next;
            RefreshGridTypePresentation();
            WorldGridTypeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SelectView(WorkspaceView view) => SelectView(view, raiseEvent: true);

    public bool TrySelectWorkspaceShortcut(Keys keyData)
    {
        var index = ShortcutProfiles.GetWorkspaceShortcutIndex(keyData);
        if (index < 0) return false;
        if (index == 2)
        {
            SelectView(WorkspaceView.ShotDirector);
            return true;
        }

        // Use visible workspace registration order, not enum values (Animation is a legacy alias).
        // Unassigned Ctrl+1..9 slots stay reserved for future workspace modules.
        if (index < _buttons.Count) SelectView(_buttons.Keys.ElementAt(index));
        return true;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateResponsiveLayout();
        LayoutButtons();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        MinimumSize = new Size(ScaleLogical(48), ScaleLogical(TopNavigationHeight));
        if (_placement == WorkspaceTabPlacement.Top) Height = ScaleLogical(TopNavigationHeight);
        ApplyPlacement();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        EnsureLocalizedAccessibility();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & Keys.Modifiers) == Keys.None
            && TryGetFocusedWorkspaceView(out var focusedView)
            && TrySelectWorkspaceFromKey(focusedView, keyData & Keys.KeyCode))
        {
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiLocalization.LanguageChanged -= EnsureLocalizedAccessibility;
            _gridTypeMenu.Dispose();
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        EnsureLocalizedAccessibility();
        if (_placement != WorkspaceTabPlacement.Left) return;
        using var pen = new Pen(SystemInformation.HighContrast ? SystemColors.ControlText : Theme.Border);
        e.Graphics.DrawLine(pen, Width - 1, 0, Width - 1, Height);
    }

    private void AddWorkspaceButton(WorkspaceView view, string text, string tip)
    {
        var button = new SegmentedButton
        {
            BoldText = true,
            Text = text,
            Height = Theme.ControlHeightCompact,
            Width = PreferredWorkspaceButtonWidth,
            Margin = new Padding(0, 0, Theme.GapXs, 0),
            Tag = view,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoEllipsis = true,
            // Localized captions such as "Scene & Animation" must not be read as mnemonics.
            UseMnemonic = false,
            AccessibleName = text,
            AccessibleDescription = tip,
            AccessibleRole = AccessibleRole.PageTab,
            TabIndex = _buttons.Count
        };
        Theme.StyleSegmentedButton(button);
        button.Click += (_, _) => SelectView(view, raiseEvent: true);
        button.PreviewKeyDown += (_, e) =>
        {
            if (NavigationInTitle && e.Modifiers == Keys.None && e.KeyCode is Keys.Left or Keys.Right or Keys.Home or Keys.End)
                e.IsInputKey = true;
        };
        button.KeyDown += HandleWorkspaceButtonKeyDown;
        button.MouseEnter += (_, _) => EnsureLocalizedAccessibility();
        _toolTip.SetToolTip(button, tip);
        _buttons[view] = button;
        _buttonLabels[view] = text;
        _buttonDescriptions[view] = tip;
        _tabStrip.Controls.Add(button);
    }

    private void SelectView(WorkspaceView view, bool raiseEvent)
    {
        var openShots = view == WorkspaceView.ShotDirector;
        view = NormalizeWorkspaceView(view);
        if (!_buttons.ContainsKey(view)) return;
        if (_selectedView == view)
        {
            RefreshButtons();
            if (openShots && raiseEvent) ShotPageRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        var previous = _selectedView;
        _selectedView = view;
        _gridControls.Visible = view != WorkspaceView.PostProduction;
        RefreshButtons();
        var previousContext = previous == WorkspaceView.PostProduction ? WorkspaceView.SceneEditor : previous;
        if (raiseEvent && previous == WorkspaceView.PostProduction) PostModeChanged?.Invoke(false);
        if (raiseEvent && previousContext != SelectedView)
            SelectedViewChanged?.Invoke(this, new WorkspaceViewChangedEventArgs(previousContext, SelectedView));
        if (raiseEvent && view == WorkspaceView.PostProduction) PostModeChanged?.Invoke(true);
        if (openShots && raiseEvent) ShotPageRequested?.Invoke(this, EventArgs.Empty);
    }

    private static WorkspaceView NormalizeWorkspaceView(WorkspaceView view)
    {
        return view is WorkspaceView.Animation or WorkspaceView.ShotDirector ? WorkspaceView.SceneEditor : view;
    }

    private void ApplyPlacement()
    {
        _tabStrip.FlowDirection = _placement == WorkspaceTabPlacement.Top
            ? FlowDirection.LeftToRight
            : FlowDirection.TopDown;
        _tabStrip.Padding = _placement == WorkspaceTabPlacement.Top
            ? ScalePadding(8, 3, 8, 3)
            : ScalePadding(6, 8, 6, 8);
        _gridControls.Dock = _placement == WorkspaceTabPlacement.Top
            ? DockStyle.Right
            : DockStyle.Bottom;
        _gridControls.Height = ScaleLogical(TopNavigationHeight);
        UpdateResponsiveLayout(force: true);
        LayoutButtons();
    }

    private void LayoutButtons()
    {
        if (_buttons.Count == 0 || _layingOutTabs) return;

        _layingOutTabs = true;
        try
        {
            var horizontal = _placement == WorkspaceTabPlacement.Top;
            var gap = ScaleLogical(horizontal ? Theme.GapSm : Theme.GapXs);
            var size = _tabStrip.ClientSize;
            var padding = _tabStrip.Padding;
            var top = 0;
            Size buttonSize;
            if (horizontal)
            {
                var room = size.Width - padding.Horizontal - gap * (_buttons.Count - 1);
                var width = Math.Max(1, Math.Min(MeasureWorkspaceButtonWidth(), room / _buttons.Count));
                var height = Math.Clamp(size.Height - padding.Vertical, 0, ScaleLogical(Theme.ControlHeightCompact));
                top = Math.Max(0, (size.Height - height) / 2 - padding.Top);
                buttonSize = new Size(width, height);
            }
            else
            {
                buttonSize = new Size(Math.Max(ScaleLogical(36), ClientSize.Width - padding.Horizontal),
                    ScaleLogical(Theme.ControlHeight));
            }

            _tabStrip.SuspendLayout();
            try
            {
                var remaining = _buttons.Count;
                foreach (var button in _buttons.Values)
                {
                    var trailing = --remaining == 0 ? 0 : gap;
                    button.Size = buttonSize;
                    button.Margin = horizontal ? new Padding(0, top, trailing, 0) : new Padding(0, 0, 0, trailing);
                }
            }
            finally { _tabStrip.ResumeLayout(performLayout: true); }
        }
        finally
        {
            _layingOutTabs = false;
        }
    }

    /// <summary>
    /// Tabs size to their localized label so a longer English caption is not truncated,
    /// while both tabs stay the same width so the pair reads as one segmented control.
    /// </summary>
    private int MeasureWorkspaceButtonWidth()
    {
        // The title and the workspace independently query the same fixed set of captions.
        var language = UiLocalization.CurrentLanguage;
        if (_tabMeasurement.Language == language && _tabMeasurement.Dpi == DeviceDpi
            && _tabMeasurement.Count == _buttonLabels.Count)
            return _tabMeasurement.Width;

        using var font = Theme.UiFont(9.5f, FontStyle.Bold);
        var widest = 0;
        foreach (var label in _buttonLabels.Values)
        {
            var text = UiLocalization.T(label);
            var size = TextRenderer.MeasureText(
                text,
                font,
                Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            widest = Math.Max(widest, size.Width);
        }

        var preferred = widest + ScaleLogical(TabLabelHorizontalPadding * 2);
        var width = Math.Clamp(
            preferred,
            ScaleLogical(PreferredWorkspaceButtonWidth),
            ScaleLogical(MaximumWorkspaceButtonWidth));
        _tabMeasurement = (language, DeviceDpi, _buttonLabels.Count, width);
        return width;
    }

    private void RefreshButtons()
    {
        foreach (var (view, button) in _buttons)
        {
            var selected = view == _selectedView;
            Theme.StyleSegmentedButton(button, selected);
            button.TabStop = selected;
        }

        RefreshAccessibility();
    }

    private void RefreshGridTypePresentation()
    {
        _cartesianGridItem.Checked = _worldGridType == VectorAnimationEngine.WorldGridType.Cartesian;
        _goldenSpiralGridItem.Checked = _worldGridType == VectorAnimationEngine.WorldGridType.GoldenSpiral;
        _polarGridItem.Checked = _worldGridType == VectorAnimationEngine.WorldGridType.Polar;
        _gridTypeButton.Icon = _worldGridType switch
        {
            VectorAnimationEngine.WorldGridType.GoldenSpiral => SvgIconKind.GoldenSpiral,
            VectorAnimationEngine.WorldGridType.Polar => SvgIconKind.PolarGrid,
            _ => SvgIconKind.Grid
        };
        RefreshAccessibility();
        _gridTypeButton.Invalidate();
    }

    private void UpdateResponsiveLayout(bool force = false)
    {
        if (_gridControls.ColumnStyles.Count < 5) return;

        var compact = _placement == WorkspaceTabPlacement.Left || ClientSize.Width < ScaleLogical(ExpandedGridBreakpoint);
        if (!force && _compactGridControls == compact) return;

        _compactGridControls = compact;
        _gridControls.SuspendLayout();
        var rulerWidth = _showRulerButton ? RulerButtonWidth : 0;
        _rulerButton.Visible = _showRulerButton;
        SetGridColumn(4, SizeType.Absolute, ScaleLogical(rulerWidth));
        _gridOpacity.Visible = !compact;
        _gridOpacityValue.Visible = !compact;
        if (_placement == WorkspaceTabPlacement.Left)
        {
            _gridControls.Padding = ScalePadding(6, 5, 6, 5);
            SetGridColumn(0, SizeType.Percent, 50);
            SetGridColumn(1, SizeType.Absolute, ScaleLogical(Theme.ControlHeightCompact));
            SetGridColumn(2, SizeType.Percent, 50);
            SetGridColumn(3, SizeType.Absolute, 0);
            _gridTypeButton.Margin = Padding.Empty;
        }
        else if (compact)
        {
            _gridControls.Width = ScaleLogical(CompactGridControlsWidth + rulerWidth);
            _gridControls.Padding = ScalePadding(4, 3, 8, 3);
            SetGridColumn(0, SizeType.Absolute, 0);
            SetGridColumn(1, SizeType.Percent, 100);
            SetGridColumn(2, SizeType.Absolute, 0);
            SetGridColumn(3, SizeType.Absolute, 0);
            _gridTypeButton.Margin = Padding.Empty;
        }
        else
        {
            _gridControls.Width = ScaleLogical(ExpandedGridControlsWidth + rulerWidth);
            _gridControls.Padding = ScalePadding(0, 3, 8, 3);
            SetGridColumn(0, SizeType.Absolute, 0);
            SetGridColumn(1, SizeType.Absolute, ScaleLogical(28));
            SetGridColumn(2, SizeType.Percent, 100);
            SetGridColumn(3, SizeType.Absolute, ScaleLogical(48));
            _gridTypeButton.Margin = ScalePadding(1, 0, 1, 0);
        }

        _gridControls.ResumeLayout(performLayout: true);
    }

    private void SetGridColumn(int index, SizeType sizeType, float width)
    {
        _gridControls.ColumnStyles[index].SizeType = sizeType;
        _gridControls.ColumnStyles[index].Width = width;
    }

    private int ScaleLogical(int value) => value == 0
        ? 0
        : Math.Max(1, (int)Math.Round(value * DeviceDpi / 96f));

    private Padding ScalePadding(int left, int top, int right, int bottom) => new(
        ScaleLogical(left),
        ScaleLogical(top),
        ScaleLogical(right),
        ScaleLogical(bottom));

    private void HandleWorkspaceButtonKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Button { Tag: WorkspaceView current }) return;
        if (!TrySelectWorkspaceFromKey(current, e.KeyCode)) return;

        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private bool TrySelectWorkspaceFromKey(WorkspaceView current, Keys keyCode)
    {
        var views = _buttons.Keys.ToArray();
        var currentIndex = Array.IndexOf(views, current);
        if (currentIndex < 0) return false;

        var targetIndex = keyCode switch
        {
            Keys.Home => 0,
            Keys.End => views.Length - 1,
            Keys.Left when _placement == WorkspaceTabPlacement.Top => (currentIndex - 1 + views.Length) % views.Length,
            Keys.Right when _placement == WorkspaceTabPlacement.Top => (currentIndex + 1) % views.Length,
            Keys.Up when _placement == WorkspaceTabPlacement.Left => (currentIndex - 1 + views.Length) % views.Length,
            Keys.Down when _placement == WorkspaceTabPlacement.Left => (currentIndex + 1) % views.Length,
            _ => -1
        };
        if (targetIndex < 0) return false;

        var target = views[targetIndex];
        SelectView(target, raiseEvent: true);
        _buttons[target].Focus();
        return true;
    }

    private bool TryGetFocusedWorkspaceView(out WorkspaceView view)
    {
        foreach (var (candidate, button) in _buttons)
        {
            if (!button.Focused) continue;
            view = candidate;
            return true;
        }

        view = default;
        return false;
    }

    private void EnsureLocalizedAccessibility()
    {
        if (_accessibilityLanguage == UiLocalization.CurrentLanguage) return;
        RefreshAccessibility();
        // A translated caption has a different width; keep the measured tab pair in sync.
        LayoutButtons();
        PerformLayout();
        Invalidate();
    }

    private void RefreshAccessibility()
    {
        _accessibilityLanguage = UiLocalization.CurrentLanguage;
        var shortcutIndex = 1;
        foreach (var (view, button) in _buttons)
        {
            button.AccessibleName = UiLocalization.T(_buttonLabels[view]);
            var description = UiLocalization.T(_buttonDescriptions[view]);
            if (view != WorkspaceView.PostProduction) description += Environment.NewLine + "Ctrl+" + shortcutIndex++;
            button.AccessibleDescription = view == _selectedView
                ? $"{UiLocalization.T("Selected: ")}{description}"
                : description;
            SetTip(button, button.AccessibleDescription);
        }

        var gridType = _worldGridType switch
        {
            VectorAnimationEngine.WorldGridType.GoldenSpiral => "Golden Spiral",
            VectorAnimationEngine.WorldGridType.Polar => "Polar Grid",
            _ => "Cartesian Grid"
        };
        _gridTypeButton.AccessibleName = UiLocalization.T("Grid type");
        _gridTypeButton.AccessibleDescription = $"{UiLocalization.T("Grid type")}: {UiLocalization.T(gridType)}";
        SetTip(_gridTypeButton, _gridTypeButton.AccessibleDescription);
        _rulerButton.AccessibleName = UiLocalization.T("Rulers");
        SetTip(_rulerButton, _rulerButton.AccessibleName);
        SetTip(_gridOpacity, UiLocalization.T("World grid opacity"));

        void SetTip(Control control, string? text)
        {
            if (_toolTip.GetToolTip(control) != text) _toolTip.SetToolTip(control, text);
        }
    }
}
