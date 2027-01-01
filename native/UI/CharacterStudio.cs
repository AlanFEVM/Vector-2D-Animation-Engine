namespace VectorAnimationEngine;

internal sealed record CharacterPlacement(string CharacterId, int Part, int Frame);
internal sealed record CharacterSelectionDrag(string ProjectId, string[] Symbols, string[]? Folders = null,
    CharacterLayer[]? Placements = null);

internal sealed partial class CharacterStudio : UserControl
{
    private static string T(string en, string zh) => PluginUi.Text(en, zh);
    private CharacterProfile[] _matches = [];
    private int _selectedIndex = -1;
    private readonly Dictionary<string, (int Part, int Frame)> _lastPose = [];
    private readonly ComboBox _parts = Selector(T("Part", "部件"));
    private readonly ModernTextInput _name = new() { MaxLength = 80 };
    private readonly CharacterDirectionDial _dial = new();
    private readonly CharacterFrameStrip _strip = new();
    private readonly ModernSlider _slider = new() { Minimum = 1, LargeChange = 1 };
    private readonly ModernNumericUpDown _number = new() { Minimum = 1, DecimalPlaces = 0, MouseWheelChangesValue = false };
    private readonly Label _summary = PluginUi.Caption("");
    private readonly Button _add, _insert, _other, _menu;
    private readonly Func<VectorProject> _project;
    private readonly Func<CharacterLayer[]> _selected;
    private readonly Dictionary<(int Frame, int Pixels), Bitmap?> _images = [];
    private CharacterProfile[] _entries = [];
    private CharacterProfile? _profile;
    private VectorProject? _previewProject, _source;
    private DrawingObjectDefinition? _draft;
    private string[] _labels = [];
    private int?[] _angles = [];
    private bool _updating;
    private int _frame, _gestureStart = -1;
    private string? _linked;
    private int Part => _parts.SelectedIndex - 1;
    internal bool Adding { get; private set; }
    internal event Action<CharacterPlacement>? Place;
    internal event Action<CharacterPlacement>? FramePicked;
    internal event Action<CharacterPlacement>? EditStarted;
    internal event Action<bool>? EditEnded;
    internal event Action<CharacterProfile>? Saved;
    internal event Action<string>? Removed;
    private CharacterPlacement? Placement => !Adding && _profile is not null && _draft is not null
        ? new(_profile.Id, Part, _frame) : null;

    internal CharacterStudio(Func<VectorProject> project, Func<CharacterLayer[]> selected)
    {
        _project = project;
        _selected = selected;
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = AccessibleName = T("Character Studio", "角色工作台");
        BackColor = Theme.Panel;
        Font = Theme.UiFont();
        _add = ActionButton("", ToggleAdding);
        _menu = ActionButton("•••", ShowOptions);
        _other = ActionButton("", OtherAction);
        _insert = ActionButton("", PrimaryAction);
        BuildStudioLayout();
        _parts.SelectedIndexChanged += (_, _) =>
        {
            if (_updating) return;
            var angle = (uint)_frame < _angles.Length ? _angles[_frame] : null;
            Run(() => SelectPart(preferredAngle: angle));
        };
        _name.TextChanged += (_, _) =>
        {
            if (_updating) return;
            if (!Adding) Run(() => FilterLibrary(_profile?.Id, preservePreview: true));
            else if (_profile is not null && _selectedIndex >= 0)
            {
                _entries[_selectedIndex] = _profile = _profile with { Name = _name.Text.Trim() };
                UpdateGallery();
            }
        };
        _dial.Picked += Pick;
        _strip.Picked += Pick;
        _dial.Started += StartGesture;
        _dial.Completed += () => EndGesture(false);
        _dial.Canceled += () => EndGesture(true);
        _slider.InteractionStarted += (_, _) => StartGesture();
        _slider.InteractionCompleted += (_, _) => EndGesture(false);
        _slider.InteractionCanceled += (_, _) => EndGesture(true);
        _slider.ValueChanged += (_, _) => Pick(_slider.Value - 1);
        _number.ValueChanged += (_, _) => Pick((int)_number.Value - 1);
        _number.InteractionStarted += (_, _) => StartGesture();
        _number.InteractionCompleted += (_, _) => EndGesture(false);
        _number.InteractionCanceled += (_, _) => EndGesture(true);
        EnablePlacementDrag(_insert);
        EnablePlacementDrag(_strip);
        _dial.DragArtwork += () => DragPlacement(_dial);
        AllowDrop = true;
        DragEnter += DragFeedback;
        DragOver += DragFeedback;
        DragLeave += (_, _) => SetDropHighlight(false);
        DragDrop += (_, e) =>
        {
            SetDropHighlight(false);
            Run(() => DropAssets(e));
        };
        // Mounting the hidden inspector must not read the user's character packs.
        // Keep any pending intake intact when switching between inspector tabs.
        var loaded = false;
        VisibleChanged += (_, _) =>
        {
            if (!Visible) EndGesture(true);
            else if (!loaded) Run(() =>
            {
                Reload();
                loaded = true;
            });
        };
    }

