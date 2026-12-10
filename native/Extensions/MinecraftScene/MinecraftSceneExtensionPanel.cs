namespace VectorAnimationEngine;

internal sealed class MinecraftSceneExtensionPanel : UserControl
{
    private readonly Label _title = new() { Text = "Minecraft Scene", UseMnemonic = false };
    private readonly ThemedScrollPanel _scroll = new();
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
    private readonly Button _inspect;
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
    private const int MissingLinesShown = 8;

    private sealed record Section(Label Heading, ShotDirectorPanel.CameraSectionToggle Toggle,
        (Label Caption, Control Editor)[] Fields, Control[] FullWidthRows);

    private MinecraftSectionImport.Plan? PreparedPlan { get; set; }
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
        _scroll.ShowScrollBar = false;
        InspectorModuleStyle.StylePageTitle(_title);
        Theme.StyleToolTip(_tooltips);
        InspectorModuleStyle.StyleField(_size);
        InspectorModuleStyle.StyleField(_blockTool);
        _paletteCaption.Font = Theme.UiFont();
        _paletteCaption.Text = "Block material";
        _blockHint.Font = Theme.UiFont();
        // Set the text before subscribing: TextChanged relayouts, and the sections do not exist yet.
        _blockHint.Text = "Double-click a chunk on the Stage to open it. The block paint and erase tools then appear in the left toolbar.";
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
        _status.Text = "Not checked";
        _inspect = CreateAction("Check Scene");
        _generate = CreateAction("Generate Scene", primary: true);
        _backFromChunk = CreateAction("Back to MC scene");
        _backFromChunk.Click += (_, _) => ExitChunkRequested?.Invoke();
        var actions = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 1, Padding = Padding.Empty, Margin = Padding.Empty,
            AccessibleName = "Scene check actions"
        };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _inspect.Dock = _generate.Dock = DockStyle.Fill;
        _inspect.Margin = new Padding(0, 0, 4, 0);
        _generate.Margin = new Padding(4, 0, 0, 0);
        actions.Controls.Add(_inspect, 0, 0);
        actions.Controls.Add(_generate, 1, 0);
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
            CreateSection("Scene check", [], [_status, actions, _horizon])
        ];
        _blockSectionExpanded = _sections[0].Toggle.Expanded;
        Controls.AddRange([_title, _scroll]);
        _scroll.Content.SizeChanged += (_, _) => LayoutInspector();
        _scroll.Content.Paint += (_, e) =>
        {
            for (var i = 1; i < _sections.Length; i++)
                InspectorModuleStyle.DrawDivider(_scroll.Content, e.Graphics, _sections[i].Heading.Top - ScaleMetric(10));
        };
        _status.TextChanged += (_, _) => LayoutInspector();
        _editStatus.TextChanged += (_, _) => LayoutInspector();

        _inspect.Click += async (_, _) => await InspectAsync();
        _generate.Click += (_, _) =>
        {
            if (_size.TryCommitInput() && !_busy && PreparedPlan is { } plan)
                GenerateRequested?.Invoke(plan);
        };
        foreach (var path in new[] { _source, _textures, _mapping }) path.TextChanged += (_, _) => ResetPlan();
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
        // The plan is consumed: keep the button disabled so a second click cannot add another
        // identical scene and a duplicate set of textures.
        PreparedPlan = null;
        SetStatus("Scene created: {0}", name);
        UpdateButtons();
    }

    internal void ShowGenerationError(string detail) =>
        UiLocalization.SetDataText(_status, () => UiLocalization.T("Could not generate the Minecraft scene.")
            + "\n" + UiLocalization.TranslateKnownText(detail));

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
        _activeChunk = chunk;
        UpdateBlockControls();
        if (!_sections[0].Toggle.Expanded)
        {
            _blockSectionExpanded = false;
            _sections[0].Toggle.SetExpanded(true);
        }
        UiLocalization.SetDataText(_sections[0].Heading, () => _grid is { SectionDepth: > 0 }
            ? $"{UiLocalization.T("MC Chunk")} ({chunk.X}, {chunk.Y}, {chunk.Z})"
            : $"{UiLocalization.T("MC Chunk")} ({chunk.X}, {chunk.Y})");
        LayoutInspector();
    }

    internal void EndChunkEditing()
    {
        if (_activeChunk is null) return;
        _activeChunk = null;
        UpdateBlockControls();
        UiLocalization.SetDataText(_sections[0].Heading, () => UiLocalization.T("Block editing"));
        if (!_blockSectionExpanded) _sections[0].Toggle.SetExpanded(false);
        _blockSectionExpanded = _sections[0].Toggle.Expanded;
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
            new Rectangle(ScaleMetric(16), ScaleMetric(21), ScaleMetric(18), ScaleMetric(18)), Theme.PanelSecondaryText);
        InspectorModuleStyle.DrawDivider(this, e.Graphics, ScaleMetric(InspectorModuleStyle.PageHeaderHeight));
    }

    private void LayoutInspector()
    {
        if (_layingOut || IsDisposed || _sections is null) return;
        _layingOut = true;
        _scroll.SuspendContentLayout();
        var changed = false;
        try
        {
            var inset = ScaleMetric(16);
            var headerHeight = ScaleMetric(InspectorModuleStyle.PageHeaderHeight);
            var titleLeft = inset + ScaleMetric(24);
            changed |= SetBoundsIfChanged(_title, titleLeft, inset,
                ClientSize.Width - titleLeft - inset, ScaleMetric(28));
            changed |= SetBoundsIfChanged(_scroll, 0, headerHeight,
                ClientSize.Width, ClientSize.Height - headerHeight);

            // Take the column width from the panel itself. The scroll host hides its rail, so the
            // content is exactly as wide as the panel; reading the content control here would make
            // this pass depend on the previous one, and a label sitting on a wrap boundary would
            // change height on every refresh - the hover "jump" symptom.
            var width = Math.Max(1, ClientSize.Width - 2 * inset);
            var headingHeight = ScaleMetric(28);
            var fieldHeight = ScaleMetric(Theme.ControlHeight);
            var rowStep = ScaleMetric(Theme.InspectorRowHeightComfortable);
            var gap = ScaleMetric(8);
            var captionColumn = (int)Math.Floor(width * 0.48f);
            var top = ScaleMetric(6);
            _scroll.ContentPadding = new Padding(0, 0, 0, gap);

            foreach (var section in _sections)
            {
                changed |= SetBoundsIfChanged(section.Heading, inset, top, width - headingHeight - gap, headingHeight);
                changed |= SetBoundsIfChanged(section.Toggle, inset + Math.Max(0, width - headingHeight), top,
                    headingHeight, headingHeight);
                top += ScaleMetric(36);
                var expanded = section.Toggle.Expanded;
                foreach (var (caption, editor) in section.Fields)
                {
                    changed |= SetVisibleIfChanged(caption, expanded);
                    changed |= SetVisibleIfChanged(editor, expanded);
                    if (!expanded) continue;
                    var labelHeight = Math.Min(fieldHeight, caption.Font.Height + ScaleMetric(4));
                    changed |= SetBoundsIfChanged(caption, inset, top + (fieldHeight - labelHeight) / 2,
                        captionColumn - gap, labelHeight);
                    changed |= SetBoundsIfChanged(editor, inset + captionColumn, top, width - captionColumn, fieldHeight);
                    top += rowStep;
                }
                foreach (var row in section.FullWidthRows)
                {
                    var visible = expanded;
                    if (ReferenceEquals(row, _backFromChunk) && _activeChunk is null) visible = false;
                    if (ReferenceEquals(row, _blockHint) && Editing) visible = false;
                    if (ReferenceEquals(row, _palette) || ReferenceEquals(row, _paletteCaption)
                        || ReferenceEquals(row, _editStatus)) visible &= Editing;
                    if (!visible)
                    {
                        changed |= SetVisibleIfChanged(row, false);
                        continue;
                    }
                    var status = row as Label;
                    var rowHeight = status is not null
                        ? (status.Text.Length == 0 ? 0 : TextRenderer.MeasureText(status.Text, status.Font, new Size(width, int.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height)
                        : row is MinecraftBlockPalette palette ? palette.PreferredHeight
                        : fieldHeight;
                    if (rowHeight <= 0)
                    {
                        changed |= SetVisibleIfChanged(row, false);
                        continue;
                    }
                    changed |= SetVisibleIfChanged(row, true);
                    changed |= SetBoundsIfChanged(row, inset, top, width, rowHeight);
                    top += status is not null ? rowHeight + gap : rowHeight + ScaleMetric(4);
                }
                top += gap;
            }
        }
        finally
        {
            _scroll.ResumeContentLayout(performLayout: true);
            _layingOut = false;
        }
        if (changed) _scroll.Content.Invalidate();
    }

    private static bool SetBoundsIfChanged(Control control, int x, int y, int width, int height)
    {
        var bounds = new Rectangle(x, y, Math.Max(1, width), Math.Max(1, height));
        if (control.Bounds == bounds) return false;
        control.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        return true;
    }

    private static bool SetVisibleIfChanged(Control control, bool visible)
    {
        if (control.Visible == visible) return false;
        control.Visible = visible;
        return true;
    }

    private Section CreateSection(string title, (Label Caption, Control Editor)[] fields, Control[]? fullWidthRows = null,
        bool expanded = true)
    {
        var heading = InspectorModuleStyle.CreateTextLabel();
        heading.Text = title;
        heading.Font = Theme.UiFont(Theme.InspectorSectionFontSize);
        heading.ForeColor = Theme.Text;
        heading.Margin = Padding.Empty;
        heading.Cursor = Cursors.Hand;
        var toggle = new ShotDirectorPanel.CameraSectionToggle(title, expanded) { Margin = Padding.Empty };
        Theme.StyleButton(toggle);
        heading.Click += (_, _) =>
        {
            toggle.Focus();
            toggle.PerformClick();
        };
        toggle.Click += (_, _) => LayoutInspector();
        var rows = fullWidthRows ?? [];
        _scroll.Content.Controls.AddRange([heading, toggle]);
        foreach (var (caption, editor) in fields) _scroll.Content.Controls.AddRange([caption, editor]);
        _scroll.Content.Controls.AddRange(rows);
        return new Section(heading, toggle, fields, rows);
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

    private Control PathPicker(ModernTextInput input, Action choose, bool optional = false)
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
        AddButton(SvgIconKind.Open, "Browse...", choose, 1);
        if (optional) AddButton(SvgIconKind.Close, "Clear", () => input.Text = string.Empty, 2);
        return picker;

        void AddButton(SvgIconKind icon, string name, Action click, int column)
        {
            var button = new SvgIconButton(icon) { AccessibleName = name, Dock = DockStyle.Fill, Margin = new Padding(4, 0, 0, 0) };
            Theme.StyleToolbarButton(button);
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
        PreparedPlan = null;
        SetStatus("Not checked");
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _inspect.Enabled = !_busy && _source.Text.Length > 0 && _textures.Text.Length > 0;
        _generate.Enabled = !_busy && PreparedPlan is not null;
        SetLocalizedToolTip(_generate, _generate.Enabled ? "Generate Scene" : "Check the scene first.");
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

    private async Task InspectAsync()
    {
        if (_busy || !_size.TryCommitInput()) return;
        var (source, textures, map, size, lighting, editable, quality, nightVision) = (_source.Text, _textures.Text, _mapping.Text,
            (int)_size.Value, _lighting.Checked, _editable.Checked, LightQuality, _nightVision.Checked);
        var token = _lifetime.Token;
        _busy = true;
        PreparedPlan = null;
        SetStatus("Checking scene...");
        UpdateButtons();
        try
        {
            var plan = await Task.Run(() => MinecraftSectionImport.Prepare(source, textures, map, size, lighting, token, editable, quality, nightVision), token);
            if (!MinecraftBlockNames.IsLoaded) await LoadEditorBlockNamesAsync(token);
            if (IsDisposed || token.IsCancellationRequested) return;
            if (source != _source.Text || textures != _textures.Text || map != _mapping.Text
                || size != (int)_size.Value || lighting != _lighting.Checked || editable != _editable.Checked
                || quality != LightQuality || nightVision != _nightVision.Checked) return;
            PreparedPlan = plan;
            object[] dimensions = [plan.Tiles.Length, plan.SourceCount, plan.SectionDepth > 0
                ? SceneBlockChunk.CountFor(plan.SectionDepth) : plan.Tiles.Select(tile => tile.Depth).Distinct().Count(),
                plan.Width, plan.Height];
            int? shaded = plan.ProceduralLighting ? plan.Tiles.Count(tile => tile.ShadowCorners != 0) : null;
            var hidden = plan.MissingHiddenCount;
            var missing = plan.MissingCount;
            var shown = plan.Missing.Take(MissingLinesShown).ToArray();
            UiLocalization.SetDataText(_status, () =>
            {
                var summary = string.Format(UiLocalization.T("{0} visible / {1} source blocks   |   {2} depth layers\n{3} × {4} px"), dimensions);
                if (shaded is { } count) summary += "\n" + string.Format(UiLocalization.T("Shaded blocks: {0}"), count);
                if (hidden > 0) summary += "\n" + string.Format(UiLocalization.T("Missing hidden block textures: {0}"), hidden);
                if (missing == 0) return summary;
                var remaining = missing - shown.Length;
                return summary + "\n\n"
                    + string.Format(UiLocalization.T("Missing textures ({0}):"), missing) + "\n"
                    + string.Join("\n", shown)
                    + (remaining > 0 ? "\n" + string.Format(UiLocalization.T("... and {0} more"), remaining) : "")
                    + "\n" + UiLocalization.T("Missing textures will use the placeholder texture.");
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or InvalidDataException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException
            or System.Runtime.InteropServices.ExternalException)
        {
            if (!IsDisposed && !token.IsCancellationRequested)
                UiLocalization.SetDataText(_status, () => UiLocalization.T("Could not check the scene.")
                    + "\n" + UiLocalization.TranslateKnownText(e.Message));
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
