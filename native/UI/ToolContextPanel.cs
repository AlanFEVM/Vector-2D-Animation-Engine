namespace VectorAnimationEngine;

internal enum ToolOptionKind
{
    StrokeWidth, EraseStroke, EraseFill, Snap, Grid, Objects, Angle, AngleStep
}

internal sealed class ToolContextPanel : UserControl
{
    private readonly Label _title = new();
    private readonly Label _description = new() { AutoEllipsis = true, UseMnemonic = false };
    private readonly Label _unavailable = new() { AutoEllipsis = true, UseMnemonic = false };
    private readonly ColorTargetButton _fillSwatch = new("Fill");
    private readonly ColorTargetButton _strokeSwatch = new("Stroke") { OutlineSwatch = true };
    private readonly Dictionary<ToolOptionKind, (Label Caption, Control Editor)> _options = [];
    private readonly Button _related = new();
    private readonly Button _zoomIn = new() { Text = "+", AccessibleName = "Zoom In" };
    private readonly Button _zoomOut = new() { Text = "−", AccessibleName = "Zoom Out" };
    private readonly Button _blackArrow = new SegmentedButton { Text = "Black Arrow", AccessibleName = "Black Arrow" };
    private readonly Button _whiteArrow = new SegmentedButton { Text = "White Arrow", AccessibleName = "White Arrow" };
    private readonly FlowLayoutPanel _extensionTools = new()
    {
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = false,
        Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Theme.Panel, AccessibleName = "Extension tools"
    };
    private Control? _extensionContent;
    private ToolMode[] _extensionToolModes = [];
    private ToolMode _extensionActive;
    private int _extensionContentHeight;
    private bool _extensionVisible;
    private readonly ToolTip _toolTip = new();
    private ToolMode _tool;
    private SvgIconKind _icon;
    private bool _available;
    private bool _updating;
    private bool _numericInteracting;
    private bool _ready;

    public ToolContextPanel()
    {
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = Theme.UiFont();
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = "Tool Settings";
        AccessibleRole = AccessibleRole.Pane;
        InspectorModuleStyle.StylePageTitle(_title);
        _description.Font = _unavailable.Font = Theme.UiFont();
        _description.ForeColor = _unavailable.ForeColor = Theme.PanelSecondaryText;
        _unavailable.Text = "This tool is not available in the current editing context.";
        Controls.AddRange([_title, _description, _unavailable, _related, _zoomIn, _zoomOut]);
        Controls.AddRange([_fillSwatch, _strokeSwatch]);
        _fillSwatch.Click += (_, _) => PaintColorRequested?.Invoke(false, _fillSwatch);
        _strokeSwatch.Click += (_, _) => PaintColorRequested?.Invoke(true, _strokeSwatch);
        Controls.AddRange([_blackArrow, _whiteArrow]);
        Controls.Add(_extensionTools);
        _blackArrow.Click += (_, _) => SelectionArrowRequested?.Invoke(ToolMode.ObjectSelect);
        _whiteArrow.Click += (_, _) => SelectionArrowRequested?.Invoke(ToolMode.Select);
        foreach (var (kind, caption) in new[]
        {
            (ToolOptionKind.StrokeWidth, "Width"),
            (ToolOptionKind.EraseStroke, "Erase stroke geometry"),
            (ToolOptionKind.EraseFill, "Erase fill geometry"),
            (ToolOptionKind.Snap, "Snapping"), (ToolOptionKind.Grid, "Snap to grid"),
            (ToolOptionKind.Objects, "Snap to objects"), (ToolOptionKind.Angle, "Angle snap"),
            (ToolOptionKind.AngleStep, "Angle step")
        })
        {
            var label = InspectorModuleStyle.CreateFieldLabel(caption);
            Control editor;
            if (kind is ToolOptionKind.AngleStep or ToolOptionKind.StrokeWidth)
            {
                var strokeWidthOption = kind == ToolOptionKind.StrokeWidth;
                var numeric = new ModernNumericUpDown
                {
                    Minimum = strokeWidthOption ? MaterialEditorPanel.MinimumStrokeWidth : 0.1m,
                    Maximum = strokeWidthOption ? MaterialEditorPanel.MaximumStrokeWidth : 90m,
                    DecimalPlaces = 1,
                    Increment = strokeWidthOption ? 0.5m : 1m,
                    Suffix = strokeWidthOption ? UiLocalization.T("pt") : "°",
                    ShowSuffix = true,
                    AccessibleName = caption
                };
                InspectorModuleStyle.StyleField(numeric);
                numeric.InteractionStarted += (_, _) => _numericInteracting = true;
                numeric.InteractionCanceled += (_, _) => _numericInteracting = false;
                numeric.InteractionCompleted += (_, interaction) =>
                {
                    _numericInteracting = false;
                    if (interaction.Changed && !_updating) OptionChanged?.Invoke(kind, numeric.Value);
                };
                numeric.ValueChanged += (_, _) =>
                {
                    if (!_updating && !_numericInteracting) OptionChanged?.Invoke(kind, numeric.Value);
                };
                editor = numeric;
            }
            else
            {
                var toggle = new ModernToggleSwitch { AutoSize = false, AccessibleName = caption };
                toggle.CheckedChanged += (_, _) =>
                {
                    if (!_updating) OptionChanged?.Invoke(kind, toggle.Checked ? 1m : 0m);
                };
                editor = toggle;
            }
            _options.Add(kind, (label, editor));
            Controls.AddRange([label, editor]);
        }
        foreach (var button in new[] { _related, _zoomIn, _zoomOut }) Theme.StyleStandardButton(button);
        _related.Click += (_, _) => RelatedPageRequested?.Invoke(this, EventArgs.Empty);
        _zoomIn.Click += (_, _) => ZoomRequested?.Invoke(1.25f);
        _zoomOut.Click += (_, _) => ZoomRequested?.Invoke(0.8f);
        Theme.StyleToolTip(_toolTip);
        _ready = true;
    }

