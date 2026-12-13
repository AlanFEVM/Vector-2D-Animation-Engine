using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal enum ObjectTransformField { X, Y, Width, Height, Rotation }

internal sealed class ObjectGeometryPanel : UserControl
{
    private readonly ShotDirectorPanel.CameraSectionToggle _header = new("Position and Size", expanded: true)
        { Text = "Position and Size", UseInspectorSectionText = true, TabIndex = 0 };
    private readonly Label[] _captions = new[] { "X", "Y", "Width", "Height", "Rotation" }
        .Select(InspectorModuleStyle.CreateFieldLabel).ToArray();
    private readonly ModernNumericUpDown[] _values = Enumerable.Range(0, 5).Select(_ => new ModernNumericUpDown()).ToArray();
    private readonly SvgToggleButton _keepRatio = new(SvgIconKind.RatioUnlocked, "Keep aspect ratio")
        { IconOnly = true, IconSize = 15, Cursor = Cursors.Hand, TabIndex = 5 };
    private readonly ToolTip _toolTip = new();
    private readonly CollapseMotion _collapse;
    private string _bindingToken = "";
    private bool _ready;
    private bool _updating;
    private bool _interacting;
    private bool _ratioPreference;

    public ObjectGeometryPanel()
    {
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Panel;
        Font = Theme.UiFont();
        ForeColor = Theme.Text;
        AccessibleName = "Position and Size";
        AccessibleRole = AccessibleRole.Pane;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _collapse = new CollapseMotion(this, ApplyLayout);
        Theme.StyleToolbarButton(_header);
        _header.Click += (_, _) => UpdateExpansion();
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
            editor.UseAccentText = true;
            editor.LightweightAppearance = true;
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
        _keepRatio.CheckedChanged += (_, _) =>
        {
            if (!_updating) _ratioPreference = _keepRatio.Checked;
            _keepRatio.Icon = _keepRatio.Checked ? SvgIconKind.RatioLocked : SvgIconKind.RatioUnlocked;
            Invalidate();
        };
        _keepRatio.EnabledChanged += (_, _) => Invalidate();
        Controls.AddRange([_header, _keepRatio, .. _captions, .. _values]);
        Height = PreferredHeight;
        _ready = true;
        UpdateExpansion();
        UiLocalization.Watch(this);
        UpdateRatioToolTip();
        UiLocalization.LanguageChanged += UpdateRatioToolTip;
    }

    public int PreferredHeight => ScaleMetric((int)Math.Round(52 + 200 * _collapse.Progress(_header)));
    public event Action<ObjectTransformField, float, bool>? ValueCommitted;
    public event Action<ObjectTransformField, float, bool>? ValuePreviewed;
    public event EventHandler? InteractionStarted;
    public event EventHandler? InteractionCompleted;
    public event EventHandler? InteractionCanceled;

    private const int FirstFieldTop = 44;
    private const int FieldPitch = 40;
    private const int FieldHeight = 32;
    private const int ContentLogicalHeight = 5 * FieldPitch;

    public void SetGeometry(RectangleF geometry,
        float rotationDegrees = 0, bool editable = true, bool group = false, string bindingToken = "",
        bool relativeRotation = false, bool heightEditable = true, bool mixedSelection = false)
    {
        if (_interacting && _bindingToken == bindingToken) return;
        _bindingToken = bindingToken;
        _updating = true;
        try
        {
            var values = new[] { geometry.X, geometry.Y, geometry.Width, geometry.Height, rotationDegrees };
            for (var index = 0; index < values.Length; index++)
            {
                _values[index].Value = Math.Clamp((decimal)values[index], _values[index].Minimum, _values[index].Maximum);
                _values[index].Enabled = editable && (index != 3 || heightEditable);
            }
            _captions[4].Text = UiLocalization.T(group || relativeRotation ? "Rotate by" : "Rotation");
            _captions[2].Text = UiLocalization.T(heightEditable ? "Width" : "Length");
            var heightHint = heightEditable ? "" : UiLocalization.T("Edit line thickness on the Appearance page.");
            _toolTip.SetToolTip(_captions[3], heightEditable ? "" : UiLocalization.T("Selection height"));
            _toolTip.SetToolTip(_values[3], heightHint);
            var hint = UiLocalization.T(mixedSelection
                ? "Select either drawing objects or instances to edit transforms."
                : group
                ? "Multiple objects: center position, proportional group size and relative rotation."
                : relativeRotation ? "Whole-object bounds in document pixels (px); rotation is applied as an increment."
                : "Center position and local size in document pixels (px). Edits affect the whole object.");
            _header.AccessibleDescription = hint;
            _toolTip.SetToolTip(_header, hint);
            for (var index = 0; index < _values.Length; index++) _values[index].AccessibleName = _captions[index].Text;
            if (!heightEditable) _values[3].AccessibleName = UiLocalization.T("Selection height");
            _keepRatio.Enabled = editable && !group;
            _keepRatio.Checked = group || _ratioPreference;
        }
        finally { _updating = false; }
    }

