namespace VectorAnimationEngine;

// Composition root: leaf controls know nothing about these hosts or their siblings.
internal sealed partial class MainForm
{
    private InspectorRegistry _inspectorPages = null!;
    private InspectorColumn _objectColumn = null!;
    private InspectorColumn _sceneColumn = null!;

    private InspectorRegistry RegisterInspectorPages()
    {
        WorkspaceView? SceneWorkspace() => IsSceneWorkspaceSelected ? null : WorkspaceView.SceneEditor;
        WorkspaceView? DrawingWorkspace() => IsDrawingInspectorContext() || IsSceneWorkspaceSelected
            ? null : WorkspaceView.BasicDrawing;

        List<InspectorRegistry.Group> groups =
        [
            new(InspectorCategory.None, "Properties", SvgIconKind.InspectorSettings, _inspectorPropertyNavigation,
                [
                    new(InspectorCategory.None, "Object", SvgIconKind.InspectorObject, _basicInspectorPage, Keys.D1, HasInspectorObjectTarget),
                    new(InspectorCategory.Tools, "Tool", SvgIconKind.InspectorTools, _toolInspectorPage, Keys.D6, RequiredWorkspace: DrawingWorkspace),
                    new(InspectorCategory.Document, "Document", SvgIconKind.InspectorProperties, _documentInspectorPage, Keys.D7),
#if !EXCLUDE_BENCHMARKS
                    InspectorComponents.Diagnostics(_flaDiagnostics, RunFlaDiagnostics),
#endif
                ]),
            new(new InspectorRegistry.Page(InspectorCategory.Color, "Appearance", SvgIconKind.InspectorColor, _colorInspectorPage, Keys.D2)),
            new(new InspectorRegistry.Page(InspectorCategory.Camera, "Camera", SvgIconKind.InspectorCamera,
                _shotDirectorPanel, Keys.D4, RequiredWorkspace: SceneWorkspace)),
            new(new InspectorRegistry.Page(InspectorCategory.Scene, "Scene", SvgIconKind.InspectorScene,
                _sceneEditPage, Keys.D5, RequiredWorkspace: SceneWorkspace))
        ];

        CreateNativeExtensionInspector(ref _extensionInspectorPage);
        if (_extensionInspectorPage is { } extension)
        {
            CreateNativeEnvironmentInspector(ref _environmentInspectorPage);
            var generator = new InspectorRegistry.Page(InspectorCategory.Extension, "Minecraft Scene",
                SvgIconKind.MinecraftImportFile, extension);
            List<InspectorRegistry.Page> pages = [generator];
            if (_environmentInspectorPage is { } environment)
                pages.Add(new(InspectorCategory.Environment, "MC Environment", SvgIconKind.MinecraftEnvironment,
                    environment, RequiredWorkspace: SceneWorkspace));
            Control? particles = null;
            CreateNativeParticleInspector(ref particles);
            if (particles is not null)
                pages.Add(new(InspectorCategory.Particles, "MC Particles", SvgIconKind.MinecraftParticles,
                    particles, RequiredWorkspace: SceneWorkspace));
            groups.Add(new(InspectorCategory.Extension, "Extensions", SvgIconKind.MinecraftScene,
                pages.Count > 1 ? new Panel() : null, [.. pages]));
        }
#if !EXCLUDE_BENCHMARKS
        groups.Add(new(new InspectorRegistry.Page(InspectorCategory.Characters, "Character Studio",
            SvgIconKind.CharacterStudio, CreateCharacterStudio())));
#endif
        return new(_inspectorUnavailablePage, [.. groups]);
    }