    public event Action<ToolOptionKind, decimal>? OptionChanged;
    public event Action<bool, Control>? PaintColorRequested;
    public event EventHandler? RelatedPageRequested;
    public event Action<float>? ZoomRequested;
    public event Action<ToolMode>? SelectionArrowRequested;
    internal event Action<ToolMode>? ExtensionToolRequested;

    // Extension-owned tools plug into this page instead of adding a second tool state: the panel
    // only shows the switcher and whatever option content the extension hands over.
    internal void SetExtensionTools(bool visible, IReadOnlyList<(ToolMode Tool, string Name)> tools, ToolMode active,
        Control? content, int contentHeightLogical)
    {
        _extensionVisible = visible && tools.Count != 0;
        _extensionActive = active;
        _extensionContentHeight = contentHeightLogical;
        if (!_extensionToolModes.SequenceEqual(tools.Select(item => item.Tool)))
        {
            _extensionToolModes = tools.Select(item => item.Tool).ToArray();
            _extensionTools.Controls.Clear();
            foreach (var (tool, name) in tools)
            {
                var button = new SvgIconButton(MainForm.ToolIconKindFor(tool))
                {
                    Width = ScaleMetric(32), Height = ScaleMetric(32), Margin = new Padding(0, 0, ScaleMetric(4), 0),
                    Tag = tool, AccessibleName = UiLocalization.T(name)
                };
                Theme.StyleButton(button);
                _toolTip.SetToolTip(button, UiLocalization.T(name));
                button.Click += (_, _) => ExtensionToolRequested?.Invoke(tool);
                _extensionTools.Controls.Add(button);
            }
        }
        if (!ReferenceEquals(_extensionContent, content))
        {
            if (_extensionContent is not null && Controls.Contains(_extensionContent)) Controls.Remove(_extensionContent);
            _extensionContent = content;
            if (content is not null) Controls.Add(content);
        }
        if (_extensionContent is not null) _extensionContent.Enabled = _available;
        PerformLayout();
        Invalidate();
    }

    internal static bool UsesDrawingOptions(ToolMode tool) => tool is ToolMode.Rectangle or ToolMode.Ellipse
        or ToolMode.Triangle or ToolMode.Polygon or ToolMode.Star or ToolMode.Line or ToolMode.Pen or ToolMode.SimplePen;

    internal static bool UsesObjectPage(ToolMode tool) => tool is ToolMode.ObjectSelect or ToolMode.Select or ToolMode.PolygonLasso
        or ToolMode.FreehandLasso or ToolMode.Transform or ToolMode.Transform3D or ToolMode.Distort;

    internal static bool ShowsFillSwatch(ToolMode tool) => MainForm.IsShapeTool(tool)
        || tool is ToolMode.Brush or ToolMode.PressureBrush or ToolMode.MixingBrush or ToolMode.Text;

