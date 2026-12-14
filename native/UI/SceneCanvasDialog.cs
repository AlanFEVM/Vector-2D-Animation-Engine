using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace VectorAnimationEngine;

internal sealed class SceneCanvasDialog : ModernDialogForm
{
    private const float MaximumImageOffset = 5_000_000f;
    private readonly ModernNumericUpDown _width = NumberInput("Canvas width in pixels");
    private readonly ModernNumericUpDown _height = NumberInput("Canvas height in pixels");
    private readonly ModernNumericUpDown _colorOpacity = NumberInput("Color opacity percentage");
    private readonly ModernNumericUpDown _imageScale = NumberInput("Uniform image scale percentage");
    private readonly ModernNumericUpDown _offsetX = NumberInput("Image X offset in pixels");
    private readonly ModernNumericUpDown _offsetY = NumberInput("Image Y offset in pixels");
    private readonly ModernNumericUpDown _imageOpacity = NumberInput("Image opacity percentage");
    private readonly ModernNumericUpDown _displayWidth = NumberInput("Displayed image width in pixels");
    private readonly ModernNumericUpDown _displayHeight = NumberInput("Displayed image height in pixels");
    private readonly ComboBox _background = Selector("Background");
    private readonly ComboBox _projectImage = Selector("Project image");
    private readonly ComboBox _imageFit = Selector("Image fit");
    private readonly SvgToggleButton _lockAspect = new(SvgIconKind.RatioUnlocked, "Lock aspect ratio")
    {
        IconOnly = true, IconSize = 15, Cursor = Cursors.Hand, TabStop = true,
        Size = new Size(20, 20), Margin = Padding.Empty
    };
    private readonly ModernToggleSwitch _dimOutside = Toggle("Dim outside canvas");
    private readonly CanvasContentButton _colorButton = ActionButton("Choose color…");
    private readonly Button _externalButton = ActionButton("Choose external image…");
    private readonly Button _centerButton = ActionButton("Center image");
    private readonly Button _matchButton = ActionButton("Match image size");
    private readonly Label _source = ValueLabel();
    private readonly Label _originalSize = ValueLabel();
    private readonly Label _validation = ValueLabel();
    private readonly CanvasPreview _preview = new();
    private readonly Label _previewSummary = ValueLabel();
    private readonly Label _aspectReference = ValueLabel();
    private readonly Label _sizeReference = ValueLabel();
    private readonly SvgIconButton _advancedToggle = new(SvgIconKind.ChevronRight)
    {
        Text = "Advanced settings", AccessibleName = "Advanced settings", IsDisclosureHeader = true,
        Dock = DockStyle.Fill, Margin = Padding.Empty
    };
    private readonly ToolTip _toolTip = new();
    private readonly CollapseMotion _collapse;
    private readonly List<(Button Button, Size Size)> _presets = [];
    private readonly List<Control> _imageControls = [];
    private readonly List<(TableLayoutPanel Panel, int Row, int Height, SettingVisibility Visibility)> _conditionalRows = [];
    private readonly List<(Button Button, int Horizontal, int Vertical)> _alignmentButtons = [];
    private readonly Func<ImageAssetDefinition, string?> _resolveImagePath;
    private readonly Button _apply;
    private SceneCanvasSettings _draft;
    private Bitmap? _thumbnail;
    private Size _imagePixelSize;
    private Color _color;
    private string? _pendingExternalPath;
    private string? _loadedImagePath;
    private string? _imageError;
    private bool _updating;
    private bool _advancedExpanded;
    private bool _displaySizeInvalid;
    private ModernNumericUpDown? _displayEditSource;
    private CancellationTokenSource? _imageLoadCancellation;
    private int _imageLoadVersion;
    private double _aspectRatio;
    private readonly int _previewFrame;
    private readonly double _previewSeconds;
    private readonly BitmapImageRaster? _moonTexture;

    public SceneCanvasDialog(
        SceneCanvasSettings? settings,
        IReadOnlyList<ImageAssetDefinition> images,
        Func<ImageAssetDefinition, string?> resolveImagePath,
        bool environmentAvailable = false, int frame = 0, decimal fps = 24, BitmapImageRaster? moonTexture = null)
        : base("Canvas Background", SettingsDialogSize)
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(resolveImagePath);
        _resolveImagePath = resolveImagePath;
        _previewFrame = frame;
        _previewSeconds = frame / (double)fps;
        _moonTexture = moonTexture;
        Settings = settings ?? new SceneCanvasSettings { BackgroundKind = SceneBackgroundKind.Solid };
        _draft = Settings;
        _color = Color.FromArgb(Settings.ColorArgb);
        MinimumSize = new Size(820, 520);
        AccessibleName = "Canvas Background";
        _collapse = new CollapseMotion(this, UpdateSettingsVisibility);

        _background.Items.AddRange(new object[]
        {
            new Choice<SceneBackgroundKind>(SceneBackgroundKind.None, "None"),
            new Choice<SceneBackgroundKind>(SceneBackgroundKind.Solid, "Solid color"),
            new Choice<SceneBackgroundKind>(SceneBackgroundKind.Image, "Image")
        });
        if (environmentAvailable || Settings.BackgroundKind == SceneBackgroundKind.MinecraftEnvironment)
            _background.Items.Add(new Choice<SceneBackgroundKind>(SceneBackgroundKind.MinecraftEnvironment, "MC Environment"));
        _imageFit.Items.AddRange(new object[]
        {
            new Choice<CanvasImageFit>(CanvasImageFit.Contain, "Contain"),
            new Choice<CanvasImageFit>(CanvasImageFit.Cover, "Cover"),
            new Choice<CanvasImageFit>(CanvasImageFit.Original, "Original")
        });
        _projectImage.Items.Add(new ImageChoice(null, "Choose a project image…"));
        foreach (var image in images) _projectImage.Items.Add(new ImageChoice(image, null));
        Theme.UpdateComboBoxDropDownHeight(_background);
        Theme.UpdateComboBoxDropDownHeight(_imageFit);
        Theme.UpdateComboBoxDropDownHeight(_projectImage);

