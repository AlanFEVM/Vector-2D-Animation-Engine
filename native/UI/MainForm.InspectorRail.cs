namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private const int InspectorRailWidth = 38;
    private const int InspectorRailButtonHeight = 34;
    private const int InspectorRailButtonInset = 3;
    private const int InspectorRailButtonGap = 4;
    private const int InspectorRailMinHostWidth = 324;
    private const int InspectorPropertyButtonHeight = 30;

    private enum InspectorCategory
    {
        None,
        Color,
        Physics,
        Camera,
        Scene,
        Tools,
        Document,
        Extension,
        Environment
    }

    private readonly Panel _inspectorRail = new();
    private InspectorCategory[] _inspectorCategoryOrder =
        [InspectorCategory.None, InspectorCategory.Color,
            InspectorCategory.Camera, InspectorCategory.Scene];
    private Control? _extensionInspectorPage;
    private Control? _environmentInspectorPage;
    private readonly Panel _inspectorExtensionNavigation = new();
    private static readonly InspectorCategory[] InspectorExtensionOrder =
        [InspectorCategory.Extension, InspectorCategory.Environment];
    private static readonly InspectorCategory[] InspectorPropertyOrder =
        [InspectorCategory.None, InspectorCategory.Tools, InspectorCategory.Document];
    private readonly Panel _inspectorPropertyNavigation = new();
    private readonly Dictionary<InspectorCategory, SvgIconButton> _inspectorPropertyButtons = [];
    private InspectorCategory _inspectorPropertyCategory = InspectorCategory.Document;
    private readonly HashSet<string> _inspectorSelectedInstanceIds = new(StringComparer.Ordinal);
    private bool _objectInspectorSelectionPending;
    private bool _inspectorToolContextActive;
    private readonly ThemedScrollPanel _colorInspectorPage = new() { IsInspectorPage = true };
    private readonly ThemedScrollPanel _toolInspectorPage = new() { IsInspectorPage = true };
    private readonly TextSettingsPanel _textToolSettingsPanel = new();
    private readonly ThemedScrollPanel _inspectorUnavailablePage = new();
    private readonly ToolContextPanel _toolContextPanel = new();
    private readonly Label _appearanceInspectorSummary = new();
    private readonly Label _inspectorUnavailableMessage = new();
    private readonly Button _inspectorContextButton = new();
    private readonly Dictionary<InspectorCategory, SvgIconButton> _inspectorCategoryButtons = [];
    private InspectorCategory _inspectorCategory = InspectorCategory.Document;
    private readonly record struct InspectorPresentation(
        InspectorCategory Category, bool DrawingContext, ToolMode? Tool,
        bool Text, bool Image, bool ImportedSvg, bool SceneInstance, bool Tween, bool Multiple);
    private InspectorPresentation? _inspectorPresentation;
    private Padding _inspectorRailBasePadding;
    private bool _layingOutInspectorRail;
    private bool _colorMaterialAvailable = true;

    private void BuildInspectorCategoryRail(Control inspector)
    {
        CreateNativeExtensionInspector(ref _extensionInspectorPage);
        if (_extensionInspectorPage is { } extension)
        {
            _inspectorCategoryOrder = [.. _inspectorCategoryOrder, InspectorCategory.Extension];
            extension.Dock = DockStyle.Fill;
            extension.Visible = false;
            inspector.Controls.Add(extension);
            CreateNativeEnvironmentInspector(ref _environmentInspectorPage);
            if (_environmentInspectorPage is { } environment)
            {
                environment.Dock = DockStyle.Fill;
                environment.Visible = false;
                inspector.Controls.Add(environment);
                BuildInspectorSubpages(_inspectorExtensionNavigation, InspectorExtensionOrder);
            }
        }
        _inspectorRailBasePadding = inspector.Padding;
        _inspectorRail.AutoScroll = true;
        _inspectorRail.AccessibleRole = AccessibleRole.PageTabList;
        _inspectorRail.AccessibleName = "Inspector categories";
        inspector.Controls.Add(_inspectorRail);
        foreach (var category in _inspectorCategoryOrder)
        {
            var label = InspectorCategoryLabel(category);
            var button = new SvgIconButton(InspectorCategoryIcon(category))
            {
                AccessibleName = label,
                AccessibleRole = AccessibleRole.PageTab,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                IsHeaderAction = true,
                Tag = category,
                Enabled = category != InspectorCategory.Physics
            };
            Theme.StyleToolbarButton(button);
            button.Click += (_, _) => ToggleInspectorCategory((InspectorCategory)button.Tag!);
            BindInspectorWorkspaceHint(button, category, label);
            _inspectorCategoryButtons[category] = button;
            _inspectorRail.Controls.Add(button);
        }
        BuildInspectorSubpages(_inspectorPropertyNavigation, InspectorPropertyOrder);
        _colorInspectorPage.Dock = DockStyle.Fill;
        _colorInspectorPage.BackColor = Theme.Panel;
        _colorInspectorPage.ShowScrollBar = true;
        _colorInspectorPage.ContentPadding = new Padding(0, 0, 2, 0);
        _colorInspectorPage.Visible = false;
        inspector.Controls.Add(_colorInspectorPage);
        BuildInspectorContextPages(inspector);
        inspector.Layout += (_, _) => LayoutInspectorCategoryRail();
        inspector.VisibleChanged += (_, _) => LayoutInspectorCategoryRail();
        LayoutInspectorCategoryRail();
    }

    private void BuildInspectorSubpages(Panel group, InspectorCategory[] order)
    {
        group.AccessibleRole = AccessibleRole.PageTabList;
        group.Paint += PaintInspectorPropertyNavigation;
        _inspectorRail.Controls.Add(group);
        foreach (var category in order)
        {
            var button = new SvgIconButton(InspectorPropertyIcon(category))
            {
                AccessibleRole = AccessibleRole.PageTab,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                IsInspectorSubpage = true,
                UseMnemonic = false
            };
            Theme.StyleToolbarButton(button);
            button.Click += (_, _) => RevealInspectorCategory(category, "properties page");
            BindInspectorWorkspaceHint(button, category, InspectorPropertyLabel(category));
            _inspectorPropertyButtons[category] = button;
            group.Controls.Add(button);
        }
    }

    private void BindInspectorWorkspaceHint(SvgIconButton button, InspectorCategory category, string label)
    {
        button.MouseEnter += (_, _) => _toolTip.ShowFor(button, InspectorWorkspaceHint(category) ?? label);
        button.MouseLeave += (_, _) => _toolTip.HideTip();
        button.MouseDoubleClick += (_, _) => JumpToInspectorWorkspace(category);
    }

    private void BuildInspectorContextPages(Control inspector)
    {
        foreach (var page in new[] { _toolInspectorPage, _inspectorUnavailablePage })
        {
            page.Dock = DockStyle.Fill;
            page.BackColor = Theme.Panel;
            page.ShowScrollBar = true;
            page.ContentPadding = new Padding(0, 0, 2, 12);
            page.Visible = false;
            inspector.Controls.Add(page);
        }
        foreach (var label in new[] { _appearanceInspectorSummary, _inspectorUnavailableMessage })
        {
            label.AutoSize = true;
            label.Padding = new Padding(4, 12, 4, 12);
            label.ForeColor = Theme.PanelSecondaryText;
            label.Font = Theme.UiFont(9f);
            label.UseMnemonic = false;
        }
        UiComposition.MountVertical(_colorInspectorPage.Content,
            [new(_appearanceInspectorSummary), new(_materialEditor)]);
        _toolInspectorPage.SizeChanged += (_, _) =>
            _toolContextPanel.SetViewportHeight(_toolInspectorPage.ClientSize.Height - _toolInspectorPage.ContentPadding.Vertical);
        UiComposition.MountVertical(_toolInspectorPage.Content,
        [
            new(_toolContextPanel),
            new(_textToolSettingsPanel, _textToolSettingsPanel.PreferredHeight),
            new(_brushTipPanel, _brushTipPanel.PreferredHeight),
            new(_mixingBrushSettingsPanel, _mixingBrushSettingsPanel.PreferredPanelHeight),
            new(_drawSettingsPanel, _drawSettingsPanel.PreferredHeight),
            new(_shapeSettingsPanel, _shapeSettingsPanel.PreferredHeight)
        ]);
        Theme.StyleStandardButton(_inspectorContextButton);
        _inspectorContextButton.UseMnemonic = false;
        _inspectorContextButton.Height = Theme.ControlHeight;
        _inspectorContextButton.Click += (_, _) => JumpToInspectorWorkspace(_inspectorCategory);
        UiComposition.MountVertical(_inspectorUnavailablePage.Content,
            [new(_inspectorUnavailableMessage), new(_inspectorContextButton)]);
        _colorInspectorPage.Content.SizeChanged += (_, _) =>
            _appearanceInspectorSummary.MaximumSize = new Size(Math.Max(1, _colorInspectorPage.Content.ClientSize.Width), 0);
        _inspectorUnavailablePage.Content.SizeChanged += (_, _) =>
            _inspectorUnavailableMessage.MaximumSize = new Size(Math.Max(1, _inspectorUnavailablePage.Content.ClientSize.Width), 0);
        BindInspectorCoverageEvents();
    }

    private void UpdateToolInspectorSummary()
    {
        _toolContextPanel.Visible = _tool != ToolMode.Text;
        var toolName = IsShapeTool(_tool) ? ShapeToolName(_tool)
            : IsLineTool(_tool) ? LineToolName(_tool)
            : IsBrushTool(_tool) ? BrushToolName(_tool)
            : _tool switch
            {
                ToolMode.Text => "Text Tool",
                ToolMode.BlockPaint => "Block Paint Tool",
                ToolMode.BlockErase => "Block Erase Tool",
                ToolMode.Eraser => "Eraser Tool",
                ToolMode.Gradient => "Gradient Tool",
                ToolMode.Eyedropper => "Eyedropper Tool",
                ToolMode.Hand => "Hand Tool",
                ToolMode.SnapPoint => "Snap Point Tool",
                _ => ToolPairName(_tool)
            };
        _toolContextPanel.SetContext(_tool, UiLocalization.T(toolName), ToolIconKind(_tool), CanActivateTool(_tool), _drawSettings,
            _applicationSettings.SelectionArrows.BehaviorFor(_tool), _standardStrokeWidthPoints, ObjectDrawingActive);
        ConfigureNativeExtensionToolPanel(_toolContextPanel);
    }

    private void UpdateDrawingToolPaintPreview()
    {
        if (_inspectorCategory != InspectorCategory.Tools || _drawingToolPaint is not null
            || !(ToolContextPanel.ShowsFillSwatch(_tool) || ToolContextPanel.ShowsStrokeSwatch(_tool))) return;
        if (_tool == ToolMode.Text)
        {
            _textToolSettingsPanel.SetFillPreview(!IsTextEditActive() && IsDrawingInspectorContext(), _materialEditor.Fill);
            return;
        }
        _toolContextPanel.SetPaintPreview(_materialEditor.CapturePaintState());
    }

    /// <summary>
    /// Paints the inspector as two separate rounded cards: the page body and the category rail.
    /// Compact layouts keep a single card because the rail becomes a horizontal strip on top.
    /// </summary>
    private void PaintInspectorHostCards(Graphics graphics)
    {
        var host = _inspectorHost;
        using var fill = new SolidBrush(Theme.Panel);
        using var border = new Pen(Theme.PanelStrong);
        void PaintCard(Rectangle bounds)
        {
            if (bounds.Width <= 2 || bounds.Height <= 2) return;
            // Keep the antialiased outline inside the card's share of the workbench.
            var state = graphics.Save();
            graphics.SetClip(bounds, System.Drawing.Drawing2D.CombineMode.Intersect);
            Theme.PaintUiSurface(graphics, fill, border, bounds);
            graphics.Restore(state);
        }

        var scale = host.DeviceDpi / 96d;
        var compact = host.ClientSize.Width < ScaleResponsive(InspectorRailMinHostWidth, scale);
        if (compact || !_inspectorPanelOpen)
        {
            PaintCard(WorkbenchCardBounds(host));
            return;
        }
        const int gutter = Theme.WorkbenchGap;
        var cardInset = WorkbenchCardFrame + WorkbenchCardPadding(host);
        var railWidth = ScaleResponsive(InspectorRailWidth, scale) + cardInset * 2;
        var railCard = new Rectangle(
            host.ClientSize.Width - gutter - railWidth, gutter,
            railWidth, Math.Max(0, host.ClientSize.Height - gutter * 2));
        var bodyCard = new Rectangle(
            gutter, gutter,
            Math.Max(0, railCard.Left - gutter * 2),
            Math.Max(0, host.ClientSize.Height - gutter * 2));
        PaintCard(bodyCard);
        fill.Color = _inspectorRail.BackColor;
        PaintCard(railCard);
    }

    private void LayoutInspectorCategoryRail()
    {
        var host = _inspectorHost;
        if (_layingOutInspectorRail || !ReferenceEquals(_inspectorRail.Parent, host)) return;
        _layingOutInspectorRail = true;
        host.SuspendLayout();
        try
        {
            var scale = host.DeviceDpi / 96d;
            var compact = host.ClientSize.Width < ScaleResponsive(InspectorRailMinHostWidth, scale);
            var width = ScaleResponsive(InspectorRailWidth, scale);
            var properties = IsInspectorPropertyCategory(_inspectorCategory);
            var propertyHeight = ScaleResponsive(InspectorPropertyButtonHeight, scale);
            var gap = ScaleResponsive(InspectorRailButtonGap, scale);
            var inset = ScaleResponsive(InspectorRailButtonInset, scale);
            var categoryHeight = ScaleResponsive(InspectorRailButtonHeight, scale);
            var railHeight = categoryHeight + 2 * inset;
            // The host is a rounded card: content and rail stay inside its hairline so the corners
            // and frame remain visible instead of being covered by square children.
            var cardInset = WorkbenchCardFrame + WorkbenchCardPadding(host);
            var hostInset = WorkbenchCardInset(host);
            const int gutter = Theme.WorkbenchGap;
            var contentWidth = Math.Max(1,
                host.ClientSize.Width - _inspectorRailBasePadding.Horizontal - hostInset * 2);
            var navigationHeight = compact ? railHeight + propertyHeight + 2 * gap : 0;
            var railCardWidth = width + cardInset * 2;
            // Balance the scroll track and content gutter on the right without adding
            // the navigation strip's padding to the property pages a second time.
            var bodyEdge = gutter + WorkbenchCardFrame;
            var scrollGutter = ThemedScrollPanel.ScrollTrackWidth + _basicInspectorPage.ContentPadding.Right;
            host.Padding = new Padding(
                bodyEdge + scrollGutter,
                _inspectorRailBasePadding.Top + navigationHeight + hostInset,
                compact ? bodyEdge : bodyEdge + gutter + railCardWidth,
                _inspectorRailBasePadding.Bottom + hostInset);
            _inspectorRail.BackColor = compact ? Theme.Panel : Theme.IsLight ? Theme.Top : Theme.App;
            _inspectorRail.Visible = _inspectorPanelOpen;
            _inspectorRail.AutoScroll = !compact;
            if (compact)
                _inspectorRail.SetBounds(_inspectorRailBasePadding.Left + hostInset,
                    _inspectorRailBasePadding.Top + hostInset, contentWidth, railHeight);
            else
            {
                var card = WorkbenchCardBounds(host);
                _inspectorRail.SetBounds(card.Right - cardInset - width, card.Top + cardInset, width,
                    Math.Max(0, card.Height - cardInset * 2));
            }
            var top = inset;
            var propertyWidth = _environmentInspectorPage is null ? contentWidth : (contentWidth - gap) * 3 / 5;
            for (var index = 0; index < _inspectorCategoryOrder.Length; index++)
            {
                var category = _inspectorCategoryOrder[index];
                var button = _inspectorCategoryButtons[category];
                if (compact)
                {
                    var left = contentWidth * index / _inspectorCategoryOrder.Length;
                    var right = contentWidth * (index + 1) / _inspectorCategoryOrder.Length;
                    var buttonWidth = Math.Max(1, Math.Min(width - inset * 2, right - left));
                    button.SetBounds(left + (right - left - buttonWidth) / 2, inset, buttonWidth, categoryHeight);
                }
                else
                {
                    button.SetBounds(inset, top, width - inset * 2, categoryHeight);
                    top += categoryHeight + gap;
                }
                if (category == InspectorCategory.None)
                    LayoutGroup(_inspectorPropertyNavigation, InspectorPropertyOrder, "Properties", 0, propertyWidth);
                if (category == InspectorCategory.Extension && _environmentInspectorPage is not null)
                    LayoutGroup(_inspectorExtensionNavigation, InspectorExtensionOrder, "Extensions",
                        propertyWidth + gap, contentWidth - propertyWidth - gap);
                var label = InspectorCategoryLabel(category);
                var active = category == InspectorCategory.None ? properties : category == _inspectorCategory
                    || category == InspectorCategory.Extension && _inspectorCategory == InspectorCategory.Environment;
                var hint = InspectorWorkspaceHint(category);
                button.AccessibleName = UiLocalization.T(label);
                button.AccessibleDescription = UiLocalization.T(hint ?? (active ? "Visible" : "Hidden"));
                button.IsContextUnavailable = hint is not null;
                Theme.StyleToolbarButton(button, active && hint is null);
            }
            void LayoutGroup(Panel group, InspectorCategory[] order, string title, int offset, int compactWidth)
            {
                var parent = compact ? host : _inspectorRail;
                if (!ReferenceEquals(group.Parent, parent)) parent.Controls.Add(group);
                group.BackColor = SystemInformation.HighContrast
                    ? SystemColors.Control : Theme.Mix(Theme.Panel, Theme.Accent, 0.045f);
                group.Visible = _inspectorPanelOpen;
                group.AccessibleName = UiLocalization.T(title);
                if (compact)
                    group.SetBounds(_inspectorRailBasePadding.Left + hostInset + offset,
                        _inspectorRailBasePadding.Top + hostInset + railHeight + gap, compactWidth, propertyHeight);
                else
                {
                    var groupHeight = propertyHeight * order.Length + gap * (order.Length - 1) + inset * 2;
                    group.SetBounds(0, top, width, groupHeight);
                    top += groupHeight + ScaleResponsive(8, scale);
                }
                for (var index = 0; index < order.Length; index++) LayoutButton(group, order, index);
                group.Invalidate();
            }

            void LayoutButton(Panel group, InspectorCategory[] order, int index)
            {
                var category = order[index];
                var button = _inspectorPropertyButtons[category];
                var label = InspectorPropertyLabel(category);
                var hint = InspectorWorkspaceHint(category);
                button.AccessibleName = UiLocalization.T(label);
                button.Enabled = category != InspectorCategory.None || HasInspectorObjectTarget();
                button.IsContextUnavailable = hint is not null;
                button.Cursor = button.Enabled ? Cursors.Hand : Cursors.Default;
                var buttonWidth = ScaleResponsive(InspectorRailWidth - InspectorRailButtonInset * 2 - 4, scale);
                if (compact)
                {
                    var left = group.Width * index / order.Length;
                    var right = group.Width * (index + 1) / order.Length;
                    button.SetBounds(left + (right - left - buttonWidth) / 2, 0, buttonWidth, propertyHeight);
                }
                else
                {
                    button.SetBounds(inset + ScaleResponsive(4, scale), inset + index * (propertyHeight + gap), buttonWidth, propertyHeight);
                }
                Theme.StyleToolbarButton(button, category == _inspectorCategory && hint is null);
                button.AccessibleDescription = UiLocalization.T(hint ?? (!button.Enabled
                    ? "Select an object on the stage to inspect its properties."
                    : category == _inspectorCategory ? "Visible" : "Hidden"));
            }
            RestoreInspectorPresentationOrder(ApplyInspectorPageVisibility());
        }
        finally
        {
            host.ResumeLayout(true);
            _layingOutInspectorRail = false;
        }
    }

    private void PaintInspectorPropertyNavigation(object? sender, PaintEventArgs args)
    {
        if (sender is not Panel group) return;
        var inset = ScaleResponsive(3, group.DeviceDpi / 96d);
        using var guide = new Pen(SystemInformation.HighContrast ? SystemColors.ControlText
            : Theme.Mix(group.BackColor, Theme.Accent, 0.24f), Math.Max(1, group.DeviceDpi / 96f));
        if (ReferenceEquals(group.Parent, _inspectorRail))
            args.Graphics.DrawLine(guide, inset, inset, inset, Math.Max(inset, group.Height - inset));
        else
            args.Graphics.DrawLine(guide, inset, group.Height - 1, Math.Max(inset, group.Width - inset), group.Height - 1);
    }

    private Control? ApplyInspectorPageVisibility()
    {
        var properties = _inspectorCategory == InspectorCategory.None;
        var color = _inspectorCategory == InspectorCategory.Color;
        var tools = _inspectorCategory == InspectorCategory.Tools;
        var camera = _inspectorCategory == InspectorCategory.Camera;
        var scene = _inspectorCategory == InspectorCategory.Scene;
        var drawingContext = IsDrawingInspectorContext();
        var showInstanceAppearance = color && ReferenceEquals(_drawingObjectInstancePanel.Parent, _colorInspectorPage.Content);
        var requiredWorkspace = RequiredInspectorWorkspace(_inspectorCategory);
        var unavailable = requiredWorkspace.HasValue;
        var document = IsDocumentInspectorContext;
        _materialEditor.Visible = color && !showInstanceAppearance;
        _materialEditor.Enabled = _colorMaterialAvailable && drawingContext;
        _appearanceInspectorSummary.Text = showInstanceAppearance ? ""
            : !drawingContext && IsSceneCompositionContext()
                ? UiLocalization.T("Select a symbol instance to edit its color effects and filters.")
            : !drawingContext ? UiLocalization.TranslateKnownText("Drawing defaults (read-only in this view)")
            : !_colorMaterialAvailable ? UiLocalization.T("This selection has no editable fill or stroke.")
            : _selectedObjects.Count == 0 && !_selectedElement.IsValid
                ? UiLocalization.T("No selection: current drawing appearance.") : "";
        _appearanceInspectorSummary.Visible = _appearanceInspectorSummary.Text.Length > 0;
        _colorInspectorPage.Visible = color && !unavailable;
        _toolInspectorPage.Visible = tools && !unavailable;
        _inspectorUnavailablePage.Visible = unavailable;
        _documentInspectorPage.Visible = document;
        _documentInfoPanel.Visible = document;
        _basicInspectorPage.Visible = properties && !document;
        _sceneEditPage.Visible = scene && !unavailable;
        _animationPage.Visible = false;
        _shotDirectorPanel.Visible = camera && !unavailable;
        var extension = _inspectorCategory switch
        {
            InspectorCategory.Extension => _extensionInspectorPage,
            InspectorCategory.Environment when !unavailable => _environmentInspectorPage,
            _ => null
        };
        if (_extensionInspectorPage is { } extensionPage) extensionPage.Visible = extension == extensionPage;
        if (_environmentInspectorPage is { } environmentPage) environmentPage.Visible = extension == environmentPage;
        var showObjectSummary = properties && !document
            && !(drawingContext && (IsTextEditActive() || TryGetSelectedTextObject(out _, out _)
                || (_objectAppearancePanel.Visible && _objectAppearancePanel.ShapeAppearance)
                || (_selectedSceneInstanceIds.Count == 0 && IsBitmapInspectorSelection(_selectedObjects))));
        _layerBlendModePanel.Visible = showObjectSummary;
        _objectInspector.Visible = showObjectSummary;
        if (unavailable)
        {
            _inspectorUnavailableMessage.Text = UiLocalization.T(requiredWorkspace == WorkspaceView.SceneEditor
                ? "Switch to Scene & Animation to use this page." : "Switch to Basic Drawing to use this page.");
            _inspectorContextButton.Text = UiLocalization.T(requiredWorkspace == WorkspaceView.SceneEditor
                ? "Open Scene & Animation" : "Open Basic Drawing");
        }
        if (_inspectorTransition is not { Visible: true }
            || !ReferenceEquals(_inspectorTransition.Parent, _inspectorHost))
        {
            return extension ?? (unavailable ? _inspectorUnavailablePage
                : color ? _colorInspectorPage
                : tools ? _toolInspectorPage
                : camera ? _shotDirectorPanel
                : document ? _documentInspectorPage
                : scene ? _sceneEditPage
                : _basicInspectorPage);
        }
        return null;
    }

    private void ToggleInspectorCategory(InspectorCategory category)
    {
        if (!_inspectorPanelOpen || !_inspectorRail.Visible
            || !_inspectorCategoryButtons.TryGetValue(category, out var button) || !button.Enabled) return;
        if (category == InspectorCategory.None)
            category = AvailableInspectorPropertyCategory();
        RevealInspectorCategory(category, "category button");
    }

    private WorkspaceView? RequiredInspectorWorkspace(InspectorCategory category) => category switch
    {
        InspectorCategory.Tools when !IsDrawingInspectorContext() && !IsSceneWorkspaceSelected => WorkspaceView.BasicDrawing,
        InspectorCategory.Camera or InspectorCategory.Scene or InspectorCategory.Environment when !IsSceneWorkspaceSelected => WorkspaceView.SceneEditor,
        _ => null
    };

    private string? InspectorWorkspaceHint(InspectorCategory category) => RequiredInspectorWorkspace(category) switch
    {
        WorkspaceView.BasicDrawing => "Double-click to open this page in Basic Drawing.",
        WorkspaceView.SceneEditor => "Double-click to open this page in Scene & Animation.",
        _ => null
    };

    private void JumpToInspectorWorkspace(InspectorCategory category)
    {
        if (RequiredInspectorWorkspace(category) is not { } view || !CommitTextEdit()) return;
        if (IsSymbolEditing && !ExitSceneSymbolEditing()) return;
        _toolTip.HideTip();
        _workspaceTabs.SelectView(view);
        if (RequiredInspectorWorkspace(category) is null)
            RevealInspectorCategory(category, "workspace shortcut");
    }

    /// <summary>
    /// Explicit-action entry: when the user does something that belongs to a domain
    /// (pick a fill color, open the shot page, add a light) the matching category comes
    /// forward instead of quietly editing state the user cannot see. Selection changes
    /// are handled separately without re-entering the inspector refresh chain.
    /// </summary>
    private void RevealInspectorCategory(InspectorCategory category, string reason)
    {
        if (!CanPresentInspectorCategory(category)) return;
        _objectInspectorSelectionPending = false;
        if (!_inspectorPanelOpen) return;
        if (category == _inspectorCategory)
        {
            UpdateInspector();
            return;
        }
        if (!CommitTextEdit()) return;
        ApplyInspectorCategoryPresentation(category, resetObjectScroll: category == InspectorCategory.None);
        AppLog.Info($"Inspector category revealed: {category} ({reason})");
    }

    private bool CanPresentInspectorCategory(InspectorCategory category) => category switch
    {
        InspectorCategory.None => HasInspectorObjectTarget(),
        InspectorCategory.Color => true,
        InspectorCategory.Tools => true,
        InspectorCategory.Document => true,
        // Reserved for document/shortcut compatibility; no navigation is exposed yet.
        InspectorCategory.Physics => false,
        InspectorCategory.Camera => true,
        InspectorCategory.Scene => true,
        InspectorCategory.Extension => _extensionInspectorPage is not null,
        InspectorCategory.Environment => _environmentInspectorPage is not null,
        _ => false
    };

    internal bool HandleInspectorCategoryShortcut(Keys keyData)
    {
        if ((keyData & Keys.Modifiers) != (Keys.Control | Keys.Alt)) return false;
        var key = keyData & Keys.KeyCode;
        if (key is < Keys.D1 or > Keys.D7) return false;
        var category = (InspectorCategory)(key - Keys.D1);
        if (RequiredInspectorWorkspace(category).HasValue) return true;
        if (!_inspectorPanelOpen) ToggleInspectorPanel();
        RevealInspectorCategory(category, "keyboard shortcut");
        return true;
    }

    private void ApplyInspectorCategoryPresentation(InspectorCategory category, bool resetObjectScroll = false)
    {
        var transitionStarted = BeginInspectorTransition();

        try
        {
            _inspectorCategory = category;
            if (IsInspectorPropertyCategory(category)) _inspectorPropertyCategory = category;
            UpdateInspector();
            RefreshShotDirector(force: true);
            LayoutInspectorCategoryRail();
            if (resetObjectScroll) _basicInspectorPage.RestoreScrollPosition(0);
            if (transitionStarted) CompleteInspectorTransition();
        }
        catch
        {
            _inspectorTransition?.Cancel();
            throw;
        }
    }

    private bool BeginInspectorTransition()
    {
        if (_inspectorTransition is { IsPreparing: true }) return false;
        if (!_inspectorPanelOpen)
        {
            _inspectorTransition?.Cancel();
            return false;
        }
        _inspectorTransition ??= new InspectorTransitionOverlay(_inspectorHost);
        return _inspectorTransition.Begin();
    }

    private InspectorPresentation ResolveInspectorPresentation(InspectorCategory category)
    {
        var objectContent = category is InspectorCategory.None or InspectorCategory.Color;
        var selection = objectContent
            ? _selectedObjects.Where(index => (uint)index < _scene.ObjectCount).ToArray() : [];
        return new InspectorPresentation(category, IsDrawingInspectorContext(),
            category == InspectorCategory.Tools ? _tool : null,
            objectContent && (IsTextEditActive() || selection.Any(index => _scene.ShapeKind[index] == ShapeKind.Text)),
            selection.Any(index => _scene.ShapeKind[index] == ShapeKind.Bitmap),
            selection.Any(index => _scene.ShapeKind[index] == ShapeKind.ImportedSvg),
            objectContent && _selectedSceneInstanceIds.Count > 0,
            category is InspectorCategory.None or InspectorCategory.Camera && TryResolveSelectedTimelineTween(out _),
            objectContent && (selection.Length > 1 || _selectedElements.Count > 1 || _selectedSceneInstanceIds.Count > 1));
    }

    private void CompleteInspectorTransition()
    {
        _inspectorTransition?.Complete();
        RestoreInspectorPresentationOrder();
    }

    private void RestoreInspectorPresentationOrder(Control? page = null)
    {
        // Set final indices front-to-back. Bringing every child to the front in
        // succession forces native z-order changes even on a value-only refresh.
        var index = 0;
        void RaiseNavigation(Panel group)
        {
            if (!group.Visible) return;
            group.BringToFront();
            if (ReferenceEquals(group.Parent, _inspectorHost)) index++;
        }
        RaiseNavigation(_inspectorPropertyNavigation);
        if (_environmentInspectorPage is not null) RaiseNavigation(_inspectorExtensionNavigation);
        if (_inspectorRail.Visible && ReferenceEquals(_inspectorRail.Parent, _inspectorHost))
            _inspectorHost.Controls.SetChildIndex(_inspectorRail, index++);
        if (_inspectorTransition is { Visible: true } transition
            && ReferenceEquals(transition.Parent, _inspectorHost)) _inspectorHost.Controls.SetChildIndex(transition, index);
        else if (page is not null && ReferenceEquals(page.Parent, _inspectorHost)) _inspectorHost.Controls.SetChildIndex(page, index);
        else page?.BringToFront();
    }

    private void NotifyInspectorSelectionChanged(bool drawingSelectionChanged)
    {
        var instancesChanged = !_inspectorSelectedInstanceIds.SetEquals(_selectedSceneInstanceIds);
        if (instancesChanged)
        {
            _inspectorSelectedInstanceIds.Clear();
            _inspectorSelectedInstanceIds.UnionWith(_selectedSceneInstanceIds);
        }
        if (drawingSelectionChanged || instancesChanged) RequestObjectInspectorForSelection();
    }

    private void RequestObjectInspectorForSelection()
    {
        if (!_playing && !_syncingFrame
            && (_selectedObjects.Count > 0 || _selectedSceneInstanceIds.Count > 0 || IsTextEditActive()))
            _inspectorToolContextActive = false;
        _objectInspectorSelectionPending = _inspectorPanelOpen && !_playing && !_syncingFrame
            && HasInspectorObjectTarget();
    }

    private bool HasInspectorObjectTarget() => !_inspectorToolContextActive
        && (IsTextEditActive() || _selectedSceneInstanceIds.Count > 0
            || _selectedObjects.Any(index => (uint)index < _scene.ObjectCount)
            || TryResolveSelectedTimelineTween(out var tween)
                && tween.SceneDefinition?.FindShot(tween.Track.TargetId) is null);

    private InspectorCategory DefaultInspectorCategory(ToolMode tool) => IsSelectionArrow(tool)
        ? InspectorCategory.Color : DefaultInspectorPropertyCategory(tool);

    private InspectorCategory DefaultInspectorPropertyCategory(ToolMode tool) =>
        IsSelectionArrow(tool) || RequiredInspectorWorkspace(InspectorCategory.Tools).HasValue
            ? InspectorCategory.Document : InspectorCategory.Tools;

    private InspectorCategory AvailableInspectorPropertyCategory() =>
        CanPresentInspectorCategory(_inspectorPropertyCategory)
            && !RequiredInspectorWorkspace(_inspectorPropertyCategory).HasValue
            ? _inspectorPropertyCategory : DefaultInspectorPropertyCategory(_tool);

    private void RevealToolInspectorForActivation()
    {
        if (_playing || _syncingFrame || !CommitTextEdit()) return;
        _inspectorToolContextActive = true;
        _objectInspectorSelectionPending = false;
        RevealInspectorCategory(DefaultInspectorCategory(_tool), "tool activation");
    }

    private InspectorCategory ResolvePendingObjectInspectorCategory()
    {
        if (_inspectorCategory is InspectorCategory.Extension or InspectorCategory.Environment) return _inspectorCategory;
        var hasTarget = HasInspectorObjectTarget();
        if (_objectInspectorSelectionPending && _inspectorPanelOpen && !_playing && !_syncingFrame && hasTarget)
            return InspectorCategory.None;
        return _inspectorCategory == InspectorCategory.None && !hasTarget
            ? DefaultInspectorCategory(_tool) : _inspectorCategory;
    }

    private void ApplyPendingObjectInspectorSelection()
    {
        var category = ResolvePendingObjectInspectorCategory();
        var resetObjectScroll = _objectInspectorSelectionPending && category == InspectorCategory.None
            && _inspectorPanelOpen && !_playing && !_syncingFrame && HasInspectorObjectTarget();
        _objectInspectorSelectionPending = false;
        _inspectorCategory = category;
        if (IsInspectorPropertyCategory(category)) _inspectorPropertyCategory = category;
        if (resetObjectScroll) _basicInspectorPage.RestoreScrollPosition(0);
    }

    private void CloseInspectorCategory()
    {
        _objectInspectorSelectionPending = false;
        var category = HasInspectorObjectTarget() ? InspectorCategory.None : DefaultInspectorPropertyCategory(_tool);
        ApplyInspectorCategoryPresentation(category);
        _inspectorCategoryButtons[InspectorCategory.None].Focus();
    }

    private bool HandleInspectorCategoryKey(Keys keyData)
    {
        if (!_inspectorRail.ContainsFocus && !_inspectorPropertyNavigation.ContainsFocus
            && !_inspectorExtensionNavigation.ContainsFocus) return false;
        IEnumerable<SvgIconButton> Navigation(InspectorCategory category)
        {
            yield return _inspectorCategoryButtons[category];
            var pages = category == InspectorCategory.None ? InspectorPropertyOrder
                : category == InspectorCategory.Extension && _environmentInspectorPage is not null ? InspectorExtensionOrder : [];
            foreach (var page in pages) yield return _inspectorPropertyButtons[page];
        }
        var buttons = _inspectorCategoryOrder.SelectMany(Navigation).Where(button => button.Visible && button.Enabled).ToArray();
        if (keyData is Keys.Enter or Keys.Space)
        {
            var focused = buttons.FirstOrDefault(button => button.Focused);
            if (focused is null) return false;
            focused.PerformClick();
            return true;
        }
        if (keyData == Keys.Escape && _inspectorCategory != InspectorCategory.None)
        {
            CloseInspectorCategory();
            return true;
        }
        if (keyData is not (Keys.Up or Keys.Down or Keys.Home or Keys.End)) return false;
        if (buttons.Length == 0) return false;
        var index = Array.FindIndex(buttons, button => button.Focused);
        var next = keyData switch
        {
            Keys.Home => 0,
            Keys.End => buttons.Length - 1,
            Keys.Up => (index + buttons.Length - 1) % buttons.Length,
            _ => (index + 1) % buttons.Length
        };
        buttons[next].Focus();
        return true;
    }

    private static string InspectorCategoryLabel(InspectorCategory category) => category switch
    {
        InspectorCategory.Color => "Appearance",
        InspectorCategory.Tools => "Tool Settings",
        InspectorCategory.Physics => "Physics",
        InspectorCategory.Camera => "Camera",
        InspectorCategory.Scene => "Scene",
        InspectorCategory.Extension => "Extensions",
        _ => "Properties"
    };

    private static bool IsInspectorPropertyCategory(InspectorCategory category) =>
        category is InspectorCategory.None or InspectorCategory.Tools or InspectorCategory.Document;

    private static string InspectorPropertyLabel(InspectorCategory category) => category switch
    {
        InspectorCategory.Tools => "Tool",
        InspectorCategory.Document => "Document",
        InspectorCategory.Extension => "Minecraft Scene",
        InspectorCategory.Environment => "MC Environment",
        _ => "Object"
    };

    private static SvgIconKind InspectorPropertyIcon(InspectorCategory category) => category switch
    {
        InspectorCategory.Tools => SvgIconKind.InspectorTools,
        InspectorCategory.Document => SvgIconKind.InspectorProperties,
        InspectorCategory.Extension => SvgIconKind.MinecraftImportFile,
        InspectorCategory.Environment => SvgIconKind.MinecraftEnvironment,
        _ => SvgIconKind.InspectorObject
    };

    private static SvgIconKind InspectorCategoryIcon(InspectorCategory category) => category switch
    {
        InspectorCategory.Color => SvgIconKind.InspectorColor,
        InspectorCategory.Tools => SvgIconKind.Brush,
        InspectorCategory.Physics => SvgIconKind.InspectorPhysics,
        InspectorCategory.Camera => SvgIconKind.InspectorCamera,
        InspectorCategory.Scene => SvgIconKind.InspectorScene,
        InspectorCategory.Extension => SvgIconKind.MinecraftScene,
        _ => SvgIconKind.InspectorSettings
    };
}