    internal static bool ShowsStrokeSwatch(ToolMode tool) => MainForm.IsShapeTool(tool)
        || tool is ToolMode.Line or ToolMode.Pen or ToolMode.SimplePen or ToolMode.Pencil;

    internal static bool SupportsSwatchGradients(ToolMode tool, bool strokeTarget) => strokeTarget
        ? tool == ToolMode.Line
        : MainForm.IsShapeTool(tool) || tool is ToolMode.Brush or ToolMode.PressureBrush;

    public void SetPaintPreview(MaterialEditorPanel.PaintState paint)
    {
        _fillSwatch.SwatchColor = paint.Fill;
        _strokeSwatch.SwatchColor = paint.Stroke;
        _fillSwatch.SetGradientPreview(SupportsSwatchGradients(_tool, false) ? paint.FillKind : GradientKind.Solid, paint.FillStops);
        _strokeSwatch.SetGradientPreview(SupportsSwatchGradients(_tool, true) ? paint.StrokeKind : GradientKind.Solid, paint.StrokeStops);
    }

    public void SetContext(ToolMode tool, string title, SvgIconKind icon, bool available, DrawSettings settings,
        SelectionArrowBehavior? arrowBehavior = null, float strokeWidth = 0)
    {
        var layoutChanged = _tool != tool || _available != available || Height == 0;
        _tool = tool;
        _icon = icon;
        _available = available;
        Theme.StyleSegmentedButton(_blackArrow, tool == ToolMode.ObjectSelect);
        Theme.StyleSegmentedButton(_whiteArrow, tool == ToolMode.Select);
        var description = UiLocalization.T(MainForm.IsSelectionArrow(tool) && arrowBehavior is { } behavior
            ? behavior == SelectionArrowBehavior.Object
                ? "Select fills or strokes independently; groups stay whole. Preferences: Settings > Selection and editing."
                : "Edit paths and geometry. Preferences: Settings > Selection and editing."
            : Description(tool));
        if (_title.Text != title) _title.Text = title;
        if (_description.Text != description) _description.Text = description;
        _toolTip.SetToolTip(_description, description);
        _description.AccessibleDescription = description;
        _related.Text = UiLocalization.T(UsesObjectPage(tool) ? "Object Properties" : "Appearance");
        _related.AccessibleName = _related.Text;
        _fillSwatch.AccessibleName = UiLocalization.T("Edit fill color");
        _strokeSwatch.AccessibleName = UiLocalization.T("Edit stroke color");
        _updating = true;
        try
        {
            foreach (var (kind, row) in _options)
            {
                if (row.Editor is ModernToggleSwitch toggle)
                {
                    var value = kind switch
                    {
                        ToolOptionKind.EraseStroke => settings.EraseLines,
                        ToolOptionKind.EraseFill => settings.EraseFills,
                        ToolOptionKind.Snap => settings.SnapEnabled,
                        ToolOptionKind.Grid => settings.SnapToGrid,
                        ToolOptionKind.Objects => settings.SnapToObjects,
                        ToolOptionKind.Angle => settings.AngleSnapEnabled,
                        _ => false
                    };
                    if (toggle.Checked != value) toggle.Checked = value;
                }
                else if (!_numericInteracting && row.Editor is ModernNumericUpDown numeric)
                {
                    var value = kind == ToolOptionKind.StrokeWidth
                        ? (decimal)strokeWidth
                        : (decimal)settings.AngleSnapDegrees;
                    if (numeric.Value != value) numeric.Value = value;
                }
                row.Editor.Enabled = available && (kind switch
                {
                    ToolOptionKind.Grid or ToolOptionKind.Objects or ToolOptionKind.Angle => settings.SnapEnabled,
                    ToolOptionKind.AngleStep => settings.SnapEnabled && settings.AngleSnapEnabled,
                    _ => true
                });
            }
        }
        finally { _updating = false; }
        if (layoutChanged) PerformLayout();
        Invalidate();
    }

    private bool Shows(ToolOptionKind kind) => kind switch
    {
        ToolOptionKind.StrokeWidth => MainForm.IsShapeTool(_tool) || _tool == ToolMode.Line,
        ToolOptionKind.EraseStroke or ToolOptionKind.EraseFill => _tool == ToolMode.Eraser,
        ToolOptionKind.Angle or ToolOptionKind.AngleStep => _tool is ToolMode.Line or ToolMode.Pen or ToolMode.SimplePen,
        _ => UsesDrawingOptions(_tool)
    };

