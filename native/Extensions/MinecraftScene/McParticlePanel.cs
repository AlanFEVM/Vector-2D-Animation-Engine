using static VectorAnimationEngine.McParticleControls;

namespace VectorAnimationEngine;

internal sealed class McParticlePanel : UserControl
{
    internal event Action<McParticleSettings>? AddRequested, BindRequested, UpdateRequested;
    internal event Action? BakeRequested, DeleteRequested, BreakRequested, AddColliderRequested, ClearCollidersRequested;
    internal event Action<string?>? EffectSelected;

    private readonly Label _title = new();
    private readonly ComboBox _effects = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ModernTextInput _search = new() { SearchAppearance = true };
    private readonly ThemedScrollPanel _catalog = new() { UseDocumentScrollBar = true, BackColor = Theme.Field };
    private readonly McParticleGallery _grid;
    private readonly Segments _filters;
    private readonly McParticleControls _editor;
    private readonly Label _status = InspectorModuleStyle.CreateTextLabel();
    private readonly Button _primary, _bind, _bake, _delete, _clearColliders;
    private (string Id, string Name)[] _entries = [];
    private McParticleSettings? _original;
    private string? _selected;
    private int _filter;
    private float _fps = 24;
    private bool _canBreak;
    private bool _binding;
    private int _colliderCount;

    internal McParticlePanel()
    {
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Panel;
        DoubleBuffered = true;
        InspectorModuleStyle.StylePageTitle(_title);
        Caption(_title, "MC Particles", "MC 粒子");
        InspectorModuleStyle.StyleField(_effects);
        _effects.SelectionChangeCommitted += (_, _) =>
        {
            if (_binding || _effects.SelectedIndex < 0) return;
            EffectSelected?.Invoke(_effects.SelectedIndex == 0 ? null : _entries[_effects.SelectedIndex - 1].Id);
        };
        var library = new Panel { BackColor = InspectorModuleStyle.SectionSurface };
        InspectorModuleStyle.StyleField(_search);
        _grid = new McParticleGallery(_catalog);
        _catalog.Content.Controls.Add(_grid);
        _filters = new Segments([("All", "全部"), ("Seq.", "序列"), ("Still", "单帧"), ("Sets", "预设")], ChangeFilter);
        _search.TextChanged += (_, _) => ChangeFilter(_filter);
        _grid.Chosen += Choose;
        library.Controls.AddRange([_search, _filters, _catalog]);
        library.SizeChanged += (_, _) =>
        {
            var gap = LogicalToDeviceUnits(8);
            _search.SetBounds(0, 0, library.Width, Math.Max(LogicalToDeviceUnits(Theme.ControlHeight), _search.PreferredFieldHeight));
            _filters.SetBounds(0, _search.Bottom + gap, library.Width, LogicalToDeviceUnits(28));
            _catalog.SetBounds(0, _filters.Bottom + gap, library.Width, Math.Max(1, library.Height - _filters.Bottom - gap));
        };
        _editor = new McParticleControls(library);
        _clearColliders = Command("Clear colliders", "清空碰撞体", () => ClearCollidersRequested?.Invoke());
        _editor.ExtraSection("Static colliders", "静态碰撞体",
            Command("Use selection as collider", "将选区设为碰撞体", () => AddColliderRequested?.Invoke()),
            _clearColliders);
        _primary = Command("Add to stage", "添加到舞台", () =>
        {
            if (_selected is null) AddRequested?.Invoke(_editor.Settings);
            else UpdateRequested?.Invoke(_editor.Settings);
        });
        Theme.StylePrimaryButton(_primary);
        _bind = Command("Bind to selection", "绑定选中对象", () => BindRequested?.Invoke(_editor.Settings));
        _bake = Command("Bake frames", "转为逐帧", () => BakeRequested?.Invoke());
        _delete = Command("Delete", "删除", () => DeleteRequested?.Invoke());
        Theme.StyleDangerButton(_delete);
        Controls.AddRange([_title, _effects, _editor, _status, _primary, _bind, _bake, _delete]);
        ChangeFilter(0);
        NewDraft("flame");
        UiLocalization.Watch(this);
        UiLocalization.LanguageChanged += LanguageChanged;
        LanguageChanged();
    }

    private void ChangeFilter(int filter)
    {
        _filter = filter;
        _filters.Mark(filter);
        _grid.Filter(_search.Text, filter);
    }

    private void Choose(string id)
    {
        if (id == "block_break")
        {
            if (_canBreak) BreakRequested?.Invoke();
            else Report(L("Select a block in an editable chunk.", "请先在可编辑区块中选中方块。"));
            return;
        }
        if (_selected is not null) EffectSelected?.Invoke(null);
        NewDraft(id);
        Report("");
    }

    private void NewDraft(string id)
    {
        _grid.Highlight(id, reveal: false);
        _editor.LoadDraft(new McParticleSettings { Id = id, Seed = Random.Shared.Next(1, 1000000) }, null, _fps);
    }

