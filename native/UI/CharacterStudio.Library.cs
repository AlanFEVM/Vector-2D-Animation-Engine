namespace VectorAnimationEngine;

internal sealed partial class CharacterStudio
{
    private bool _editingCopy;
    private CharacterAssetKind? _intakeKind;
    internal bool AcceptsSelection => Adding && !_editingCopy;

    internal static string Marker(string id, int part) => $"Character Studio/{id}/{part}";

    internal void FollowSelection(string? marker, int frame)
    {
        if (Adding)
        {
            if (AcceptsSelection && _source != null && !ReferenceEquals(_source, _project())) Run(() => Reload());
            return;
        }
        if (_updating || _gestureStart >= 0) return;
        var changed = _linked != marker;
        _linked = marker;
        if (_expanded) return;
        if (marker?.Split('/') is not ["Character Studio", var id, var text] || !int.TryParse(text, out var part)
            || _entries.FirstOrDefault(e => e.Id == id) is not { } entry || part < -1 || part >= entry.Parts.Length)
        {
            if (changed) RefreshFrame();
            return;
        }
        Run(() =>
        {
            if (_profile?.Id != id)
            {
                _category = entry.Category;
                UpdateFields(() => _name.Text = "");
                FilterLibrary(id);
            }
            if (_profile?.Id != id) return;
            if (Part != part)
            {
                UpdateFields(() => _parts.SelectedIndex = part + 1);
                SelectPart(frame);
            }
            else if (_draft is not null && (changed || _frame != frame))
            {
                _frame = Math.Clamp(frame, 0, _labels.Length - 1);
                RefreshFrame();
            }
        });
    }