    protected override void OnLayout(LayoutEventArgs eventArgs)
    {
        base.OnLayout(eventArgs);
        if (!_ready) return;
        var inset = ScaleMetric(16);
        var width = Math.Max(1, Width - inset * 2);
        var split = (int)Math.Floor(width * 0.48f);
        _title.SetBounds(inset + ScaleMetric(24), ScaleMetric(16), Math.Max(1, width - ScaleMetric(24)), ScaleMetric(28));
        var shape = MainForm.IsShapeTool(_tool);
        _description.SetBounds(inset, ScaleMetric(66), width, ScaleMetric(shape ? 36 : 64));
        var top = shape ? 110 : 142;
        _blackArrow.Visible = _whiteArrow.Visible = MainForm.IsSelectionArrow(_tool);
        _blackArrow.Enabled = _whiteArrow.Enabled = _available;
        if (MainForm.IsSelectionArrow(_tool))
        {
            _blackArrow.SetBounds(inset, ScaleMetric(top), Math.Max(1, (width - ScaleMetric(6)) / 2), ScaleMetric(32));
            _whiteArrow.SetBounds(inset + (width + ScaleMetric(6)) / 2, ScaleMetric(top), Math.Max(1, (width - ScaleMetric(6)) / 2), ScaleMetric(32));
            top += 42;
        }
        _unavailable.Visible = !_available;
        _unavailable.SetBounds(inset, ScaleMetric(top), width, ScaleMetric(52));
        if (!_available) top += 60;
        var tabIndex = 0;
        var showFill = ShowsFillSwatch(_tool);
        var showStroke = ShowsStrokeSwatch(_tool);
        _fillSwatch.Visible = showFill;
        _strokeSwatch.Visible = showStroke;
        _fillSwatch.Enabled = _strokeSwatch.Enabled = _available;
        if (showFill || showStroke)
        {
            var gap = ScaleMetric(8);
            var fillWidth = showStroke ? Math.Max(1, (width - gap) / 2) : width;
            var rowHeight = ScaleMetric(Theme.ControlHeight);
            if (showFill)
            {
                _fillSwatch.SetBounds(inset, ScaleMetric(top), fillWidth, rowHeight);
                _fillSwatch.TabIndex = tabIndex++;
            }
            if (showStroke)
            {
                var strokeOffset = showFill ? fillWidth + gap : 0;
                _strokeSwatch.SetBounds(inset + strokeOffset, ScaleMetric(top), Math.Max(1, width - strokeOffset), rowHeight);
                _strokeSwatch.TabIndex = tabIndex++;
            }
            top += Theme.ControlHeight + 8;
        }
        if (MainForm.IsSelectionArrow(_tool))
        {
            _blackArrow.TabIndex = tabIndex++;
            _whiteArrow.TabIndex = tabIndex++;
        }
        foreach (var (kind, row) in _options)
        {
            row.Caption.Dock = DockStyle.None;
            row.Caption.Visible = row.Editor.Visible = Shows(kind);
            row.Editor.TabIndex = tabIndex++;
            if (!Shows(kind)) continue;
            row.Caption.SetBounds(inset, ScaleMetric(top), Math.Max(1, split - ScaleMetric(8)), ScaleMetric(32));
            row.Editor.SetBounds(inset + split, ScaleMetric(top), Math.Max(1, width - split), ScaleMetric(32));
            top += 40;
        }
        _extensionTools.Visible = _extensionVisible;
        if (_extensionContent is not null) _extensionContent.Visible = _extensionVisible;
        if (_extensionVisible)
        {
            foreach (Control control in _extensionTools.Controls)
            {
                if (control.Tag is not ToolMode tool) continue;
                if (tool == _extensionActive) Theme.StyleActiveButton((Button)control);
                else Theme.StyleButton((Button)control);
                control.Invalidate();
            }
            _extensionTools.SetBounds(inset, ScaleMetric(top), width, ScaleMetric(32));
            top += 40;
            if (_extensionContent is not null)
            {
                _extensionContent.SetBounds(inset, ScaleMetric(top), width, ScaleMetric(_extensionContentHeight));
                top += _extensionContentHeight + 8;
            }
        }
        _related.Visible = _tool is not (ToolMode.Hand or ToolMode.SnapPoint or ToolMode.Eraser
            or ToolMode.BlockPaint or ToolMode.BlockErase);
        _related.Enabled = _available;
        _related.TabIndex = tabIndex++;
        _related.SetBounds(inset, ScaleMetric(top), width, ScaleMetric(32));
        _zoomIn.Visible = _zoomOut.Visible = _tool == ToolMode.Hand;
        _zoomIn.Enabled = _zoomOut.Enabled = _available;
        _zoomOut.TabIndex = tabIndex++;
        _zoomIn.TabIndex = tabIndex;
        _zoomOut.SetBounds(inset, ScaleMetric(top), Math.Max(1, (width - ScaleMetric(8)) / 2), ScaleMetric(32));
        _zoomIn.SetBounds(inset + (width + ScaleMetric(8)) / 2, ScaleMetric(top), Math.Max(1, (width - ScaleMetric(8)) / 2), ScaleMetric(32));
        var height = ScaleMetric(top + (_tool is ToolMode.SnapPoint or ToolMode.Eraser ? 0 : 40) + 12);
        if (Height != height) Height = height;
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        base.OnPaint(eventArgs);
        SvgIcons.Draw(eventArgs.Graphics, _icon, new Rectangle(ScaleMetric(16), ScaleMetric(21), ScaleMetric(18), ScaleMetric(18)), Theme.PanelSecondaryText);
        InspectorModuleStyle.DrawDivider(this, eventArgs.Graphics, ScaleMetric(54));
        InspectorModuleStyle.DrawBottomDivider(this, eventArgs.Graphics);
    }

