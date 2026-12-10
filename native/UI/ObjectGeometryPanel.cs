namespace VectorAnimationEngine;

internal enum ObjectTransformField { X, Y, Width, Height, Rotation }

internal sealed class ObjectGeometryPanel : UserControl
{
    private readonly ShotDirectorPanel.CameraSectionToggle _disclosure = new("Object transform", expanded: false);
    private readonly ShotDirectorPanel.CameraSectionToggle _leftHeader = new("Object transform", expanded: false)
        { Text = "Object transform", UseInspectorSectionText = true, Visible = false };
    private readonly Control _title;
    private readonly Label _scope = new() { AutoEllipsis = true, UseMnemonic = false };
    private readonly Label[] _captions = new[] { "X", "Y", "Width", "Height", "Rotation" }
        .Select(InspectorModuleStyle.CreateFieldLabel).ToArray();
    private readonly ModernNumericUpDown[] _values = Enumerable.Range(0, 5).Select(_ => new ModernNumericUpDown()).ToArray();
    private readonly Label _ratioCaption = InspectorModuleStyle.CreateFieldLabel("Keep aspect ratio");
    private readonly ModernToggleSwitch _keepRatio = new() { AutoSize = false, AccessibleName = "Keep aspect ratio" };
    private readonly Label _source = InspectorModuleStyle.CreateTextLabel();
    private readonly Button _appearance = new() { Text = "Appearance" };
    private readonly ToolTip _toolTip = new();
    private string _bindingToken = "";
    private bool _ready;
    private bool _updating;
    private bool _interacting;
    private bool _ratioPreference;
    private bool _expanded;
    private bool _textGeometry;
    private bool _bitmapGeometry;
    private bool UsesLeftHeader => _textGeometry || _bitmapGeometry;
    private int ScopeRowHeight => UsesLeftHeader ? 0 : 30;
    private int SourceRowHeight => _bitmapGeometry ? 0 : 32;

    public ObjectGeometryPanel()
    {
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Panel;
        Font = Theme.UiFont();
        ForeColor = Theme.Text;
        AccessibleName = "Object transform";
        AccessibleRole = AccessibleRole.Pane;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _title = InspectorModuleStyle.CreateSectionHeader("Object transform", _disclosure, () =>
        {
            _expanded = _disclosure.Expanded;
            _leftHeader.SetExpanded(_expanded);
            UpdateExpansion();
        });
        Theme.StyleToolbarButton(_leftHeader);
        _leftHeader.Click += (_, _) => _disclosure.SetExpanded(_leftHeader.Expanded);
        _scope.Font = Theme.UiFont();
        _scope.ForeColor = Theme.PanelSecondaryText;
        Theme.StyleStandardButton(_appearance);
        _appearance.Click += (_, _) => AppearanceRequested?.Invoke(this, EventArgs.Empty);
        Theme.StyleToolTip(_toolTip);
        for (var index = 0; index < _values.Length; index++)
        {
            var field = (ObjectTransformField)index;
            var editor = _values[index];
            editor.Minimum = field is ObjectTransformField.Width or ObjectTransformField.Height ? 1 : -1_000_000;
            editor.Maximum = 1_000_000;
            editor.DecimalPlaces = 2;
            editor.Increment = 1;
            editor.AccessibleName = _captions[index].Text;
            editor.Suffix = field == ObjectTransformField.Rotation ? "°" : "px";
            editor.ShowSuffix = true;
            InspectorModuleStyle.StyleField(editor);
            var gestureToken = "";
            editor.InteractionStarted += (_, _) =>
            {
                if (_updating) return;
                _interacting = true;
                gestureToken = _bindingToken;
                InteractionStarted?.Invoke(this, EventArgs.Empty);
            };
            editor.InteractionCanceled += (_, _) =>
            {
                if (!_interacting) return;
                _interacting = false;
                InteractionCanceled?.Invoke(this, EventArgs.Empty);
            };
            editor.InteractionCompleted += (_, interaction) =>
            {
                var active = _interacting;
                _interacting = false;
                if (active) InteractionCompleted?.Invoke(this, EventArgs.Empty);
            };
            editor.ValueChanged += (_, _) =>
            {
                if (_updating) return;
                if (_interacting && gestureToken == _bindingToken)
                    ValuePreviewed?.Invoke(field, (float)editor.Value, _keepRatio.Checked);
                else if (!_interacting)
                    ValueCommitted?.Invoke(field, (float)editor.Value, _keepRatio.Checked);
            };
        }
        _keepRatio.CheckedChanged += (_, _) => { if (!_updating) _ratioPreference = _keepRatio.Checked; };
        Controls.AddRange([_title, _leftHeader, _scope, _source, _appearance, _ratioCaption, _keepRatio, .. _captions, .. _values]);
        Height = PreferredHeight;
        _ready = true;
        UpdateExpansion();
        UiLocalization.Watch(this);
    }

    public int PreferredHeight => ScaleMetric(_expanded
        ? (_appearance.Enabled ? 332 : 288) + ScopeRowHeight + SourceRowHeight : 52);
    public event EventHandler? AppearanceRequested;
    public event Action<ObjectTransformField, float, bool>? ValueCommitted;
    public event Action<ObjectTransformField, float, bool>? ValuePreviewed;
    public event EventHandler? InteractionStarted;
    public event EventHandler? InteractionCompleted;
    public event EventHandler? InteractionCanceled;