    private void Reload(string? select = null)
    {
        _entries = CharacterLibraryStore.List();
        _expanded = true;
        _category = null;
        _intakeKind = null;
        ClearPortraits();
        ReleaseCopy();
        _source = null;
        Adding = false;
        UpdateFields(() =>
        {
            _name.PlaceholderText = T("Search library", "搜索素材");
            _name.Text = "";
        });
        FilterLibrary(select);
        var savedIds = _entries.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _lastPose.Keys.Where(id => !savedIds.Contains(id)).ToArray()) _lastPose.Remove(id);
    }

    private void ReleaseCopy()
    {
        if (_editingCopy && _source is not null) ProjectTemporaryResources.DiscardUnopenedImport(_source.Id);
        _editingCopy = false;
    }

    private void FilterLibrary(string? id, bool preservePreview = false)
    {
        var query = Adding ? "" : _name.Text.Trim();
        _matches = Adding || query.Length == 0 && _category is null ? _entries : _entries.Where(entry =>
            (_category == null || entry.Category == _category) &&
            entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        _allIndices = Enumerable.Range(0, _matches.Length).ToArray();
        foreach (var card in _categories)
            card.Bind(_allIndices.Where(i => _matches[i].Category == card.Kind).ToArray());
        _selectedIndex = Array.FindIndex(_matches, entry => entry.Id == id);
        // Category navigation and search only need pack headers. Defer opening a
        // full editable preview until the user actually chooses a card.
        if (!_expanded && _selectedIndex < 0 && _matches.Length > 0) _selectedIndex = 0;
        _page = 0;
        _revealPortrait = true;
        if (_expanded && !Adding && preservePreview)
        {
            RefreshStudioLayout();
            return;
        }
        if (preservePreview && _selectedIndex >= 0 && _profile?.Id == _matches[_selectedIndex].Id)
        {
            RefreshStudioLayout();
            return;
        }
        SelectCharacter();
    }

    private void ChoosePortrait(int index)
    {
        if ((uint)index >= _matches.Length) return;
        var skin = _expanded;
        _expanded = false;
        _revealPortrait = true;
        _scroll.RestoreScrollPosition(0);
        if (_profile?.Id == _matches[index].Id)
        {
            _selectedIndex = index;
            if (skin)
            {
                UpdateFields(() => _parts.SelectedIndex = 0);
                SelectPart(SkinFrame(_profile));
            }
            else RefreshStudioLayout();
            return;
        }
        _selectedIndex = index;
        SelectCharacter(wholeSkin: skin);
    }

    private void ToggleAdding()
    {
        if (Adding) { Reload(); return; }
        _intakeKind = _expanded ? _category : null;
        _category = null;
        Adding = true;
        _expanded = false;
        ClearPortraits();
        _source = _project();
        _entries = [];
        _name.PlaceholderText = T("Asset name", "素材名称");
        FilterLibrary(null);
        BrowseAssets?.Invoke();
    }

    private void DragFeedback(object? sender, DragEventArgs e)
    {
        var data = e.Data;
        e.Effect = AcceptsSelection && data != null && (data.GetDataPresent(typeof(DrawingObjectDragData))
            || data.GetDataPresent(typeof(VaultStageDragData)) || data.GetDataPresent(typeof(ProjectAssetFolderDragData))
            || data.GetDataPresent(typeof(CharacterSelectionDrag)))
            ? e.AllowedEffect & DragDropEffects.Copy : DragDropEffects.None;
        SetDropHighlight(e.Effect == DragDropEffects.Copy);
    }

    private void DropAssets(DragEventArgs e)
    {
        if (!AcceptsSelection || _source is null || e.Data is not { } data) return;
        var project = _source;
        var symbols = new List<string>();
        string[] folders = [];
        if (data.GetData(typeof(VaultStageDragData)) is VaultStageDragData batch && batch.ProjectId == project.Id)
            symbols.AddRange(batch.SymbolIds);
        else if (data.GetData(typeof(CharacterSelectionDrag)) is CharacterSelectionDrag stage && stage.ProjectId == project.Id)
        {
            if (stage.Placements is { } placements)
            {
                ReviewImport(placements);
                return;
            }
            symbols.AddRange(stage.Symbols);
            folders = stage.Folders ?? [];
        }
        else if (data.GetData(typeof(DrawingObjectDragData)) is DrawingObjectDragData item && item.ProjectId == project.Id)
            symbols.Add(item.DrawingObjectId);
        else if (data.GetData(typeof(ProjectAssetFolderDragData)) is ProjectAssetFolderDragData folder && folder.ProjectId == project.Id)
            folders = [folder.FolderId];
        if (folders.Length > 0)
        {
            var children = project.AssetFolders.ToLookup(f => f.ParentFolderId);
            var ids = folders.ToHashSet(StringComparer.Ordinal);
            var pending = new Queue<string>(ids);
            while (pending.TryDequeue(out var parent))
                foreach (var child in children[parent])
                    if (ids.Add(child.Id)) pending.Enqueue(child.Id);
            symbols.AddRange(project.DrawingObjects.Where(o => ids.Contains(o.AssetFolderId)).Select(o => o.Id));
        }
        ReviewImport([], symbols.Distinct(StringComparer.Ordinal).ToArray());
    }

    private void ReviewImport(CharacterLayer[] placements, string[]? symbols = null, bool edit = false)
    {
        if (_source is null || !ReferenceEquals(_source, _project()) || !edit && placements.Length == 0 && symbols is not { Length: > 0 })
            throw new InvalidOperationException(T("Select symbols in this project first.", "请先在当前工程中选择元件。"));
        var current = _profile is { Category: CharacterAssetKind.Character } ? _profile : null;
        var append = edit ? null : current;
        if (append != null && string.IsNullOrWhiteSpace(append.Name))
            throw new InvalidOperationException(T("Enter a character name first.", "请先填写角色名称。"));
        // Keep prior batches out of Select All, stacking, angle ranges and renaming.
        var intake = new CharacterIntake(_source, current == null ? _entries : edit ? [current] : []);
        var first = intake.Rows.Count;
        if (symbols != null)
        {
            var pending = intake.Rows.SelectMany(row => row.Layers).Where(l => !l.Bounds.HasValue).Select(l => l.Id);
            intake.AddSymbols(symbols.Except(pending).ToArray(), append?.Category ?? _intakeKind);
        }
        else intake.AddStage(placements, append?.Category ?? _intakeKind);
        if (intake.Rows.Count == 0) throw new InvalidOperationException(T("No symbols found.", "没有找到可用元件。"));
        using var dialog = new ImportReview(_source, intake, first < intake.Rows.Count ? first : 0, append,
            current != null || _entries.Length == 0 && intake.Rows.All(p => p.Kind == CharacterAssetKind.Character),
            _entries.Length > 0);
        if (dialog.ShowDialog(this) != DialogResult.OK || !ReferenceEquals(_source, _project())) return;
        if (current != null)
        {
            var updated = dialog.Result.Single() with { Id = current.Id };
            _entries[_selectedIndex] = updated;
        }
        else _entries = dialog.Result;
        _expanded = false;
        ClearPortraits();
        FilterLibrary(current?.Id);
        if (append != null && _profile != null)
        {
            var part = Array.FindIndex(_profile.Parts, p => p.Name.Equals(dialog.FocusedPart, StringComparison.OrdinalIgnoreCase));
            if (part < 0) return;
            UpdateFields(() => _parts.SelectedIndex = part + 1);
            SelectPart(append.Parts.ElementAtOrDefault(part)?.Frames.Length ?? 0);
        }
    }

    private void PrimaryAction()
    {
        if (!Adding)
        {
            if (Placement is { } item) Place?.Invoke(item);
            return;
        }
        if (_profile is not null) SaveEntries([_profile]);
    }

    private void SaveEntries(CharacterProfile[] entries)
    {
        if (_source is null || !_editingCopy && !ReferenceEquals(_source, _project())) return;
        var saved = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var profile in entries)
            {
                CharacterLibraryStore.Save(_source, profile);
                saved.Add(profile.Id);
                // Detached stack symbols only exist in the pack. Placement must
                // resolve those through the regular import and ID remapping path.
                if (!_editingCopy && !profile.Parts.SelectMany(p => p.Frames).Any(f => f.Stack != null))
                    Saved?.Invoke(profile);
            }
        }
        finally
        {
            if (saved.Count > 0)
            {
                _entries = _entries.Where(e => !saved.Contains(e.Id)).ToArray();
                if (_entries.Length > 0) FilterLibrary(null);
                else Reload(_profile?.Id ?? entries[0].Id);
            }
        }
    }

    private void OtherAction()
    {
        if (Adding)
        {
            if (AcceptsSelection && _profile?.Category == CharacterAssetKind.Character)
            {
                var menu = new AnimatedContextMenuStrip();
                menu.Closed += (_, _) => menu.Dispose();
                menu.Items.Add(T("Add stage selection…", "添加舞台选区…"), null, (_, _) => Run(() => ReviewImport(_selected())));
                menu.Items.Add(T("Open Vault", "打开素材库"), null, (_, _) => BrowseAssets?.Invoke());
                menu.Items.Add(T("Review all parts…", "整理全部部件…"), null, (_, _) => Run(() => ReviewImport([], edit: true)));
                menu.Show(_other, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
            }
            else if (_entries.Length > 1) SaveEntries(_entries);
            else ReviewImport(_selected());
            return;
        }
        using var dialog = new OpenFileDialog { Filter = PackageFilter, RestoreDirectory = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) Reload(CharacterLibraryStore.Install(dialog.FileName).Id);
    }

    private const string PackageFilter = "V2D Character|*.v2dCharacter";

    private void ShowOptions()
    {
        if (_profile is not { } profile) return;
        var menu = new AnimatedContextMenuStrip();
        menu.Closed += (_, _) => menu.Dispose();
        void Item(string text, Action action) => menu.Items.Add(text, null, (_, _) => Run(action));
        var categories = new ToolStripMenuItem(T("Category", "分类"));
        foreach (var kind in Enum.GetValues<CharacterAssetKind>())
        {
            var choice = new ToolStripMenuItem(CategoryName(kind)) { Checked = profile.Category == kind };
            choice.Click += (_, _) => Run(() =>
            {
                if (kind == profile.Category) return;
                var changed = profile with { Category = kind };
                if (Adding)
                {
                    _entries[_selectedIndex] = changed;
                    ClearPortraits();
                    FilterLibrary(changed.Id);
                }
                else
                {
                    CharacterLibraryStore.Save(_previewProject!, changed);
                    Reload(changed.Id);
                }
            });
            categories.DropDownItems.Add(choice);
        }
        menu.Items.Add(categories);
        if (Adding)
        {
            if (AcceptsSelection)
            {
                Item(T("Review poses and layers…", "整理部件、角度和叠层…"), () => ReviewImport([], edit: true));
                Item(T("Add stage selection", "添加舞台选区"), () => ReviewImport(_selected()));
            }
            if (_entries.Length > 1)
            {
                Item(T("Save all", "全部保存"), () => SaveEntries(_entries));
            }
            if (_entries.Length > 1 || profile.Parts.Length > 1)
            {
                Item(T("Merge as one sequence", "合并为单个帧序列"), () =>
                {
                    var frames = _entries.SelectMany(e => e.Parts).SelectMany(p => p.Frames).ToArray();
                    _entries = [profile with { Parts = [new(T("Poses", "姿势"), frames)] }];
                    ClearPortraits();
                    _lastPose.Remove(profile.Id);
                    FilterLibrary(null);
                });
            }
            if (Part >= 0)
            {
                Item(T("Edit current frame…", "调整当前帧的朝向和位置…"), EditFrame);
                if (_frame > 0) Item(T("Move frame left", "帧左移"), () => MoveFrame(-1));
                if (_frame + 1 < _labels.Length) Item(T("Move frame right", "帧右移"), () => MoveFrame(1));
            }
            if (!_editingCopy) Item(T("Clear selection", "清空待添加素材"), () =>
            {
                _entries = [];
                ClearPortraits();
                FilterLibrary(null);
            });
        }
        else
        {
            Item(T("Edit as a new character…", "复制并调整部件…"), () =>
            {
                _source = _previewProject!;
                _previewProject = null;
                _editingCopy = true;
                Adding = true;
                _name.PlaceholderText = T("Character name", "角色名称");
                ClearPortraits();
                _entries = [profile with { Id = Guid.NewGuid().ToString("N"), Name = profile.Name + T(" copy", " 副本") }];
                FilterLibrary(null);
            });
            Item(T("Rename…", "重命名…"), () =>
            {
                using var dialog = new NameEditor(profile.Name);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                CharacterLibraryStore.Save(_previewProject!, profile with { Name = dialog.Value });
                Reload(profile.Id);
            });
            Item(T("Export pack…", "导出角色包…"), () =>
            {
                using var dialog = new SaveFileDialog { Filter = PackageFilter, RestoreDirectory = true,
                    FileName = string.Concat(profile.Name.Split(Path.GetInvalidFileNameChars())) + CharacterLibraryStore.Extension };
                if (dialog.ShowDialog(this) == DialogResult.OK) CharacterLibraryStore.Export(profile.Id, dialog.FileName);
            });
            Item(T("Delete from library…", "从角色库删除…"), () =>
            {
                if (ModernMessageDialog.Show(this, T($"Remove {profile.Name} from the local library? Placed symbols will remain.",
                    $"从本地角色库删除“{profile.Name}”？已放入工程的元件会保留。"), Text, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                CharacterLibraryStore.Delete(profile.Id);
                Removed?.Invoke(profile.Id);
                Reload();
            });
        }
        menu.Show(_menu, new Point(0, _menu.Height));
    }

    private void MoveFrame(int offset)
    {
        var frames = _profile!.Parts[Part].Frames;
        (frames[_frame], frames[_frame + offset]) = (frames[_frame + offset], frames[_frame]);
        ClearPortraits();
        SelectPart(_frame + offset);
    }

    private void EditFrame()
    {
        var frames = _profile!.Parts[Part].Frames;
        using var dialog = new FrameEditor(frames[_frame]);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        frames[_frame] = dialog.Value;
        ClearPortraits();
        SelectPart(_frame);
    }

    private sealed class NameEditor : ModernDialogForm
    {
        private readonly ModernTextInput _input = new() { Dock = DockStyle.Top, MaxLength = 80 };
        internal string Value => _input.Text.Trim();

        internal NameEditor(string name, string? title = null) : base(title ?? T("Rename character", "重命名角色"), NameDialogSize)
        {
            _input.Text = name;
            DialogContent.Controls.Add(_input);
            CancelButton = AddDialogAction(T("Cancel", "取消"), DialogResult.Cancel);
            AcceptButton = AddDialogAction(T("Save", "保存"), DialogResult.OK, DialogActionStyle.Primary);
        }
    }

    private sealed class FrameEditor : ModernDialogForm
    {
        private readonly CharacterFrame _original;
        private readonly ModernNumericUpDown _x = Coordinate(), _y = Coordinate();
        private readonly ModernNumericUpDown _angle = new() { Minimum = -180, Maximum = 180 };
        private readonly CheckBox _direction = new() { Text = T("Angle", "指定角度"), ForeColor = Theme.Text };
        private static ModernNumericUpDown Coordinate() => new() { Minimum = -5000000, Maximum = 5000000, DecimalPlaces = 2 };
        internal CharacterFrame Value => _original with
        {
            Angle = _direction.Checked ? (int)_angle.Value : null,
            Label = _direction.Checked && _original.Label == $"{_original.Angle}°" ? $"{_angle.Value}°" : _original.Label,
            Offset = new PointF((float)_x.Value, (float)_y.Value)
        };

        internal FrameEditor(CharacterFrame frame) : base(T("Frame alignment", "帧朝向与整体对位"), new Size(380, 274))
        {
            _original = frame;
            _x.Value = (decimal)(frame.Offset?.X ?? 0);
            _y.Value = (decimal)(frame.Offset?.Y ?? 0);
            _direction.Checked = _angle.Enabled = frame.Angle.HasValue;
            _angle.Value = frame.Angle ?? 0;
            _direction.CheckedChanged += (_, _) => _angle.Enabled = _direction.Checked;
            foreach (var row in new[] { Line((PluginUi.Caption("Y"), 106), (_y, 0)),
                Line((PluginUi.Caption("X"), 106), (_x, 0)), Line((_direction, 106), (_angle, 0)) })
            {
                row.Height = 40;
                row.Dock = DockStyle.Top;
                DialogContent.Controls.Add(row);
            }
            CancelButton = AddDialogAction(T("Cancel", "取消"), DialogResult.Cancel);
            AcceptButton = AddDialogAction(T("Apply", "应用"), DialogResult.OK, DialogActionStyle.Primary);
        }
    }
}