    internal void Bind(IReadOnlyList<(string Id, string Name)> effects, string? selectedId,
        McParticleSettings? settings, Bitmap? blockTexture, float fps, bool canBreak, int colliderCount)
    {
        if (_binding) return;
        _binding = true;
        try
        {
            _canBreak = canBreak;
            if (_colliderCount != colliderCount)
            {
                _colliderCount = colliderCount;
                RefreshColliders();
            }
            if (settings is null || selectedId is null || !effects.Any(item => item.Id == selectedId))
            {
                selectedId = null;
                settings = null;
            }
            var selectionChanged = _selected != selectedId;
            var reload = selectionChanged || settings != _original;
            var listChanged = !effects.SequenceEqual(_entries);
            _selected = selectedId;
            _original = settings;
            if (listChanged) _entries = effects.ToArray();
            if (listChanged || selectionChanged) RefreshSelection();
            if (reload)
            {
                _fps = fps;
                if (settings is null) NewDraft("flame");
                else
                {
                    _grid.Highlight(settings.Id);
                    _editor.LoadDraft(settings, blockTexture, fps);
                }
                if (selectionChanged) Report("");
                RefreshActions();
            }
            else if (_fps != fps)
            {
                _fps = fps;
                _editor.LoadDraft(_editor.Settings, blockTexture, fps);
            }
        }
        finally { _binding = false; }
    }

    private void LanguageChanged()
    {
        _search.PlaceholderText = _search.AccessibleName = L("Search by name or ID", "搜索粒子名称或 ID");
        _effects.AccessibleName = L("Scene effects", "场景粒子");
        _grid.AccessibleName = L("Particle library", "粒子库");
        _grid.Invalidate();
        RefreshSelection();
        RefreshActions();
        RefreshColliders();
    }

    private void RefreshSelection()
    {
        _effects.BeginUpdate();
        try
        {
            _effects.Items.Clear();
            _effects.Items.Add(L("New particle effect", "新建粒子效果"));
            foreach (var (_, name) in _entries) _effects.Items.Add(name);
            _effects.SelectedIndex = 1 + Array.FindIndex(_entries, entry => entry.Id == _selected);
        }
        finally { _effects.EndUpdate(); }
    }

    private void RefreshActions()
    {
        var editing = _selected is not null;
        Caption(_primary, editing ? "Apply changes" : "Add to stage", editing ? "应用更改" : "添加到舞台");
        _bind.Visible = !editing;
        _bake.Visible = _delete.Visible = editing;
    }

    private void RefreshColliders()
    {
        UiLocalization.SetDataText(_clearColliders, $"{L("Clear colliders", "清空碰撞体")} ({_colliderCount})");
        _clearColliders.Enabled = _colliderCount > 0;
    }

    internal void Report(string message) => UiLocalization.SetDataText(_status, message);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        SvgIcons.Draw(e.Graphics, SvgIconKind.MinecraftParticles,
            new Rectangle(LogicalToDeviceUnits(InspectorModuleStyle.SectionInset), LogicalToDeviceUnits(21),
                LogicalToDeviceUnits(18), LogicalToDeviceUnits(18)), Theme.PanelSecondaryText);
        InspectorModuleStyle.DrawDivider(this, e.Graphics, LogicalToDeviceUnits(InspectorModuleStyle.PageHeaderHeight));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_editor is null || _primary is null) return;
        var inset = LogicalToDeviceUnits(InspectorModuleStyle.SectionInset);
        var width = Math.Max(1, ClientSize.Width - inset * 2);
        var gap = LogicalToDeviceUnits(8);
        var header = LogicalToDeviceUnits(InspectorModuleStyle.PageHeaderHeight);
        var row = LogicalToDeviceUnits(Theme.ControlHeight);
        var icon = LogicalToDeviceUnits(24);
        _title.SetBounds(inset + icon, LogicalToDeviceUnits(16), Math.Max(1, width - icon), LogicalToDeviceUnits(28));
        _effects.SetBounds(inset, header + gap, width, row);
        var bottom = ClientSize.Height - gap - row;
        _bind.SetBounds(inset, bottom, width, row);
        _bake.SetBounds(inset, bottom, Math.Max(1, (width - gap) * 3 / 5), row);
        _delete.SetBounds(_bake.Right + gap, bottom, Math.Max(1, inset + width - _bake.Right - gap), row);
        _primary.SetBounds(inset, bottom - row - gap, width, row);
        var statusHeight = LogicalToDeviceUnits(32);
        _status.SetBounds(inset, _primary.Top - statusHeight - gap, width, statusHeight);
        var top = _effects.Bottom + gap;
        _editor.SetBounds(0, top, ClientSize.Width, Math.Max(1, _status.Top - top));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) UiLocalization.LanguageChanged -= LanguageChanged;
        base.Dispose(disposing);
    }
}
