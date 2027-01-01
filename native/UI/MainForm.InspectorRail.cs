namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private const int InspectorRailWidth = 38;
    private const int InspectorRailButtonHeight = 34;
    private const int InspectorRailButtonInset = 3;
    private const int InspectorRailButtonGap = 4;
    private const int InspectorRailMinHostWidth = 324;
    private const int InspectorPropertyButtonHeight = 30;

    private readonly Panel _inspectorRail = new();
    private Control? _extensionInspectorPage;
    private Control? _environmentInspectorPage;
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
        _inspectorRailBasePadding = inspector.Padding;
        _inspectorRail.AutoScroll = true;
        _inspectorRail.AccessibleRole = AccessibleRole.PageTabList;
        _inspectorRail.AccessibleName = "Inspector categories";
        inspector.Controls.Add(_inspectorRail);
        foreach (var group in _inspectorPages.Groups)
        {
            var category = group.Id;
            var button = new SvgIconButton(group.Icon)
            {
                AccessibleName = group.Title,
                AccessibleRole = AccessibleRole.PageTab,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                IsHeaderAction = true,
                Tag = category
            };
            Theme.StyleToolbarButton(button);
            button.Click += (_, _) => ToggleInspectorCategory((InspectorCategory)button.Tag!);
            BindInspectorWorkspaceHint(button, category, group.Title);
            _inspectorCategoryButtons[category] = button;
            _inspectorRail.Controls.Add(button);
            if (group.Navigation is { } navigation) BuildInspectorSubpages(navigation, group.Pages);
        }
        // The two-pixel transition cue is positioned explicitly. Its animation
        // and z-order changes must not lay out every inspector page again.
        inspector.Layout += (_, args) =>
        {
            if (args.AffectedControl is not InspectorTransitionOverlay) LayoutInspectorCategoryRail();
        };
        inspector.VisibleChanged += (_, _) => LayoutInspectorCategoryRail();
        LayoutInspectorCategoryRail();
    }

    private void BuildInspectorSubpages(Panel group, IReadOnlyList<InspectorRegistry.Page> pages)
    {
        group.AccessibleRole = AccessibleRole.PageTabList;
        group.Paint += PaintInspectorPropertyNavigation;
        _inspectorRail.Controls.Add(group);
        foreach (var page in pages)
        {
            var category = page.Id;
            var button = new SvgIconButton(page.Icon)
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
            BindInspectorWorkspaceHint(button, category, page.Title);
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

    private void BuildInspectorContextPages()
    {
        _colorInspectorPage.BackColor = Theme.Panel;
        _colorInspectorPage.ShowScrollBar = true;
        _colorInspectorPage.ContentPadding = new Padding(0, 0, 2, 0);
        foreach (var page in new[] { _toolInspectorPage, _inspectorUnavailablePage })
        {
            page.BackColor = Theme.Panel;
            page.ShowScrollBar = true;
            page.ContentPadding = new Padding(0, 0, 2, 12);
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
        BuildToolInspectorColumn();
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
        if (_switchingWorkspace || _layingOutInspectorRail || !ReferenceEquals(_inspectorRail.Parent, host)) return;
        _layingOutInspectorRail = true;
        host.SuspendLayout();
        try
        {
            var scale = host.DeviceDpi / 96d;
            var compact = host.ClientSize.Width < ScaleResponsive(InspectorRailMinHostWidth, scale);
            var width = ScaleResponsive(InspectorRailWidth, scale);
            var activeGroup = _inspectorPages.GroupOf(_inspectorCategory);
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
            var groups = _inspectorPages.Groups;
            var availableWidth = Math.Max(0, contentWidth - gap * (_inspectorPages.NavigationCount - 1));
            var subpages = 0;
            var groupOffset = 0;
            for (var index = 0; index < groups.Count; index++)
            {
                var group = groups[index];
                var category = group.Id;
                var button = _inspectorCategoryButtons[category];
                if (compact)
                {
                    var left = contentWidth * index / groups.Count;
                    var right = contentWidth * (index + 1) / groups.Count;
                    var buttonWidth = Math.Max(1, Math.Min(width - inset * 2, right - left));
                    button.SetBounds(left + (right - left - buttonWidth) / 2, inset, buttonWidth, categoryHeight);
                }
                else
                {
                    button.SetBounds(inset, top, width - inset * 2, categoryHeight);
                    top += categoryHeight + gap;
                }
                if (group.Navigation is { } navigation)
                {
                    var start = availableWidth * subpages / _inspectorPages.SubpageCount;
                    subpages += group.Pages.Count;
                    var end = availableWidth * subpages / _inspectorPages.SubpageCount;
                    LayoutGroup(navigation, group.Pages, group.Title, start + groupOffset, end - start);
                    groupOffset += gap;
                }
                var active = category == activeGroup;
                var hint = InspectorWorkspaceHint(category);
                button.AccessibleName = UiLocalization.T(group.Title);
                button.AccessibleDescription = UiLocalization.T(hint ?? (active ? "Visible" : "Hidden"));
                button.IsContextUnavailable = hint is not null;
                Theme.StyleToolbarButton(button, active && hint is null);
            }
            void LayoutGroup(Panel group, IReadOnlyList<InspectorRegistry.Page> order, string title, int offset, int compactWidth)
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
                    var groupHeight = propertyHeight * order.Count + gap * (order.Count - 1) + inset * 2;
                    group.SetBounds(0, top, width, groupHeight);
                    top += groupHeight + ScaleResponsive(8, scale);
                }
                for (var index = 0; index < order.Count; index++) LayoutButton(group, order, index);
                group.Invalidate();
            }

            void LayoutButton(Panel group, IReadOnlyList<InspectorRegistry.Page> order, int index)
            {
                var page = order[index];
                var category = page.Id;
                var button = _inspectorPropertyButtons[category];
                var hint = InspectorWorkspaceHint(category);
                button.AccessibleName = UiLocalization.T(page.Title);
                button.Enabled = CanPresentInspectorCategory(category);
                button.IsContextUnavailable = hint is not null;
                button.Cursor = button.Enabled ? Cursors.Hand : Cursors.Default;
                var buttonWidth = ScaleResponsive(InspectorRailWidth - InspectorRailButtonInset * 2 - 4, scale);
                if (compact)
                {
                    var left = group.Width * index / order.Count;
                    var right = group.Width * (index + 1) / order.Count;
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
        var drawingContext = IsDrawingInspectorContext();
        var showInstanceAppearance = color && ReferenceEquals(_drawingObjectInstancePanel.Parent, _colorInspectorPage.Content);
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
        var activePage = _inspectorPages.Present(_inspectorCategory, out var requiredWorkspace);
        _documentInfoPanel.Visible = document;
        var showObjectSummary = properties && !document
            && !(drawingContext && (IsTextEditActive() || TryGetSelectedTextObject(out _, out _)
                || (_objectAppearancePanel.Visible && _objectAppearancePanel.ShapeAppearance)
                || (_selectedSceneInstanceIds.Count == 0 && IsBitmapInspectorSelection(_selectedObjects))));
        _layerBlendModePanel.Visible = showObjectSummary;
        _objectInspector.Visible = showObjectSummary;
        if (requiredWorkspace.HasValue)
        {
            _inspectorUnavailableMessage.Text = UiLocalization.T(requiredWorkspace == WorkspaceView.SceneEditor
                ? "Switch to Scene & Animation to use this page." : "Switch to Basic Drawing to use this page.");
            _inspectorContextButton.Text = UiLocalization.T(requiredWorkspace == WorkspaceView.SceneEditor
                ? "Open Scene & Animation" : "Open Basic Drawing");
        }
        return _inspectorTransition is { Visible: true } && ReferenceEquals(_inspectorTransition.Parent, _inspectorHost)
            ? null : activePage;
    }

    private void ToggleInspectorCategory(InspectorCategory category)
    {
        if (!_inspectorPanelOpen || !_inspectorRail.Visible
            || !_inspectorCategoryButtons.TryGetValue(category, out var button) || !button.Enabled) return;
        if (category == InspectorCategory.None)
            category = AvailableInspectorPropertyCategory();
        RevealInspectorCategory(category, "category button");
    }

    private WorkspaceView? RequiredInspectorWorkspace(InspectorCategory category) =>
        _inspectorPages.RequiredWorkspace(category);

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

    private bool CanPresentInspectorCategory(InspectorCategory category) => _inspectorPages.CanOpen(category);

    internal bool HandleInspectorCategoryShortcut(Keys keyData)
    {
        if ((keyData & Keys.Modifiers) != (Keys.Control | Keys.Alt)) return false;
        if (!_inspectorPages.TryGetShortcut(keyData & Keys.KeyCode, out var category)) return false;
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
        var railIndex = 0;
        var groups = _inspectorPages.Groups;
        for (var i = groups.Count - 1; i >= 0; --i)
        {
            if (groups[i].Navigation is not { Visible: true } navigation) continue;
            if (ReferenceEquals(navigation.Parent, _inspectorHost))
                _inspectorHost.Controls.SetChildIndex(navigation, index++);
            else if (ReferenceEquals(navigation.Parent, _inspectorRail))
                _inspectorRail.Controls.SetChildIndex(navigation, railIndex++);
        }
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
        if (_inspectorCategory == InspectorCategory.Characters && IsSelectionArrow(_tool)) return;
        _inspectorToolContextActive = true;
        _objectInspectorSelectionPending = false;
        RevealInspectorCategory(DefaultInspectorCategory(_tool), "tool activation");
    }

    private InspectorCategory ResolvePendingObjectInspectorCategory()
    {
        if (_inspectorPages.GroupOf(_inspectorCategory) is InspectorCategory.Extension or InspectorCategory.Characters)
            return _inspectorCategory;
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
        if (!_inspectorRail.ContainsFocus && !_inspectorPages.Groups.Any(group => group.Navigation?.ContainsFocus == true))
            return false;
        IEnumerable<SvgIconButton> Navigation(InspectorRegistry.Group group)
        {
            yield return _inspectorCategoryButtons[group.Id];
            if (group.Navigation is null) yield break;
            foreach (var page in group.Pages) yield return _inspectorPropertyButtons[page.Id];
        }
        var buttons = _inspectorPages.Groups.SelectMany(Navigation).Where(button => button.Visible && button.Enabled).ToArray();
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

    private bool IsInspectorPropertyCategory(InspectorCategory category) =>
        _inspectorPages.GroupOf(category) == InspectorCategory.None;
}