    private void BuildInspectorPages(Control inspector)
    {
        _basicInspectorPage.ShowScrollBar = true;
        _sceneEditPage.ShowScrollBar = true;
        _basicInspectorPage.BackColor = Theme.Panel;
        _basicInspectorPage.ContentPadding = new Padding(0, 0, 2, 0);
        _sceneEditPage.BackColor = Theme.Panel;
        _objectColumn = new(_basicInspectorPage,
            InspectorComponents.Hidden(_objectInspector, _objectInspector.PreferredHeight),
            InspectorComponents.Hidden(_tweenCurveEditorPanel, _tweenCurveEditorPanel.PreferredPanelHeight),
            InspectorComponents.Hidden(_drawingObjectInstancePanel, _drawingObjectInstancePanel.PreferredPanelHeight),
            InspectorComponents.Hidden(_spatialMaterialPanel, _spatialMaterialPanel.PreferredPanelHeight),
            InspectorComponents.Hidden(_textSettingsPanel, _textSettingsPanel.PreferredHeight),
            InspectorComponents.Image(_imageInspector, EditImageAssetImportSettings, SetInspectorImageDisplayMode),
            InspectorComponents.Hidden(_objectAppearancePanel, _objectAppearancePanel.PreferredHeight),
            InspectorComponents.Hidden(_objectGeometryPanel, _objectGeometryPanel.PreferredHeight));
        _sceneColumn = new(_sceneEditPage,
            InspectorComponents.Hidden(_sceneLightingPanel, _sceneLightingPanel.PreferredPanelHeight),
            new(_sceneEditorPanel, _sceneEditorPanel.PreferredPanelHeight),
            new(_playbackSettings, _playbackSettings.PreferredPanelHeight));
        _hierarchyWindow = new HierarchyWindow(_hierarchyPanel, ProcessCmdKey);
        _inspectorPages = RegisterInspectorPages();
        BuildInspectorContextPages();
        _inspectorPages.Mount(inspector);
        BuildInspectorCategoryRail(inspector);
        BuildDocumentInfoPanel();

        // The selection summary docks above the active page.
        _layerBlendModePanel.Dock = DockStyle.Top;
        _layerBlendModePanel.Height = _layerBlendModePanel.PreferredPanelHeight;
        inspector.Controls.Add(_layerBlendModePanel);
        _layerBlendModePanel.SendToBack();
        // Complete the module boundary across the host's outer content gutters.
        inspector.Paint += (_, e) =>
        {
            if (_layerBlendModePanel.Visible)
                InspectorModuleStyle.DrawDivider(inspector, e.Graphics, _layerBlendModePanel.Bottom);
        };
        inspector.Layout += (_, _) => inspector.Invalidate();
        _layerBlendModePanel.VisibleChanged += (_, _) => inspector.Invalidate();
        ShowWorkspace(WorkspaceView.BasicDrawing);
    }

    private void BuildToolInspectorColumn()
    {
        UiComposition.MountVertical(_toolInspectorPage.Content,
        [
            new(_toolContextPanel),
            new(_textToolSettingsPanel, _textToolSettingsPanel.PreferredHeight),
            InspectorComponents.Hidden(_brushTipPanel, _brushTipPanel.PreferredHeight),
            InspectorComponents.Hidden(_mixingBrushSettingsPanel, _mixingBrushSettingsPanel.PreferredPanelHeight),
            InspectorComponents.Hidden(_drawSettingsPanel, _drawSettingsPanel.PreferredHeight),
            InspectorComponents.Shape(_shapeSettingsPanel, ApplyShapeSettings)
        ]);
    }

    private bool PlaceDrawingObjectInstancePanel(bool showOnAppearancePage)
    {
        var content = showOnAppearancePage ? _colorInspectorPage.Content : _basicInspectorPage.Content;
        if (ReferenceEquals(_drawingObjectInstancePanel.Parent, content)) return false;
        if (!UiComposition.MountVertical(content, [new(_drawingObjectInstancePanel)])) return false;
        if (!showOnAppearancePage) ArrangeBasicDrawingInspectorPanels();
        return true;
    }

    private bool PlaceDrawingParameterPanels()
    {
        var moved = false;
        if (!ReferenceEquals(_materialEditor.Parent, _colorInspectorPage.Content))
            moved |= UiComposition.MountVertical(_colorInspectorPage.Content, [new(_appearanceInspectorSummary), new(_materialEditor)]);
        if (moved)
        {
            _colorInspectorPage.Content.PerformLayout();
        }
        return moved;
    }

    private void ArrangeBasicDrawingInspectorPanels() => _objectColumn.RestoreOrder();

    private void ArrangeSceneMaskInspectorPanels() => _sceneColumn.RestoreOrder();

    private void ArrangeSceneInspectorSections()
    {
        if (ReferenceEquals(_sceneEditorPanel.Parent, _sceneEditPage.Content)) _sceneColumn.RestoreOrder();
    }
}
