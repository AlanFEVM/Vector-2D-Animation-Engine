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
    private string? _location;
    private readonly Label _scene = Caption("");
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
    private readonly ShotDirectorPanel.CameraSectionToggle _projectTitle = new("Current project");
    private readonly ShotDirectorPanel.CameraSectionToggle _layerTitle = new("Current layer");
    private readonly ShotDirectorPanel.CameraSectionToggle _canvasTitle = new("Canvas & background");
    private readonly CollapseMotion _collapse;
    private bool _layoutReady;

    internal LayerBlendModePanel LayerPanel { get; } = new(compact: true);
    public event EventHandler<string>? RenameCommitted;
    public event EventHandler? CanvasSettingsRequested;
    internal event EventHandler<bool>? LayerEditingChanged;
    public int PreferredHeight { get; private set; }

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
        _name.Font = Theme.UiFont(10f);
        _name.Cursor = Cursors.Hand;
        _name.Click += (_, _) => BeginNameEdit();
        _name.TextChanged += (_, _) => UpdateNameHint();
        LayerPanel.MinimumSize = new Size(0, LayerPanel.PreferredPanelHeight);
        LayerPanel.ShowDivider = false;
        LayerPanel.BackColor = Color.Transparent;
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
        Theme.StyleStandardButton(_canvasSettings);
        _canvasSettings.Click += (_, _) => CanvasSettingsRequested?.Invoke(this, EventArgs.Empty);
        Controls.AddRange([_title, _saveState, _name, _scene,
            _layerEditingCaption, _layerEditing, LayerPanel, _canvas,
            _background, _canvasValue, _backgroundValue, _canvasSettings, _nameEditor]);
        foreach (var toggle in new[] { _projectTitle, _layerTitle, _canvasTitle, _enterPlaybackTitle })
        {
            toggle.Text = toggle.AccessibleName;
            toggle.UseInspectorSectionText = true;
            Theme.StyleToolbarButton(toggle);
            toggle.Dock = DockStyle.None;
            toggle.Click += (_, _) =>
            {
                if (!_projectTitle.Expanded) _nameEditor.Visible = false;
                _collapse.Toggle(toggle, toggle.Expanded);
            };
            _collapse.SetExpanded(toggle, toggle.Expanded);
            Controls.Add(toggle);
        }
        BuildPlaybackViewControls();
        _layoutReady = true;
        PerformLayout();
        UiLocalization.Watch(this);
    }

    internal void SetLayerEditingMode(bool visible, bool editLayers, bool enabled)
    {
        _layerEditing.Enabled = enabled;
        _layerEditing.SelectedIndex = editLayers ? 1 : 0;
        if (_showLayerEditing == visible) return;
        _showLayerEditing = visible;
        PerformLayout();
    }

    private sealed record LayerEditingChoice(string Label)
    {
        public override string ToString() => UiLocalization.T(Label);
    }

    private void UpdateNameHint() =>
        _toolTip.SetToolTip(_name, string.IsNullOrWhiteSpace(_location)
            ? _name.Text : $"{_name.Text}{Environment.NewLine}{_location}");

    public void SetDocument(DocumentInfo info)
    {
        _updating = true;
        try
        {
            UiLocalization.SetDataText(_name, () => string.IsNullOrWhiteSpace(info.Name) || info.Name == "Untitled Project"
                ? UiLocalization.T("Untitled Project") : info.Name);
            _location = info.Location;
            UpdateNameHint();
            _toolTip.SetToolTip(_saveState, _location);
            _saveState.Text = UiLocalization.T(string.IsNullOrWhiteSpace(info.Location)
                ? "Unsaved" : info.IsDirty ? "Unsaved changes" : "Saved");
            _saveState.ForeColor = info.IsDirty || string.IsNullOrWhiteSpace(info.Location) ? Theme.Warning : Theme.PanelSecondaryText;
            _saveState.TextAlign = ContentAlignment.MiddleRight;
            _scene.Text = info.SceneSummary;
            _toolTip.SetToolTip(_scene, info.SceneSummary);
            _canvasValue.Text = info.CanvasSummary ?? UiLocalization.T("Not added");
            _backgroundValue.Text = info.BackgroundSummary ?? UiLocalization.T("Not added");
            _toolTip.SetToolTip(_canvasValue, _canvasValue.Text);
            _toolTip.SetToolTip(_backgroundValue, _backgroundValue.Text);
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
        if (!_layoutReady) return;
        var inset = ScaleLogical(InspectorModuleStyle.SectionInset);
        var width = Math.Max(0, ClientSize.Width - inset * 2);
        void Place(Control control, int top, int height, int left = 0, int? controlWidth = null) =>
            control.SetBounds(inset + ScaleLogical(left), ScaleLogical(top), controlWidth ?? width, ScaleLogical(height));
        Place(_title, 16, 28, 24, Math.Max(1, width - ScaleLogical(24)));
        var stateWidth = Math.Min(width / 2, _saveState.PreferredWidth + ScaleLogical(4));
        _saveState.SetBounds(inset + width - stateWidth, ScaleLogical(60), stateWidth, ScaleLogical(32));
        Place(_projectTitle, 60, Theme.ControlHeight, controlWidth: Math.Max(0, width - stateWidth));
        Place(_name, 96, 28);
        _nameEditor.Bounds = _name.Bounds;
        Place(_scene, 124, 22);
        const int projectHeight = 54;
        _name.Visible = _collapse.ShowsRow(_projectTitle, 32, projectHeight);
        _scene.Visible = _collapse.ShowsRow(_projectTitle, projectHeight, projectHeight);
        var layerTitleTop = 106 + (int)Math.Round(_collapse.BlockHeight(_projectTitle, projectHeight));
        Place(_layerTitle, layerTitleTop, Theme.ControlHeight);
        var layerStart = layerTitleTop + Theme.ControlHeight + (int)Math.Round(_collapse.BlockHeight(_layerTitle, 8));
        var layerProgress = _collapse.Progress(_layerTitle);
        var editingHeight = _showLayerEditing ? ScaleLogical(40) : 0;
        var blockHeight = editingHeight + LayerPanel.PreferredPanelHeight;
        var revealedHeight = (int)Math.Round(blockHeight * layerProgress);
        _layerEditingCaption.Visible = _layerEditing.Visible = _showLayerEditing && revealedHeight >= ScaleLogical(Theme.ControlHeight);
        var layerHeight = Math.Max(0, revealedHeight - editingHeight);
        var layerTop = ScaleLogical(layerStart) + Math.Min(editingHeight, revealedHeight);
        LayerPanel.AllowPartialHeight = layerProgress < 0.999f;
        LayerPanel.MinimumSize = new Size(0, LayerPanel.AllowPartialHeight ? 0 : LayerPanel.PreferredPanelHeight);
        LayerPanel.Visible = layerHeight > 0;
        LayerPanel.SetBounds(inset, layerTop, width, layerHeight);
        if (_showLayerEditing)
        {
            var blendField = LayerPanel.BlendFieldBounds;
            var left = LayerPanel.Left + blendField.Left;
            Place(_layerEditingCaption, layerStart, Theme.ControlHeight, controlWidth: Math.Max(0, left - inset));
            _layerEditing.SetBounds(left, ScaleLogical(layerStart), blendField.Width, ScaleLogical(Theme.ControlHeight));
        }
        var canvasTop = (int)Math.Ceiling(LayerPanel.Bottom * 96f / DeviceDpi) + 16;
        Place(_canvasTitle, canvasTop, Theme.ControlHeight);
        var captionWidth = (int)(width * 0.48);
        Place(_canvas, canvasTop + 36, 24, controlWidth: captionWidth);
        _canvasValue.SetBounds(inset + captionWidth, _canvas.Top, width - captionWidth, _canvas.Height);
        Place(_background, canvasTop + 60, 24, controlWidth: captionWidth);
        _backgroundValue.SetBounds(inset + captionWidth, _background.Top, width - captionWidth, _background.Height);
        Place(_canvasSettings, canvasTop + 92, Theme.ControlHeight);
        const int canvasHeight = 92;
        _canvas.Visible = _canvasValue.Visible = _collapse.ShowsRow(_canvasTitle, 28, canvasHeight);
        _background.Visible = _backgroundValue.Visible = _collapse.ShowsRow(_canvasTitle, 52, canvasHeight);
        _canvasSettings.Visible = _collapse.ShowsRow(_canvasTitle, canvasHeight, canvasHeight);
        var playbackTop = canvasTop + Theme.ControlHeight + 16 + (int)Math.Round(_collapse.BlockHeight(_canvasTitle, canvasHeight));
        LayoutPlaybackViewControls(inset, width, playbackTop);
        PreferredHeight = ScaleLogical(playbackTop + PlaybackViewHeight + 16);
        if (Height != PreferredHeight) Height = PreferredHeight;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        SvgIcons.Draw(e.Graphics, SvgIconKind.InspectorProperties,
            new Rectangle(ScaleLogical(InspectorModuleStyle.SectionInset), ScaleLogical(21), ScaleLogical(18), ScaleLogical(18)), Theme.PanelSecondaryText);
        InspectorModuleStyle.DrawDivider(this, e.Graphics, ScaleLogical(54));
        var gap = ScaleLogical(7);
        InspectorModuleStyle.DrawSection(e.Graphics, _projectTitle, _layerTitle.Top - gap, _saveState.Right);
        InspectorModuleStyle.DrawSection(e.Graphics, _layerTitle, _canvasTitle.Top - gap);
        InspectorModuleStyle.DrawSection(e.Graphics, _canvasTitle, _enterPlaybackTitle.Top - gap);
        InspectorModuleStyle.DrawSection(e.Graphics, _enterPlaybackTitle, Height - gap);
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
