namespace VectorAnimationEngine;

internal sealed class ObjectAppearancePanel : UserControl
{
    private readonly Label _title = new();
    private readonly ShotDirectorPanel.CameraSectionToggle _textHeader = new("Appearance")
        { Text = "Appearance", UseInspectorSectionText = true, Visible = false, TabIndex = 0 };
    private readonly ShotDirectorPanel.CameraSectionToggle _shapeHeader = new("Appearance")
        { Text = "Appearance", UseInspectorSectionText = true, Visible = false, TabIndex = 0 };
    private readonly Label _fillLabel = InspectorModuleStyle.CreateFieldLabel("Font Color");
    private readonly Label _strokeLabel = InspectorModuleStyle.CreateFieldLabel("Stroke Color");
    private readonly ColorTargetButton _fill = new("Fill");
    private readonly ColorTargetButton _stroke = new("Stroke") { OutlineSwatch = true };
    private readonly Label _widthLabel = InspectorModuleStyle.CreateFieldLabel("Width");
    private readonly Label _opacityLabel = InspectorModuleStyle.CreateFieldLabel("Opacity");
    private readonly ModernNumericUpDown _width = new();
    private readonly ModernSlider _widthSlider = new() { CompactWidth = true, TickFrequency = 0, LargeChange = 10 };
    private readonly ModernNumericUpDown _opacity = new();
    private readonly LinkLabel _more = new()
    {
        Text = "More",
        AccessibleName = "Open Appearance settings",
        AutoEllipsis = true,
        BackColor = Color.Transparent,
        LinkBehavior = LinkBehavior.HoverUnderline,
        TextAlign = ContentAlignment.MiddleRight,
        TabIndex = 1
    };
    private bool _updating;
    private bool _ready;
    private bool _interacting;
    private bool _fillAvailable = true;
    private bool _strokeAvailable = true;
    private bool _textAppearance;
    private bool _lineAppearance;
    private bool _multipleSelection;
    private readonly CollapseMotion _collapse;
    public bool ShapeAppearance { get; private set; }

