namespace VectorAnimationEngine;

internal sealed class MinecraftSceneExtensionPanel : UserControl
{
    private readonly Label _title = new() { Text = "Minecraft Scene", UseMnemonic = false };
    private readonly ThemedScrollPanel _scroll = new() { IsInspectorPage = true, ScrollOverClosedSelectors = true };
    private readonly ModernTextInput _source = new() { ReadOnly = true, AccessibleName = "Section JSON" };
    private readonly ModernTextInput _textures = new() { ReadOnly = true, AccessibleName = "Texture folder" };
    private readonly ModernTextInput _mapping = new() { ReadOnly = true, AccessibleName = "Texture map (optional)" };
    private readonly ModernNumericUpDown _size = new()
    {
        Minimum = 1, Maximum = 512, Value = MinecraftSectionImport.DefaultCellSize, Suffix = "px", ShowSuffix = true,
        MouseWheelChangesValue = false, AccessibleName = "Block size"
    };
    private readonly ModernToggleSwitch _lighting = new() { AutoSize = false, Checked = true, AccessibleName = "Block lighting" };
    private readonly ModernToggleSwitch _nightVision = new() { AutoSize = false, Checked = true, AccessibleName = "Night vision" };
    private readonly ComboBox _lightQuality = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Lighting quality" };
    private readonly ModernToggleSwitch _editable = new() { AutoSize = false, Checked = true, AccessibleName = "Grid layers" };
    private readonly ComboBox _blockTool = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Block tool" };
    private readonly MinecraftBlockPalette _palette = new();
    private readonly Label _paletteCaption = new()
    {
        AutoEllipsis = true, UseMnemonic = false, ForeColor = Theme.Muted, Margin = Padding.Empty
    };
    // Shown until a chunk is open: the brush tools live on the Stage only inside a chunk, so the
    // panel has to say where they are instead of showing an empty, disabled palette.
    private readonly Label _blockHint = new()
    {
        AutoEllipsis = false, UseMnemonic = false, ForeColor = Theme.Muted, Margin = Padding.Empty
    };
    private readonly Label _editTarget = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.PanelValueText, UseMnemonic = false };
    private readonly Label _editStatus = new() { ForeColor = Theme.PanelValueText, UseMnemonic = false };
    private SceneBlockGrid? _grid;
    private SceneBlockChunk? _activeChunk;
    private readonly Label _status = new()
    {
        Font = Theme.UiFont(), ForeColor = Theme.PanelValueText, UseMnemonic = false,
        Margin = Padding.Empty
    };
    private readonly Button _generate;
    private readonly Button _backFromChunk;
    // Absolutely positioned like every other full-width row: a Dock style here would fight
    // LayoutInspector and make the button jump between passes.
    private readonly Button _horizon = new() { Dock = DockStyle.None, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Section[] _sections;
    private readonly ToolTip _tooltips = new();
    private readonly Dictionary<Control, string> _tooltipKeys = new();
    private readonly CancellationTokenSource _lifetime = new();
    private bool _busy;
    private bool _layingOut;
    private bool _syncingTool;
    private bool _blockSectionExpanded = true;

    private sealed record Section(InspectorModuleStyle.Section Group,
        (Label Caption, Control Editor)[] Fields, Control[] FullWidthRows);

    private Task? _loadEditorBlockNames;
    internal event Action<MinecraftSectionImport.Plan>? GenerateRequested;
    internal event Action? ExitChunkRequested;
    // Locate is what the black and white arrows do inside a chunk; the panel list and the toolbar
    // icons switch the workspace to the block brush for the other two, and even those fall back to
    // Locate as soon as an arrow is active again.
    internal enum BlockTool { Locate, Erase, Paint }
    private bool Editing => _grid is not null && _activeChunk.HasValue;
    internal BlockTool Tool => (BlockTool)Math.Max(0, _blockTool.SelectedIndex);
    internal int Material => _palette.SelectedIndex;
    internal Func<string, BitmapImageRaster?>? RasterResolver { get; set; }
    internal event Action? ToolChanged;
    internal event Action<int>? MaterialChanged;
    private SceneBlockLightQuality LightQuality => _lightQuality.SelectedIndex switch
    {
        1 => SceneBlockLightQuality.Medium,
        2 => SceneBlockLightQuality.HighDetailed,
        _ => SceneBlockLightQuality.Low
    };
    private sealed record MaterialChoice(int Index, string Name)
    {
        public override string ToString() => Name;
    }

    public MinecraftSceneExtensionPanel()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Panel;
        AccessibleName = "Minecraft Scene";
        SetStyle(ControlStyles.ResizeRedraw, true);
        _scroll.ContentPadding = new Padding(0, 0, 2, 4);
        InspectorModuleStyle.StylePageTitle(_title);
        Theme.StyleToolTip(_tooltips);
        InspectorModuleStyle.StyleField(_size);
        InspectorModuleStyle.StyleField(_blockTool);
        _paletteCaption.Font = Theme.UiFont();
        _paletteCaption.Text = "Block material";
        _blockHint.Font = Theme.UiFont();
        // Set the text before subscribing: TextChanged relayouts, and the sections do not exist yet.
        _blockHint.Text = "Double-click a chunk on the Stage to open it. The block paint and erase tools then appear on the bottom toolbar.";
        _blockHint.TextChanged += (_, _) => LayoutInspector();
        InspectorModuleStyle.StyleField(_lightQuality);
        _lightQuality.Items.AddRange(["Low", "Medium", "High"]);
        _lightQuality.SelectedIndex = 2;
        _blockTool.Items.AddRange(["Locate", "Remove block", "Place block"]);
        _blockTool.SelectedIndex = 0;
        _blockTool.Enabled = _palette.Enabled = false;
        _blockTool.SelectedIndexChanged += (_, _) =>
        {
            UpdateBlockControls();
            if (!_syncingTool) ToolChanged?.Invoke();
        };
        _palette.BlockChosen += index => MaterialChanged?.Invoke(index);
        _textures.Text = MinecraftSectionImport.DefaultTextureDirectory(AppContext.BaseDirectory);
        _status.Text = "";
        _generate = CreateAction("Generate Scene", primary: true);
        _backFromChunk = CreateAction("Back to MC scene");
        _backFromChunk.Click += (_, _) => ExitChunkRequested?.Invoke();
        _sections =
        [
            CreateSection("Block editing", [Field("Active layer", _editTarget),
                Field("Block tool", _blockTool)],
                [_blockHint, _editStatus, _paletteCaption, _palette, _backFromChunk],
                expanded: false),
            CreateSection("Scene source",
            [
                Field("Section JSON", PathPicker(_source, () => PickFile(_source, "Section JSON"))),
                Field("Texture folder", PathPicker(_textures, PickDirectory)),
                Field("Texture map", PathPicker(_mapping, () => PickFile(_mapping, "Texture map (optional)"), optional: true))
            ]),
            CreateSection("Scene layout", [Field("Block size", _size), Field("Grid layers", _editable),
                Field("Block lighting", _lighting), Field("Night vision", _nightVision), Field("Lighting quality", _lightQuality)]),
            CreateSection("Scene generation", [], [_status, _generate, _horizon])
        ];
        _blockSectionExpanded = _sections[0].Group.Heading.Expanded;
        Controls.AddRange([_title, _scroll]);
        _scroll.Content.SizeChanged += (_, _) => LayoutInspector();
        _status.TextChanged += (_, _) => LayoutInspector();
        _editStatus.TextChanged += (_, _) => LayoutInspector();

        _generate.Click += async (_, _) => await GenerateAsync();
        foreach (var path in new[] { _source, _textures, _mapping })
        {
            _tooltips.SetToolTip(path, path.Text);
            path.TextChanged += (_, _) =>
            {
                _tooltips.SetToolTip(path, path.Text);
                ResetPlan();
            };
        }
        _size.ValueChanged += (_, _) => ResetPlan();
        _lighting.CheckedChanged += (_, _) =>
        {
            _lightQuality.Enabled = _lighting.Checked;
            _nightVision.Enabled = _lighting.Checked;
            ResetPlan();
        };
        _lightQuality.SelectedIndexChanged += (_, _) => ResetPlan();
        _nightVision.CheckedChanged += (_, _) => ResetPlan();
        _editable.CheckedChanged += (_, _) => ResetPlan();
        _horizon.Text = "Show terrain range";
        _horizon.AccessibleName = "Show terrain range";
        Theme.StyleStandardButton(_horizon);
        _horizon.Click += (_, _) => ReportHorizon();
        UpdateButtons();
        UiLocalization.Watch(this);
        UiLocalization.LanguageChanged += RefreshLocalizedToolTips;
    }

    private void SetLocalizedToolTip(Control control, string key)
    {
        _tooltipKeys[control] = key;
        _tooltips.SetToolTip(control, UiLocalization.T(key));
    }

    private void RefreshLocalizedToolTips()
    {
        foreach (var (control, key) in _tooltipKeys)
            _tooltips.SetToolTip(control, UiLocalization.T(key));
    }

    private static Button CreateAction(string title, bool primary = false)
    {
        var button = new Button { Text = title, AutoEllipsis = true, Margin = Padding.Empty, AccessibleName = title };
        Theme.StyleStandardButton(button, primary);
        return button;
    }

    internal void ShowGenerated(string name)
    {
        // The result stays in the status line; another generation starts from Generate Scene again.
        SetStatus("Scene created: {0}", name);
        UpdateButtons();
    }

    internal void ShowGenerationError(string detail)
    {
        var message = UiLocalization.T("Could not generate the Minecraft scene.")
            + Environment.NewLine + UiLocalization.TranslateKnownText(detail);
        UiLocalization.SetDataText(_status, () => message);
        ModernMessageDialog.Show(FindForm(), message, UiLocalization.T("Generate Scene"),
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void SetStatus(string text, params object[] args) =>
        UiLocalization.SetDataText(_status, () => string.Format(UiLocalization.T(text), args));

    internal void BindBlockEditor(SceneBlockGrid? grid, string? layerName)
    {
        if (!ReferenceEquals(_grid, grid))
        {
            _grid = grid;
            EndChunkEditing();
            _blockTool.SelectedIndex = 0;
            _palette.Bind(grid, RasterResolver);
            _editStatus.Text = "";
            UpdateBlockControls();
            if (grid is not null && !MinecraftBlockNames.IsLoaded)
                _loadEditorBlockNames ??= LoadEditorBlockNamesAsync(_lifetime.Token);
        }
        UiLocalization.SetDataText(_editTarget, layerName ?? "-");
    }

    internal void BeginChunkEditing(SceneBlockChunk chunk)
    {
        if (_activeChunk == chunk) return;
        if (_activeChunk is null) _blockSectionExpanded = _sections[0].Group.Heading.Expanded;
        _activeChunk = chunk;
        UpdateBlockControls();
        _sections[0].Group.Heading.SetExpanded(true);
        UiLocalization.SetDataText(_sections[0].Group.Heading, () => _grid is { SectionDepth: > 0 }
            ? $"{UiLocalization.T("MC Chunk")} ({chunk.X}, {chunk.Y}, {chunk.Z})"
            : $"{UiLocalization.T("MC Chunk")} ({chunk.X}, {chunk.Y})");
        LayoutInspector();
    }

    internal void EndChunkEditing()
    {
        if (_activeChunk is null) return;
        _activeChunk = null;
        UpdateBlockControls();
        UiLocalization.SetDataText(_sections[0].Group.Heading, () => UiLocalization.T("Block editing"));
        _sections[0].Group.Heading.SetExpanded(_blockSectionExpanded);
        LayoutInspector();
    }

    internal void ReportBlockEdit(string message) => _editStatus.Text = message;

    /// <summary>
    /// Summarizes the terrain body the export detected: rows at or below the horizon use the
    /// cross-section fill, rows above it are air or blocks added on the surface.
    /// </summary>
    private void ReportHorizon()
    {
        if (_grid is not { HasHorizon: true } grid)
        {
            SetStatus("This layer has no terrain range yet. Import the section JSON again.");
            return;
        }
        var terrain = 0;
        var top = int.MaxValue;
        var bottom = -1;
        for (var y = 0; y < grid.Rows; y++)
            for (var x = 0; x < grid.Columns; x++)
            {
                var row = grid.Horizon(x, y);
                if (row < 0 || y < row) continue;
                terrain++;
                top = Math.Min(top, row);
                bottom = Math.Max(bottom, row);
            }
        if (terrain == 0)
        {
            SetStatus("No terrain range was detected in this layer.");
            return;
        }
        SetStatus("Terrain range: {0} cells, horizon rows {1}-{2}.", terrain, top + 1, bottom + 1);
    }

    internal void SelectMaterial(int material) => _palette.Select(material);

    internal void SelectTool(BlockTool tool)
    {
        _syncingTool = true;
        try
        {
            var index = (int)tool;
            if (index >= 0 && index < _blockTool.Items.Count) _blockTool.SelectedIndex = index;
        }
        finally
        {
            _syncingTool = false;
        }
        UpdateBlockControls();
    }

    private void UpdateBlockControls()
    {
        _blockTool.Enabled = Editing;
        _palette.Enabled = Editing;
        // Row visibility is owned by LayoutInspector so the palette, its caption and the hint never
        // fight over Visible; only the enablement and the relayout belong here.
        LayoutInspector();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_sections is not null) LayoutInspector();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        SvgIcons.Draw(e.Graphics, SvgIconKind.MinecraftScene,
            new Rectangle(ScaleMetric(InspectorModuleStyle.SectionInset), ScaleMetric(21), ScaleMetric(18), ScaleMetric(18)), Theme.PanelSecondaryText);
        InspectorModuleStyle.DrawDivider(this, e.Graphics, ScaleMetric(InspectorModuleStyle.PageHeaderHeight));
    }

    private void LayoutInspector()
    {
        if (_layingOut || IsDisposed || _sections is null) return;
        _layingOut = true;
        _scroll.SuspendContentLayout();
        try
        {
            var inset = ScaleMetric(InspectorModuleStyle.SectionInset);
            var headerHeight = ScaleMetric(InspectorModuleStyle.PageHeaderHeight);
            var titleLeft = inset + ScaleMetric(24);
            _title.SetBounds(titleLeft, ScaleMetric(16), Math.Max(1, ClientSize.Width - titleLeft - inset), ScaleMetric(28));
            _scroll.SetBounds(0, headerHeight, ClientSize.Width, Math.Max(1, ClientSize.Height - headerHeight));
            var columnWidth = Math.Max(1, _scroll.ContentViewportWidth - _scroll.ContentPadding.Horizontal);
            var width = Math.Max(1, columnWidth - 2 * inset);
            var fieldHeight = ScaleMetric(Theme.ControlHeight);
            var gap = ScaleMetric(8);
            var split = (int)Math.Floor(width * 0.48f);
            var top = ScaleMetric(4);
            foreach (var section in _sections)
            {
                var y = 0;
                foreach (var (caption, editor) in section.Fields)
                {
                    if (editor is TableLayoutPanel picker)
                    {
                        // File paths need the whole row, especially when Clear is available.
                        caption.SetBounds(0, y, width, caption.Font.Height + ScaleMetric(4));
                        y = caption.Bottom + ScaleMetric(4);
                        foreach (ColumnStyle column in picker.ColumnStyles)
                            if (column.SizeType == SizeType.Absolute) column.Width = fieldHeight + ScaleMetric(4);
                        picker.SetBounds(0, y, width, fieldHeight);
                    }
                    else
                    {
                        caption.SetBounds(0, y, Math.Max(1, split - gap), fieldHeight);
                        editor.SetBounds(split, y, width - split, fieldHeight);
                    }
                    y += fieldHeight + gap;
                }
                foreach (var row in section.FullWidthRows)
                {
                    var visible = row == _blockHint ? !Editing
                        : row == _palette || row == _paletteCaption || row == _editStatus || row == _backFromChunk ? Editing
                        : true;
                    if (row is Label label && label.Text.Length == 0) visible = false;
                    row.Visible = visible;
                    if (!visible) continue;
                    var height = row switch
                    {
                        Label status => TextRenderer.MeasureText(status.Text, status.Font, new Size(width, int.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + ScaleMetric(4),
                        MinecraftBlockPalette palette => palette.PreferredHeight,
                        _ => fieldHeight
                    };
                    row.SetBounds(0, y, width, height);
                    y += height + gap;
                }
                top = section.Group.Arrange(top, columnWidth, y);
            }
        }
        finally
        {
            try { _scroll.ResumeContentLayout(performLayout: true); }
            finally { _layingOut = false; }
        }
    }

    private Section CreateSection(string title, (Label Caption, Control Editor)[] fields, Control[]? fullWidthRows = null,
        bool expanded = true)
    {
        var group = new InspectorModuleStyle.Section(title, LayoutInspector, expanded);
        var rows = fullWidthRows ?? [];
        foreach (var (caption, editor) in fields) group.Body.Controls.AddRange([caption, editor]);
        group.Body.Controls.AddRange(rows);
        _scroll.Content.Controls.Add(group);
        return new Section(group, fields, rows);
    }

    private (Label Caption, Control Editor) Field(string title, Control editor)
    {
        var caption = InspectorModuleStyle.CreateFieldLabel(title);
        caption.Dock = DockStyle.None;
        caption.Margin = editor.Margin = Padding.Empty;
        SetLocalizedToolTip(caption, editor.AccessibleName ?? title);
        return (caption, editor);
    }

    private int ScaleMetric(int logical) => (int)Math.Round(logical * DeviceDpi / 96d);

    private TableLayoutPanel PathPicker(ModernTextInput input, Action choose, bool optional = false)
    {
        InspectorModuleStyle.StyleField(input);
        var picker = new TableLayoutPanel
        {
            ColumnCount = optional ? 3 : 2, RowCount = 1, Padding = Padding.Empty, AccessibleName = input.AccessibleName
        };
        picker.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        picker.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.ControlHeight));
        if (optional) picker.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.ControlHeight));
        input.Dock = DockStyle.Fill;
        input.Margin = Padding.Empty;
        picker.Controls.Add(input, 0, 0);
        AddButton(SvgIconKind.MinecraftImportFile, "Browse...", choose, 1);
        if (optional) AddButton(SvgIconKind.Close, "Clear", () => input.Text = string.Empty, 2);
        return picker;

        void AddButton(SvgIconKind icon, string name, Action click, int column)
        {
            var button = new SvgIconButton(icon) { AccessibleName = name, Dock = DockStyle.Fill, Margin = new Padding(ScaleMetric(4), 0, 0, 0) };
            Theme.StyleStandardButton(button);
            button.Click += (_, _) => click();
            SetLocalizedToolTip(button, name);
            picker.Controls.Add(button, column, 0);
        }
    }

    private void PickFile(ModernTextInput target, string title)
    {
        using var dialog = new OpenFileDialog { Title = UiLocalization.T(title), Filter = "JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) target.Text = dialog.FileName;
    }

    private void PickDirectory()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = UiLocalization.T("Texture folder"), UseDescriptionForTitle = true, ShowNewFolderButton = false,
            SelectedPath = _textures.Text
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) _textures.Text = dialog.SelectedPath;
    }

    private void ResetPlan()
    {
        // Any input change invalidates the result shown for the previous generation.
        UiLocalization.SetDataText(_status, () => string.Empty);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _generate.Enabled = !_busy && _source.Text.Length > 0 && _textures.Text.Length > 0;
        SetLocalizedToolTip(_generate, "Generate Scene");
    }

    private async Task LoadEditorBlockNamesAsync(CancellationToken token)
    {
        try
        {
            await MinecraftBlockNames.EnsureLoadedAsync(token);
            if (!IsDisposed && !token.IsCancellationRequested && MinecraftBlockNames.IsLoaded)
                _palette.RefreshNames();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task GenerateAsync()
    {
        if (_busy || !_size.TryCommitInput()) return;
        var (source, textures, map, size, lighting, editable, quality, nightVision) = (_source.Text, _textures.Text, _mapping.Text,
            (int)_size.Value, _lighting.Checked, _editable.Checked, LightQuality, _nightVision.Checked);
        if (source.Length == 0 || textures.Length == 0) return;
        var token = _lifetime.Token;
        _busy = true;
        SetStatus("Generating scene...");
        UpdateButtons();
        try
        {
            var plan = await Task.Run(() => MinecraftSectionImport.Prepare(source, textures, map, size, lighting, token, editable, quality, nightVision), token);
            if (!MinecraftBlockNames.IsLoaded) await LoadEditorBlockNamesAsync(token);
            if (IsDisposed || token.IsCancellationRequested) return;
            if (source != _source.Text || textures != _textures.Text || map != _mapping.Text
                || size != (int)_size.Value || lighting != _lighting.Checked || editable != _editable.Checked
                || quality != LightQuality || nightVision != _nightVision.Checked) return;
            // Missing textures are tolerated: Prepare falls back to the placeholder texture, so the
            // plan reaches generation whenever the section itself is usable.
            GenerateRequested?.Invoke(plan);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or InvalidDataException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException
            or System.Runtime.InteropServices.ExternalException)
        {
            if (!IsDisposed && !token.IsCancellationRequested) ShowGenerationError(e.Message);
        }
        finally
        {
            _busy = false;
            if (!IsDisposed) UpdateButtons();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            UiLocalization.LanguageChanged -= RefreshLocalizedToolTips;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _tooltips.Dispose();
        }
        base.Dispose(disposing);
    }
}