    public void SetGeometry(RectangleF geometry, string? source, bool appearanceAvailable,
        float rotationDegrees = 0, bool editable = true, bool group = false, string bindingToken = "",
        bool relativeRotation = false, bool heightEditable = true, bool mixedSelection = false,
        bool lightweightInputs = false, bool textGeometry = false, bool bitmapGeometry = false)
    {
        if (_interacting && _bindingToken == bindingToken) return;
        _bindingToken = bindingToken;
        var layoutChanged = _textGeometry != textGeometry || _bitmapGeometry != bitmapGeometry;
        _textGeometry = textGeometry;
        _bitmapGeometry = bitmapGeometry;
        _updating = true;
        try
        {
            var values = new[] { geometry.X, geometry.Y, geometry.Width, geometry.Height, rotationDegrees };
            var captionColor = bitmapGeometry ? Theme.AccentLabel : Theme.PanelSecondaryText;
            for (var index = 0; index < values.Length; index++)
            {
                _values[index].Value = Math.Clamp((decimal)values[index], _values[index].Minimum, _values[index].Maximum);
                _values[index].Enabled = editable && (index != 3 || heightEditable);
                _captions[index].ForeColor = captionColor;
                _values[index].LightweightAppearance = lightweightInputs || bitmapGeometry;
                _values[index].UseAccentText = bitmapGeometry;
            }
            _captions[4].Text = UiLocalization.T(group || relativeRotation ? "Rotate by" : "Rotation");
            _captions[2].Text = UiLocalization.T(heightEditable ? "Width" : "Length");
            _captions[3].Text = UiLocalization.T(heightEditable ? "Height" : "Selection height");
            _toolTip.SetToolTip(_values[3], heightEditable ? "" : UiLocalization.T("Edit line thickness on the Appearance page."));
            _scope.Text = UiLocalization.T(mixedSelection
                ? "Select either drawing objects or instances to edit transforms."
                : group
                ? "Multiple objects: center position, proportional group size and relative rotation."
                : relativeRotation ? "Whole-object bounds in document pixels (px); rotation is applied as an increment."
                : "Center position and local size in document pixels (px). Edits affect the whole object.");
            _toolTip.SetToolTip(_scope, _scope.Text);
            for (var index = 0; index < _values.Length; index++) _values[index].AccessibleName = _captions[index].Text;
            _keepRatio.Enabled = editable && !group;
            _keepRatio.Checked = group || _ratioPreference;
            _ratioCaption.Enabled = editable;
            _ratioCaption.ForeColor = captionColor;
            var sourceText = source ?? UiLocalization.T("Geometry");
            if (_source.Text != sourceText) _source.Text = sourceText;
            _source.AccessibleDescription = sourceText;
            _toolTip.SetToolTip(_source, sourceText);
            _appearance.Enabled = appearanceAvailable;
            _appearance.Visible = _expanded && appearanceAvailable;
        }
        finally { _updating = false; }
        if (layoutChanged) UpdateExpansion();
        else PerformLayout();
    }

    private void UpdateExpansion()
    {
        SuspendLayout();
        try
        {
            _title.Visible = !UsesLeftHeader;
            _leftHeader.Visible = UsesLeftHeader;
            foreach (Control control in Controls)
                if (control != _title && control != _leftHeader)
                    control.Visible = _expanded && (control != _appearance || _appearance.Enabled)
                        && (control != _scope || ScopeRowHeight > 0)
                        && (control != _source || SourceRowHeight > 0);
            foreach (var editor in _values) editor.TabStop = _expanded;
            _keepRatio.TabStop = _appearance.TabStop = _expanded;
            Height = PreferredHeight;
            _title.Invalidate();
        }
        finally { ResumeLayout(performLayout: true); }
    }

    protected override void OnLayout(LayoutEventArgs eventArgs)
    {
        base.OnLayout(eventArgs);
        if (!_ready) return;
        var inset = ScaleMetric(16);
        var width = Math.Max(1, Width - inset * 2);
        var split = (int)Math.Floor(width * 0.48f);
        _title.Dock = DockStyle.None;
        _title.SetBounds(inset, ScaleMetric(8), width, ScaleMetric(28));
        _title.TabIndex = 0;
        _leftHeader.Bounds = _title.Bounds;
        _leftHeader.TabIndex = 0;
        _scope.SetBounds(inset, ScaleMetric(44), width, ScaleMetric(20));
        var firstFieldTop = 44 + ScopeRowHeight;
        for (var index = 0; index < _values.Length; index++)
        {
            _captions[index].Dock = DockStyle.None;
            var top = ScaleMetric(firstFieldTop + index * 40);
            _captions[index].SetBounds(inset, top, Math.Max(1, split - ScaleMetric(8)), ScaleMetric(32));
            _values[index].SetBounds(inset + split, top, Math.Max(1, width - split), ScaleMetric(32));
            _values[index].TabIndex = index + 1;
        }
        _ratioCaption.Dock = DockStyle.None;
        var ratioTop = ScaleMetric(firstFieldTop + 200);
        _ratioCaption.SetBounds(inset, ratioTop, Math.Max(1, split - ScaleMetric(8)), ScaleMetric(32));
        _keepRatio.SetBounds(inset + split, ratioTop, Math.Max(1, width - split), ScaleMetric(32));
        _keepRatio.TabIndex = 6;
        _source.SetBounds(inset, ScaleMetric(firstFieldTop + 240), width, ScaleMetric(20));
        _appearance.SetBounds(inset, ScaleMetric(firstFieldTop + 240 + SourceRowHeight), width, ScaleMetric(32));
        _appearance.TabIndex = 7;
        var height = PreferredHeight;
        if (Height != height) Height = height;
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        base.OnPaint(eventArgs);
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
}