    private void UpdateExpansion()
    {
        foreach (var editor in _values) editor.TabStop = _header.Expanded;
        _keepRatio.TabStop = _header.Expanded;
        _collapse.Toggle(_header, _header.Expanded);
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
        var width = Math.Max(1, Width - inset * 2);
        var split = (int)Math.Floor(width * 0.48f);
        _header.SetBounds(inset, ScaleMetric(8), width, ScaleMetric(28));
        const int lockWidth = 20;
        var lockLeft = inset + Math.Clamp(split - ScaleMetric(lockWidth) - ScaleMetric(8), 0, ScaleMetric(40));
        var captionWidth = Math.Max(1, split - ScaleMetric(8));
        for (var index = 0; index < _values.Length; index++)
        {
            var top = ScaleMetric(FirstFieldTop + index * FieldPitch);
            var revealed = _collapse.ShowsRow(_header, index * FieldPitch + FieldHeight, ContentLogicalHeight);
            _captions[index].Dock = DockStyle.None;
            _captions[index].Visible = revealed;
            _values[index].Visible = revealed;
            if (!revealed) continue;
            var labelWidth = index is 2 or 3 ? Math.Max(1, lockLeft - inset - ScaleMetric(2)) : captionWidth;
            _captions[index].SetBounds(inset, top, labelWidth, ScaleMetric(FieldHeight));
            _values[index].SetBounds(inset + split, top, Math.Max(1, width - split), ScaleMetric(FieldHeight));
            _values[index].TabIndex = index + (index == 4 ? 2 : 1);
        }
        var showRatio = _collapse.ShowsRow(_header, 3 * FieldPitch + FieldHeight, ContentLogicalHeight);
        _keepRatio.Visible = showRatio;
        if (showRatio)
        {
            var centerY = (ScaleMetric(FirstFieldTop + 2 * FieldPitch + FieldHeight) + ScaleMetric(FirstFieldTop + 3 * FieldPitch)) / 2;
            _keepRatio.SetBounds(lockLeft, centerY - ScaleMetric(10), ScaleMetric(lockWidth), ScaleMetric(20));
        }
        var height = PreferredHeight;
        if (Height != height) Height = height;
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        base.OnPaint(eventArgs);
        InspectorModuleStyle.DrawBottomDivider(this, eventArgs.Graphics);
        if (_collapse.ShowsContent(_header)) DrawRatioGuides(eventArgs.Graphics);
    }

    protected override void OnDpiChangedAfterParent(EventArgs eventArgs)
    {
        base.OnDpiChangedAfterParent(eventArgs);
        PerformLayout();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _collapse.Dispose();
            UiLocalization.LanguageChanged -= UpdateRatioToolTip;
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private void UpdateRatioToolTip() =>
        _toolTip.SetToolTip(_keepRatio, UiLocalization.T("Keep aspect ratio"));

    private void DrawRatioGuides(Graphics graphics)
    {
        var color = SystemInformation.HighContrast
            ? _keepRatio.Enabled ? SystemColors.ControlText : SystemColors.GrayText
            : Theme.Mix(BackColor, _keepRatio.Checked && _keepRatio.Enabled ? Theme.AccentLabel : Theme.PanelSecondaryText,
                _keepRatio.Enabled ? 0.65f : 0.25f);
        var x = _keepRatio.Left + _keepRatio.Width / 2 - ScaleMetric(4);
        var length = ScaleMetric(5);
        var top = _keepRatio.Top - 1;
        var bottom = _keepRatio.Bottom;
        using var pen = new Pen(color, ScaleMetric(1));
        var smoothing = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.DrawLine(pen, x, top, x - length, top - length);
        graphics.DrawLine(pen, x, bottom, x - length, bottom + length);
        graphics.SmoothingMode = smoothing;
    }

    private int ScaleMetric(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96f));
}
