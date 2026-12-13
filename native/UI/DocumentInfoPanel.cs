namespace VectorAnimationEngine;

internal readonly record struct DocumentInfo(
    string Name, string? Location, int SceneCount, int SymbolCount,
    int SvgAssetCount, int ImageAssetCount, int TagCount, string SceneSummary,
    int FrameCount, decimal FrameRate, int ObjectCount,
    string? CanvasSummary = null, string? BackgroundSummary = null,
    bool IsDirty = false, bool HasCanvas = false);

internal sealed partial class DocumentInfoPanel : UserControl
{
    private readonly Label _title = Caption("Document & layers", false);
    private readonly Label _saveState = Caption("");
    private readonly Label _name = Caption("", false);
    private readonly Label _location = Caption("");
    private readonly Label _scene = Caption("", false);
    private readonly Label _canvas = Caption("Canvas");
    private readonly Label _canvasValue = Caption("", false);
    private readonly Label _background = Caption("Background");
    private readonly Label _backgroundValue = Caption("", false);
    private readonly Button _canvasSettings = new SvgIconButton(SvgIconKind.Settings);
    private readonly TextBox _nameEditor = new() { Visible = false };
    private readonly Label _layerEditingCaption = Caption("Editing mode");
    private readonly ComboBox _layerEditing = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        AccessibleName = "Editing mode"
    };
    private readonly ToolTip _toolTip = new();
    private bool _updating;
    private bool _showLayerEditing;
    private bool _layingOut;
    private int LayerEditingHeight => _showLayerEditing ? 40 : 0;
    private readonly ShotDirectorPanel.CameraSectionToggle[] _sections =
        [new("Current project"), new("Current layer"), new("Canvas & background")];
    private readonly CollapseMotion _collapse;
    private readonly Control[] _sectionHeaders = new Control[3];
    private int CollapsedHeight
    {
        get
        {
            var layerLogical = (int)Math.Ceiling(LayerPanel.PreferredPanelHeight * 96f / DeviceDpi);
            return (int)Math.Round(120 * (1 - _collapse.Progress(_sections[0])))
        + (int)Math.Round((layerLogical + LayerEditingHeight) * (1 - _collapse.Progress(_sections[1])))
                + (int)Math.Round(112 * (1 - _collapse.Progress(_sections[2])));
        }
    }

    private int _projectBottom;
    private int _layerBottom;
    private int _canvasBottom;

    internal LayerBlendModePanel LayerPanel { get; } = new();
    public event EventHandler<string>? RenameCommitted;
    public event EventHandler? CanvasSettingsRequested;
    internal event EventHandler<bool>? LayerEditingChanged;
    public int PreferredHeight => ScaleLogical(556 + PlaybackViewHeight
        + (int)Math.Round((int)Math.Ceiling(LayerPanel.PreferredPanelHeight * 96f / DeviceDpi) * _collapse.Progress(_sections[1]))
        - 98 + LayerEditingHeight - CollapsedHeight);

    public DocumentInfoPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = Theme.UiFont();
        AccessibleName = "Document & layers";
        AccessibleRole = AccessibleRole.Pane;
        _collapse = new CollapseMotion(this, PerformLayout);
        InspectorModuleStyle.StylePageTitle(_title);
        _name.Font = Theme.UiFont(15f);
        _name.Cursor = Cursors.Hand;
        _name.Click += (_, _) => BeginNameEdit();
        _name.TextChanged += (_, _) => _toolTip.SetToolTip(_name, _name.Text);
        _location.TextChanged += (_, _) => _toolTip.SetToolTip(_location, _location.Text);
        LayerPanel.MinimumSize = new Size(0, LayerPanel.PreferredPanelHeight);
        LayerPanel.ShowDivider = false;
        Theme.StyleComboBox(_layerEditing);
        Theme.StyleComboBoxSelection(_layerEditing, Theme.InspectorLabelFontSize, Theme.ControlHeight);
        _layerEditing.Items.AddRange([new LayerEditingChoice("Block building"), new LayerEditingChoice("Layer editing")]);
        _layerEditing.SelectedIndex = 0;
        _layerEditing.SelectionChangeCommitted += (_, _) => LayerEditingChanged?.Invoke(this, _layerEditing.SelectedIndex == 1);
        Theme.StyleToolTip(_toolTip);
        Theme.StyleTextBox(_nameEditor);
        _nameEditor.Visible = false;
        _nameEditor.AccessibleName = "Project name";
        _nameEditor.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                CommitNameEdit();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                _nameEditor.Visible = false;
            }
        };
        _nameEditor.Leave += (_, _) => CommitNameEdit();
        _canvasSettings.Text = "Set canvas & background";
        _canvasSettings.AccessibleName = "Set canvas & background";
        Theme.StyleStandardButton(_canvasSettings, active: true);
        _canvasSettings.Click += (_, _) => CanvasSettingsRequested?.Invoke(this, EventArgs.Empty);
        Controls.AddRange([_title, _saveState, _name, _location, _scene,
            _layerEditingCaption, _layerEditing, LayerPanel, _canvas,
            _background, _canvasValue, _backgroundValue, _canvasSettings, _nameEditor]);
        string[] sectionNames = ["Current project", "Current layer", "Canvas & background"];
        for (var index = 0; index < _sections.Length; index++)
        {
            var toggle = _sections[index];
            toggle.Text = sectionNames[index];
            toggle.UseInspectorSectionText = true;
            toggle.Dock = DockStyle.None;
            toggle.Click += (_, _) =>
            {
                if (!_sections[0].Expanded) _nameEditor.Visible = false;
                _collapse.Toggle(toggle, toggle.Expanded);
            };
            _sectionHeaders[index] = toggle;
            Controls.Add(toggle);
        }
        BuildPlaybackViewControls();
        foreach (var section in _sections) _collapse.SetExpanded(section, section.Expanded);
        UiLocalization.Watch(this);
    }

    internal void SetLayerEditingMode(bool visible, bool editLayers, bool enabled)
    {
        _layerEditing.Enabled = enabled;
        _layerEditing.SelectedIndex = editLayers ? 1 : 0;
        if (_showLayerEditing == visible) return;
        _showLayerEditing = visible;
        Height = PreferredHeight;
        PerformLayout();
    }

    private sealed record LayerEditingChoice(string Label)
    {
        public override string ToString() => UiLocalization.T(Label);
    }

    public void SetDocument(DocumentInfo info)
    {
        _updating = true;
        try
        {
            UiLocalization.SetDataText(_name, () => string.IsNullOrWhiteSpace(info.Name) || info.Name == "Untitled Project"
                ? UiLocalization.T("Untitled Project") : info.Name);
            UiLocalization.SetDataText(_location, () => string.IsNullOrWhiteSpace(info.Location)
                ? UiLocalization.T("No save location selected") : info.Location);
            _saveState.Text = UiLocalization.T(string.IsNullOrWhiteSpace(info.Location)
                ? "Unsaved" : info.IsDirty ? "Unsaved changes" : "Saved");
            _saveState.ForeColor = info.IsDirty || string.IsNullOrWhiteSpace(info.Location) ? Theme.Warning : Theme.PanelSecondaryText;
            _saveState.TextAlign = ContentAlignment.MiddleRight;
            _scene.Text = info.SceneSummary;
            _toolTip.SetToolTip(_scene, info.SceneSummary);
            _canvasValue.Text = info.CanvasSummary ?? UiLocalization.T("Not added");
            _backgroundValue.Text = info.BackgroundSummary ?? UiLocalization.T("Not added");
            _toolTip.SetToolTip(_backgroundValue, _backgroundValue.Text);
            if (Height != PreferredHeight) Height = PreferredHeight;
            PerformLayout();
        }
        finally { _updating = false; }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        // Every row is positioned from the collapse progress, so one pass is authoritative.
        // Setting Height below re-enters layout through the scroll host; skipping that pass
        // keeps a 15 ms animation frame to a single layout instead of two or three.
        if (_layingOut) return;
        _layingOut = true;
        try
        {
            LayoutRows(e);
        }
        finally { _layingOut = false; }
    }

    private void LayoutRows(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_sectionHeaders[2] is null) return;
        var inset = ScaleLogical(18);
        var width = Math.Max(0, ClientSize.Width - inset * 2);
        void Place(Control control, int top, int height, int left = 0, int? controlWidth = null) =>
            control.SetBounds(inset + ScaleLogical(left), ScaleLogical(top), controlWidth ?? width, ScaleLogical(height));
        Place(_title, 16, 28, 24, Math.Max(1, width - ScaleLogical(24)));
        _saveState.SetBounds(inset + width / 2, ScaleLogical(62), width - width / 2, ScaleLogical(24));
        Place(_name, 90, 36);
        _nameEditor.Bounds = _name.Bounds;
        Place(_location, 132, 24);
        Place(_scene, 170, 30);
        var projectOffset = (int)Math.Round(-120 * (1 - _collapse.Progress(_sections[0])));
        _projectBottom = ScaleLogical(214 + projectOffset);
        Place(_sectionHeaders[0], 58, 28, controlWidth: width / 2);
        _name.Visible = _collapse.ShowsRow(_sections[0], 40, 120);
        _location.Visible = _collapse.ShowsRow(_sections[0], 70, 120);
        _scene.Visible = _collapse.ShowsRow(_sections[0], 114, 120);
        if (!_collapse.ShowsContent(_sections[0])) _nameEditor.Visible = false;
        Place(_sectionHeaders[1], 218 + projectOffset, 36);
        var layerProgress = _collapse.Progress(_sections[1]);
        var layerRevealed = _collapse.ShowsContent(_sections[1]);
        _layerEditingCaption.Visible = _layerEditing.Visible = layerRevealed && _showLayerEditing;
        var layerHeight = (int)Math.Round(LayerPanel.PreferredPanelHeight * layerProgress);
        var layerTop = 258 + projectOffset + (int)Math.Round(LayerEditingHeight * layerProgress);
        LayerPanel.AllowPartialHeight = layerProgress < 0.999f;
        LayerPanel.MinimumSize = new Size(0, LayerPanel.AllowPartialHeight ? 0 : LayerPanel.PreferredPanelHeight);
        LayerPanel.Visible = layerRevealed;
        LayerPanel.SetBounds(inset - ScaleLogical(4), ScaleLogical(layerTop),
            width + ScaleLogical(14), layerHeight);
        if (_showLayerEditing)
        {
            var blendField = LayerPanel.BlendFieldBounds;
            var left = LayerPanel.Left + blendField.Left;
            Place(_layerEditingCaption, 258 + projectOffset, Theme.ControlHeight, controlWidth: Math.Max(0, left - inset));
            _layerEditing.SetBounds(left, ScaleLogical(258 + projectOffset), blendField.Width, ScaleLogical(Theme.ControlHeight));
        }
        _layerBottom = LayerPanel.Bottom + ScaleLogical(4);
        var offset = (int)Math.Ceiling(_layerBottom * 96f / DeviceDpi) - 376;
        Place(_sectionHeaders[2], 380 + offset, 36);
        var captionWidth = Math.Min(ScaleLogical(76), width / 2);
        Place(_canvas, 420 + offset, 26, controlWidth: captionWidth);
        _canvasValue.SetBounds(inset + captionWidth, _canvas.Top, width - captionWidth, _canvas.Height);
        Place(_background, 450 + offset, 26, controlWidth: captionWidth);
        _backgroundValue.SetBounds(inset + captionWidth, _background.Top, width - captionWidth, _background.Height);
        Place(_canvasSettings, 490 + offset, Theme.ControlHeight);
        _canvas.Visible = _canvasValue.Visible = _collapse.ShowsRow(_sections[2], 26, 112);
        _background.Visible = _backgroundValue.Visible = _collapse.ShowsRow(_sections[2], 56, 112);
        _canvasSettings.Visible = _collapse.ShowsRow(_sections[2], 102, 112);
        var canvasProgress = _collapse.Progress(_sections[2]);
        if (canvasProgress < 0.999f) offset -= (int)Math.Round(112 * (1 - canvasProgress));
        _canvasBottom = ScaleLogical(536 + offset);
        LayoutPlaybackViewControls(inset, width, 540 + offset);
        var desired = ScaleLogical(556 + offset + PlaybackViewHeight);
        if (Height != desired) Height = desired;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        SvgIcons.Draw(e.Graphics, SvgIconKind.InspectorProperties,
            new Rectangle(ScaleLogical(18), ScaleLogical(21), ScaleLogical(18), ScaleLogical(18)), Theme.PanelSecondaryText);
        using var pen = new Pen(Theme.ControlOutline);
        foreach (var top in new[] { ScaleLogical(54), _projectBottom, _layerBottom, _canvasBottom })
            e.Graphics.DrawLine(pen, 0, top, Width, top);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _collapse.Dispose();
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private void BeginNameEdit()
    {
        if (_updating) return;
        _nameEditor.Text = _name.Text;
        _nameEditor.Visible = true;
        _nameEditor.BringToFront();
        _nameEditor.Focus();
        _nameEditor.SelectAll();
    }

    private void CommitNameEdit()
    {
        if (!_nameEditor.Visible) return;
        var name = _nameEditor.Text.Trim();
        _nameEditor.Visible = false;
        if (name.Length > 0 && name != _name.Text) RenameCommitted?.Invoke(this, name);
    }

    private int ScaleLogical(int value) => (int)Math.Round(value * DeviceDpi / 96f);

    private static Label Caption(string text, bool muted = true)
    {
        var label = InspectorModuleStyle.CreateTextLabel();
        label.Text = text;
        label.ForeColor = muted ? Theme.PanelSecondaryText : Theme.Text;
        label.BackColor = Color.Transparent;
        label.Margin = Padding.Empty;
        return label;
    }
}