    private static ComboBox Selector(string name)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = name };
        Theme.StyleComboBox(box);
        return box;
    }

    private Button ActionButton(string text, Action action)
    {
        var button = new Button { Text = text, AutoEllipsis = true };
        Theme.StyleButton(button);
        button.Click += (_, _) => Run(action);
        return button;
    }

    private static TableLayoutPanel Line(params (Control Control, int Width)[] cells)
    {
        var row = new TableLayoutPanel { ColumnCount = cells.Length, RowCount = 1, Margin = Padding.Empty };
        row.RowStyles.Add(new(SizeType.Percent, 100));
        foreach (var (control, width) in cells)
        {
            row.ColumnStyles.Add(width == 0 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.Absolute, width));
            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(control == cells[0].Control ? 0 : 6, 0, 0, 0);
            row.Controls.Add(control);
        }
        return row;
    }

    private void Run(Action operation)
    {
        try { operation(); }
        catch (Exception error)
        {
            AppLog.Error("Character Studio", error);
            ModernMessageDialog.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void UpdateFields(Action update)
    {
        var previous = _updating;
        _updating = true;
        try { update(); }
        finally { _updating = previous; }
    }

    private void StartGesture()
    {
        if (_updating || _gestureStart >= 0) return;
        _gestureStart = _frame;
        if (Placement is { } item) EditStarted?.Invoke(item);
    }

    private void EndGesture(bool cancel)
    {
        if (_gestureStart < 0) return;
        if (cancel) _frame = _gestureStart;
        _gestureStart = -1;
        if (cancel) RefreshFrame();
        EditEnded?.Invoke(cancel);
    }

    private void Pick(int index)
    {
        if (_updating || index == _frame || (uint)index >= _labels.Length) return;
        _frame = index;
        RefreshFrame();
        if (Placement is { } item) FramePicked?.Invoke(item);
    }

    private void SelectCharacter(bool wholeSkin = false)
    {
        if (_profile is not null && _draft is not null) _lastPose[_profile.Id] = (Part, _frame);
        ReleasePreview();
        _profile = null;
        if ((uint)_selectedIndex < _matches.Length)
        {
            var choice = _matches[_selectedIndex];
            if (Adding) _profile = choice;
            else
            {
                _previewProject = VectorProject.CreateEmpty();
                try { _profile = CharacterLibraryStore.Import(_previewProject, choice.Id); }
                catch
                {
                    ReleasePreview();
                    UpdateFields(() => _parts.Items.Clear());
                    SelectPart();
                    throw;
                }
            }
        }
        int? frame = null;
        UpdateFields(() =>
        {
            if (Adding) _name.Text = _profile?.Name ?? "";
            _name.SearchAppearance = !Adding;
            _name.AccessibleName = Adding ? T("Asset name", "素材名称") : T("Search library", "搜索素材");
            _parts.Items.Clear();
            if (_profile is null) return;
            _parts.Items.Add(_profile.Category == CharacterAssetKind.Character ? T("Full body", "整体联动") : T("Overview", "整体"));
            foreach (var part in _profile.Parts) _parts.Items.Add(part.Name);
            var partIndex = !wholeSkin && _profile.Parts.Length == 1 ? 1 : 0;
            if (!wholeSkin && _lastPose.TryGetValue(_profile.Id, out var pose) && pose.Part + 1 < _parts.Items.Count)
            {
                partIndex = pose.Part + 1;
                frame = pose.Frame;
            }
            _parts.SelectedIndex = partIndex;
            if (wholeSkin || frame is null && _profile.Category == CharacterAssetKind.Weapon && _profile.Parts.Length == 1)
                frame = SkinFrame(_profile);
        });
        SelectPart(frame);
    }

    private void SelectPart(int? selected = null, int? preferredAngle = null)
    {
        ClearImages();
        _draft = null;
        _labels = [];
        _angles = [];
        _frame = 0;
        if (_profile is not null && (_previewProject ?? _source) is { } project)
        {
            var part = _profile.Parts[Part < 0 ? CharacterRigBuilder.PrimaryPart(_profile) : Part];
            _draft = CharacterRigBuilder.CreateDraft(project, _profile, Part);
            _labels = part.Frames.Select(f => f.Label).ToArray();
            _angles = part.Frames.Select(f => f.Angle).ToArray();
            var match = preferredAngle is null ? -1 : Array.IndexOf(_angles, preferredAngle);
            _frame = Math.Clamp(selected ?? (match >= 0 ? match : Array.IndexOf(_angles, 0)), 0, _labels.Length - 1);
        }
        RefreshFrame();
        RefreshStudioLayout();
    }

    private Image? Preview(int frame, int displayPixels)
    {
        if (_draft is null || (_previewProject ?? _source) is not { } project) return null;
        // Supersample the original vectors at the requested device size. Round up
        // in small steps so a live panel resize can reuse nearby render sizes.
        var pixels = (displayPixels + 15) / 16 * 16 * 3;
        var key = (frame, pixels);
        if (_images.TryGetValue(key, out var cached)) return cached;
        Bitmap? image = null;
        try { image = RenderArtwork(project, _draft, frame, pixels, definitions: _profile!.Definitions(project)); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("Character preview", error);
        }

        // A high-DPI dial can be much larger than a strip cell. Bound both
        // pixel storage and entry count, including empty frames.
        const long pixelBudget = 8 * 1024 * 1024;
        var used = _images.Values.Sum(Area) + Area(image);
        while (_images.Count > 0 && (_images.Count >= 48 || used > pixelBudget))
        {
            var oldest = _images.Keys.First();
            _images.Remove(oldest, out var stale);
            used -= Area(stale);
            stale?.Dispose();
        }
        return _images[key] = image;

        static long Area(Bitmap? bitmap) => bitmap is null ? 0 : (long)bitmap.Width * bitmap.Height;
    }

    private static Bitmap? RenderArtwork(VectorProject project, DrawingObjectDefinition draft, int frame, int pixels,
        bool draftSymbol = true, IReadOnlyList<DrawingObjectDefinition>? definitions = null)
    {
        var scene = new VectorScene();
        definitions ??= project.DrawingObjects;
        var composition = SceneCompositionBuilder.BuildDrawingObjectPreview(scene, draft,
            draftSymbol ? [.. definitions, draft] : definitions,
            PointF.Empty, frame, opacity: 1, parentFps: project.PlaybackFps);
        RectangleF? bounds = null;
        for (var i = 0; i < scene.ObjectCount; i++)
        {
            if (!scene.IsObjectActive(i, frame)) continue;
            var rect = scene.GetObjectWorldBounds(i);
            bounds = bounds is { } current ? RectangleF.Union(current, rect) : rect;
        }
        if (bounds is not { } artwork) return null;
        var width = VectorUnits.ToPixels(artwork.Width);
        var height = VectorUnits.ToPixels(artwork.Height);
        var longest = Math.Max(width, height);
        if (!float.IsFinite(longest) || longest <= 0) return null;

        var zoom = pixels / longest;
        var padding = LayerFilterBounds.GetPadding(scene, zoom);
        var size = new Size(checked((int)Math.Ceiling(width * zoom) + padding.Left + padding.Right + 4),
            checked((int)Math.Ceiling(height * zoom) + padding.Top + padding.Bottom + 4));
        var center = new PointF(
            artwork.Left + artwork.Width / 2 + VectorUnits.FromPixels((padding.Right - padding.Left) / (2 * zoom)),
            artwork.Top + artwork.Height / 2 + VectorUnits.FromPixels((padding.Bottom - padding.Top) / (2 * zoom)));
        using var stage = new StageControl(scene, initializeRulers: false)
        {
            Frame = frame,
            BitmapImageResolver = id => project.FindImageAsset(id) is { } asset
                ? BitmapImageRasterizer.Decode(new FileInfo(asset.SourcePath), asset.ImportSettings, asset) : null,
            BitmapImageSamplingProvider = id => project.FindImageAsset(id)?.ImportSettings.FilterMode == ImageFilterMode.Point
                ? BitmapSampling.Point : BitmapSampling.Linear
        };
        stage.SetSceneCompositionResult(composition, requestPaint: false);
        return stage.CaptureTransparentArtwork(center, size, zoom);
    }

    private void RefreshFrame()
    {
        UpdateFields(() =>
        {
            var available = _draft is not null;
            _slider.Enabled = _number.Enabled = _strip.Enabled = _labels.Length > 1;
            _dial.Enabled = available;
            _dial.CanDragArtwork = Placement is not null;
            _parts.Enabled = available;
            _slider.Maximum = Math.Max(1, _labels.Length);
            _number.Maximum = _slider.Maximum;
            _slider.Value = _frame + 1;
            _number.Value = _frame + 1;
            _dial.Bind(_labels, _angles, _frame, Preview);
            _strip.Bind(_labels, _frame, Preview);
            var position = $"{_frame + 1}/{_labels.Length}";
            _summary.Text = !available ? "" : _labels[_frame] == (_frame + 1).ToString()
                ? position : $"{_labels[_frame]}  {position}";
            _summary.AccessibleName = _summary.Text;
            var linked = Placement is { } item && _linked == Marker(item.CharacterId, item.Part);
            _insert.Text = Adding ? (_entries.Length > 1 ? T("Save current", "保存当前") :
                _profile?.Category == CharacterAssetKind.Character ? T("Save character", "保存角色") : T("Save asset", "保存素材"))
                : linked ? T("Insert another", "再插入一个") : T("Insert on stage", "插入舞台");
            _current.Text = Adding && _profile != null ? T(_profile.Parts.Length == 1 ? "1 part" : $"{_profile.Parts.Length} parts", $"{_profile.Parts.Length} 部件")
                : linked ? T("Linked · ", "联动 · ") + _profile?.Name : _profile?.Name ?? "";
            _current.ForeColor = linked ? Theme.AccentLabel : Theme.Text;
        });
    }

    private void ClearImages()
    {
        _dial.Bind([], [], -1, null);
        _strip.Bind([], -1, null);
        foreach (var image in _images.Values) image?.Dispose();
        _images.Clear();
    }

    private void ReleasePreview()
    {
        ClearImages();
        _draft = null;
        if (_previewProject is not null) ProjectTemporaryResources.DiscardUnopenedImport(_previewProject.Id);
        _previewProject = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            ClearPortraits();
            _portraitTimer.Dispose();
            _tips.Dispose();
            ReleasePreview();
            ReleaseCopy();
        }
        base.Dispose(disposing);
    }
}
