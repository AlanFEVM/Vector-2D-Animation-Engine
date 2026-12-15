namespace VectorAnimationEngine;

internal enum ToolOptionKind
{
    StrokeWidth, EraseStroke, EraseFill, Snap, Grid, Objects, Angle, AngleStep, OverwriteStrokes, OverwriteFills, PointEraser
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
    private readonly InspectorModuleStyle.Section _settingsSection;
    private readonly InspectorModuleStyle.Section _snappingSection;
    private readonly InspectorModuleStyle.Section _extensionSection;
    private readonly FlowLayoutPanel _extensionTools = new()
    {
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = false,
        Margin = Padding.Empty, Padding = Padding.Empty, BackColor = InspectorModuleStyle.SectionSurface, AccessibleName = "Extension tools"
    };
    private Control? _extensionContent;
    private ToolMode[] _extensionToolModes = [];
    private ToolMode _extensionActive;
    private bool _extensionVisible;
    private int _viewportHeight;

    internal void SetViewportHeight(int height)
    {
        if (_viewportHeight == height) return;
        _viewportHeight = height;
        if (_extensionVisible) PerformLayout();
    }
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
        _settingsSection = new("Tool Settings", PerformLayout);
        _snappingSection = new("Snapping", PerformLayout);
        _extensionSection = new("Block editing", PerformLayout);
        Controls.AddRange([_title, _description, _unavailable, _settingsSection, _snappingSection, _extensionSection]);
        _settingsSection.Body.Controls.AddRange([_related, _zoomIn, _zoomOut]);
        _settingsSection.Body.Controls.AddRange([_fillSwatch, _strokeSwatch]);
        _fillSwatch.Click += (_, _) => PaintColorRequested?.Invoke(false, _fillSwatch);
        _strokeSwatch.Click += (_, _) => PaintColorRequested?.Invoke(true, _strokeSwatch);
        _settingsSection.Body.Controls.AddRange([_blackArrow, _whiteArrow]);
        _extensionSection.Body.Controls.Add(_extensionTools);
        _blackArrow.Click += (_, _) => SelectionArrowRequested?.Invoke(ToolMode.ObjectSelect);
        _whiteArrow.Click += (_, _) => SelectionArrowRequested?.Invoke(ToolMode.Select);
        foreach (var (kind, caption) in new[]
        {
            (ToolOptionKind.StrokeWidth, "Width"),
            (ToolOptionKind.OverwriteStrokes, "Overwrite lines"),
            (ToolOptionKind.OverwriteFills, "Overwrite fills"),
            (ToolOptionKind.PointEraser, "Point eraser"),
            (ToolOptionKind.EraseStroke, "Erase Lines"),
            (ToolOptionKind.EraseFill, "Erase Fills"),
            (ToolOptionKind.Snap, "Snapping"), (ToolOptionKind.Grid, "Snap to grid"),
            (ToolOptionKind.Objects, "Snap to objects"), (ToolOptionKind.Angle, "Angle snap"),
            (ToolOptionKind.AngleStep, "Angle step")
        })
        {
            var label = InspectorModuleStyle.CreateFieldLabel(kind == ToolOptionKind.Snap ? "Enabled" : caption);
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
            label.Dock = DockStyle.None;
            var hint = UiLocalization.T(kind switch
            {
                ToolOptionKind.OverwriteStrokes => "Replace retraced strokes and cut lines under new opaque fills on this layer.",
                ToolOptionKind.OverwriteFills => "Merge matching fills and cut other fills under new paint on this layer.",
                ToolOptionKind.PointEraser => "Click one segment or fill on the active layer. Tip size is ignored.",
                _ => caption
            });
            _toolTip.SetToolTip(label, hint);
            _toolTip.SetToolTip(editor, hint);
            editor.AccessibleDescription = hint;
            var section = IsSnappingOption(kind) ? _snappingSection : _settingsSection;
            section.Body.Controls.AddRange([label, editor]);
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
        Control? content)
    {
        _extensionActive = active;
        if (!_extensionToolModes.SequenceEqual(tools.Select(item => item.Tool)))
        {
            _extensionToolModes = tools.Select(item => item.Tool).ToArray();
            foreach (var previous in _extensionTools.Controls.Cast<Control>().ToArray()) previous.Dispose();
            foreach (var (tool, name) in tools)
            {
                var button = new SvgIconButton(MainForm.ToolIconKindFor(tool))
                {
                    Margin = Padding.Empty,
                    Text = UiLocalization.T(tool switch
                    {
                        ToolMode.BlockPaint => "Place block",
                        ToolMode.BlockErase => "Remove block",
                        _ => name
                    }),
                    Tag = tool, AccessibleName = UiLocalization.T(name)
                };
                Theme.StyleButton(button);
                _toolTip.SetToolTip(button, UiLocalization.T(name));
                button.Click += (_, _) => ExtensionToolRequested?.Invoke(tool);
                _extensionTools.Controls.Add(button);
            }
        }
        _extensionVisible = visible && tools.Count != 0;
        if (!ReferenceEquals(_extensionContent, content))
        {
            if (_extensionContent is not null) _extensionSection.Body.Controls.Remove(_extensionContent);
            _extensionContent = content;
            if (content is not null) _extensionSection.Body.Controls.Add(content);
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
        SelectionArrowBehavior? arrowBehavior = null, float strokeWidth = 0, bool objectDrawing = false)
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
        layoutChanged |= _description.Text != description;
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
                        ToolOptionKind.OverwriteStrokes => settings.OverwriteStrokes,
                        ToolOptionKind.OverwriteFills => settings.OverwriteFills,
                        ToolOptionKind.PointEraser => settings.PointEraser,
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
                    ToolOptionKind.OverwriteStrokes or ToolOptionKind.OverwriteFills => !objectDrawing,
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
        ToolOptionKind.OverwriteStrokes => ShowsStrokeSwatch(_tool) || _tool is ToolMode.Brush or ToolMode.PressureBrush,
        ToolOptionKind.OverwriteFills => MainForm.IsShapeTool(_tool) || _tool is ToolMode.Brush or ToolMode.PressureBrush or ToolMode.Fill,
        ToolOptionKind.EraseStroke or ToolOptionKind.EraseFill or ToolOptionKind.PointEraser => _tool == ToolMode.Eraser,
        ToolOptionKind.Angle or ToolOptionKind.AngleStep => _tool is ToolMode.Line or ToolMode.Pen or ToolMode.SimplePen,
        _ => UsesDrawingOptions(_tool)
    };