    public ObjectAppearancePanel()
    {
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = Theme.UiFont();
        AccessibleName = "Appearance";
        AccessibleRole = AccessibleRole.Pane;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _collapse = new CollapseMotion(this, ApplyLayout);
        InspectorModuleStyle.StylePageTitle(_title);
        _title.Text = "Appearance";
        foreach (var header in new[] { _textHeader, _shapeHeader })
        {
            Theme.StyleToolbarButton(header);
            var disclosure = header;
            header.Click += (_, _) => _collapse.Toggle(disclosure, disclosure.Expanded);
        }
        _more.Font = Theme.UiFont(Theme.InspectorLabelFontSize);
        _more.LinkColor = SystemInformation.HighContrast ? SystemColors.HotTrack : Theme.AccentLabel;
        _more.ActiveLinkColor = _more.LinkColor;
        _more.DisabledLinkColor = SystemInformation.HighContrast ? SystemColors.GrayText : Theme.DisabledText;
        _fill.Click += (_, _) => ColorRequested?.Invoke(false, _fill);
        _stroke.Click += (_, _) => ColorRequested?.Invoke(true, _stroke);
        _more.LinkClicked += (_, _) => MoreRequested?.Invoke(this, EventArgs.Empty);
        _width.Minimum = MaterialEditorPanel.MinimumStrokeWidth;
        _width.Maximum = MaterialEditorPanel.MaximumStrokeWidth;
        _width.DecimalPlaces = 1;
        _width.Increment = 0.1m;
        _width.Suffix = "pt";
        _width.ShowSuffix = true;
        ModernSlider.StyleReadout(_width);
        _opacity.Minimum = 0;
        _opacity.Maximum = 100;
        _opacity.DecimalPlaces = 1;
        _opacity.Increment = 1;
        _opacity.Suffix = "%";
        _opacity.ShowSuffix = true;
        _width.AccessibleName = "Width";
        _opacity.AccessibleName = "Opacity";
        foreach (var editor in new[] { _width, _opacity })
        {
            InspectorModuleStyle.StyleField(editor);
            editor.InteractionStarted += (_, _) =>
            {
                if (_updating) return;
                _interacting = true;
                InteractionStarted?.Invoke(this, EventArgs.Empty);
            };
            editor.InteractionCompleted += (_, _) =>
            {
                _interacting = false;
                InteractionCompleted?.Invoke(this, EventArgs.Empty);
            };
            editor.InteractionCanceled += (_, _) =>
            {
                _interacting = false;
                InteractionCanceled?.Invoke(this, EventArgs.Empty);
            };
        }
        _widthSlider.Minimum = (int)(_width.Minimum * 10);
        _widthSlider.Maximum = (int)(_width.Maximum * 10);
        _widthSlider.Value = (int)(_width.Value * 10);
        _widthSlider.AccessibleName = "Stroke width";
        _widthSlider.InteractionStarted += (_, _) =>
        {
            _interacting = true;
            InteractionStarted?.Invoke(this, EventArgs.Empty);
        };
        _widthSlider.InteractionCompleted += (_, _) =>
        {
            _interacting = false;
            InteractionCompleted?.Invoke(this, EventArgs.Empty);
        };
        _widthSlider.InteractionCanceled += (_, _) =>
        {
            _interacting = false;
            InteractionCanceled?.Invoke(this, EventArgs.Empty);
        };
        _widthSlider.ValueChanged += (_, _) => { if (!_updating) _width.Value = _widthSlider.Value / 10m; };
        _width.ValueChanged += (_, _) =>
        {
            _widthSlider.Value = (int)(_width.Value * 10);
            if (!_updating) StrokeWidthChanged?.Invoke((float)_width.Value);
        };
        _opacity.ValueChanged += (_, _) => { if (!_updating) OpacityChanged?.Invoke((float)_opacity.Value / 100f); };
        Controls.AddRange([_title, _textHeader, _shapeHeader, _fillLabel, _fill, _strokeLabel, _stroke,
            _widthLabel, _widthSlider, _width, _opacityLabel, _opacity, _more]);
        Height = PreferredHeight;
        _collapse.SetExpanded(_textHeader, _textHeader.Expanded);
        _collapse.SetExpanded(_shapeHeader, _shapeHeader.Expanded);
        _ready = true;
        UiLocalization.Watch(this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _collapse.Dispose();
        base.Dispose(disposing);
    }

    public event Action<bool, Control>? ColorRequested;
    public event Action<float>? StrokeWidthChanged;
    public event Action<float>? OpacityChanged;
    public event EventHandler? MoreRequested;
    public event EventHandler? InteractionStarted;
    public event EventHandler? InteractionCompleted;
    public event EventHandler? InteractionCanceled;
    public int PreferredHeight => ScaleMetric(ShapeAppearance
        ? 90 + (int)Math.Round(ShapeBlockHeight * _collapse.Progress(_shapeHeader))
        : _textAppearance ? 44 + (int)Math.Round(TextBlockHeight * _collapse.Progress(_textHeader))
        : (_strokeAvailable ? 182 : 142));

    private const int TextBlockHeight = 2 * 40 + 4;

    private int ShapeBlockHeight => 40 * ((_fillAvailable ? 1 : 0) + (_strokeAvailable ? 2 : 0) + 1) + 4;

    public void SetMaterial(MaterialEditorPanel editor, bool fillAvailable, bool strokeAvailable, bool mixed,
        bool? strokeWidthMixed = null, bool? opacityMixed = null, bool textAppearance = false,
        bool shapeAppearance = false, bool? strokeColorMixed = null, bool lineAppearance = false,
        bool multipleSelection = false)
    {
        _updating = true;
        try
        {
            _fillAvailable = fillAvailable;
            _strokeAvailable = strokeAvailable;
            _textAppearance = textAppearance;
            ShapeAppearance = shapeAppearance;
            _lineAppearance = lineAppearance;
            _multipleSelection = multipleSelection;
            _fill.Selected = !editor.EditingStroke;
            _stroke.Selected = editor.EditingStroke;
            _fill.SwatchColor = editor.Fill;
            _stroke.SwatchColor = editor.Stroke;
            var fillPaint = editor.GetGradientPaintForTarget(false);
            var strokePaint = editor.GetGradientPaintForTarget(true);
            _fill.SetGradientPreview(fillPaint.Kind, fillPaint.Stops);
            _stroke.SetGradientPreview(strokePaint.Kind, strokePaint.Stops);
            _fill.DetailText = mixed ? UiLocalization.T("Mixed") : string.Empty;
            _stroke.DetailText = (strokeColorMixed ?? mixed) ? UiLocalization.T("Mixed") : string.Empty;
            if (!_interacting)
            {
                _width.Value = Math.Clamp((decimal)editor.StrokeWidth, _width.Minimum, _width.Maximum);
                _opacity.Value = Math.Clamp((decimal)(editor.Opacity * 100f), _opacity.Minimum, _opacity.Maximum);
                _width.MixedValue = strokeWidthMixed ?? mixed;
                _opacity.MixedValue = opacityMixed ?? mixed;
            }
        }
        finally { _updating = false; }
        UpdateSectionVisibility();
    }

    private void UpdateSectionVisibility()
    {
        var hasSection = _textAppearance || ShapeAppearance;
        var expanded = _textAppearance ? _collapse.ShowsContent(_textHeader)
            : ShapeAppearance ? _collapse.ShowsContent(_shapeHeader) : true;
        SuspendLayout();
        try
        {
            _title.Visible = !_textAppearance;
            _title.Text = _multipleSelection
                ? "Shape"
                : _strokeAvailable && !_fillAvailable ? "Line" : ShapeAppearance ? "Shape" : "Appearance";
            _textHeader.Visible = _textAppearance;
            _shapeHeader.Visible = ShapeAppearance;
            _fillLabel.Text = ShapeAppearance ? "Shape Color" : "Font Color";
            _fillLabel.Visible = hasSection && expanded && _fillAvailable;
            _fill.Visible = _fill.TabStop = expanded && _fillAvailable;
            _stroke.Visible = _stroke.TabStop = expanded && _strokeAvailable;
            _strokeLabel.Text = "Stroke Color";
            _strokeLabel.Visible = ShapeAppearance && expanded && _strokeAvailable;
            _widthLabel.Visible = _width.Visible = _width.TabStop = expanded && _strokeAvailable;
            _widthSlider.Visible = _widthSlider.TabStop = expanded && _strokeAvailable;
            _opacityLabel.Visible = _opacity.Visible = _opacity.TabStop = expanded;
            _fill.AccessibleName = UiLocalization.T(ShapeAppearance ? "Shape Color" : _textAppearance ? "Font Color" : "Fill");
        }
        finally { ResumeLayout(performLayout: true); }
        PerformLayout();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs eventArgs)
    {
        base.OnLayout(eventArgs);
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        if (!_ready) return;
        var inset = ScaleMetric(16);
        var available = Math.Max(1, Width - inset * 2);
        var split = (int)Math.Floor(available * 0.48f);
        var gap = ScaleMetric(8);
        var linkWidth = ScaleMetric(48);
        var titleWidth = Math.Max(1, available - linkWidth - gap);
        if (_textAppearance)
        {
            LayoutSectionHeader(_textHeader, 8);
            LayoutRevealedField(_textHeader, _fillLabel, _fill, 44, 0, TextBlockHeight);
            LayoutRevealedField(_textHeader, _opacityLabel, _opacity, 44, 40, TextBlockHeight);
            if (Height != PreferredHeight) Height = PreferredHeight;
            return;
        }
        _title.SetBounds(inset + ScaleMetric(24), ScaleMetric(16),
            Math.Max(1, (ShapeAppearance ? available : titleWidth) - ScaleMetric(24)), ScaleMetric(28));
        if (ShapeAppearance)
        {
            LayoutSectionHeader(_shapeHeader, 58);
            const int blockTop = 90;
            var blockHeight = ShapeBlockHeight;
            var relative = 0;
            if (_fillAvailable)
            {
                LayoutRevealedField(_shapeHeader, _fillLabel, _fill, blockTop, relative, blockHeight);
                relative += 40;
            }
            if (_strokeAvailable)
            {
                LayoutRevealedField(_shapeHeader, _strokeLabel, _stroke, blockTop, relative, blockHeight);
                relative += 40;
                var widthRevealed = _collapse.ShowsRow(_shapeHeader, relative + 32, blockHeight);
                _widthLabel.Visible = _width.Visible = _widthSlider.Visible = widthRevealed;
                _width.TabStop = _widthSlider.TabStop = widthRevealed && _width.Enabled;
                if (widthRevealed) LayoutWidth(blockTop + relative);
                relative += 40;
            }
            LayoutRevealedField(_shapeHeader, _opacityLabel, _opacity, blockTop, relative, blockHeight);
            if (Height != PreferredHeight) Height = PreferredHeight;
            return;
        }
        var both = _fillAvailable && _strokeAvailable;
        var swatchWidth = both ? Math.Max(1, (available - gap) / 2) : available;
        _fill.SetBounds(inset, ScaleMetric(58), swatchWidth, ScaleMetric(32));
        _stroke.SetBounds(both ? inset + swatchWidth + gap : inset, ScaleMetric(58), both ? available - swatchWidth - gap : available, ScaleMetric(32));
        var row = 98;
        if (_strokeAvailable)
        {
            LayoutWidth(row);
            row += 40;
        }
        LayoutField(_opacityLabel, _opacity, row);
        _more.SetBounds(inset + available - linkWidth, _title.Top, linkWidth, _title.Height);
        if (Height != PreferredHeight) Height = PreferredHeight;

        void LayoutSectionHeader(Control header, int top)
        {
            header.SetBounds(inset, ScaleMetric(top), titleWidth, ScaleMetric(28));
            _more.SetBounds(inset + available - linkWidth, header.Top, linkWidth, header.Height);
        }

        void LayoutWidth(int top)
        {
            LayoutField(_widthLabel, _width, top);
            var readoutWidth = ScaleMetric(60);
            var sliderEnd = available - readoutWidth - gap / 2;
            var sliderStart = Math.Max(ScaleMetric(44), Math.Min(split, sliderEnd - ScaleMetric(54)));
            _widthLabel.Width = Math.Max(1, sliderStart - gap);
            _widthSlider.SetBounds(inset + sliderStart, _width.Top,
                Math.Max(1, sliderEnd - sliderStart), _width.Height);
            _width.SetBounds(inset + available - readoutWidth, _width.Top, readoutWidth, _width.Height);
        }

        void LayoutField(Label label, Control field, int top)
        {
            label.Dock = DockStyle.None;
            label.SetBounds(inset, ScaleMetric(top), Math.Max(1, split - gap), ScaleMetric(32));
            field.SetBounds(inset + split, ScaleMetric(top), Math.Max(1, available - split), ScaleMetric(32));
        }

        void LayoutRevealedField(Control key, Label label, Control field, int blockTop, int relativeTop, int blockHeight)
        {
            var revealed = _collapse.ShowsRow(key, relativeTop + 32, blockHeight);
            label.Visible = revealed;
            field.Visible = revealed;
            field.TabStop = revealed && field.Enabled;
            if (revealed) LayoutField(label, field, blockTop + relativeTop);
        }
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        base.OnPaint(eventArgs);
        if (!_textAppearance)
        {
            SvgIcons.Draw(eventArgs.Graphics, ShapeAppearance
                    ? _lineAppearance ? SvgIconKind.Line : SvgIconKind.Rectangle
                    : SvgIconKind.Swatches,
                new Rectangle(ScaleMetric(16), ScaleMetric(21), ScaleMetric(18), ScaleMetric(18)), Theme.PanelSecondaryText);
            InspectorModuleStyle.DrawDivider(this, eventArgs.Graphics, ScaleMetric(54));
        }
        InspectorModuleStyle.DrawBottomDivider(this, eventArgs.Graphics);
    }

    protected override void OnDpiChangedAfterParent(EventArgs eventArgs)
    {
        base.OnDpiChangedAfterParent(eventArgs);
        PerformLayout();
    }

    private int ScaleMetric(int value) => (int)Math.Round(value * DeviceDpi / 96f);
}
