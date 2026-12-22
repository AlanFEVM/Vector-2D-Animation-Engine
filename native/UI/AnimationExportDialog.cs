namespace VectorAnimationEngine;

internal sealed class AnimationExportDialog : ModernDialogForm
{
    private const int FieldRowHeight = Theme.ControlHeight + 2 * Theme.GapXs;
    private const int FieldLabelWidth = 164;
    private const int PairedFieldWidth = 2 * SettingsPageLayout.NumericFieldWidth + 24;
    private static readonly string[] FormatNames = ["MP4 (H.264)", "WebM (VP9)", "Animated WebP", "PNG Sequence"];
    private static readonly string[] QualityNames = ["Smaller file", "Standard", "High quality"];
    private static readonly (string Name, Size? Bounds)[] ResolutionPresets =
    [
        ("Framing size", Size.Empty), ("720p", new Size(1280, 720)), ("1080p", new Size(1920, 1080)),
        ("2K (1440p)", new Size(2560, 1440)), ("4K (2160p)", new Size(3840, 2160)), ("Custom", null)
    ];
    private readonly ComboBox _formats = Selector();
    private readonly ComboBox _resolution = Selector();
    private readonly Size _canvasSize;
    private readonly decimal _timelineFps;
    private readonly ModernNumericUpDown _first;
    private readonly ModernNumericUpDown _last;
    private readonly ModernNumericUpDown _width;
    private readonly ModernNumericUpDown _height;
    private readonly ModernNumericUpDown _fps;
    private readonly ComboBox _camera = Selector();
    private readonly ComboBox _quality = Selector();
    private readonly ModernToggleSwitch _background = new() { Checked = true, AutoSize = false };
    private readonly Button _encoder = new() { Text = "Choose FFmpeg…" };
    private readonly Label _summary = ValueLabel();
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Bottom, Height = 6, Margin = Padding.Empty };
    private readonly TableLayoutPanel _settings;
    private int _expandedHeight;
    private readonly TableLayoutPanel _dimensions;
    private readonly TableLayoutPanel _encodingFields;
    private readonly Button _export;
    private readonly Button _cancel;
    private readonly Func<AnimationExportSettings, string, bool, Action<int>, CancellationToken, Task<string>> _runExport;
    private bool IsPreview { get; }
    private const int PreviewHeight = 394;
    internal bool PreRender { get; private set; }
    private readonly string _name;
    private readonly string _initialDirectory;
    private AnimationExportFormat _format;
    private bool _updating;
    private CancellationTokenSource? _cancellation;
    private bool _closeAfterCancellation;

    public AnimationExportDialog(string name, int frames, SceneCanvasSettings canvas, decimal fps,
        IReadOnlyList<SceneShotDefinition> cameras, string initialDirectory, string? encoderPath,
        Func<AnimationExportSettings, string, bool, Action<int>, CancellationToken, Task<string>> runExport,
        bool preview = false)
        : base(preview ? "Render preview" : "Export Animation…", new Size(488, preview ? PreviewHeight : 524))
    {
        MinimumSize = new Size(456, preview ? PreviewHeight : 448);
        IsPreview = preview;
        _name = name;
        _initialDirectory = initialDirectory;
        _runExport = runExport;
        EncoderPath = encoderPath;
        _timelineFps = fps;
        _canvasSize = new Size(canvas.Width, canvas.Height);
        var maximum = AnimationExportSettings.MaximumDimension;
        _width = Numeric(8, maximum, canvas.Width);
        _height = Numeric(8, maximum, canvas.Height);
        _first = Numeric(0, frames - 1, 0);
        _last = Numeric(0, frames - 1, frames - 1);
        _fps = Numeric(1, 120, fps, 2);

        _camera.Items.Add(new CameraChoice(null, UiLocalization.T("Canvas")));
        foreach (var camera in cameras) _camera.Items.Add(new CameraChoice(camera, camera.Name));
        _camera.SelectedIndex = 0;
        _camera.Enabled = cameras.Count > 0;

        _settings = IsPreview ? SettingsPageLayout.CreateContent(36, 48, 0, 0, 0)
            : SettingsPageLayout.CreateContent(28, 0, 36, 0);
        DialogContent.Padding = Padding.Empty;
        var scroll = new ThemedScrollPanel
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, AccessibleName = "Output settings"
        };
        DialogContent.Controls.Add(scroll);
        scroll.Content.Controls.Add(_settings);

        Theme.UpdateComboBoxDropDownHeight(_camera);
        Theme.StyleStandardButton(_encoder);
        _encoder.Click += (_, _) => ChooseEncoder();
        var range = PairedEditors(_first, "First frame", "–", _last, "Last frame");
        _dimensions = CreateFields(("Output size (px)", PairedEditors(_width, "Width (px)", "×", _height, "Height (px)")));
        _encodingFields = CreateFields(("Frame rate", _fps), ("Encoding quality", _quality), ("FFmpeg", _encoder));
        if (IsPreview)
        {
            AddPreviewModes();
            for (var i = 2; i < _settings.RowCount; i++) _settings.RowStyles[i].SizeType = SizeType.AutoSize;
            _settings.Controls.Add(CreateFields(("Framing", _camera), ("Frame range", range),
                ("Render resolution", _resolution)), 0, 2);
            _settings.Controls.Add(_dimensions, 0, 3);
            _settings.Controls.Add(CreateFields(("Include canvas background", _background)), 0, 4);
            // These export-only controls still own the shared frame rate and quality values.
            _encodingFields.Visible = _formats.Visible = false;
            DialogContent.Controls.AddRange([_encodingFields, _formats]);
        }
        else
        {
            SetItems(_formats, FormatNames.Select(UiLocalization.T));
            _settings.RowStyles[1].SizeType = _settings.RowStyles[3].SizeType = SizeType.AutoSize;
            SettingsPageLayout.AddHeading(_settings, 0, "Frame settings");
            _settings.Controls.Add(CreateFields(("Framing", _camera), ("Frame range", range),
                ("Include canvas background", _background)), 0, 1);
            SettingsPageLayout.AddHeading(_settings, 2, "Output settings");
            var outputFields = CreateColumn(3);
            outputFields.AutoSize = true;
            outputFields.Dock = DockStyle.Top;
            outputFields.Controls.Add(CreateFields(("Export format", _formats), ("Render resolution", _resolution)), 0, 0);
            outputFields.Controls.Add(_dimensions, 0, 1);
            outputFields.Controls.Add(_encodingFields, 0, 2);
            _settings.Controls.Add(outputFields, 0, 3);
        }

        var footer = DialogActions.Parent!;
        DialogActions.Dock = DockStyle.Right;
        DialogActions.Width = 204;
        var exportInfo = new Panel { Dock = DockStyle.Fill, BackColor = footer.BackColor, Padding = new Padding(0, 0, 12, 0) };
        _summary.AutoEllipsis = false;
        _summary.AccessibleRole = AccessibleRole.StatusBar;
        exportInfo.Controls.Add(_summary);
        exportInfo.Controls.Add(_progress);
        footer.Controls.Add(exportInfo);
        exportInfo.BringToFront();
        _progress.Visible = false;

        _export = AddDialogAction(IsPreview ? "Preview" : "Export…", DialogResult.None, DialogActionStyle.Primary, () =>
        {
            if (!CommitNumericDrafts(DialogContent)) return false;
            if (IsPreview) RequestDialogResult(DialogResult.OK);
            else _ = ExportAsync();
            return false;
        });
        _cancel = AddDialogAction("Cancel", DialogResult.Cancel);
        AcceptButton = _export;
        CancelButton = _cancel;
        _formats.SelectedIndexChanged += (_, _) =>
        {
            if (_formats.SelectedIndex >= 0 && !IsPreview) SelectFormat((AnimationExportFormat)_formats.SelectedIndex);
        };
        _resolution.SelectedIndexChanged += (_, _) =>
        {
            if (!_updating) ApplyResolution();
        };
        _camera.SelectedIndexChanged += (_, _) =>
        {
            _fps.Value = SelectedShot?.PlaybackFps ?? _timelineFps;
            RefreshResolutions(_resolution.SelectedIndex);
        };
        foreach (var numeric in new[] { _first, _last, _width, _height, _fps })
            numeric.ValueChanged += (_, _) =>
            {
                if (!_updating) UpdateSummary();
            };
        AutoScaleDimensions = new SizeF(96, 96);
        UiLocalization.Watch(this);
        if (!IsPreview) _formats.SelectedIndex = 0;
        else _format = AnimationExportFormat.PngSequence;
        RefreshResolutions(IsPreview ? 1 : 2);
    }

    private void AddPreviewModes()
    {
        var quick = new SegmentedButton { Text = "Quick preview", ShowSelectionIndicator = true };
        var cached = new SegmentedButton { Text = "Pre-render frames", ShowSelectionIndicator = true };
        var modes = SettingsPageLayout.CreateChoiceField(quick, cached);
        modes.Dock = DockStyle.Fill;
        modes.AccessibleName = UiLocalization.T("Render preview");
        var hint = ValueLabel();
        hint.Padding = new Padding(0, 0, 0, Theme.GapXs);
        hint.Paint += (_, e) => InspectorModuleStyle.DrawDivider(hint, e.Graphics, hint.Height - 8 * hint.DeviceDpi / 96f);
        _settings.Controls.Add(modes, 0, 0);
        _settings.Controls.Add(hint, 0, 1);
        quick.Click += (_, _) => SelectMode(false);
        cached.Click += (_, _) => SelectMode(true);
        SelectMode(false);

        void SelectMode(bool preRender)
        {
            PreRender = preRender;
            Theme.StyleSegmentedButton(quick, !preRender);
            Theme.StyleSegmentedButton(cached, preRender);
            UiLocalization.SetDataText(hint, () => UiLocalization.T(PreRender
                ? "Cache all frames first for smoother playback."
                : "Start immediately and draw frames during playback."));
        }
    }

    internal void SelectRange((int Start, int End) range)
    {
        _first.Value = Math.Clamp(range.Start, 0, _first.Maximum);
        _last.Value = Math.Clamp(range.End, _first.Value, _last.Maximum);
    }

    public string? EncoderPath { get; private set; }
    internal void SelectCamera(SceneShotDefinition? camera)
    {
        if (camera == null) return;
        for (var i = 1; i < _camera.Items.Count; i++)
            if (_camera.Items[i] is CameraChoice choice && choice.Shot == camera) _camera.SelectedIndex = i;
    }

    private SceneShotDefinition? SelectedShot => (_camera.SelectedItem as CameraChoice)?.Shot;

    internal AnimationExportSettings ReadSettings() => new(_format, new Size((int)_width.Value, (int)_height.Value),
        (int)_first.Value, (int)_last.Value, _fps.Value, _background.Checked, _quality.SelectedIndex,
        EncoderPath, SelectedShot?.Id, _timelineFps) { IsPreview = IsPreview };

    private void SelectFormat(AnimationExportFormat format)
    {
        if (_format != format) _background.Checked = format != AnimationExportFormat.PngSequence;
        _format = format;
        _encodingFields.Visible = format != AnimationExportFormat.PngSequence;
        if (format != AnimationExportFormat.PngSequence)
        {
            var selectedQuality = _quality.SelectedIndex < 0 ? 2 : _quality.SelectedIndex;
            var names = format == AnimationExportFormat.WebP ? QualityNames.Append("Lossless (pixel art)") : QualityNames;
            SetItems(_quality, names.Select(UiLocalization.T));
            _quality.SelectedIndex = Math.Min(selectedQuality, _quality.Items.Count - 1);
        }
        UpdateSummary();
    }

    private void RefreshResolutions(int selection)
    {
        _updating = true;
        var shot = SelectedShot;
        var aspect = shot?.Settings.ResolveAspectRatio(_canvasSize.Width, _canvasSize.Height)
            ?? _canvasSize.Width / (float)_canvasSize.Height;
        var presets = IsPreview ? ResolutionPresets.Append((Name: "480p", Bounds: (Size?)new Size(854, 480))) : ResolutionPresets;
        var choices = presets.Select(preset => new ResolutionChoice(
            UiLocalization.T(preset.Name), preset.Bounds is { } bounds ? FitResolution(bounds, aspect) : null));
        SetItems(_resolution, choices);
        _resolution.SelectedIndex = selection;
        _updating = false;
        ApplyResolution();
    }

    private Size FitResolution(Size bounds, double aspect)
    {
        if (bounds.IsEmpty) bounds = _canvasSize;
        else if (aspect < 1) bounds = new Size(bounds.Height, bounds.Width);
        var width = Math.Min(bounds.Width, bounds.Height * aspect);
        var height = width / aspect;
        var fit = Math.Min(1d, AnimationExportSettings.MaximumDimension / Math.Max(width, height));
        return new Size(RoundDimension(width * fit), RoundDimension(height * fit));

        static int RoundDimension(double value) => Math.Max(8, 2 * (int)Math.Round(value / 2));
    }

    private void ApplyResolution()
    {
        if (_resolution.SelectedItem is not ResolutionChoice choice) return;
        _updating = true;
        _dimensions.Visible = choice.Size is null;
        if (IsPreview && IsHandleCreated && WindowState == FormWindowState.Normal)
        {
            var expanded = LogicalToDeviceUnits(PreviewHeight + FieldRowHeight);
            if (choice.Size is null && Height < expanded)
            {
                var room = Screen.FromControl(this).WorkingArea.Bottom - Top;
                _expandedHeight = Math.Max(0, Math.Min(expanded, room) - Height);
                Height += _expandedHeight;
            }
            else if (choice.Size is not null && _expandedHeight > 0)
            {
                Height -= _expandedHeight;
                _expandedHeight = 0;
            }
        }
        if (choice.Size is { } size)
        {
            _width.Value = size.Width;
            _height.Value = size.Height;
        }
        _updating = false;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var settings = ReadSettings();
        var hasEncoder = File.Exists(EncoderPath);
        string? issue = null;
        if (settings.LastFrame < settings.FirstFrame)
            issue = "Last frame must be at or after the first frame.";
        else if (settings.Format == AnimationExportFormat.Mp4 && (settings.Size.Width % 2 != 0 || settings.Size.Height % 2 != 0))
            issue = "MP4 width and height must be even.";
        else if (!settings.IsSequence && !hasEncoder)
            issue = "FFmpeg not found. Use Choose FFmpeg… to enable export.";
        _encoder.AccessibleDescription = EncoderPath;
        _summary.ForeColor = issue is null ? Theme.SecondaryText : IsPreview ? Theme.Warning : Theme.Text;
        _summary.Text = issue is not null ? UiLocalization.T(issue) : IsPreview
            ? string.Format(UiLocalization.T("{0} frames · {1:0.##} s · {2:0.##} FPS"),
                settings.FrameCount, settings.FrameCount / settings.Fps, settings.Fps)
            : settings.IsSequence
            ? string.Format(UiLocalization.T("{0} PNG images · {1} × {2} px"), settings.FrameCount, settings.Size.Width, settings.Size.Height)
            : string.Format(UiLocalization.T("{0} frames · {1:0.##} s · {2} × {3} px"), settings.FrameCount,
                settings.FrameCount / settings.Fps, settings.Size.Width, settings.Size.Height);
        _export.AccessibleDescription = issue is null ? null : UiLocalization.T(issue);
        _export.Enabled = issue is null;
    }

    private void ChooseEncoder()
    {
        using var picker = new OpenFileDialog
        {
            Title = UiLocalization.T("Choose FFmpeg…"), Filter = "FFmpeg executable (*.exe)|*.exe",
            FileName = "ffmpeg.exe", CheckFileExists = true
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        EncoderPath = picker.FileName;
        UpdateSummary();
    }

    private async Task ExportAsync()
    {
        if (_cancellation is not null) return;
        UpdateSummary();
        if (!_export.Enabled) return;
        var settings = ReadSettings();
        var destination = ChooseDestination(settings, out var overwrite);
        if (destination is null) return;
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _settings.Enabled = _export.Enabled = false;
        _progress.Value = 0;
        _progress.Maximum = settings.FrameCount;
        _progress.Visible = true;
        _summary.Text = UiLocalization.T("Preparing animation…");
        SetCancelText("Cancel export");
        string? savedPath = null;
        try
        {
            await Task.Yield();
            cancellation.Token.ThrowIfCancellationRequested();
            savedPath = await _runExport(settings, destination, overwrite, done =>
            {
                if (!ReferenceEquals(_cancellation, cancellation) || cancellation.IsCancellationRequested) return;
                _progress.Value = done;
                _summary.Text = done == settings.FrameCount ? UiLocalization.T("Finishing export…")
                    : string.Format(UiLocalization.T("Exporting frame {0} of {1}…"), done, settings.FrameCount);
            }, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            _summary.Text = UiLocalization.T("Export canceled.");
        }
        catch (Exception ex)
        {
            AppLog.Error($"Animation export failed: {destination}", ex);
            _summary.Text = UiLocalization.T("Animation export failed.");
            ModernMessageDialog.Show(this, $"{_summary.Text}\n\n{ex.Message}", Text, icon: MessageBoxIcon.Error);
        }
        finally
        {
            _cancellation = null;
            _settings.Enabled = true;
            _progress.Visible = false;
            SetCancelText("Cancel");
            UpdateSummary();
        }
        if (savedPath is not null)
        {
            var message = string.Equals(savedPath, destination, StringComparison.OrdinalIgnoreCase)
                ? "Animation exported successfully."
                : "The requested file name was unavailable. The animation was saved under a new name.";
            ModernMessageDialog.Show(this, $"{UiLocalization.T(message)}\n\n{savedPath}",
                Text, icon: MessageBoxIcon.Information);
            RequestDialogResult(DialogResult.OK);
        }
        else if (_closeAfterCancellation) RequestDialogResult(DialogResult.Cancel);
    }

    private string? ChooseDestination(AnimationExportSettings settings, out bool overwrite)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(_name.Select(character => invalid.Contains(character) ? '_' : character)).Trim().TrimEnd('.');
        if (name.Length == 0) name = "Animation";
        overwrite = false;
        if (settings.IsSequence)
        {
            using var picker = new FolderBrowserDialog
            {
                Description = UiLocalization.T("Choose a parent folder for the PNG sequence."),
                UseDescriptionForTitle = true, InitialDirectory = _initialDirectory
            };
            if (picker.ShowDialog(this) != DialogResult.OK) return null;
            var desired = Path.Combine(picker.SelectedPath, name + " - PNG");
            var folder = desired;
            for (var suffix = 2; Directory.Exists(folder) || File.Exists(folder); suffix++)
                folder = $"{desired} ({suffix})";
            return folder;
        }
        using var save = new SaveFileDialog
        {
            Title = Text, FileName = $"{name}.{settings.Extension}", InitialDirectory = _initialDirectory,
            DefaultExt = settings.Extension, Filter = $"{UiLocalization.T(FormatNames[(int)settings.Format])}|*.{settings.Extension}",
            OverwritePrompt = false
        };
        if (save.ShowDialog(this) != DialogResult.OK) return null;
        var path = Path.ChangeExtension(save.FileName, settings.Extension);
        overwrite = File.Exists(path);
        if (overwrite && ModernMessageDialog.Show(this, UiLocalization.T("Replace the existing animation file?"),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return null;
        return path;
    }

    private void SetCancelText(string text) => UiLocalization.SetDataText(_cancel, () => UiLocalization.T(text));

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_cancellation is not null)
        {
            _closeAfterCancellation = true;
            _cancellation.Cancel();
            _summary.Text = UiLocalization.T("Canceling export…");
            DialogResult = DialogResult.None;
            e.Cancel = true;
        }
        base.OnFormClosing(e);
    }

    private static TableLayoutPanel CreateColumn(int rows)
    {
        var column = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = rows, Margin = Padding.Empty,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        column.ColumnStyles.Add(new(SizeType.Percent, 100));
        return column;
    }

    private TableLayoutPanel CreateFields(params (string Label, Control Editor)[] fields)
    {
        var rows = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            RowCount = fields.Length, ColumnCount = 2, Margin = Padding.Empty
        };
        rows.ColumnStyles.Add(IsPreview ? new ColumnStyle(SizeType.Percent, 48) : new ColumnStyle(SizeType.Absolute, FieldLabelWidth));
        rows.ColumnStyles.Add(new(SizeType.Percent, IsPreview ? 52 : 100));
        for (var index = 0; index < fields.Length; index++)
        {
            var (label, editor) = fields[index];
            rows.RowStyles.Add(new(SizeType.Absolute, FieldRowHeight));
            var width = editor switch
            {
                ModernNumericUpDown => SettingsPageLayout.NumericFieldWidth,
                TableLayoutPanel => PairedFieldWidth,
                ModernToggleSwitch => 52,
                Button => 144,
                _ => SettingsPageLayout.ChoiceFieldWidth
            };
            SettingsPageLayout.AddField(rows, index, InspectorModuleStyle.CreateFieldLabel(label), editor,
                IsPreview && editor is ComboBox or TableLayoutPanel ? 0 : width);
        }
        return rows;
    }

    private static TableLayoutPanel PairedEditors(ModernNumericUpDown left, string leftName, string separator,
        ModernNumericUpDown right, string rightName)
    {
        var panel = new TableLayoutPanel { ColumnCount = 3, RowCount = 1 };
        panel.ColumnStyles.Add(new(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new(SizeType.Absolute, 24));
        panel.ColumnStyles.Add(new(SizeType.Percent, 50));
        panel.RowStyles.Add(new(SizeType.Percent, 100));
        foreach (var editor in new[] { left, right })
        {
            editor.Dock = DockStyle.Fill;
            editor.Margin = Padding.Empty;
        }
        left.AccessibleName = UiLocalization.T(leftName);
        right.AccessibleName = UiLocalization.T(rightName);
        var label = ValueLabel();
        label.TextAlign = ContentAlignment.MiddleCenter;
        label.Text = separator;
        panel.Controls.Add(left, 0, 0);
        panel.Controls.Add(label, 1, 0);
        panel.Controls.Add(right, 2, 0);
        return panel;
    }

    private static void SetItems<T>(ComboBox box, IEnumerable<T> items) where T : class
    {
        box.Items.Clear();
        box.Items.AddRange(items.ToArray());
        Theme.UpdateComboBoxDropDownHeight(box);
    }

    private static ModernNumericUpDown Numeric(int min, int max, decimal value, int decimals = 0) => new()
    {
        Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), DecimalPlaces = decimals,
        MouseWheelChangesValue = false
    };

    private static ComboBox Selector()
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        Theme.StyleComboBox(box);
        return box;
    }

    private static Label ValueLabel() => new() { Dock = DockStyle.Fill, Margin = Padding.Empty,
        TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.SecondaryText, AutoEllipsis = true, UseMnemonic = false };

    private sealed record CameraChoice(SceneShotDefinition? Shot, string Name)
    {
        public override string ToString() => Name;
    }
    private sealed record ResolutionChoice(string Name, Size? Size)
    {
        public override string ToString() => Size is { } size ? $"{Name} · {size.Width} × {size.Height}" : Name;
    }
}