        BuildUi();
        _collapse.SetExpanded(_advancedToggle, _advancedExpanded);
        _apply = AddDialogAction("Apply", DialogResult.OK, DialogActionStyle.Primary, CommitSettings);
        var cancel = AddDialogAction("Cancel", DialogResult.Cancel);
        AcceptButton = _apply;
        CancelButton = cancel;
        BindSettings();
        WireEvents();
        AutoScaleDimensions = new SizeF(96, 96);
        UiLocalization.Watch(this);
        LoadSelectedImage();
        UpdateDraft();
    }

    public SceneCanvasSettings Settings { get; private set; }
    public string? SelectedImagePath { get; private set; }

    private void BuildUi()
    {
        DialogContent.Padding = Padding.Empty;
        var columns = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            Margin = Padding.Empty, BackColor = Theme.Panel
        };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        DialogContent.Controls.Add(columns);

        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
            Margin = Padding.Empty, Padding = new Padding(20, 16, 20, 16), BackColor = Theme.Top
        };
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 174));
        left.Paint += (_, e) =>
        {
            using var border = new Pen(Theme.Border);
            e.Graphics.DrawLine(border, left.Width - 1, 0, left.Width - 1, left.Height);
        };
        columns.Controls.Add(left, 0, 0);
        left.Controls.Add(Heading("Preview"), 0, 0);
        _preview.Dock = DockStyle.Fill;
        _preview.Margin = Padding.Empty;
        _preview.AccessibleName = "Canvas background preview";
        _preview.Paint += PaintPreview;
        left.Controls.Add(_preview, 0, 1);
        _previewSummary.BackColor = Theme.Top;
        _previewSummary.TextAlign = ContentAlignment.MiddleCenter;
        _previewSummary.Font = Theme.UiFont(9f);
        _previewSummary.ForeColor = Theme.PanelSecondaryText;
        _previewSummary.AccessibleName = "Canvas preview dimensions";
        left.Controls.Add(_previewSummary, 0, 2);
        left.Controls.Add(Heading("Canvas presets"), 0, 3);
        var presets = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3,
            Margin = Padding.Empty, BackColor = Theme.Top
        };
        for (var column = 0; column < 2; column++)
            presets.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (var row = 0; row < 3; row++)
            presets.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 3));
        string[] names = ["Standard", "HD", "Full HD", "4K", "Portrait", "Square"];
        Size[] sizes = [new(640, 480), new(1280, 720), new(1920, 1080),
            new(3840, 2160), new(1080, 1920), new(1080, 1080)];
        for (var index = 0; index < sizes.Length; index++)
        {
            var size = sizes[index];
            var name = names[index];
            var button = ActionButton("");
            button.AccessibleName = name;
            button.AccessibleDescription = $"{size.Width} × {size.Height} px";
            var column = index % 2;
            var row = index / 2;
            button.Margin = new Padding(column == 0 ? 0 : 4, row == 0 ? 0 : 3,
                column == 1 ? 0 : 4, row == 2 ? 0 : 3);
            button.ContentPaint += (_, e) => PaintPresetCard(button, size, name, e);
            button.Click += (_, _) => SetCanvasSize(size.Width, size.Height);
            presets.Controls.Add(button, column, row);
            _presets.Add((button, size));
        }
        left.Controls.Add(presets, 0, 4);

        var scroll = new ThemedScrollPanel
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty,
            ContentPadding = new Padding(24, 10, 24, 20), AccessibleName = "Canvas background settings"
        };
        columns.Controls.Add(scroll, 1, 0);
        var fields = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 0, BackColor = Theme.Panel, Margin = Padding.Empty
        };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        scroll.Content.Controls.Add(fields);

        DimensionField(_width);
        DimensionField(_height);

        AddWideRow(fields, CreateCanvasSizeHeading(), 34);
        AddWideRow(fields, CreateSizeFields(), 80);
        AddWideRow(fields, CreateSizeReferenceRow(), 30);
        AddSectionHeading(fields, "Background", divider: true);
        AddRow(fields, "Background type", _background);
        _colorButton.Text = "";
        _colorButton.ContentPaint += PaintColorSwatch;
        AddConditionalRow(fields, "Color", _colorButton, SettingVisibility.Background);
        AddConditionalRow(fields, "Quick colors", CreateQuickColors(), SettingVisibility.Background, 36);
        AddImageRow(fields, "Image", CreateImageSourceRow());
        AddImageRow(fields, "Image fit", _imageFit);
        AddWideRow(fields, CreateDivider(), 16);
        Theme.StyleToolbarButton(_advancedToggle);
        AddWideRow(fields, _advancedToggle, 34);
        _advancedToggle.Click += (_, _) =>
        {
            _advancedExpanded = !_advancedExpanded;
            _advancedToggle.Icon = _advancedExpanded ? SvgIconKind.ChevronDown : SvgIconKind.ChevronRight;
            Theme.StyleToolbarButton(_advancedToggle, _advancedExpanded);
            _collapse.Toggle(_advancedToggle, _advancedExpanded);
        };
        AddConditionalRow(fields, "Color opacity", _colorOpacity, SettingVisibility.AdvancedBackground);
        AddImageRow(fields, "Uniform scale", _imageScale, advanced: true);
        AddImageRow(fields, "Display width", _displayWidth, advanced: true, requiresLoadedImage: true);
        AddImageRow(fields, "Display height", _displayHeight, advanced: true, requiresLoadedImage: true);
        AddImageRow(fields, "Offset X", _offsetX, advanced: true);
        AddImageRow(fields, "Offset Y", _offsetY, advanced: true);
        AddImageRow(fields, "Image opacity", _imageOpacity, advanced: true);
        AddImageRow(fields, "Image alignment", CreateImageAlignment(), 120,
            advanced: true, requiresLoadedImage: true);
        var placement = Pair(_centerButton, _matchButton);
        AddConditionalWideRow(fields, placement, SettingVisibility.AdvancedLoadedImage);
        _imageControls.Add(placement);
        _source.AccessibleName = "Selected image source";
        AddImageRow(fields, "Source", _source, advanced: true, requiresLoadedImage: true);
        AddImageRow(fields, "Original size (px)", _originalSize, advanced: true, requiresLoadedImage: true);
        AddConditionalWideRow(fields, _dimOutside, SettingVisibility.Advanced);
        _validation.ForeColor = Theme.Danger;
        _validation.AccessibleName = "Canvas settings validation";
        AddConditionalWideRow(fields, _validation, SettingVisibility.Validation, 62);

        _toolTip.SetToolTip(_lockAspect, UiLocalization.T("Lock aspect ratio"));
        _toolTip.SetToolTip(_imageScale, UiLocalization.T("Uniform scale is applied after image fit."));
        _toolTip.SetToolTip(_offsetX, UiLocalization.T("Offset from the centered image, in canvas pixels."));
        _toolTip.SetToolTip(_offsetY, UiLocalization.T("Offset from the centered image, in canvas pixels."));
        _toolTip.SetToolTip(_externalButton, UiLocalization.T("The image is imported only after you apply these settings."));
        _toolTip.SetToolTip(_displayWidth, UiLocalization.T("Edit either display dimension to scale the image uniformly."));
        _toolTip.SetToolTip(_displayHeight, UiLocalization.T("Edit either display dimension to scale the image uniformly."));
    }

    private static void DimensionField(ModernNumericUpDown input) => input.Dock = DockStyle.None;

    private TableLayoutPanel CreateCanvasSizeHeading()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            BackColor = Theme.Panel, Margin = Padding.Empty
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var label = Heading("Canvas size");
        label.BackColor = Theme.Panel;
        label.Padding = new Padding(0, 4, 0, 0);
        label.Margin = Padding.Empty;
        _aspectReference.TextAlign = ContentAlignment.MiddleRight;
        _aspectReference.Font = Theme.UiFont(Theme.InspectorLabelFontSize);
        _aspectReference.ForeColor = Theme.PanelSecondaryText;
        _aspectReference.AccessibleName = "Aspect ratio";
        _aspectReference.Margin = Padding.Empty;
        row.Controls.Add(label, 0, 0);
        row.Controls.Add(_aspectReference, 1, 0);
        return row;
    }

    private Panel CreateSizeFields()
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Margin = Padding.Empty };
        var widthLabel = InspectorModuleStyle.CreateFieldLabel("Width");
        var heightLabel = InspectorModuleStyle.CreateFieldLabel("Height");
        widthLabel.Dock = heightLabel.Dock = DockStyle.None;
        widthLabel.Margin = heightLabel.Margin = Padding.Empty;
        panel.Controls.Add(widthLabel);
        panel.Controls.Add(heightLabel);
        panel.Controls.Add(_width);
        panel.Controls.Add(_height);
        panel.Controls.Add(_lockAspect);
        panel.Layout += (_, _) =>
        {
            var scale = panel.DeviceDpi / 96f;
            int Scaled(int value) => (int)Math.Round(value * scale);
            var fieldHeight = Scaled(32);
            var inset = Scaled(16);
            var contentWidth = Math.Max(1, panel.Width - inset);
            var split = (int)Math.Floor(contentWidth * 0.48f);
            var lockSize = Scaled(20);
            // Keep the ratio lock in the label gutter instead of hugging the value column.
            var lockLeft = Math.Clamp(split - lockSize - Scaled(8), 0, Scaled(40));
            var captionWidth = Math.Max(1, lockLeft - Scaled(2));
            var fieldWidth = Math.Max(1, contentWidth - split);
            widthLabel.SetBounds(0, 0, captionWidth, fieldHeight);
            _width.SetBounds(split, 0, fieldWidth, fieldHeight);
            var secondTop = fieldHeight + Scaled(8);
            heightLabel.SetBounds(0, secondTop, captionWidth, fieldHeight);
            _height.SetBounds(split, secondTop, fieldWidth, fieldHeight);
            var centerY = (fieldHeight + secondTop) / 2;
            _lockAspect.SetBounds(lockLeft, centerY - lockSize / 2, lockSize, lockSize);
        };
        panel.Paint += (_, e) => DrawAspectLockGuides(panel, e.Graphics);
        return panel;
    }

    private void DrawAspectLockGuides(Panel panel, Graphics graphics)
    {
        if (!_lockAspect.Visible) return;
        var scale = panel.DeviceDpi / 96f;
        var color = _lockAspect.Enabled
            ? Theme.Mix(panel.BackColor,
                _lockAspect.Checked ? Theme.AccentLabel : Theme.PanelSecondaryText, 0.65f)
            : Theme.Mix(panel.BackColor, Theme.PanelSecondaryText, 0.25f);
        var x = _lockAspect.Left + _lockAspect.Width / 2f - 4 * scale;
        var length = 5 * scale;
        var top = _lockAspect.Top - 1;
        var bottom = _lockAspect.Bottom;
        using var pen = new Pen(color, Math.Max(1f, scale));
        var smoothing = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.DrawLine(pen, x, top, x - length, top - length);
        graphics.DrawLine(pen, x, bottom, x - length, bottom + length);
        graphics.SmoothingMode = smoothing;
    }

    private TableLayoutPanel CreateSizeReferenceRow()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            BackColor = Theme.Panel, Margin = Padding.Empty
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var label = InspectorModuleStyle.CreateFieldLabel("Size reference");
        label.Margin = Padding.Empty;
        _sizeReference.Font = Theme.UiFont(Theme.InspectorLabelFontSize);
        _sizeReference.ForeColor = Theme.PanelSecondaryText;
        _sizeReference.AccessibleName = "Size reference";
        _sizeReference.Margin = Padding.Empty;
        row.Controls.Add(label, 0, 0);
        row.Controls.Add(_sizeReference, 1, 0);
        return row;
    }

    private Control CreateImageSourceRow()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            BackColor = Theme.Panel, Margin = Padding.Empty
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Theme.StyleComboBoxSelection(_projectImage, Theme.InspectorLabelFontSize, Theme.ControlHeight);
        _projectImage.Margin = new Padding(0, 0, 6, 0);
        _externalButton.Text = "Browse...";
        _externalButton.AccessibleName = "Choose external image…";
        _externalButton.Margin = Padding.Empty;
        if (_projectImage.Items.Count <= 1 && string.IsNullOrEmpty(_draft.ImageAssetId))
        {
            // No project images yet: an empty chooser would only add noise.
            _projectImage.Visible = false;
            row.ColumnStyles[0].SizeType = SizeType.Absolute;
            row.ColumnStyles[0].Width = 0;
            row.ColumnStyles[1].SizeType = SizeType.Percent;
            row.ColumnStyles[1].Width = 100;
        }
        row.Controls.Add(_projectImage, 0, 0);
        row.Controls.Add(_externalButton, 1, 0);
        return row;
    }

    private static Panel CreateDivider()
    {
        var divider = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Panel, Margin = Padding.Empty
        };
        divider.Paint += (_, e) =>
        {
            using var pen = new Pen(InspectorModuleStyle.DividerColor, 1.5f * divider.DeviceDpi / 96f);
            var y = Math.Max(0f, divider.ClientSize.Height / 2f - 0.75f);
            e.Graphics.DrawLine(pen, 0, y, divider.Width, y);
        };
        return divider;
    }

    private static void AddSectionHeading(TableLayoutPanel panel, string text, bool divider)
    {
        var label = Heading(text);
        label.BackColor = Theme.Panel;
        label.Padding = new Padding(0, divider ? 14 : 4, 0, 0);
        label.Margin = Padding.Empty;
        if (divider)
            label.Paint += (_, e) => InspectorModuleStyle.DrawDivider(label, e.Graphics, 1.5f * label.DeviceDpi / 96f);
        AddWideRow(panel, label, divider ? 42 : 34);
    }

    private FlowLayoutPanel CreateQuickColors()
    {
        var palette = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false,
            BackColor = Theme.Panel, Margin = Padding.Empty, Padding = Padding.Empty
        };
        (string Name, Color Color)[] colors =
        [
            ("White", Color.White), ("Black", Color.Black),
            ("Light gray", Color.FromArgb(224, 224, 224)), ("Transparent", Color.Transparent)
        ];
        for (var index = 0; index < colors.Length; index++)
        {
            var (name, color) = colors[index];
            var button = ActionButton(name);
            button.Text = "";
            button.Dock = DockStyle.None;
            button.Size = new Size(28, 28);
            button.Margin = new Padding(0, 0, 8, 0);
            _toolTip.SetToolTip(button, UiLocalization.T(name));
            button.ContentPaint += (_, e) => PaintSwatch(button, color, e, compact: true);
            button.Click += (_, _) =>
            {
                _updating = true;
                try
                {
                    _color = color;
                    SetNumber(_colorOpacity, FormatNumber(color.A * 100d / 255));
                    if (_background.SelectedItem is not Choice<SceneBackgroundKind> { Value: SceneBackgroundKind.Image })
                        _background.SelectedIndex = FindChoice(_background, SceneBackgroundKind.Solid);
                }
                finally { _updating = false; }
                UpdateDraft();
            };
            palette.Controls.Add(button);
        }
        return palette;
    }

    private TableLayoutPanel CreateImageAlignment()
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3,
            BackColor = Theme.Panel, Margin = Padding.Empty
        };
        string[] symbols = ["↖", "↑", "↗", "←", "•", "→", "↙", "↓", "↘"];
        string[] names =
        [
            "Align top left", "Align top center", "Align top right",
            "Align middle left", "Align center", "Align middle right",
            "Align bottom left", "Align bottom center", "Align bottom right"
        ];
        for (var index = 0; index < 3; index++)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 3));
        }
        for (var row = 0; row < 3; row++)
            for (var column = 0; column < 3; column++)
            {
                var index = row * 3 + column;
                var horizontal = column - 1;
                var vertical = row - 1;
                var button = ActionButton(symbols[index]);
                button.AccessibleName = names[index];
                button.Margin = new Padding(0, 0, column == 2 ? 0 : 4, row == 2 ? 0 : 4);
                _toolTip.SetToolTip(button, UiLocalization.T(names[index]));
                button.Click += (_, _) => AlignImage(horizontal, vertical);
                grid.Controls.Add(button, column, row);
                _alignmentButtons.Add((button, horizontal, vertical));
            }
        return grid;
    }

    private void AlignImage(int horizontal, int vertical)
    {
        if (_displaySizeInvalid || !TryImageLayout(out var settings, out var bounds)) return;
        var offsetX = (settings.Width - (double)bounds.Width) * horizontal / 2;
        var offsetY = (settings.Height - (double)bounds.Height) * vertical / 2;
        if (Math.Abs(offsetX) > MaximumImageOffset || Math.Abs(offsetY) > MaximumImageOffset) return;
        _updating = true;
        try
        {
            SetNumber(_offsetX, FormatNumber(offsetX));
            SetNumber(_offsetY, FormatNumber(offsetY));
        }
        finally { _updating = false; }
        UpdateDraft();
    }

    private bool TryImageLayout(out SceneCanvasSettings settings, out RectangleF bounds, bool unitScale = false)
    {
        settings = _draft;
        bounds = RectangleF.Empty;
        if (_thumbnail is null || _imagePixelSize.IsEmpty
            || !TryDimension(_width, out var width) || !TryDimension(_height, out var height)
            || _imageFit.SelectedItem is not Choice<CanvasImageFit> fit) return false;
        var percent = 100f;
        if (!unitScale && !TryNumber(_imageScale, 0.1f, 10000, out percent)) return false;
        settings = _draft with
        {
            Width = width, Height = height, ImageFit = fit.Value,
            ImageScale = percent / 100, ImageOffsetX = 0, ImageOffsetY = 0
        };
        bounds = SceneCanvasLayout.ResolveImageBounds(settings, new RectangleF(0, 0, width, height), _imagePixelSize);
        return bounds.Width > 0 && bounds.Height > 0 && float.IsFinite(bounds.Width) && float.IsFinite(bounds.Height);
    }

    private void ResetDisplaySizeAndUpdate()
    {
        if (_updating) return;
        _displaySizeInvalid = false;
        UpdateDraft();
    }

    private void DisplayDimensionChanged(ModernNumericUpDown input, bool widthChanged)
    {
        if (_updating) return;
        _displayEditSource = input;
        try
        {
            _displaySizeInvalid = true;
            if (TryNumber(input, float.Epsilon, float.MaxValue, out var desired)
                && TryImageLayout(out _, out var baseline, unitScale: true))
            {
                var scale = (float)(desired / (double)(widthChanged ? baseline.Width : baseline.Height));
                if (float.IsFinite(scale) && scale is >= 0.001f and <= 100f)
                {
                    _displaySizeInvalid = false;
                    _updating = true;
                    try { SetNumber(_imageScale, FormatNumber(scale * 100d)); }
                    finally { _updating = false; }
                }
            }
            UpdateDraft();
        }
        finally { _displayEditSource = null; }
    }

    private void RefreshDisplayDimensions(bool isImage)
    {
        var invalid = isImage && _displaySizeInvalid;
        var hint = UiLocalization.T(invalid
            ? "Enter a positive display size within the supported uniform scale range."
            : "Edit either display dimension to scale the image uniformly.");
        _displayWidth.ForeColor = _displayHeight.ForeColor = invalid ? Theme.Danger : Theme.Text;
        _toolTip.SetToolTip(_displayWidth, hint);
        _toolTip.SetToolTip(_displayHeight, hint);
        if (_displaySizeInvalid) return;
        var bounds = RectangleF.Empty;
        var available = isImage && TryImageLayout(out _, out bounds);
        _updating = true;
        try
        {
            if (_displayEditSource != _displayWidth)
                SetNumber(_displayWidth, available ? FormatNumber(bounds.Width) : string.Empty);
            if (_displayEditSource != _displayHeight)
                SetNumber(_displayHeight, available ? FormatNumber(bounds.Height) : string.Empty);
        }
        finally { _updating = false; }
    }

    private void BindSettings()
    {
        _updating = true;
        try
        {
            SetNumber(_width, Settings.Width.ToString(CultureInfo.CurrentCulture));
            SetNumber(_height, Settings.Height.ToString(CultureInfo.CurrentCulture));
            _aspectRatio = Settings.Height > 0 ? Settings.Width / (double)Settings.Height : 16d / 9;
            SetNumber(_colorOpacity, FormatNumber(_color.A * 100d / 255));
            SetNumber(_imageScale, FormatNumber(Settings.ImageScale * 100d));
            SetNumber(_offsetX, FormatNumber(Settings.ImageOffsetX));
            SetNumber(_offsetY, FormatNumber(Settings.ImageOffsetY));
            SetNumber(_imageOpacity, FormatNumber(Settings.ImageOpacity * 100d));
            _dimOutside.Checked = Settings.DimOutside;
            _background.SelectedIndex = FindChoice(_background, Settings.BackgroundKind);
            _imageFit.SelectedIndex = FindChoice(_imageFit, Settings.ImageFit);
            _projectImage.SelectedIndex = 0;
            for (var index = 1; index < _projectImage.Items.Count; index++)
            {
                if (_projectImage.Items[index] is ImageChoice { Asset: { } asset }
                    && string.Equals(asset.Id, Settings.ImageAssetId, StringComparison.Ordinal))
                {
                    _projectImage.SelectedIndex = index;
                    break;
                }
            }
            if (!string.IsNullOrWhiteSpace(Settings.ImageAssetId) && _projectImage.SelectedIndex == 0)
            {
                _projectImage.Items.Add(new ImageChoice(null, "Missing project image", Settings.ImageAssetId));
                _projectImage.SelectedIndex = _projectImage.Items.Count - 1;
                _projectImage.Visible = true;
                if (_projectImage.Parent is TableLayoutPanel sourceRow)
                {
                    sourceRow.ColumnStyles[0].SizeType = SizeType.Percent;
                    sourceRow.ColumnStyles[0].Width = 100;
                    sourceRow.ColumnStyles[1].SizeType = SizeType.Absolute;
                    sourceRow.ColumnStyles[1].Width = 84;
                }
                Theme.UpdateComboBoxDropDownHeight(_projectImage);
            }
        }
        finally { _updating = false; }
    }

    private void WireEvents()
    {
        _width.ValueChanged += (_, _) => DimensionChanged(widthChanged: true);
        _height.ValueChanged += (_, _) => DimensionChanged(widthChanged: false);
        _lockAspect.CheckedChanged += (_, _) =>
        {
            _lockAspect.Icon = _lockAspect.Checked ? SvgIconKind.RatioLocked : SvgIconKind.RatioUnlocked;
            if (TryDimension(_width, out var width) && TryDimension(_height, out var height))
                _aspectRatio = width / (double)height;
        };
        ModernNumericUpDown[] inputs = [_colorOpacity, _offsetX, _offsetY, _imageOpacity];
        foreach (var input in inputs) input.ValueChanged += (_, _) => UpdateDraft();
        _imageScale.ValueChanged += (_, _) => ResetDisplaySizeAndUpdate();
        _background.SelectedIndexChanged += (_, _) => ResetDisplaySizeAndUpdate();
        _imageFit.SelectedIndexChanged += (_, _) => ResetDisplaySizeAndUpdate();
        _displayWidth.ValueChanged += (_, _) => DisplayDimensionChanged(_displayWidth, widthChanged: true);
        _displayHeight.ValueChanged += (_, _) => DisplayDimensionChanged(_displayHeight, widthChanged: false);
        _dimOutside.CheckedChanged += (_, _) => UpdateDraft();
        _projectImage.SelectedIndexChanged += (_, _) =>
        {
            if (_updating) return;
            _pendingExternalPath = null;
            LoadSelectedImage();
            UpdateDraft();
        };
        _externalButton.Click += (_, _) => ChooseExternalImage();
        _centerButton.Click += (_, _) =>
        {
            _updating = true;
            try { SetNumber(_offsetX, "0"); SetNumber(_offsetY, "0"); }
            finally { _updating = false; }
            UpdateDraft();
        };
        _matchButton.Click += (_, _) =>
        {
            if (_imagePixelSize.IsEmpty) return;
            _updating = true;
            try { SetNumber(_imageScale, "100"); SetNumber(_offsetX, "0"); SetNumber(_offsetY, "0"); }
            finally { _updating = false; }
            SetCanvasSize(_imagePixelSize.Width, _imagePixelSize.Height);
        };
        _colorButton.Click += (_, _) =>
        {
            using var picker = new ProfessionalColorPickerDialog(_color, "Canvas color");
            picker.ColorChanged += (_, _) =>
            {
                _color = Color.FromArgb(_color.A, picker.Color);
                _colorButton.Invalidate();
                UpdateDraft();
            };
            picker.ShowDialog(this);
        };
    }

    private void DimensionChanged(bool widthChanged)
    {
        if (_updating) return;
        _displaySizeInvalid = false;
        if (_lockAspect.Checked && _aspectRatio > 0
            && TryDimension(widthChanged ? _width : _height, out var dimension))
        {
            var other = Math.Round(widthChanged ? dimension / _aspectRatio : dimension * _aspectRatio);
            _updating = true;
            try
            {
                SetNumber(widthChanged ? _height : _width, other is >= 1 and <= 32768
                    ? other.ToString("0", CultureInfo.CurrentCulture) : string.Empty);
            }
            finally { _updating = false; }
        }
        UpdateDraft();
    }

    private void SetCanvasSize(int width, int height)
    {
        _displaySizeInvalid = false;
        _updating = true;
        try
        {
            SetNumber(_width, width.ToString(CultureInfo.CurrentCulture));
            SetNumber(_height, height.ToString(CultureInfo.CurrentCulture));
            _aspectRatio = width / (double)height;
        }
        finally { _updating = false; }
        UpdateDraft();
    }

    private void ChooseExternalImage()
    {
        using var dialog = new OpenFileDialog
        {
            Title = UiLocalization.T("Choose background image"),
            Filter = BitmapImageFormats.BuildDialogFilter(),
            CheckFileExists = true, Multiselect = false, RestoreDirectory = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _pendingExternalPath = dialog.FileName;
        _updating = true;
        try { _projectImage.SelectedIndex = 0; }
        finally { _updating = false; }
        LoadSelectedImage();
        UpdateDraft();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        LoadSelectedImage();
    }

    private async void LoadSelectedImage()
    {
        if (!IsHandleCreated || IsDisposed) return;
        _imageLoadCancellation?.Cancel();
        _imageLoadCancellation?.Dispose();
        var cancellation = _imageLoadCancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var version = ++_imageLoadVersion;
        _displaySizeInvalid = false;
        _thumbnail?.Dispose();
        _thumbnail = null;
        _imagePixelSize = Size.Empty;
        _loadedImagePath = null;
        _imageError = UiLocalization.T("Loading background image...");
        var choice = _projectImage.SelectedItem as ImageChoice;
        UiLocalization.SetDataText(_source, _pendingExternalPath ?? choice?.Asset?.Name ?? choice?.ToString() ?? "—");
        _toolTip.SetToolTip(_source, _source.Text);
        _originalSize.Text = "—";
        UpdateDraft();
        Bitmap? loaded = null;
        try
        {
            var external = _pendingExternalPath is not null;
            var asset = choice?.Asset;
            var path = _pendingExternalPath ?? (asset is null ? null : _resolveImagePath(asset));
            if (string.IsNullOrWhiteSpace(path))
                throw new InvalidDataException(UiLocalization.T("Choose an available project image or an external file."));
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!BitmapImageFormats.IsSupportedExtension(Path.GetExtension(path)))
                    throw new InvalidDataException(UiLocalization.T("The image file format is not supported."));
                var info = new FileInfo(path);
                if (!info.Exists || info.Length <= 0 || info.Length > BitmapImageFormats.MaximumSourceBytes)
                    throw new InvalidDataException(UiLocalization.T("The image is missing, empty, or exceeds the image file size limit."));
                if (!external && asset is not null)
                {
                    var raster = BitmapImageRasterizer.Decode(path, asset.ImportSettings);
                    using var bitmap = raster.AcquireBitmap();
                    return (Thumbnail: CreateThumbnail(bitmap.Bitmap),
                        PixelSize: new Size(raster.PixelWidth, raster.PixelHeight),
                        SourceSize: new Size(asset.PixelWidth, asset.PixelHeight));
                }
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var image = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: true);
                if (!BitmapImageFormats.TryValidateDecodedBudget(image.Width, image.Height, out var error))
                    throw new InvalidDataException(error);
                return (Thumbnail: CreateThumbnail(image), PixelSize: image.Size, SourceSize: image.Size);
            }, token);
            loaded = result.Thumbnail;
            if (IsDisposed || token.IsCancellationRequested || version != _imageLoadVersion) return;
            _thumbnail = loaded;
            loaded = null;
            _imagePixelSize = result.PixelSize;
            _loadedImagePath = path;
            _imageError = null;
            _originalSize.Text = PixelSizeText(result.SourceSize.Width, result.SourceSize.Height);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or OutOfMemoryException or System.Runtime.InteropServices.ExternalException)
        {
            if (!IsDisposed && version == _imageLoadVersion)
                _imageError = string.Format(CultureInfo.CurrentCulture,
                    UiLocalization.T("Unable to open background image: {0}"), exception.Message);
        }
        finally
        {
            loaded?.Dispose();
            if (!IsDisposed && version == _imageLoadVersion)
            {
                UpdateDraft();
                _preview.Invalidate();
            }
        }
    }
    private static Bitmap CreateThumbnail(Image source)
    {
        var factor = Math.Min(1d, 960d / Math.Max(source.Width, source.Height));
        var thumbnail = new Bitmap(Math.Max(1, (int)Math.Round(source.Width * factor)),
            Math.Max(1, (int)Math.Round(source.Height * factor)), PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(thumbnail);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(source, new Rectangle(Point.Empty, thumbnail.Size),
                0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            return thumbnail;
        }
        catch { thumbnail.Dispose(); throw; }
    }

    private void UpdateDraft()
    {
        if (_updating) return;
        var kind = (_background.SelectedItem as Choice<SceneBackgroundKind>)?.Value;
        var isImage = kind == SceneBackgroundKind.Image;
        var hasBackground = kind is SceneBackgroundKind.Solid or SceneBackgroundKind.Image;
        _colorButton.Enabled = _colorOpacity.Enabled = hasBackground;
        foreach (var control in _imageControls) control.Enabled = isImage;
        _centerButton.Enabled = _matchButton.Enabled = isImage && _thumbnail is not null;

        var valid = TryReadSettings(out var candidate, out var error);
        _apply.Enabled = valid;
        _validation.Text = error;
        _toolTip.SetToolTip(_validation, error);
        UpdateSettingsVisibility();
        if (valid) _draft = candidate;
        RefreshDisplayDimensions(isImage);
        var alignmentSettings = _draft;
        var imageBounds = RectangleF.Empty;
        var canAlign = isImage && !_displaySizeInvalid && TryImageLayout(out alignmentSettings, out imageBounds);
        foreach (var (button, horizontal, vertical) in _alignmentButtons)
        {
            button.Enabled = canAlign
                && Math.Abs((alignmentSettings.Width - (double)imageBounds.Width) * horizontal / 2) <= MaximumImageOffset
                && Math.Abs((alignmentSettings.Height - (double)imageBounds.Height) * vertical / 2) <= MaximumImageOffset;
        }
        foreach (var (button, size) in _presets)
        {
            Theme.StyleStandardButton(button, TryDimension(_width, out var width)
                && TryDimension(_height, out var height) && size.Width == width && size.Height == height);
        }
        _colorButton.Invalidate();
        var hasWidth = TryDimension(_width, out var previewWidth);
        var hasHeight = TryDimension(_height, out var previewHeight);
        var hasSize = hasWidth && hasHeight;
        _previewSummary.Text = hasSize ? PixelSizeText(previewWidth, previewHeight) : "—";
        _aspectReference.Text = hasSize ? AspectReference(previewWidth, previewHeight) : "—";
        _sizeReference.Text = hasSize ? SizeReference(previewWidth, previewHeight) : "—";
        _preview.Invalidate();
    }

    private static string AspectReference(int width, int height)
    {
        var divisor = GreatestCommonDivisor(width, height);
        var orientation = width == height ? "Square" : width > height ? "Landscape" : "Portrait";
        return $"{width / divisor} : {height / divisor} · {UiLocalization.T(orientation)}";
    }

    private static string SizeReference(int width, int height) =>
        $"{width} × {height} px · {(width * (long)height / 1_000_000d)
            .ToString("0.##", CultureInfo.CurrentCulture)} MP";

    private static int GreatestCommonDivisor(int first, int second)
    {
        first = Math.Abs(first);
        second = Math.Abs(second);
        while (second != 0)
        {
            var remainder = first % second;
            first = second;
            second = remainder;
        }
        return Math.Max(1, first);
    }

    private bool TryReadSettings(out SceneCanvasSettings candidate, out string error)
    {
        candidate = _draft;
        error = UiLocalization.T("Enter canvas dimensions between 1 and 32768 pixels.");
        if (!TryDimension(_width, out var width) || !TryDimension(_height, out var height)) return false;
        error = UiLocalization.T("Choose a background type and image fit.");
        if (_background.SelectedItem is not Choice<SceneBackgroundKind> background
            || _imageFit.SelectedItem is not Choice<CanvasImageFit> fit) return false;
        var alpha = Color.FromArgb(_draft.ColorArgb).A;
        var scale = _draft.ImageScale;
        var offsetX = _draft.ImageOffsetX;
        var offsetY = _draft.ImageOffsetY;
        var opacity = _draft.ImageOpacity;
        if (background.Value is SceneBackgroundKind.Solid or SceneBackgroundKind.Image)
        {
            error = UiLocalization.T("Color opacity must be between 0 and 100 percent.");
            if (!TryNumber(_colorOpacity, 0, 100, out var percent)) return false;
            alpha = (byte)Math.Round(percent * 255d / 100);
        }
        if (background.Value == SceneBackgroundKind.Image)
        {
            error = UiLocalization.T("Enter a positive display size within the supported uniform scale range.");
            if (_displaySizeInvalid) return false;
            error = UiLocalization.T("Uniform scale must be between 0.1 and 10000 percent.");
            if (!TryNumber(_imageScale, 0.1f, 10000, out var percent)) return false;
            scale = percent / 100;
            error = UiLocalization.T("Image offsets must be between -5000000 and 5000000 pixels.");
            if (!TryNumber(_offsetX, -MaximumImageOffset, MaximumImageOffset, out offsetX)
                || !TryNumber(_offsetY, -MaximumImageOffset, MaximumImageOffset, out offsetY)) return false;
            error = UiLocalization.T("Image opacity must be between 0 and 100 percent.");
            if (!TryNumber(_imageOpacity, 0, 100, out var imagePercent)) return false;
            opacity = imagePercent / 100;
            error = _imageError ?? UiLocalization.T("The selected background image is no longer available.");
            if (_thumbnail is null || _imageError is not null || !File.Exists(_loadedImagePath)) return false;
        }
        candidate = _draft with
        {
            Width = width, Height = height, BackgroundKind = background.Value,
            Environment = background.Value == SceneBackgroundKind.MinecraftEnvironment
                ? _draft.Environment ?? new SceneEnvironmentSettings() : _draft.Environment,
            ColorArgb = Color.FromArgb(alpha, _color).ToArgb(),
            ImageAssetId = _pendingExternalPath is not null ? string.Empty
                : (_projectImage.SelectedItem as ImageChoice)?.Asset?.Id
                    ?? (_projectImage.SelectedItem as ImageChoice)?.MissingId ?? string.Empty,
            ImageFit = fit.Value, ImageScale = scale, ImageOffsetX = offsetX, ImageOffsetY = offsetY,
            ImageOpacity = opacity, DimOutside = _dimOutside.Checked
        };
        error = UiLocalization.T("The canvas settings are outside the supported range.");
        var validationSettings = background.Value == SceneBackgroundKind.Image && _pendingExternalPath is not null
            ? candidate with { ImageAssetId = "pending" } : candidate;
        if (!validationSettings.IsValid) return false;
        error = string.Empty;
        return true;
    }

    private bool CommitSettings()
    {
        if (!TryReadSettings(out var settings, out var error))
        {
            _validation.Text = error;
            _toolTip.SetToolTip(_validation, error);
            _apply.Enabled = false;
            return false;
        }
        Settings = settings;
        SelectedImagePath = settings.BackgroundKind == SceneBackgroundKind.Image ? _pendingExternalPath : null;
        return true;
    }

    private void PaintPreview(object? sender, PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.Clear(Theme.Top);
        using var surface = new SolidBrush(_draft.DimOutside ? Theme.Mix(Theme.Stage, Color.Black, 90f / 255f) : Theme.Stage);
        using var frameBorder = new Pen(Theme.Border);
        Theme.PaintUiSurface(graphics, surface, frameBorder, _preview.ClientRectangle);
        var inset = 12 * _preview.DeviceDpi / 96;
        var area = Rectangle.Inflate(_preview.ClientRectangle, -inset, -inset);
        if (area.Width <= 0 || area.Height <= 0 || _draft.Width <= 0 || _draft.Height <= 0) return;
        var zoom = Math.Min(area.Width / (double)_draft.Width, area.Height / (double)_draft.Height) * 0.9;
        var canvas = new RectangleF((float)(area.Left + (area.Width - _draft.Width * zoom) / 2),
            (float)(area.Top + (area.Height - _draft.Height * zoom) / 2),
            (float)(_draft.Width * zoom), (float)(_draft.Height * zoom));
        var state = graphics.Save();
        try
        {
            graphics.SetClip(canvas);
            using var checkerLight = new SolidBrush(Theme.Panel);
            using var checkerDark = new SolidBrush(Theme.PanelHover);
            graphics.FillRectangle(checkerLight, canvas);
            var cell = Math.Max(4, 8 * _preview.DeviceDpi / 96);
            for (var row = 0; row * cell < canvas.Height; row++)
                for (var column = 0; column * cell < canvas.Width; column++)
                    if ((row + column) % 2 == 0)
                        graphics.FillRectangle(checkerDark, canvas.Left + column * cell, canvas.Top + row * cell, cell, cell);
            if (_draft is { BackgroundKind: SceneBackgroundKind.MinecraftEnvironment, Environment: { } environment })
                SceneEnvironmentPainter.Draw(graphics, canvas, environment,
                    environment.SampleMinutes(_previewFrame, _previewSeconds), _previewSeconds, PointF.Empty, _moonTexture);
            else if (_draft.BackgroundKind != SceneBackgroundKind.None)
            {
                using var fill = new SolidBrush(Color.FromArgb(_draft.ColorArgb));
                graphics.FillRectangle(fill, canvas);
            }
            if (_draft.BackgroundKind == SceneBackgroundKind.Image && _thumbnail is not null && !_imagePixelSize.IsEmpty)
            {
                var target = SceneCanvasLayout.ResolveImageBounds(_draft, canvas, _imagePixelSize);
                if (target.IntersectsWith(canvas) && float.IsFinite(target.X) && float.IsFinite(target.Y)
                    && float.IsFinite(target.Right) && float.IsFinite(target.Bottom))
                {
                    using var attributes = new ImageAttributes();
                    attributes.SetColorMatrix(new ColorMatrix { Matrix33 = _draft.ImageOpacity });
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    PointF[] corners = [new(target.Left, target.Top), new(target.Right, target.Top), new(target.Left, target.Bottom)];
                    graphics.DrawImage(_thumbnail, corners, new RectangleF(0, 0, _thumbnail.Width, _thumbnail.Height),
                        GraphicsUnit.Pixel, attributes);
                }
            }
        }
        finally { graphics.Restore(state); }
        using var border = new Pen(Theme.Border);
        graphics.DrawRectangle(border, canvas.X, canvas.Y, canvas.Width, canvas.Height);
    }

    private static void PaintPresetCard(Button button, Size size, string name, PaintEventArgs e)
    {
        var graphics = e.Graphics;
        var dpi = button.DeviceDpi / 96f;
        var padding = 12 * dpi;
        var frameHeight = Math.Min(28 * dpi, Math.Max(9 * dpi, button.Height - padding));
        var frameWidth = frameHeight * size.Width / (float)size.Height;
        var maximumWidth = 38 * dpi;
        if (frameWidth > maximumWidth)
        {
            frameWidth = maximumWidth;
            frameHeight = frameWidth * size.Height / (float)size.Width;
        }
        var frame = new RectangleF(padding, (button.Height - frameHeight) / 2f, frameWidth, frameHeight);
        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(Color.FromArgb(30, button.ForeColor));
            using var border = new Pen(Color.FromArgb(button.Enabled ? 190 : 80, button.ForeColor), Math.Max(1f, dpi));
            graphics.FillRectangle(fill, frame);
            graphics.DrawRectangle(border, frame.X, frame.Y, frame.Width, frame.Height);
        }
        finally { graphics.Restore(state); }

        var textLeft = (int)Math.Round(frame.Right + 10 * dpi);
        var textWidth = Math.Max(0, (int)Math.Round(button.Width - 10 * dpi) - textLeft);
        var titleHeight = TextRenderer.MeasureText(graphics, UiLocalization.T(name), button.Font,
            Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Height;
        var dimensionText = $"{size.Width} × {size.Height}";
        using var regularDimensionFont = Theme.UiFont(8.5f);
        var dimensionWidth = TextRenderer.MeasureText(graphics, dimensionText, regularDimensionFont,
            Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
        using var compactDimensionFont = dimensionWidth > textWidth ? Theme.UiFont(8f) : null;
        var dimensionFont = compactDimensionFont ?? regularDimensionFont;
        var dimensionHeight = dimensionFont.Height;
        var gap = Math.Max(1, (int)Math.Round(2 * dpi));
        var top = Math.Max(0, (button.Height - titleHeight - dimensionHeight - gap) / 2);
        var title = new Rectangle(textLeft, top, textWidth, titleHeight);
        var titleColor = Theme.ReadableText(button.BackColor, Theme.PanelSecondaryText);
        TextRenderer.DrawText(graphics, UiLocalization.T(name), button.Font, title, titleColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
                | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        var dimensions = new Rectangle(textLeft, title.Bottom + gap, textWidth, dimensionHeight);
        TextRenderer.DrawText(graphics, dimensionText, dimensionFont, dimensions,
            Theme.ReadableText(button.BackColor, Theme.Muted),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
                | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
    }

    private void PaintColorSwatch(object? sender, PaintEventArgs e)
    {
        var alpha = TryNumber(_colorOpacity, 0, 100, out var percent)
            ? (int)Math.Round(percent * 255d / 100) : _color.A;
        PaintSwatch(_colorButton, Color.FromArgb(alpha, _color), e);
    }

    private static void PaintSwatch(Button button, Color color, PaintEventArgs e, bool compact = false)
    {
        var inset = Math.Max(4, 6 * button.DeviceDpi / 96);
        var edge = Math.Max(8, Math.Min(button.Height - inset * 2, 16 * button.DeviceDpi / 96));
        var rect = new Rectangle(inset, (button.Height - edge) / 2, edge, edge);
        if (compact) rect.X = (button.Width - edge) / 2;
        using var checker = new HatchBrush(HatchStyle.LargeCheckerBoard, Theme.PanelHover, Theme.Panel);
        using var fill = new SolidBrush(color);
        using var border = new Pen(Theme.Border);
        e.Graphics.FillRectangle(checker, rect);
        e.Graphics.FillRectangle(fill, rect);
        e.Graphics.DrawRectangle(border, rect);
        if (compact) return;
        var textBounds = new Rectangle(rect.Right + inset, 0,
            Math.Max(0, button.Width - rect.Right - inset * 2), button.Height);
        TextRenderer.DrawText(e.Graphics, UiLocalization.T(button.AccessibleName), button.Font, textBounds,
            button.Enabled ? button.ForeColor : Theme.DisabledText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
                | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _imageLoadVersion++;
            _imageLoadCancellation?.Cancel();
            _imageLoadCancellation?.Dispose();
            _imageLoadCancellation = null;
            _thumbnail?.Dispose();
            _thumbnail = null;
            _collapse.Dispose();
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private static bool TryDimension(ModernNumericUpDown input, out int value)
    {
        value = (int)input.Value;
        return value is >= 1 and <= 32768;
    }

    private static bool TryNumber(ModernNumericUpDown input, float minimum, float maximum, out float value)
    {
        value = (float)input.Value;
        return float.IsFinite(value) && value >= minimum && value <= maximum;
    }

    private static void SetNumber(ModernNumericUpDown input, string text) =>
        input.Value = decimal.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            ? Math.Clamp(value, input.Minimum, input.Maximum) : input.Minimum;

    private static string FormatNumber(double value) => value.ToString("0.#########", CultureInfo.CurrentCulture);

    private static string PixelSizeText(double width, double height) =>
        $"{width.ToString("0.##", CultureInfo.CurrentCulture)} × {height.ToString("0.##", CultureInfo.CurrentCulture)} px";

    private static int FindChoice<T>(ComboBox box, T value) where T : struct, Enum
    {
        for (var index = 0; index < box.Items.Count; index++)
            if (box.Items[index] is Choice<T> choice && EqualityComparer<T>.Default.Equals(choice.Value, value)) return index;
        return -1;
    }

    private static ModernNumericUpDown NumberInput(string name)
    {
        var dimension = name.StartsWith("Canvas", StringComparison.Ordinal);
        var offset = name.Contains("offset", StringComparison.Ordinal);
        var percentage = name.Contains("percentage", StringComparison.Ordinal);
        var scale = name.Contains("scale", StringComparison.Ordinal);
        var input = new ModernNumericUpDown
        {
            Dock = DockStyle.Fill, AccessibleName = name, Margin = Padding.Empty,
            Minimum = offset ? -5_000_000 : scale ? 0.1m : dimension ? 1 : 0,
            Maximum = offset ? 5_000_000 : scale ? 10_000 : percentage ? 100 : dimension ? 32768 : 1_000_000_000_000,
            DecimalPlaces = dimension ? 0 : 9, Increment = dimension ? 1 : 0.1m, TrimTrailingZeros = true,
            Suffix = percentage ? "%" : "px", ShowSuffix = true, MouseWheelChangesValue = false
        };
        InspectorModuleStyle.StyleField(input);
        input.UseAccentText = true;
        input.LightweightAppearance = true;
        return input;
    }

    private static ComboBox Selector(string name)
    {
        var box = new ComboBox
        {
            Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = name, Margin = Padding.Empty
        };
        Theme.StyleComboBox(box);
        return box;
    }

    private static ModernToggleSwitch Toggle(string text) => new()
    {
        Text = text, AccessibleName = text, Dock = DockStyle.Fill, AutoSize = false,
        Margin = Padding.Empty
    };

    private static CanvasContentButton ActionButton(string text)
    {
        var button = new CanvasContentButton
        {
            Text = text, AccessibleName = text, Dock = DockStyle.Fill, AutoEllipsis = true,
            Margin = Padding.Empty, MinimumSize = new Size(0, Theme.ControlHeight)
        };
        Theme.StyleStandardButton(button);
        return button;
    }

    private static Label ValueLabel() => new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
        ForeColor = Theme.Muted, BackColor = Theme.Panel, Margin = Padding.Empty, UseMnemonic = false
    };

    private static Label Heading(string text)
    {
        var label = ValueLabel();
        label.Text = text;
        label.ForeColor = Theme.Text;
        label.BackColor = Color.Transparent;
        label.Font = Theme.UiFont(9.5f, FontStyle.Bold);
        return label;
    }

    private static TableLayoutPanel Pair(Control first, Control second)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            BackColor = Theme.Panel, Margin = Padding.Empty
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        first.Margin = new Padding(0, 0, 4, 0);
        second.Margin = new Padding(4, 0, 0, 0);
        panel.Controls.Add(first, 0, 0);
        panel.Controls.Add(second, 1, 0);
        return panel;
    }

    private static void AddRow(TableLayoutPanel panel, string text, Control editor, int height = 40)
    {
        var row = panel.RowCount++;
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        var label = InspectorModuleStyle.CreateFieldLabel(text);
        label.Margin = new Padding(0, 0, 8, 8);
        editor.Margin = new Padding(0, 0, 0, 8);
        panel.Controls.Add(label, 0, row);
        panel.Controls.Add(editor, 1, row);
        if (editor is ComboBox selector)
            Theme.StyleComboBoxSelection(selector, label.Font.Size, Theme.ControlHeight);
    }

    private void AddImageRow(TableLayoutPanel panel, string text, Control editor, int height = 40,
        bool advanced = false, bool requiresLoadedImage = false)
    {
        var visibility = requiresLoadedImage
            ? SettingVisibility.AdvancedLoadedImage
            : advanced ? SettingVisibility.AdvancedImage : SettingVisibility.Image;
        AddConditionalRow(panel, text, editor, visibility, height);
        _imageControls.Add(editor);
    }

    private void AddConditionalRow(TableLayoutPanel panel, string text, Control editor, SettingVisibility visibility, int height = 40)
    {
        _conditionalRows.Add((panel, panel.RowCount, height, visibility));
        AddRow(panel, text, editor, height);
    }

    private void AddConditionalWideRow(TableLayoutPanel panel, Control editor, SettingVisibility visibility, int height = 40)
    {
        _conditionalRows.Add((panel, panel.RowCount, height, visibility));
        AddWideRow(panel, editor, height);
    }

    private void UpdateSettingsVisibility()
    {
        var kind = (_background.SelectedItem as Choice<SceneBackgroundKind>)?.Value;
        var image = kind == SceneBackgroundKind.Image;
        var background = kind is SceneBackgroundKind.Solid or SceneBackgroundKind.Image;
        _advancedToggle.AccessibleDescription = UiLocalization.T(_advancedExpanded
            ? "Hide advanced canvas settings" : "Show advanced canvas settings");
        var advanced = _collapse.Progress(_advancedToggle);
        foreach (var panel in _conditionalRows.Select(row => row.Panel).Distinct())
        {
            panel.SuspendLayout();
            try
            {
                foreach (var row in _conditionalRows.Where(row => ReferenceEquals(row.Panel, panel)))
                {
                    var visible = row.Visibility switch
                    {
                        SettingVisibility.Background => background,
                        SettingVisibility.Image => image,
                        SettingVisibility.Advanced => _advancedExpanded,
                        SettingVisibility.AdvancedBackground => _advancedExpanded && background,
                        SettingVisibility.AdvancedImage => _advancedExpanded && image,
                        SettingVisibility.AdvancedLoadedImage => _advancedExpanded && image && _thumbnail is not null,
                        SettingVisibility.Validation => !string.IsNullOrEmpty(_validation.Text),
                        _ => false
                    };
                    var fullHeight = (float)(row.Height * panel.DeviceDpi / 96d);
                    var animated = row.Visibility is SettingVisibility.Advanced or SettingVisibility.AdvancedBackground
                        or SettingVisibility.AdvancedImage or SettingVisibility.AdvancedLoadedImage;
                    var height = animated ? fullHeight * advanced : visible ? fullHeight : 0f;
                    if (Math.Abs(panel.RowStyles[row.Row].Height - height) > 0.01f)
                        panel.RowStyles[row.Row].Height = height;
                    var shown = animated ? visible || advanced > 0.0005f : visible;
                    foreach (Control control in panel.Controls)
                        if (panel.GetRow(control) == row.Row) control.Visible = shown;
                }
            }
            finally
            {
                panel.ResumeLayout(performLayout: true);
            }
        }
    }

    private enum SettingVisibility
    {
        Background, Image, Advanced, AdvancedBackground, AdvancedImage, AdvancedLoadedImage, Validation
    }

    private static void AddWideRow(TableLayoutPanel panel, Control control, int height = 40)
    {
        var row = panel.RowCount++;
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        control.Margin = new Padding(0, 0, 0, 8);
        panel.Controls.Add(control, 0, row);
        panel.SetColumnSpan(control, 2);
    }

    private sealed record Choice<T>(T Value, string Text) where T : struct, Enum
    {
        public override string ToString() => UiLocalization.T(Text);
    }

    private sealed record ImageChoice(ImageAssetDefinition? Asset, string? Text, string? MissingId = null)
    {
        public override string ToString() => Asset?.Name ?? UiLocalization.T(Text);
    }

    private sealed class CanvasContentButton : Button
    {
        public event PaintEventHandler? ContentPaint;

        public CanvasContentButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ContentPaint?.Invoke(this, e);
        }
    }

    private sealed class CanvasPreview : Panel
    {
        public CanvasPreview()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            TabStop = false;
        }
    }
}