    protected override void OnDpiChangedAfterParent(EventArgs eventArgs)
    {
        base.OnDpiChangedAfterParent(eventArgs);
        PerformLayout();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    private int ScaleMetric(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96f));

    private static string Description(ToolMode tool) => tool switch
    {
        ToolMode.ObjectSelect => "Black arrow: select fills or strokes independently. Configure arrow behavior in Settings > Selection and editing.",
        ToolMode.Select => "White arrow: edit paths and geometry. Configure arrow behavior in Settings > Selection and editing.",
        ToolMode.PolygonLasso or ToolMode.FreehandLasso => "Enclose geometry to select it. Selection properties belong to the Object page.",
        ToolMode.Transform => "Drag selection handles to move, scale or rotate. This tool has no separate numeric defaults.",
        ToolMode.Transform3D => "Use the stage gizmo and spatial transform controls to edit selected scene instances.",
        ToolMode.Distort => "Drag the envelope handles to distort supported objects. This tool has no separate defaults.",
        ToolMode.Hand => "Drag to pan the view. Zoom changes the view only, not the document.",
        ToolMode.Rectangle or ToolMode.Ellipse or ToolMode.Triangle or ToolMode.Polygon or ToolMode.Star => "These options affect new shapes only.",
        ToolMode.Line => "Drag to draw a line. Adjust the stroke color and width below.",
        ToolMode.Pen or ToolMode.SimplePen => "Place and drag path points on the stage. Snapping uses the shared drawing settings.",
        ToolMode.Pencil => "Draw freehand paths. Adjust stroke color and smoothing below.",
        ToolMode.Brush or ToolMode.PressureBrush or ToolMode.MixingBrush => "Adjust the brush color, tip and stroke settings below.",
        ToolMode.Text => "New text defaults are separate from selected text properties.",
        ToolMode.Fill => "Click an enclosed region to apply the current fill. Choose its material in Appearance.",
        ToolMode.InkBottle => "Click a stroke to apply the current stroke material and width from Appearance.",
        ToolMode.Eyedropper => "Click the stage to sample a material into Appearance. There are no separate sampling parameters.",
        ToolMode.Gradient => "Edit gradient handles on the stage. Gradient type, colors and stops are in Appearance.",
        ToolMode.SnapPoint => "Click to add an attachment point, drag to move it, or right-click to remove it in editable drawing content.",
        ToolMode.Eraser => "Choose stroke or fill targets here. Eraser size and tip settings are below.",
        ToolMode.BlockPaint => "Click or drag across block cells to place the selected block. The active timeline depth decides which layer receives it.",
        ToolMode.BlockErase => "Click or drag across block cells to remove blocks. The active timeline depth decides which layer is cleared.",
        _ => throw new ArgumentOutOfRangeException(nameof(tool))
    };
}