    private static bool IsSnappingOption(ToolOptionKind kind) => kind is ToolOptionKind.Snap
        or ToolOptionKind.Grid or ToolOptionKind.Objects or ToolOptionKind.Angle or ToolOptionKind.AngleStep;

    protected override void OnLayout(LayoutEventArgs eventArgs)
    {
        base.OnLayout(eventArgs);
        if (!_ready) return;
        var inset = ScaleMetric(InspectorModuleStyle.SectionInset);
        var width = Math.Max(1, ClientSize.Width - inset * 2);
        var split = (int)Math.Floor(width * 0.48f);
        var gap = ScaleMetric(8);
        var fieldHeight = ScaleMetric(Theme.ControlHeight);
        var step = fieldHeight + gap;
        _title.SetBounds(inset + ScaleMetric(24), ScaleMetric(16), Math.Max(1, width - ScaleMetric(24)), ScaleMetric(28));
        var top = ScaleMetric(64);
        void PlaceDescription(Label label)
        {
            var size = TextRenderer.MeasureText(label.Text, label.Font, new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            label.SetBounds(inset, top, width, size.Height + ScaleMetric(4));
            top = label.Bottom + gap;
        }
        PlaceDescription(_description);
        _unavailable.Visible = !_available;
        if (!_available) PlaceDescription(_unavailable);

        var y = 0;
        var tabIndex = 0;
        void PlacePair(Control first, Control second)
        {
            var half = Math.Max(1, (width - gap) / 2);
            first.SetBounds(0, y, half, fieldHeight);
            second.SetBounds(half + gap, y, Math.Max(1, width - half - gap), fieldHeight);
            first.TabIndex = tabIndex++;
            second.TabIndex = tabIndex++;
            y += step;
        }
        void PlaceOptions(bool snapping)
        {
            foreach (var (kind, row) in _options)
            {
                if (IsSnappingOption(kind) != snapping) continue;
                var visible = Shows(kind);
                row.Caption.Visible = row.Editor.Visible = visible;
                if (!visible) continue;
                row.Caption.SetBounds(0, y, Math.Max(1, split - gap), fieldHeight);
                row.Editor.SetBounds(split, y, width - split, fieldHeight);
                row.Editor.TabIndex = tabIndex++;
                y += step;
            }
        }
        void FinishSection(InspectorModuleStyle.Section section)
        {
            section.Visible = y > 0;
            if (y > 0) top = section.Arrange(top, ClientSize.Width, y);
            y = tabIndex = 0;
        }
        var arrows = MainForm.IsSelectionArrow(_tool);
        _blackArrow.Visible = _whiteArrow.Visible = arrows;
        _blackArrow.Enabled = _whiteArrow.Enabled = _available;
        if (arrows) PlacePair(_blackArrow, _whiteArrow);
        var fill = ShowsFillSwatch(_tool);
        var stroke = ShowsStrokeSwatch(_tool);
        _fillSwatch.Visible = fill;
        _strokeSwatch.Visible = stroke;
        _fillSwatch.Enabled = _strokeSwatch.Enabled = _available;
        if (fill && stroke) PlacePair(_fillSwatch, _strokeSwatch);
        else if (fill || stroke)
        {
            var swatch = fill ? _fillSwatch : _strokeSwatch;
            swatch.SetBounds(0, y, width, fieldHeight);
            swatch.TabIndex = tabIndex++;
            y += step;
        }
        PlaceOptions(snapping: false);
        var related = _tool is not (ToolMode.Hand or ToolMode.SnapPoint or ToolMode.Eraser
            or ToolMode.BlockPaint or ToolMode.BlockErase);
        _related.Visible = related;
        _related.Enabled = _available;
        if (related)
        {
            _related.SetBounds(0, y, width, fieldHeight);
            _related.TabIndex = tabIndex++;
            y += step;
        }
        _zoomIn.Visible = _zoomOut.Visible = _tool == ToolMode.Hand;
        _zoomIn.Enabled = _zoomOut.Enabled = _available;
        if (_tool == ToolMode.Hand) PlacePair(_zoomOut, _zoomIn);
        FinishSection(_settingsSection);
        PlaceOptions(snapping: true);
        FinishSection(_snappingSection);
        if (_extensionVisible)
        {
            var count = _extensionTools.Controls.Count;
            var buttonWidth = Math.Max(1, (width - (count - 1) * gap) / count);
            for (var index = 0; index < count; index++)
            {
                var button = (Button)_extensionTools.Controls[index];
                button.Margin = index == 0 ? Padding.Empty : new Padding(gap, 0, 0, 0);
                button.Size = new Size(buttonWidth, fieldHeight);
                Theme.StyleSegmentedButton(button, button.Tag is ToolMode tool && tool == _extensionActive);
            }
            _extensionTools.SetBounds(0, 0, width, fieldHeight);
            y = step;
            if (_extensionContent is not null)
            {
                var available = _tool is ToolMode.BlockPaint or ToolMode.BlockErase
                    ? Math.Max(0, _viewportHeight - top - ScaleMetric(36) - gap - y - gap) : 0;
                var desired = _extensionContent.GetPreferredSize(new Size(width, available));
                _extensionContent.SetBounds(0, y, width, desired.Height);
                y = _extensionContent.Bottom + gap;
            }
        }
        FinishSection(_extensionSection);
        if (Height != top) Height = top;
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        base.OnPaint(eventArgs);
        SvgIcons.Draw(eventArgs.Graphics, _icon, new Rectangle(ScaleMetric(InspectorModuleStyle.SectionInset),
            ScaleMetric(21), ScaleMetric(18), ScaleMetric(18)), Theme.PanelSecondaryText);
        InspectorModuleStyle.DrawDivider(this, eventArgs.Graphics, ScaleMetric(54));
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
        ToolMode.Eraser => "Point eraser removes one segment or fill per click. Turn it off to erase with the brush tip.",
        ToolMode.BlockPaint => "Click or drag across block cells to place the selected block. The active timeline depth decides which layer receives it.",
        ToolMode.BlockErase => "Click or drag across block cells to remove blocks. The active timeline depth decides which layer is cleared.",
        _ => throw new ArgumentOutOfRangeException(nameof(tool))
    };
}
