using System.Diagnostics;
using CursorFeedback = VectorAnimationEngine.StageControl.SelectionArrowCursorFeedback;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void RunSceneToolPaletteVisibilityRegression()
    {
        RunSceneDrawingInteractionRegression();
        RunSceneToolPaletteControlsRegression();
        RunStageShortcutEditingRegression();
        RunSceneSymbolEditingRegression();
        RunRecursiveSceneSymbolEditingRegression();
        RunReferenceCameraKeyboardNavigationFixtureRegression();
        RunReferenceCameraRightLookPointerRegression();
        RunSpatialTransformMathRegression();
        RunSceneMaskSelectionRegression();
        RunReferenceWheelDollyDirectionRegression();
        RunReferenceCameraTransitionRegression();
        RunHierarchyFocusRegression();
    }

    private static void RunSceneToolPaletteControlsRegression()
    {
        // The extension owns the visibility of the block brush and eraser.
        var workspaceTools = Enum.GetValues<ToolMode>()
            .Where(tool => tool is not (ToolMode.BlockPaint or ToolMode.BlockErase)).ToArray();
        var basicVisibleTools = workspaceTools
            .Where(tool => MainForm.IsToolVisibleInWorkspace(WorkspaceView.BasicDrawing, tool))
            .ToHashSet();
        var sceneDrawingTools = workspaceTools
            .Where(tool => MainForm.IsToolVisibleInWorkspace(WorkspaceView.SceneEditor, tool, sceneDrawingEditing: true))
            .ToHashSet();
        var sceneVisibleTools = workspaceTools
            .Where(tool => MainForm.IsToolVisibleInWorkspace(WorkspaceView.SceneEditor, tool))
            .ToHashSet();
        if (!basicVisibleTools.SetEquals(workspaceTools.Where(tool => tool != ToolMode.Transform3D))
            || !sceneDrawingTools.SetEquals(workspaceTools)
            || !MainForm.AllowsPressureBrushPointerInput(WorkspaceView.SceneEditor, sceneMaskEditing: false, sceneDrawingEditing: true)
            || !sceneVisibleTools.SetEquals(
                [
                    ToolMode.ObjectSelect,
                    ToolMode.Select,
                    ToolMode.PolygonLasso,
                    ToolMode.FreehandLasso,
                    ToolMode.Transform,
                    ToolMode.Transform3D,
                    ToolMode.Distort,
                    ToolMode.Hand
                ])
            || !MainForm.AllowsPressureBrushPointerInput(WorkspaceView.BasicDrawing, sceneMaskEditing: false)
            || !MainForm.AllowsPressureBrushPointerInput(WorkspaceView.SceneEditor, sceneMaskEditing: true)
            || MainForm.AllowsPressureBrushPointerInput(WorkspaceView.SceneEditor, sceneMaskEditing: false)
            || Enum.GetValues<ToolMode>().Any(tool =>
                MainForm.IsToolVisibleInWorkspace(WorkspaceView.Animation, tool)
                != MainForm.IsToolVisibleInWorkspace(WorkspaceView.SceneEditor, tool)))
        {
            throw new InvalidOperationException(
                "Workspace tool visibility did not preserve all Basic Drawing tools while limiting Scene Building to scene-edit tools.");
        }

        var toolPaletteField = RequireField(typeof(MainForm), "_toolPalette");
        var workspaceTabsField = RequireField(typeof(MainForm), "_workspaceTabs");
        var vaultButtonField = RequireField(typeof(MainForm), "_vaultButton");
        var shapeFlyoutField = RequireField(typeof(MainForm), "_shapeToolFlyout");
        var selectionGroupField = RequireField(typeof(MainForm), "_selectionToolGroup");
        var lassoGroupField = RequireField(typeof(MainForm), "_lassoToolGroup");
        var transformGroupField = RequireField(typeof(MainForm), "_transformToolGroup");
        var paintGroupField = RequireField(typeof(MainForm), "_paintToolGroup");
        var toolField = RequireField(typeof(MainForm), "_tool");
        var settingsField = RequireField(typeof(MainForm), "_applicationSettings");
        var drawSettingsField = RequireField(typeof(MainForm), "_drawSettings");
        var projectField = RequireField(typeof(MainForm), "_project");
        var sceneField = RequireField(typeof(MainForm), "_scene");
        var stageField = RequireField(typeof(MainForm), "_stage");
        var sceneDimensionButtonField = RequireField(typeof(MainForm), "_sceneDimensionButton");
        var sceneProjectionButtonField = RequireField(typeof(MainForm), "_sceneProjectionButton");
        var sceneEditorPanelField = RequireField(typeof(MainForm), "_sceneEditorPanel");
        var cameraProjectionField = RequireField(typeof(SceneEditorPanel), "_cameraProjection");
        var referenceViewPadField = RequireField(typeof(MainForm), "_referenceViewPad");
        var spatialTransformPanelField = RequireField(typeof(MainForm), "_spatialTransformPanel");
        var playbackSettingsField = RequireField(typeof(MainForm), "_playbackSettings");
        var hierarchyPanelField = RequireField(typeof(MainForm), "_hierarchyPanel");
        var basicInspectorPageField = RequireField(typeof(MainForm), "_basicInspectorPage");
        var sceneInspectorPageField = RequireField(typeof(MainForm), "_sceneEditPage");
        var materialEditorField = RequireField(typeof(MainForm), "_materialEditor");
        var brushTipPanelField = RequireField(typeof(MainForm), "_brushTipPanel");
        var mixingBrushPanelField = RequireField(typeof(MainForm), "_mixingBrushSettingsPanel");
        var textSettingsPanelField = RequireField(typeof(MainForm), "_textSettingsPanel");
        var drawSettingsPanelField = RequireField(typeof(MainForm), "_drawSettingsPanel");
        var shapeSettingsPanelField = RequireField(typeof(MainForm), "_shapeSettingsPanel");
        var eraserOptionsStripField = RequireField(typeof(MainForm), "_eraserOptionsStrip");
        var projectDirtyField = RequireField(typeof(MainForm), "_projectDirty");
        var sceneInstanceMoveActiveField = RequireField(typeof(MainForm), "_sceneInstanceMoveActive");
        var spatialTransformEditSessionField = RequireField(typeof(MainForm), "_spatialTransformEditSession");
        var sceneTimelineUndoStackField = RequireField(typeof(MainForm), "_sceneTimelineUndoStack");
        var showShapeFlyout = RequireMethod(typeof(MainForm), "ShowShapeToolFlyout");
        var showToolPairFlyout = RequireMethod(typeof(MainForm), "ShowToolPairFlyout");
        var hideToolFlyouts = RequireMethod(typeof(MainForm), "HideToolFlyouts");
        var refreshToolButtons = RequireMethod(typeof(MainForm), "RefreshToolButtons");
        var tryActivateShortcut = RequireMethod(typeof(MainForm), "TryActivateConfiguredToolShortcut");
        var handleSpatialTransformShortcut = RequireMethod(typeof(MainForm), "HandleSpatialTransformShortcut");
        var handleSceneLayerEditingContextChanged = RequireMethod(typeof(MainForm),
            "HandleSceneLayerEditingContextChanged", [typeof(bool)]);
        var addTimelineMaskLayer = RequireMethod(typeof(MainForm), "AddTimelineMaskLayer");
        var undoLastEdit = RequireMethod(typeof(MainForm), "UndoLastEdit");
        var invalidateSceneCompositionCache = RequireMethod(typeof(MainForm), "InvalidateSceneCompositionCache");
        var rebuildSceneComposition = RequireMethod(typeof(MainForm), "RebuildSceneComposition");
        var stageMouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var stageMouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var stageMouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");
        var activateTool = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var setSceneInstanceSelection = RequireMethod(
            typeof(MainForm),
            "SetSceneInstanceSelection",
            [typeof(DrawingObjectInstanceDefinition), typeof(bool)]);
        var setSelection = RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]);
        var applyTextSettingsChange = RequireMethod(typeof(MainForm), "ApplyTextSettingsChange");
        var copySelectedObjects = RequireMethod(typeof(MainForm), "CopySelectedObjects");
        var pasteCopiedObjects = RequireMethod(typeof(MainForm), "PasteCopiedObjects");
        var deleteSelectedObject = RequireMethod(typeof(MainForm), "DeleteSelectedObject");
        var importSvgFile = RequireMethod(typeof(MainForm), "ImportSvgFile", [typeof(string), typeof(PointF?)]);

        using var form = new MainForm
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000),
            Size = new Size(1280, 800)
        };
        ConfigureExperimental3DForRegression(form);
        try
        {
            var palette = toolPaletteField.GetValue(form) as FlowLayoutPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the tool palette.");
            var workspaceTabs = workspaceTabsField.GetValue(form) as WorkspaceTabs
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the workspace tabs.");
            var vaultButton = vaultButtonField.GetValue(form) as Button
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the Vault button.");
            var shapeFlyout = shapeFlyoutField.GetValue(form) as FlowLayoutPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the shape flyout.");
            var selectionGroup = selectionGroupField.GetValue(form)
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the selection group.");
            var lassoGroup = lassoGroupField.GetValue(form)
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the lasso group.");
            var transformGroup = transformGroupField.GetValue(form)
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the transform group.");
            var paintGroup = paintGroupField.GetValue(form)
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the paint group.");
            var flyoutProperty = RequireProperty(
                selectionGroup.GetType(),
                "Flyout",
                System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Static);
            var selectionFlyout = flyoutProperty.GetValue(selectionGroup) as FlowLayoutPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the selection flyout.");
            var transformFlyout = flyoutProperty.GetValue(transformGroup) as FlowLayoutPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the transform flyout.");
            var lassoFlyout = flyoutProperty.GetValue(lassoGroup) as FlowLayoutPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the lasso flyout.");
            var lassoParentButton = lassoGroup.GetType().GetProperty("ParentButton")?.GetValue(lassoGroup) as SvgIconButton
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the lasso group button.");
            var transformParentButton = transformGroup.GetType().GetProperty("ParentButton")?.GetValue(transformGroup) as SvgIconButton
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the transform group button.");
            var paintFlyout = flyoutProperty.GetValue(paintGroup) as FlowLayoutPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the paint flyout.");
            var settings = settingsField.GetValue(form) as ApplicationSettings
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain application settings.");
            settingsField.SetValue(form, settings with
            {
                ActiveShortcutProfileId = ShortcutProfiles.TraditionalFlashProfileId,
                CustomShortcutProfiles = []
            });
            RequireMethod(typeof(MainForm), "LayoutToolPalette").Invoke(form, null);
            var drawSettings = drawSettingsField.GetValue(form) as DrawSettings
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain draw settings.");
            var project = projectField.GetValue(form) as VectorProject
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the project.");
            var stage = stageField.GetValue(form) as StageControl
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the Stage.");
            var dimensionButton = sceneDimensionButtonField.GetValue(form) as Button
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the dimension button.");
            var projectionButton = sceneProjectionButtonField.GetValue(form) as Button
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the projection button.");
            var sceneEditorPanel = sceneEditorPanelField.GetValue(form) as SceneEditorPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the Scene editor panel.");
            var cameraProjection = cameraProjectionField.GetValue(sceneEditorPanel) as ComboBox
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the camera projection selector.");
            var stageMetrics = projectionButton.Parent
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the Stage metrics bar.");
            var zoomOutButton = stageMetrics.Controls
                .OfType<SvgIconButton>()
                .SingleOrDefault(button => button.Icon == SvgIconKind.ZoomOut)
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the zoom-out button.");
            var referenceViewPad = referenceViewPadField.GetValue(form) as ReferenceViewPad
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the reference-view pad.");
            var spatialTransformPanel = spatialTransformPanelField.GetValue(form) as SpatialTransformPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the spatial Transform panel.");
            var playbackSettings = playbackSettingsField.GetValue(form) as PlaybackSettingsPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the playback controls.");
            var hierarchyPanel = hierarchyPanelField.GetValue(form) as HierarchyPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the hierarchy panel.");
            var basicInspectorPage = basicInspectorPageField.GetValue(form) as ThemedScrollPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the Basic Drawing inspector page.");
            var sceneInspectorPage = sceneInspectorPageField.GetValue(form) as ThemedScrollPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the Scene inspector page.");
            AssertTimeline(ReferenceEquals(sceneEditorPanel.Parent, sceneInspectorPage.Content)
                && ReferenceEquals(playbackSettings.Parent, sceneInspectorPage.Content),
                "Scene and playback components must be peers in the inspector composition.");
            var materialEditor = materialEditorField.GetValue(form) as MaterialEditorPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the material editor.");
            var brushTipPanel = brushTipPanelField.GetValue(form) as BrushTipPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the brush-tip panel.");
            var mixingBrushPanel = mixingBrushPanelField.GetValue(form) as MixingBrushSettingsPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the mixing-brush panel.");
            var textSettingsPanel = textSettingsPanelField.GetValue(form) as TextSettingsPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the text-settings panel.");
            var textToolSettingsPanel = (TextSettingsPanel)RequireField(typeof(MainForm), "_textToolSettingsPanel").GetValue(form)!;
            var toolInspectorPage = (ThemedScrollPanel)RequireField(typeof(MainForm), "_toolInspectorPage").GetValue(form)!;
            var appearanceInspectorPage = (ThemedScrollPanel)RequireField(typeof(MainForm), "_colorInspectorPage").GetValue(form)!;
            var drawSettingsPanel = drawSettingsPanelField.GetValue(form) as DrawSettingsPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the drawing-settings panel.");
            var shapeSettingsPanel = shapeSettingsPanelField.GetValue(form) as ShapeSettingsPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the shape-settings panel.");
            var eraserOptionsStrip = eraserOptionsStripField.GetValue(form) as FlowLayoutPanel
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the eraser options.");
            Control[] drawingParameterPanels =
            [
                materialEditor,
                brushTipPanel,
                mixingBrushPanel,
                textToolSettingsPanel,
                drawSettingsPanel,
                shapeSettingsPanel
            ];

            bool DrawingParameterHostsMatch() => drawingParameterPanels.All(panel => ReferenceEquals(panel.Parent,
                ReferenceEquals(panel, materialEditor) ? appearanceInspectorPage.Content : toolInspectorPage.Content))
                && ReferenceEquals(textSettingsPanel.Parent, basicInspectorPage.Content);

            ToolMode[] VisiblePaletteTools() => palette.Controls
                .Cast<Control>()
                .Where(control => control.Visible && control.Tag is ToolMode)
                .Select(control => (ToolMode)control.Tag!)
                .ToArray();
            static ToolMode[] VisibleFlyoutTools(FlowLayoutPanel flyout) => flyout.Controls
                .Cast<Control>()
                .Where(control => control.Visible && control.Tag is ToolMode)
                .Select(control => (ToolMode)control.Tag!)
                .ToArray();
            void ShowPinnedFlyout(object group)
            {
                showToolPairFlyout.Invoke(form, [group]);
                var timer = (System.Windows.Forms.Timer)RequireProperty(group.GetType(), "HideTimer",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                    .GetValue(group)!;
                timer.Stop();
            }
            ToolMode[] drawingTransformTools =
            [
                ToolMode.Transform,
                ToolMode.Distort,
                ToolMode.Gradient
            ];
            bool ToolFlyoutsMatch(params ToolMode[] expectedTransformTools)
            {
                ShowPinnedFlyout(selectionGroup);
                Application.DoEvents();
                var selectionMatches = selectionFlyout.Visible
                    && VisibleFlyoutTools(selectionFlyout).SequenceEqual([ToolMode.ObjectSelect, ToolMode.Select]);
                var expectsLasso = expectedTransformTools.Contains(ToolMode.Transform);
                if (expectsLasso)
                {
                    ShowPinnedFlyout(lassoGroup);
                    Application.DoEvents();
                }
                var lassoMatches = expectsLasso
                    ? lassoParentButton.Visible && lassoFlyout.Visible
                        && VisibleFlyoutTools(lassoFlyout).SequenceEqual([ToolMode.PolygonLasso, ToolMode.FreehandLasso])
                    : !lassoParentButton.Visible && !lassoFlyout.Visible;
                if (expectedTransformTools.Length == 0)
                    return selectionMatches && lassoMatches && !transformParentButton.Visible && !transformFlyout.Visible;
                ShowPinnedFlyout(transformGroup);
                Application.DoEvents();
                return selectionMatches && lassoMatches && transformParentButton.Visible && transformFlyout.Visible
                    && VisibleFlyoutTools(transformFlyout).SequenceEqual(expectedTransformTools);
            }
            static bool IsSelectionTool(ToolMode tool) => tool is ToolMode.ObjectSelect or ToolMode.Select;
            static bool IsLassoTool(ToolMode tool) => tool is ToolMode.PolygonLasso or ToolMode.FreehandLasso;
            static bool IsTransformTool(ToolMode tool) =>
                tool is ToolMode.Transform
                    or ToolMode.Transform3D
                    or ToolMode.Distort
                    or ToolMode.Gradient;
            static bool IsShapeTool(ToolMode tool) =>
                tool is ToolMode.Rectangle or ToolMode.Ellipse or ToolMode.Triangle or ToolMode.Polygon or ToolMode.Star;
            static bool IsLineTool(ToolMode tool) =>
                tool is ToolMode.Line or ToolMode.Pen or ToolMode.SimplePen or ToolMode.Pencil;
            static bool IsBrushTool(ToolMode tool) =>
                tool is ToolMode.Brush or ToolMode.PressureBrush or ToolMode.MixingBrush;
            static bool HasFullDrawingPalette(IReadOnlyCollection<ToolMode> tools) =>
                tools.Count == 11
                && tools.Count(IsSelectionTool) == 1
                && tools.Count(IsLassoTool) == 1
                && tools.Count(IsTransformTool) == 1
                && tools.Count(IsShapeTool) == 1
                && tools.Count(IsLineTool) == 1
                && tools.Count(IsBrushTool) == 1
                && tools.Contains(ToolMode.Text)
                && tools.Count(tool => tool is ToolMode.Fill or ToolMode.InkBottle) == 1
                && tools.Contains(ToolMode.Eyedropper)
                && tools.Contains(ToolMode.SnapPoint)
                && tools.Contains(ToolMode.Eraser);
            bool HasScenePalette(IReadOnlyCollection<ToolMode> tools) =>
                stage.ReferenceDimension == SceneDimension.TwoD
                    && stage.Reference2DViewDirection == ReferenceViewDirection.Front
                    ? HasFullDrawingPalette(tools)
                    : stage.ReferenceDimension == SceneDimension.ThreeD
                        ? tools.Count == 2 && tools.Count(IsSelectionTool) == 1 && tools.Count(IsTransformTool) == 1
                        : tools.Count == 1 && IsSelectionTool(tools.Single());
            bool TryShortcut(Keys keys) => tryActivateShortcut.Invoke(form, [keys]) is true;
            int SceneUndoCount()
            {
                var stack = sceneTimelineUndoStackField.GetValue(form)
                    ?? throw new InvalidOperationException("Scene tool-palette regression lost the Scene undo stack.");
                return stack.GetType().GetProperty("Count")?.GetValue(stack) is int count
                    ? count
                    : throw new InvalidOperationException("Scene tool-palette regression could not read the Scene undo count.");
            }

            form.Show();
            Application.DoEvents();
            var basicToolSize = palette.Controls.OfType<SvgIconButton>().First(button => button.Visible).Size;
            if (workspaceTabs.SelectedView != WorkspaceView.BasicDrawing
                || !HasFullDrawingPalette(VisiblePaletteTools())
                || !ToolFlyoutsMatch(drawingTransformTools)
                || !vaultButton.Visible
                || projectionButton.Visible
                || projectionButton.Enabled)
            {
                throw new InvalidOperationException(
                    "Basic Drawing did not initially show the complete drawing toolbar and Vault: "
                    + $"workspace={workspaceTabs.SelectedView}, tools=[{string.Join(',', VisiblePaletteTools())}], "
                    + $"vault={vaultButton.Visible}, projection={projectionButton.Visible}/{projectionButton.Enabled}.");
            }

            showShapeFlyout.Invoke(form, null);
            Application.DoEvents();
            if (!shapeFlyout.Visible
                || shapeFlyout.Controls.Cast<Control>().Count(control => control.Visible) != 5)
            {
                throw new InvalidOperationException("Basic Drawing could not open the complete shape flyout.");
            }

            workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
            Application.DoEvents();
            var paletteFits = palette.Visible && palette.Parent?.ClientRectangle.Contains(palette.Bounds) == true
                && palette.FlowDirection == FlowDirection.LeftToRight && !palette.WrapContents
                && !palette.VerticalScroll.Visible && !palette.HorizontalScroll.Visible
                && palette.Controls.Cast<Control>().Where(button => button.Visible)
                    .All(button => palette.ClientRectangle.Contains(button.Bounds) && button.Top == palette.Padding.Top);
            var sceneToolSize = palette.Controls.OfType<SvgIconButton>().First(button => button.Visible).Size;
            var projectionScene = project.Scenes[0];
            if (workspaceTabs.SelectedView != WorkspaceView.SceneEditor
                || !HasScenePalette(VisiblePaletteTools())
                || !vaultButton.Visible
                || !projectionButton.Visible
                || !projectionButton.Enabled
                || projectionButton.Text != UiLocalization.T("Perspective")
                || projectionScene.Camera.Projection != CameraProjection.Perspective
                || stage.ReferenceDimension != SceneDimension.TwoD
                || !stage.UsesSpatialFrontProjection
                || !stage.UsesReferenceProjection
                || stage.EffectiveReferenceProjection != CameraProjection.Orthographic
                || cameraProjection.SelectedIndex != 1
                || projectionButton.Right >= dimensionButton.Left
                || shapeFlyout.Visible
                || !paletteFits
                || sceneToolSize != basicToolSize)
            {
                throw new InvalidOperationException(
                    "Scene Building 2D did not retain the full drawing palette or close flyouts: "
                    + $"workspace={workspaceTabs.SelectedView}, "
                    + $"tools=[{string.Join(',', VisiblePaletteTools())}], "
                    + $"vault={vaultButton.Visible}, projectionVisible={projectionButton.Visible}, "
                    + $"projectionEnabled={projectionButton.Enabled}, projectionText={projectionButton.Text}, "
                    + $"savedProjection={projectionScene.Camera.Projection}, "
                    + $"referenceDimension={stage.ReferenceDimension}, "
                    + $"usesReferenceProjection={stage.UsesReferenceProjection}, "
                    + $"inspectorProjection={cameraProjection.SelectedIndex}, "
                    + $"projectionRight={projectionButton.Right}, dimensionLeft={dimensionButton.Left}, "
                    + $"flyout={shapeFlyout.Visible}, autoSize={palette.AutoSize}, "
                    + $"wrap={palette.WrapContents}, palette={palette.Bounds}, host={palette.Parent?.ClientRectangle}, "
                    + $"buttonsFit={paletteFits}, sceneToolSize={sceneToolSize}, basicToolSize={basicToolSize}.");
            }

            projectionButton.PerformClick();
            Application.DoEvents();
            if (dimensionButton.Text != "2D"
                || projectionScene.Camera.Projection != CameraProjection.Orthographic
                || projectionScene.Camera.Depth < 1000
                || projectionButton.Text != UiLocalization.T("Orthographic")
                || cameraProjection.SelectedIndex != 0)
            {
                throw new InvalidOperationException(
                    "The 2D Scene projection shortcut did not switch the saved camera mode and inspector to orthographic together.");
            }
            projectionButton.PerformClick();
            Application.DoEvents();
            if (projectionScene.Camera.Projection != CameraProjection.Perspective
                || projectionButton.Text != UiLocalization.T("Perspective")
                || stage.ReferenceDimension != SceneDimension.TwoD
                || !stage.UsesSpatialFrontProjection
                || !stage.UsesReferenceProjection
                || stage.EffectiveReferenceProjection != CameraProjection.Orthographic
                || cameraProjection.SelectedIndex != 1)
            {
                throw new InvalidOperationException(
                    "The 2D Scene projection shortcut did not restore the preferred perspective mode across the camera and inspector.");
            }

            if (!TryShortcut(Keys.R)
                || toolField.GetValue(form) is not ToolMode.Rectangle
                || !TryShortcut(Keys.Q)
                || toolField.GetValue(form) is not ToolMode.Transform
                || !TryShortcut(Keys.V)
                || toolField.GetValue(form) is not ToolMode.ObjectSelect
                || !TryShortcut(Keys.A)
                || toolField.GetValue(form) is not ToolMode.Select)
            {
                throw new InvalidOperationException(
                    "Scene Building 2D tool shortcuts did not activate drawing and selection tools.");
            }

            drawSettings.ShapeKind = ShapeKind.Ellipse;
            drawSettings.NotifyChanged();
            Application.DoEvents();
            if (toolField.GetValue(form) is not ToolMode.Ellipse
                || !HasScenePalette(VisiblePaletteTools()))
            {
                throw new InvalidOperationException(
                    "A Scene Building draw-settings change did not activate the available shape tool.");
            }

            ShowPinnedFlyout(paintGroup);
            Application.DoEvents();
            if (!paintFlyout.Visible
                || !VisibleFlyoutTools(paintFlyout).ToHashSet().SetEquals([ToolMode.Fill, ToolMode.InkBottle]))
            {
                throw new InvalidOperationException("Scene Building did not expose Fill and Ink Bottle.");
            }
            ShowPinnedFlyout(selectionGroup);
            Application.DoEvents();
            if (!ToolFlyoutsMatch(drawingTransformTools))
            {
                throw new InvalidOperationException(
                    "Scene Building did not retain both selection arrows and the Lasso, Transform, Distort, and Gradient tool group.");
            }
            Console.WriteLine("scene_drawing_tool_controls=ok");

            dimensionButton.PerformClick();
            Application.DoEvents();
            ShowPinnedFlyout(selectionGroup);
            Application.DoEvents();
            var spatialTransformHost = spatialTransformPanel.Parent
                ?? throw new InvalidOperationException("Scene Building 3D did not attach the Transform floating panel.");
            var spatialTransformExpectedMargin = Math.Max(
                8,
                (int)MathF.Round(12f * spatialTransformHost.DeviceDpi / 96f));
            // The project tabs sit between the metrics bar and the Stage viewport.
            var spatialTransformRightInset = stage.Right - spatialTransformPanel.Right;
            var spatialTransformTopInset = spatialTransformPanel.Top - stage.Top;
            if (dimensionButton.Text != "3D"
                || !HasScenePalette(VisiblePaletteTools())
                || !ToolFlyoutsMatch(ToolMode.Transform3D)
                || spatialTransformPanel.Visible
                || spatialTransformPanel.FloatingVisibilityRequested
                || spatialTransformPanel.FloatingMotionActive
                || referenceViewPad.Visible
                || !ReferenceEquals(spatialTransformHost, stage.Parent)
                || sceneInspectorPage.Content.Controls.Contains(spatialTransformPanel)
                || spatialTransformPanel.Dock != DockStyle.None
                || (spatialTransformPanel.Anchor & (AnchorStyles.Top | AnchorStyles.Right))
                    != (AnchorStyles.Top | AnchorStyles.Right)
                || spatialTransformPanel.Location != spatialTransformPanel.FloatingTargetLocation
                || Math.Abs(spatialTransformTopInset - spatialTransformExpectedMargin) > 1
                || Math.Abs(spatialTransformRightInset - spatialTransformExpectedMargin) > 1
                || TryShortcut(Keys.B)
                || !TryShortcut(Keys.Q)
                || toolField.GetValue(form) is not ToolMode.Transform3D
                || handleSpatialTransformShortcut.Invoke(form, [Keys.G]) is not true
                || handleSpatialTransformShortcut.Invoke(form, [Keys.R]) is not true
                || handleSpatialTransformShortcut.Invoke(form, [Keys.S]) is not true
                || toolField.GetValue(form) is not ToolMode.Transform3D
                || transformGroup.GetType().GetProperty("ActiveTool")?.GetValue(transformGroup) is not ToolMode.Transform3D
                || transformParentButton.Tag is not ToolMode.Transform3D
                || transformParentButton.Icon != SvgIconKind.Transform3D)
            {
                throw new InvalidOperationException(
                    "Scene Building 3D did not keep the Transform panel hidden until selection or synchronize its tools and shortcuts. "
                    + $"dimension={dimensionButton.Text}, tool={toolField.GetValue(form)}, "
                    + $"stage={stage.Bounds}, transform={spatialTransformPanel.Bounds}, visible={spatialTransformPanel.Visible}, "
                    + $"topInset={spatialTransformTopInset}, rightInset={spatialTransformRightInset}, margin={spatialTransformExpectedMargin}.");
            }

            if (!projectionButton.Visible
                || !projectionButton.Enabled
                || projectionButton.Text != UiLocalization.T("Perspective")
                || projectionScene.Camera.Projection != CameraProjection.Perspective
                || stage.EffectiveReferenceProjection != CameraProjection.Perspective
                || cameraProjection.SelectedIndex != 1
                || projectionButton.Right >= dimensionButton.Left
                || dimensionButton.Left - projectionButton.Right > 12)
            {
                throw new InvalidOperationException(
                    "Scene Building 3D did not place or synchronize the orthographic/perspective shortcut beside the 3D button.");
            }

            projectionButton.PerformClick();
            Application.DoEvents();
            if (projectionScene.Camera.Projection != CameraProjection.Orthographic
                || projectionButton.Text != UiLocalization.T("Orthographic")
                || stage.EffectiveReferenceProjection != CameraProjection.Orthographic
                || cameraProjection.SelectedIndex != 0)
            {
                throw new InvalidOperationException(
                    "The projection shortcut did not switch the scene, button, and inspector to orthographic together: "
                    + $"scene={projectionScene.Camera.Projection}, button={projectionButton.Text}, "
                    + $"stage={stage.EffectiveReferenceProjection}, inspector={cameraProjection.SelectedIndex}.");
            }

            projectionButton.PerformClick();
            Application.DoEvents();
            if (projectionScene.Camera.Projection != CameraProjection.Perspective
                || projectionButton.Text != UiLocalization.T("Perspective")
                || stage.EffectiveReferenceProjection != CameraProjection.Perspective
                || cameraProjection.SelectedIndex != 1)
            {
                throw new InvalidOperationException(
                    "The projection shortcut did not restore perspective mode across the scene, button, and inspector.");
            }
            Console.WriteLine("scene_projection_shortcut=ok");

            var regularFormSize = form.Size;
            form.Size = new Size(form.MinimumSize.Width, regularFormSize.Height);
            Application.DoEvents();
            spatialTransformRightInset = stage.Right - spatialTransformPanel.Right;
            spatialTransformTopInset = spatialTransformPanel.Top - stage.Top;
            if (!projectionButton.Visible
                || projectionButton.Right >= dimensionButton.Left
                || zoomOutButton.Right >= projectionButton.Left
                || !ReferenceEquals(spatialTransformPanel.Parent, stage.Parent)
                || spatialTransformPanel.Left < stage.Left + 8
                || Math.Abs(spatialTransformTopInset - spatialTransformExpectedMargin) > 1
                || spatialTransformPanel.Bottom > stage.Bottom - 8
                || Math.Abs(spatialTransformRightInset - spatialTransformExpectedMargin) > 1)
            {
                throw new InvalidOperationException(
                    "The minimum-width Scene toolbar or Transform floating panel overlapped or left the Stage bounds: "
                    + $"stage={stage.Bounds}, transform={spatialTransformPanel.Bounds}, visible={spatialTransformPanel.Visible}, "
                    + $"projection={projectionButton.Bounds}, zoomOut={zoomOutButton.Bounds}, dimension={dimensionButton.Bounds}, "
                    + $"topInset={spatialTransformTopInset}, rightInset={spatialTransformRightInset}, margin={spatialTransformExpectedMargin}.");
            }
            form.Size = form.MinimumSize;
            Application.DoEvents();
            if (spatialTransformPanel.Visible || spatialTransformPanel.FloatingVisibilityRequested
                || !projectionButton.Visible || zoomOutButton.Right >= projectionButton.Left
                || projectionButton.Right >= dimensionButton.Left)
            {
                throw new InvalidOperationException(
                    "The minimum-size Scene toolbar overlapped or exposed a Transform panel without selection.");
            }
            form.Size = regularFormSize;
            Application.DoEvents();

            dimensionButton.PerformClick();
            Application.DoEvents();
            ShowPinnedFlyout(selectionGroup);
            Application.DoEvents();
            if (dimensionButton.Text != "2D"
                || !projectionButton.Visible
                || !projectionButton.Enabled
                || projectionScene.Camera.Projection != CameraProjection.Perspective
                || stage.ReferenceDimension != SceneDimension.TwoD
                || !stage.UsesSpatialFrontProjection
                || !stage.UsesReferenceProjection
                || stage.EffectiveReferenceProjection != CameraProjection.Orthographic
                || toolField.GetValue(form) is not ToolMode.Transform
                || spatialTransformPanel.Visible
                || !referenceViewPad.Visible
                || !ToolFlyoutsMatch(drawingTransformTools)
                || transformGroup.GetType().GetProperty("ActiveTool")?.GetValue(transformGroup) is not ToolMode.Transform
                || transformParentButton.Tag is not ToolMode.Transform
                || transformParentButton.Icon != SvgIconKind.Transform)
            {
                throw new InvalidOperationException(
                    "Returning from 3D did not restore the 2D Transform tool, view pad, and hidden-tool state: "
                    + $"dimension={dimensionButton.Text}, projectionVisible={projectionButton.Visible}, "
                    + $"projectionEnabled={projectionButton.Enabled}, camera={projectionScene.Camera.Projection}, "
                    + $"referenceDimension={stage.ReferenceDimension}, front={stage.UsesSpatialFrontProjection}, "
                    + $"reference={stage.UsesReferenceProjection}, effective={stage.EffectiveReferenceProjection}, "
                    + $"tool={toolField.GetValue(form)}, spatialPanel={spatialTransformPanel.Visible}, "
                    + $"viewPad={referenceViewPad.Visible}, flyout={string.Join(',', VisibleFlyoutTools(transformFlyout))}, "
                    + $"parent={transformParentButton}, tag={transformParentButton.Tag}, icon={transformParentButton.Icon}.");
            }

            stage.SetReferenceViewDirection(ReferenceViewDirection.Right);
            refreshToolButtons.Invoke(form, null);
            ShowPinnedFlyout(selectionGroup);
            Application.DoEvents();
            var sideViewTools = VisibleFlyoutTools(selectionFlyout);
            var sideViewTransformShortcutActivated = TryShortcut(Keys.Q);
            activateTool.Invoke(form, [ToolMode.PolygonLasso]);
            var sideViewPolygonLassoActivated = toolField.GetValue(form) is ToolMode.PolygonLasso;
            activateTool.Invoke(form, [ToolMode.FreehandLasso]);
            var sideViewFreehandLassoActivated = toolField.GetValue(form) is ToolMode.FreehandLasso;
            if (!sideViewTools.SequenceEqual([ToolMode.ObjectSelect, ToolMode.Select])
                || !HasScenePalette(VisiblePaletteTools())
                || !ToolFlyoutsMatch()
                || sideViewTransformShortcutActivated
                || sideViewPolygonLassoActivated
                || sideViewFreehandLassoActivated
                || projectionScene.Camera.Projection != CameraProjection.Perspective
                || stage.EffectiveReferenceProjection != CameraProjection.Orthographic)
            {
                throw new InvalidOperationException(
                    "A 2D side reference view exposed a transform or lasso tool that cannot operate in that projection: "
                    + $"tools=[{string.Join(',', sideViewTools)}], shortcut={sideViewTransformShortcutActivated}, "
                    + $"polygonLasso={sideViewPolygonLassoActivated}, freehandLasso={sideViewFreehandLassoActivated}, "
                    + $"dimension={stage.ReferenceDimension}, direction={stage.Reference2DViewDirection}, "
                    + $"projection={stage.UsesReferenceProjection}, active={toolField.GetValue(form)}.");
            }

            stage.SetReferenceViewDirection(ReferenceViewDirection.Top);
            refreshToolButtons.Invoke(form, null);
            ShowPinnedFlyout(selectionGroup);
            Application.DoEvents();
            var topViewTools = VisibleFlyoutTools(selectionFlyout);
            activateTool.Invoke(form, [ToolMode.PolygonLasso]);
            if (!topViewTools.SequenceEqual([ToolMode.ObjectSelect, ToolMode.Select])
                || !HasScenePalette(VisiblePaletteTools())
                || !ToolFlyoutsMatch()
                || toolField.GetValue(form) is ToolMode.PolygonLasso)
            {
                throw new InvalidOperationException(
                    "A 2D top reference view exposed or activated a lasso tool: "
                    + $"tools=[{string.Join(',', topViewTools)}], active={toolField.GetValue(form)}.");
            }

            stage.SetReferenceViewDirection(ReferenceViewDirection.Front);
            refreshToolButtons.Invoke(form, null);
            ShowPinnedFlyout(selectionGroup);
            Application.DoEvents();
            if (!HasScenePalette(VisiblePaletteTools()) || !ToolFlyoutsMatch(drawingTransformTools))
            {
                throw new InvalidOperationException(
                    "Returning to the 2D Front view did not restore the lasso and transform tools: "
                    + $"tools=[{string.Join(',', VisibleFlyoutTools(transformFlyout))}], "
                    + $"dimension={stage.ReferenceDimension}, direction={stage.Reference2DViewDirection}, "
                    + $"front={stage.UsesSpatialFrontProjection}, reference={stage.UsesReferenceProjection}, "
                    + $"tool={toolField.GetValue(form)}, visible={transformFlyout.Visible}.");
            }

            dimensionButton.PerformClick();
            Application.DoEvents();
            if (dimensionButton.Text != "3D")
            {
                throw new InvalidOperationException("Scene Mask regression could not start from the 3D Scene view.");
            }

            var activeScene = project.Scenes[0];
            var contentLayer = activeScene.Layers.First(layer => layer.Kind == SceneLayerKind.Content);
            var unrelatedDrawingObject = project.DrawingObjects[0];
            var unrelatedDrawingObjectName = unrelatedDrawingObject.Name;
            var sourceDrawingObject = project.AddDrawingObject("Masked source");
            sourceDrawingObject.Scene.AddObject(
                sourceDrawingObject.Scene.ActiveLayer,
                PointF.Empty,
                new SizeF(320, 240),
                0,
                0,
                Color.CornflowerBlue,
                4,
                ShapeKind.Rectangle);
            if (!project.TryAddSceneInstance(
                    activeScene.Id,
                    sourceDrawingObject.Id,
                    PointF.Empty,
                    0,
                    contentLayer.Id,
                    out var sourceSceneInstance)
                || sourceSceneInstance is null)
            {
                throw new InvalidOperationException(
                    "Scene tool-palette regression could not create masked Scene content.");
            }
            sourceSceneInstance.Z = 500;
            sourceSceneInstance.RotationY = 25;
            invalidateSceneCompositionCache.Invoke(form, null);
            rebuildSceneComposition.Invoke(form, [false, false]);
            var hierarchyFocusScene = sceneField.GetValue(form) as VectorScene
                ?? throw new InvalidOperationException("Hierarchy focus regression lost the composed Scene.");
            RunHierarchyFocusMainFormRegression(
                form,
                stage,
                hierarchyPanel,
                hierarchyFocusScene,
                SceneUndoCount);
            sourceSceneInstance = RunSpatialTransformKeyboardRegression(
                form,
                stage,
                activeScene,
                sourceSceneInstance.Id);

            dimensionButton.PerformClick();
            Application.DoEvents();
            stage.CompleteReferenceCameraTransition();
            Application.DoEvents();
            ShowPinnedFlyout(selectionGroup);
            Application.DoEvents();
            if (!stage.UsesReferenceProjection
                || !ToolFlyoutsMatch(drawingTransformTools)
                || !stage.TransformBoundsVisible)
            {
                throw new InvalidOperationException(
                    "A spatial Scene instance lost Free Transform or Distort after switching to the projected 2D Front view.");
            }
            hideToolFlyouts.Invoke(form, null);

            var projectedTransformStart = sourceSceneInstance.EvaluateState(0);
            var projectedTransformUndo = SceneUndoCount();
            var projectedTransformGeometry = stage.GetTransformOverlayScreenGeometry();
            var projectedScaleHandle = Point.Round(projectedTransformGeometry.BottomRight);
            var projectedScaleHit = stage.HitTestTransformHandle(projectedScaleHandle);
            if (projectedScaleHit != TransformHandleKind.BottomRight)
            {
                throw new InvalidOperationException(
                    $"Projected 2D Free Transform could not hit its visible resize handle: {projectedScaleHit}.");
            }
            RequireMethod(typeof(MainForm), "UpdateInteractionCursor", [typeof(Point)]).Invoke(form, [projectedScaleHandle]);
            AssertTimeline(stage.Cursor == stage.SelectionArrowCursorFor(false, CursorFeedback.ScaleDiagonalDown,
                stage.TransformCursorDegrees(projectedScaleHit)),
                "Projected 2D Front did not show the resize cursor at the visible bottom-right handle.");
            stageMouseDown.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 1, projectedScaleHandle.X, projectedScaleHandle.Y, 0)]);
            var projectedScaleTarget = new Point(projectedScaleHandle.X + 24, projectedScaleHandle.Y + 16);
            stageMouseMove.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 0, projectedScaleTarget.X, projectedScaleTarget.Y, 0)]);
            var projectedPreviewGeometry = stage.GetTransformOverlayScreenGeometry();
            stageMouseUp.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 1, projectedScaleTarget.X, projectedScaleTarget.Y, 0)]);
            Application.DoEvents();
            var projectedTransformMoved = sourceSceneInstance.EvaluateState(0);
            if (Math.Abs(projectedTransformMoved.ScaleX - projectedTransformStart.ScaleX) <= 0.001f
                && Math.Abs(projectedTransformMoved.ScaleY - projectedTransformStart.ScaleY) <= 0.001f
                || SceneUndoCount() != projectedTransformUndo + 1
                || System.Numerics.Vector2.Distance(
                    new System.Numerics.Vector2(
                        projectedPreviewGeometry.BottomRight.X,
                        projectedPreviewGeometry.BottomRight.Y),
                    new System.Numerics.Vector2(
                        stage.GetTransformOverlayScreenGeometry().BottomRight.X,
                        stage.GetTransformOverlayScreenGeometry().BottomRight.Y)) > 1f)
            {
                throw new InvalidOperationException(
                    "Projected 2D Free Transform did not resize the spatial Scene instance as one undoable, stable preview edit: "
                    + $"start=({projectedTransformStart.ScaleX:0.###},{projectedTransformStart.ScaleY:0.###}), "
                    + $"moved=({projectedTransformMoved.ScaleX:0.###},{projectedTransformMoved.ScaleY:0.###}), "
                    + $"undo={projectedTransformUndo}->{SceneUndoCount()}.");
            }
            if (undoLastEdit.Invoke(form, null) is not true)
            {
                throw new InvalidOperationException("Projected 2D Free Transform could not be undone.");
            }
            sourceSceneInstance = activeScene.Instances.First(instance =>
                string.Equals(instance.Id, sourceSceneInstance.Id, StringComparison.Ordinal));
            setSceneInstanceSelection.Invoke(form, [sourceSceneInstance, false]);

            activateTool.Invoke(form, [ToolMode.Distort]);
            Application.DoEvents();
            if (!stage.DistortBoundsVisible)
            {
                throw new InvalidOperationException("Projected 2D Distort did not expose its editable envelope.");
            }
            var projectedDistortUndo = SceneUndoCount();
            var projectedDistortGeometry = stage.GetDistortOverlayScreenGeometry();
            var projectedDistortHandle = projectedDistortGeometry.VisualHandles
                .First(handle => handle.Reference.Kind == DistortHandleKind.Anchor)
                .Point;
            var projectedDistortStart = Point.Round(projectedDistortHandle);
            var projectedDistortTarget = new Point(projectedDistortStart.X + 22, projectedDistortStart.Y + 13);
            stageMouseDown.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 1, projectedDistortStart.X, projectedDistortStart.Y, 0)]);
            stageMouseMove.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 0, projectedDistortTarget.X, projectedDistortTarget.Y, 0)]);
            stageMouseUp.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 1, projectedDistortTarget.X, projectedDistortTarget.Y, 0)]);
            Application.DoEvents();
            if (sourceSceneInstance.EvaluateState(0).Distortion is not { IsValid: true }
                || SceneUndoCount() != projectedDistortUndo + 1)
            {
                throw new InvalidOperationException(
                    "Projected 2D Distort did not persist its envelope as one undoable Scene instance edit.");
            }
            if (undoLastEdit.Invoke(form, null) is not true)
            {
                throw new InvalidOperationException("Projected 2D Distort could not be undone.");
            }
            sourceSceneInstance = activeScene.Instances.First(instance =>
                string.Equals(instance.Id, sourceSceneInstance.Id, StringComparison.Ordinal));
            activateTool.Invoke(form, [ToolMode.Select]);
            var projectedScene = sceneField.GetValue(form) as VectorScene
                ?? throw new InvalidOperationException("Scene projected-move regression did not obtain the composition scene.");
            var compositionResult = stage.SceneCompositionResult
                ?? throw new InvalidOperationException("Scene projected-move regression did not obtain composition ownership.");
            var projectedObject = Enumerable.Range(0, projectedScene.ObjectCount)
                .Where(index =>
                {
                    if (!compositionResult.TryGetOwner(index, out var owner)) return false;
                    var rootInstanceId = string.IsNullOrWhiteSpace(owner.RootInstanceId)
                        ? owner.InstanceId
                        : owner.RootInstanceId;
                    return string.Equals(rootInstanceId, sourceSceneInstance.Id, StringComparison.Ordinal);
                })
                .DefaultIfEmpty(-1)
                .First();
            var projectedCenterSource = projectedObject >= 0
                ? new PointF(projectedScene.X[projectedObject], projectedScene.Y[projectedObject])
                : PointF.Empty;
            if (dimensionButton.Text != "2D"
                || !projectionButton.Visible
                || !projectionButton.Enabled
                || !stage.UsesSpatialFrontProjection
                || stage.EffectiveReferenceProjection != CameraProjection.Orthographic
                || projectedObject < 0
                || !stage.TryProjectScenePoint(projectedObject, projectedCenterSource, out var projectedCenter, out _))
            {
                throw new InvalidOperationException(
                    "Scene projected-move regression could not prepare a spatial object in the 2D Front view.");
            }

            var frontDelta = MainForm.ConstrainProjectedSceneMoveDelta(
                ReferenceViewDirection.Front,
                new System.Numerics.Vector3(3, 4, 5));
            var sideDelta = MainForm.ConstrainProjectedSceneMoveDelta(
                ReferenceViewDirection.Right,
                new System.Numerics.Vector3(3, 4, 5));
            var topDelta = MainForm.ConstrainProjectedSceneMoveDelta(
                ReferenceViewDirection.Top,
                new System.Numerics.Vector3(3, 4, 5));
            if (frontDelta != new System.Numerics.Vector3(3, 4, 0)
                || sideDelta != new System.Numerics.Vector3(0, 4, 5)
                || topDelta != new System.Numerics.Vector3(3, 0, 5))
            {
                throw new InvalidOperationException(
                    "Scene projected Select movement did not lock the axis normal to each 2D reference view.");
            }

            var projectedStart = Point.Round(projectedCenter);
            var projectedEnd = new Point(projectedStart.X + 28, projectedStart.Y + 18);
            stageMouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, projectedStart.X, projectedStart.Y, 0)]);
            if (spatialTransformEditSessionField.GetValue(form) is null)
                throw new InvalidOperationException("Projected cancel fixture could not begin a move.");
            var compositionBeforeCancel = RequireField(typeof(MainForm), "_sceneCompositionResult").GetValue(form);
            RequireMethod(typeof(MainForm), "CancelProjectedSceneMovePointer").Invoke(form, null);
            if (!ReferenceEquals(compositionBeforeCancel, RequireField(typeof(MainForm), "_sceneCompositionResult").GetValue(form))
                || !activeScene.Instances.Any(instance => ReferenceEquals(instance, sourceSceneInstance))
                || spatialTransformEditSessionField.GetValue(form) is not null || stage.Capture)
                throw new InvalidOperationException("Cancelling an unchanged projected move rebuilt the scene or retained its session.");
            var instanceStart = sourceSceneInstance.EvaluateState(0);
            var undoCountBeforeMove = SceneUndoCount();
            stageMouseDown.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 1, projectedStart.X, projectedStart.Y, 0)]);
            if (sceneInstanceMoveActiveField.GetValue(form) is not true
                || spatialTransformEditSessionField.GetValue(form) is null)
            {
                throw new InvalidOperationException(
                    "Select did not start a movable Scene instance session in the projected 2D Front view.");
            }
            stageMouseMove.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 0, projectedEnd.X, projectedEnd.Y, 0)]);
            stageMouseUp.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 1, projectedEnd.X, projectedEnd.Y, 0)]);
            var instanceMoved = sourceSceneInstance.EvaluateState(0);
            if (Math.Abs(instanceMoved.X - instanceStart.X) <= 0.001f
                || Math.Abs(instanceMoved.Y - instanceStart.Y) <= 0.001f
                || Math.Abs(instanceMoved.Z - instanceStart.Z) > 0.001f
                || SceneUndoCount() != undoCountBeforeMove + 1
                || sceneInstanceMoveActiveField.GetValue(form) is true
                || spatialTransformEditSessionField.GetValue(form) is not null
                || stage.Capture)
            {
                throw new InvalidOperationException(
                    "Projected 2D Select movement did not update XY, preserve Z, create one undo, or clean up its pointer session.");
            }
            if (undoLastEdit.Invoke(form, null) is not true)
            {
                throw new InvalidOperationException("Projected 2D Select movement could not be undone.");
            }
            var restoredSceneInstance = activeScene.Instances.FirstOrDefault(instance =>
                string.Equals(instance.Id, sourceSceneInstance.Id, StringComparison.Ordinal))
                ?? throw new InvalidOperationException("Undo removed the projected 2D Scene instance.");
            var instanceRestored = restoredSceneInstance.EvaluateState(0);
            if (Math.Abs(instanceRestored.X - instanceStart.X) > 0.001f
                || Math.Abs(instanceRestored.Y - instanceStart.Y) > 0.001f
                || Math.Abs(instanceRestored.Z - instanceStart.Z) > 0.001f)
            {
                throw new InvalidOperationException("Undo did not restore the projected 2D Scene instance pose.");
            }
            Console.WriteLine("scene_2d_projected_select_move=ok");

            dimensionButton.PerformClick();
            Application.DoEvents();
            if (dimensionButton.Text != "3D")
            {
                throw new InvalidOperationException(
                    "Scene projected-move regression did not restore the 3D view before Mask editing.");
            }
            contentLayer = activeScene.FindLayer(contentLayer.Id)
                ?? throw new InvalidOperationException("Scene Mask regression lost its content layer after undo.");
            addTimelineMaskLayer.Invoke(form, null);
            var sceneMask = activeScene.FindLayer(contentLayer.MaskLayerId);
            if (sceneMask is not { Kind: SceneLayerKind.Mask, MaskScene: not null }
                || !ReferenceEquals(sceneField.GetValue(form), sceneMask.MaskScene))
            {
                throw new InvalidOperationException(
                    "The Scene timeline command did not create, select, and bind an editable Scene Mask.");
            }
            var firstMaskScene = sceneMask.MaskScene;
            if (undoLastEdit.Invoke(form, null) is not true)
            {
                throw new InvalidOperationException("Scene Mask creation could not be undone.");
            }
            Application.DoEvents();
            contentLayer = activeScene.Layers.First(layer => layer.Kind == SceneLayerKind.Content);
            if (!string.IsNullOrWhiteSpace(contentLayer.MaskLayerId)
                || activeScene.Layers.Any(layer => layer.Kind == SceneLayerKind.Mask)
                || ReferenceEquals(sceneField.GetValue(form), firstMaskScene)
                || !dimensionButton.Enabled
                || dimensionButton.Text != "3D"
                || !projectionButton.Visible
                || !projectionButton.Enabled)
            {
                throw new InvalidOperationException(
                    "Undoing Scene Mask creation did not restore the content layer, Stage binding, and saved 3D view.");
            }

            addTimelineMaskLayer.Invoke(form, null);
            sceneMask = activeScene.FindLayer(contentLayer.MaskLayerId);
            if (sceneMask is not { Kind: SceneLayerKind.Mask, MaskScene: not null })
            {
                throw new InvalidOperationException("Scene Mask could not be recreated after undo.");
            }
            Application.DoEvents();
            ShowPinnedFlyout(selectionGroup);
            Application.DoEvents();
            var maskPaletteTools = VisiblePaletteTools();
            var maskSelectionTools = VisibleFlyoutTools(selectionFlyout);
            var maskBrushShortcut = TryShortcut(Keys.B);
            var maskActiveTool = toolField.GetValue(form);
            RequireMethod(typeof(MainForm), "HandleInspectorCategoryShortcut").Invoke(form, [Keys.Control | Keys.Alt | Keys.D6]);
            if (!HasFullDrawingPalette(maskPaletteTools)
                || !vaultButton.Visible
                || dimensionButton.Enabled
                || dimensionButton.Text != "2D"
                || projectionButton.Visible
                || projectionButton.Enabled
                || referenceViewPad.Visible
                || spatialTransformPanel.Visible
                || !maskSelectionTools.SequenceEqual([ToolMode.ObjectSelect, ToolMode.Select])
                || !ToolFlyoutsMatch(drawingTransformTools)
                || !maskBrushShortcut
                || maskActiveTool is not ToolMode.Brush
                || !DrawingParameterHostsMatch()
                || materialEditor.Visible
                || !brushTipPanel.Visible)
            {
                throw new InvalidOperationException(
                    "Scene Mask editing did not enable Basic Drawing tools while disabling 3D-only controls: "
                    + $"palette=[{string.Join(',', maskPaletteTools)}], selection=[{string.Join(',', maskSelectionTools)}], "
                    + $"transforms=[{string.Join(',', VisibleFlyoutTools(transformFlyout))}], "
                    + $"vault={vaultButton.Visible}, dimension={dimensionButton.Text}, dimensionEnabled={dimensionButton.Enabled}, "
                    + $"referencePad={referenceViewPad.Visible}, spatialPanel={spatialTransformPanel.Visible}, "
                    + $"brushShortcut={maskBrushShortcut}, activeTool={maskActiveTool}.");
            }

            activateTool.Invoke(form, [ToolMode.MixingBrush]);
            Application.DoEvents();
            if (!mixingBrushPanel.Visible || !brushTipPanel.Visible)
            {
                throw new InvalidOperationException(
                    "Scene Mask mixing-brush parameters were not visible with the tool active.");
            }
            activateTool.Invoke(form, [ToolMode.Pencil]);
            Application.DoEvents();
            if (!drawSettingsPanel.Visible || brushTipPanel.Visible)
            {
                throw new InvalidOperationException(
                    "Scene Mask pencil parameters did not replace the brush parameters.");
            }
            activateTool.Invoke(form, [ToolMode.Polygon]);
            Application.DoEvents();
            if (!shapeSettingsPanel.Visible)
            {
                throw new InvalidOperationException(
                    "Scene Mask polygon parameters were not visible with the tool active.");
            }
            activateTool.Invoke(form, [ToolMode.Text]);
            Application.DoEvents();
            if (!textToolSettingsPanel.Visible || textSettingsPanel.Visible)
            {
                throw new InvalidOperationException(
                    "Scene Mask text parameters were not visible with the tool active.");
            }
            activateTool.Invoke(form, [ToolMode.Eraser]);
            Application.DoEvents();
            if (!eraserOptionsStrip.Visible || !brushTipPanel.Visible)
            {
                throw new InvalidOperationException(
                    "Scene Mask eraser did not expose its brush and stroke/fill parameters.");
            }

            var maskScene = activeScene.FindMaskScene(sceneMask.Id)
                ?? throw new InvalidOperationException("Scene tool-palette regression lost the editable Mask scene.");
            var maskTrack = activeScene.Timeline.FindTrackByTargetId(sceneMask.Id)
                ?? throw new InvalidOperationException("Scene tool-palette regression lost the outer Mask track.");
            bool MaskStateMatches(bool populated)
            {
                var matchingClips = stage.SceneCompositionMaskClips
                    .Where(clip => ReferenceEquals(clip.MaskScene, maskScene))
                    .ToArray();
                return maskTrack.EvaluateExposure(0).HasContent == populated
                    && matchingClips.Length > 0
                    && matchingClips.All(clip => populated ? clip.Frame == 0 : clip.Frame < 0);
            }

            if (!MaskStateMatches(populated: false))
            {
                throw new InvalidOperationException(
                    "A new empty Scene Mask did not start with a blank outer Cel and clip.");
            }

            activateTool.Invoke(form, [ToolMode.Text]);
            var maskText = TextGeometry.NormalizeForAuthoring(new TextObjectData(
                "Mask text",
                TextGeometry.FallbackFontFamilyName,
                24,
                TextFontStyle.Regular,
                TextHorizontalAlignment.Left,
                new SizeF(2400, 1200)));
            var maskTextObject = maskScene.AddTextObject(
                maskScene.ActiveLayer,
                PointF.Empty,
                maskText,
                Color.White);
            setSelection.Invoke(form, [maskTextObject, false]);
            Application.DoEvents();
            textSettingsPanel.SetSettings(
                textSettingsPanel.FontFamilyName,
                36,
                TextFontStyle.Bold,
                TextHorizontalAlignment.Center);
            applyTextSettingsChange.Invoke(form, [TextHorizontalAlignment.Center]);
            Application.DoEvents();
            if (!maskScene.TryGetTextObjectData(maskTextObject, out var updatedMaskText)
                || Math.Abs(updatedMaskText.FontSizePoints - 36) > 0.001f
                || updatedMaskText.FontStyle != TextFontStyle.Bold
                || updatedMaskText.Alignment != TextHorizontalAlignment.Center
                || !MaskStateMatches(populated: true))
            {
                throw new InvalidOperationException(
                    "Editing an existing Scene Mask text object did not update its parameters, outer Cel, and clip.");
            }

            if (copySelectedObjects.Invoke(form, null) is not true
                || deleteSelectedObject.Invoke(form, null) is not true
                || !MaskStateMatches(populated: false))
            {
                throw new InvalidOperationException(
                    "Deleting the final copied Scene Mask object did not make its outer Cel and clip blank.");
            }
            if (pasteCopiedObjects.Invoke(form, null) is not true
                || !MaskStateMatches(populated: true))
            {
                throw new InvalidOperationException(
                    "Pasting into an empty Scene Mask did not populate its outer Cel and clip.");
            }
            if (deleteSelectedObject.Invoke(form, null) is not true
                || !MaskStateMatches(populated: false))
            {
                throw new InvalidOperationException(
                    "Deleting the pasted Scene Mask object did not restore a blank outer Cel and clip.");
            }

            var svgPath = Path.Combine(Path.GetTempPath(), $"v2d-mask-{Guid.NewGuid():N}.svg");
            try
            {
                File.WriteAllText(
                    svgPath,
                    "<svg xmlns='http://www.w3.org/2000/svg' width='24' height='24'>"
                    + "<rect width='24' height='24' fill='white'/></svg>");
                importSvgFile.Invoke(form, [svgPath, null]);
                Application.DoEvents();
                if (!MaskStateMatches(populated: true)
                    || !string.Equals(
                        unrelatedDrawingObject.Name,
                        unrelatedDrawingObjectName,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Importing SVG into an empty Scene Mask did not populate its outer Cel and clip, "
                        + "or renamed an unrelated empty Drawing Object.");
                }
            }
            finally
            {
                File.Delete(svgPath);
            }
            if (deleteSelectedObject.Invoke(form, null) is not true
                || !MaskStateMatches(populated: false))
            {
                throw new InvalidOperationException(
                    "Deleting the imported Scene Mask SVG did not restore a blank outer Cel and clip.");
            }

            workspaceTabs.SelectedView = WorkspaceView.BasicDrawing;
            Application.DoEvents();
            workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
            Application.DoEvents();
            if (dimensionButton.Enabled
                || dimensionButton.Text != "2D"
                || projectionButton.Visible
                || projectionButton.Enabled
                || !ReferenceEquals(sceneField.GetValue(form), sceneMask.MaskScene))
            {
                throw new InvalidOperationException(
                    "Returning to Scene Building with a Mask selected did not restore its 2D-only view controls.");
            }

            activeScene.SetActiveLayer(contentLayer.Id);
            handleSceneLayerEditingContextChanged.Invoke(form, [false]);
            Application.DoEvents();
            if (!dimensionButton.Enabled
                || dimensionButton.Text != "3D"
                || !projectionButton.Visible
                || !projectionButton.Enabled
                || spatialTransformPanel.Visible
                || spatialTransformPanel.FloatingVisibilityRequested
                || referenceViewPad.Visible
                || eraserOptionsStrip.Visible
                || !DrawingParameterHostsMatch())
            {
                throw new InvalidOperationException(
                    "Leaving Scene Mask editing did not restore the saved 3D Scene view with selection-only spatial controls.");
            }

            workspaceTabs.SelectedView = WorkspaceView.BasicDrawing;
            Application.DoEvents();
            if (!HasFullDrawingPalette(VisiblePaletteTools())
                || !vaultButton.Visible
                || projectionButton.Visible
                || projectionButton.Enabled
                || selectionFlyout.Visible
                || transformFlyout.Visible
                || !TryShortcut(Keys.B)
                || toolField.GetValue(form) is not ToolMode.Brush)
            {
                throw new InvalidOperationException(
                    "Returning to Basic Drawing did not restore the toolbar, flyout state, and drawing shortcuts.");
            }

            if (!ToolFlyoutsMatch(drawingTransformTools))
            {
                throw new InvalidOperationException(
                    "Returning to Basic Drawing did not restore both selection arrows and all transform-group tools.");
            }
            showShapeFlyout.Invoke(form, null);
            Application.DoEvents();
            if (!shapeFlyout.Visible
                || shapeFlyout.Controls.Cast<Control>().Count(control => control.Visible) != 5)
            {
                throw new InvalidOperationException(
                    "Returning to Basic Drawing did not restore all shape-flyout tools.");
            }
            hideToolFlyouts.Invoke(form, null);

            var drawingScene = sceneField.GetValue(form) as VectorScene
                ?? throw new InvalidOperationException("Scene tool-palette regression did not obtain the restored drawing scene.");
            drawingScene.SetLayerLocked(drawingScene.ActiveLayer, true);
            refreshToolButtons.Invoke(form, null);
            Application.DoEvents();
            var lockedTools = palette.Controls
                .Cast<Control>()
                .Where(control => control.Visible
                    && control.Tag is ToolMode tool
                    && !IsSelectionTool(tool) && !IsLassoTool(tool) && !IsTransformTool(tool))
                .ToArray();
            if (!HasFullDrawingPalette(VisiblePaletteTools())
                || lockedTools.Length != 8
                || lockedTools.Any(control => control.Enabled)
                || !lassoParentButton.Enabled
                || !transformParentButton.Enabled
                || !ToolFlyoutsMatch(drawingTransformTools)
                || transformFlyout.Controls.Cast<Control>().Any(control => control.Visible
                    && control.Tag is ToolMode tool && control.Enabled == (tool == ToolMode.Gradient)))
            {
                throw new InvalidOperationException(
                    "Locking a Basic Drawing layer hid drawing tools instead of keeping them visible and disabled.");
            }
            drawingScene.SetLayerLocked(drawingScene.ActiveLayer, false);
            refreshToolButtons.Invoke(form, null);
            hideToolFlyouts.Invoke(form, null);

            Console.WriteLine("scene_tool_palette_visibility=ok");
        }
        finally
        {
            projectDirtyField.SetValue(form, false);
            form.Hide();
        }
    }

    private static void RunSceneSymbolEditingRegression()
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000), Size = new Size(1280, 800)
        };
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var symbol = project.AddDrawingObject("In-place editing fixture");
        symbol.Scene.AddObject(0, PointF.Empty, new SizeF(400, 400), 0, 0, Color.Red, 4, ShapeKind.Rectangle);
        var scene = project.Scenes[0];
        AssertTimeline(project.TryAddSceneInstance(scene.Id, symbol.Id, new PointF(-700, 0), 0, out var selected)
            && project.TryAddSceneInstance(scene.Id, symbol.Id, new PointF(700, 0), 0, out _),
            "In-place editing fixture could not place two shared instances.");
        scene.DrawingScene.AddObject(0, new PointF(12_000, 0), new SizeF(400, 400), 0, 0,
            Color.Lime, 4, ShapeKind.Rectangle);
        selected!.RotationZ = 30;
        selected.ScaleX = selected.ScaleY = 1.3f;
        form.Show();
        tabs.SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        RequireMethod(typeof(MainForm), "SetFrame").Invoke(form, [3, true, true, false]);
        var parentView = stage.CaptureViewState();
        var parentFrame = stage.Frame;
        var activePoint = stage.WorldToScreen(-700, 0);
        if (stage.RendersReferenceProjection)
            AssertTimeline(stage.TryProjectScenePosition(new System.Numerics.Vector3(-700, 0, 0), out activePoint, out _),
                "In-place editing fixture could not project the selected scene instance.");
        var sourceCount = symbol.Scene.ObjectCount;
        var sourceLayers = symbol.Scene.LayerCount;
        var visibleLayers = symbol.Scene.LayerVisible.ToArray();
        RequireMethod(typeof(MainForm), "StageMouseDoubleClick").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 2, (int)activePoint.X, (int)activePoint.Y, 0)]);
        AssertTimeline(tabs.SelectedView == WorkspaceView.SceneEditor
            && ReferenceEquals(stage.Scene, symbol.Scene) && ReferenceEquals(timeline.Context, symbol)
            && stage.SymbolEditingReference is not null,
            "Double-click did not bind the shared source symbol and timeline inside Scene & Animation.");
        var reference = stage.SymbolEditingReference!;
        stage.SymbolEditingVeilOpacityPercent = 50;
        var isolated = stage.GetSymbolEditingReferenceRaster(out var rasterToScreen)!;
        AssertTimeline(System.Numerics.Matrix3x2.Invert(rasterToScreen, out var screenToRaster),
            "Symbol reference raster has a non-invertible viewport transform.");
        Point ReferencePoint(float x) => Point.Round(ToPoint(System.Numerics.Vector2.Transform(
            new System.Numerics.Vector2(x, 0), reference.ParentToLocal
                * stage.GetSymbolEditingScreenTransform() * screenToRaster)));
        var hiddenPoint = ReferencePoint(-700);
        var otherReferencePoint = ReferencePoint(700);
        var hiddenPixel = isolated.GetPixel(hiddenPoint.X, hiddenPoint.Y);
        var otherPixel = isolated.GetPixel(otherReferencePoint.X, otherReferencePoint.Y);
        AssertTimeline(!(hiddenPixel.R > 230 && hiddenPixel.G < 50)
            && otherPixel.R > 230 && otherPixel.G < 50
            && symbol.Scene.LayerVisible.SequenceEqual(visibleLayers) && symbol.Scene.LayerCount == sourceLayers,
            "Scene reference hid another placement, retained the edited placement, or modified source layers.");
        var mapped = System.Numerics.Vector2.Transform(new(-700, 0),
            reference.ParentToLocal * stage.GetSymbolEditingScreenTransform());
        var localOrigin = stage.WorldToScreen(0, 0);
        AssertTimeline(System.Numerics.Vector2.Distance(mapped, new(localOrigin.X, localOrigin.Y)) < 1,
            "Rotated/scaled instance reference did not align with symbol-local editing coordinates.");
        AssertTimeline(ReferenceEquals(isolated, stage.GetSymbolEditingReferenceRaster(out _)),
            "An unchanged symbol viewport rebuilt the reference raster.");
        var entryView = stage.CaptureViewState();
        var rasterField = RequireField(typeof(StageControl), "_symbolReferenceBitmap");
        var jobField = RequireField(typeof(StageControl), "_symbolReferenceRasterJob");
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        stage.NavigationPreviewEnabled = true;
        stage.ZoomAtSmooth(new Point(stage.Width / 2, stage.Height / 2), 1.25f);
        stage.Refresh();
        AssertTimeline(stage.SmoothZoomActive && stage.Zoom > entryView.Zoom && jobField.GetValue(stage) is null,
            "Wheel zoom did not present a current-view parent frame during input.");
        if (!renderer.LastSymbolReferenceDrawnLive)
        {
            var presented = rasterField.GetValue(stage);
            AssertTimeline(presented is Bitmap && !ReferenceEquals(isolated, presented)
                && ReferenceEquals(presented, stage.GetSymbolEditingReferenceRaster(out _)),
                "The first wheel frame reused the parent raster at the previous zoom.");
        }
        stage.CancelSmoothZoom();
        var marker = System.Numerics.Vector2.Transform(new(12_000, 0), reference.ParentToLocal);
        stage.RestoreViewState(entryView with { Zoom = 5 });
        var cropped = stage.GetSymbolEditingReferenceRaster(out _)!;
        stage.ZoomAtSmooth(new Point(stage.Width / 2, stage.Height / 2), .02f);
        stage.Refresh();
        WaitForSettledReference(cropped, renderer.LastSymbolReferenceDrawnLive);
        var zoomRaster = stage.GetSymbolEditingReferenceRaster(out var toScreen)!;
        AssertTimeline(System.Numerics.Matrix3x2.Invert(toScreen, out var inverse), "Invalid wheel reference transform.");
        var screen = stage.WorldToScreen(marker.X, marker.Y);
        var pixel = System.Numerics.Vector2.Transform(new(screen.X, screen.Y), inverse);
        var ink = zoomRaster.GetPixel((int)pixel.X, (int)pixel.Y);
        AssertTimeline(ink.G > 230 && ink.R < 50, "Settled wheel zoom-out omitted newly visible parent artwork.");
        Console.WriteLine("symbol_reference_settled_zoom_quality=ok");
        stage.RestoreViewState(entryView);
        var distantLocal = System.Numerics.Vector2.Transform(new(12_000, 0), reference.ParentToLocal);
        var panStart = stage.GetSymbolEditingReferenceRaster(out _)!;
        if (reference.ReferenceScene?.LightingInitialized != true)
        {
            var center = stage.WorldToScreen(distantLocal.X, distantLocal.Y);
            var dx = stage.Width * .5f - center.X;
            var dy = stage.Height * .5f - center.Y;
            for (var step = 0; step < 4; step++)
            {
                stage.Pan(dx / 4, dy / 4);
                stage.Refresh();
                AssertTimeline(ReferenceEquals(panStart, rasterField.GetValue(stage)) && jobField.GetValue(stage) is null,
                    "Dragging inside a symbol rebuilt the parent reference before idle.");
            }
            if (renderer.LastSymbolReferenceDrawnLive)
            {
                AssertLiveMarker();
                Console.WriteLine("symbol_reference_live_pan_pixels=ok");
            }
            else
            {
                WaitForSettledReference(panStart);
                Console.WriteLine("symbol_reference_deferred_pan_refresh=ok");
            }
        }
        else
        {
            stage.RestoreViewState(entryView with { CameraX = distantLocal.X, CameraY = distantLocal.Y, Zoom = 5 });
        }
        var zoomed = stage.GetSymbolEditingReferenceRaster(out _)!;
        var distantPixel = zoomed.GetPixel(zoomed.Width / 2, zoomed.Height / 2);
        AssertTimeline(!ReferenceEquals(isolated, zoomed) && distantPixel.G > 230 && distantPixel.R < 50,
            "Zoom and pan did not render artwork outside the original symbol-entry viewport.");
        stage.RestoreViewState(entryView);

        if (reference.ReferenceScene?.LightingInitialized != true)
        {
            RunExplicitGpuRegression(() =>
            {
                renderer.ReleaseTarget();
                try
                {
                    // Exercise dense ordinary artwork without retained mesh rendering.
                    var planarParent = new VectorScene();
                    planarParent.RestoreSnapshot(reference.Scene.CreateSnapshot());
                    for (var i = 0; i < 128; i++)
                        planarParent.AddObject(0, new PointF(100_000 + i * 100, 0), new SizeF(20, 20),
                            0, 0, Color.Blue, 4, ShapeKind.Rectangle);
                    stage.SetSymbolEditingReference(reference with
                    {
                        Scene = planarParent,
                        Projected = false,
                        Composition = null,
                        CompositionScene = null
                    });
                    stage.NavigationPreviewEnabled = false;
                    stage.RestoreViewState(entryView with { Zoom = 5 });
                    PaintStage(stage);
                    var anchor = new Point(stage.Width / 2, stage.Height / 2);
                    stage.ZoomAt(anchor, .02f, interactivePreview: true);
                    AssertLiveMarker();
                    AssertTimeline(jobField.GetValue(stage) is null,
                        "Live symbol navigation queued a parent raster.");
                    stage.RestoreViewState(entryView);
                    var location = stage.WorldToScreen(marker.X, marker.Y);
                    stage.Pan(anchor.X - location.X, anchor.Y - location.Y);
                    AssertLiveMarker();
                    Console.WriteLine("symbol_reference_live_without_mesh_zoom_and_pan_pixels=ok");

                    var mirrored = reference with
                    {
                        Scene = planarParent,
                        Projected = false,
                        Composition = null,
                        CompositionScene = null,
                        ParentToLocal = reference.ParentToLocal * System.Numerics.Matrix3x2.CreateScale(-1f, 1f)
                    };
                    stage.SetSymbolEditingReference(mirrored);
                    stage.RestoreViewState(entryView);
                    var mirroredMarker = System.Numerics.Vector2.Transform(new(12_000, 0), mirrored.ParentToLocal);
                    var markerScreen = stage.WorldToScreen(mirroredMarker.X, mirroredMarker.Y);
                    var target = new Point(anchor.X - 47, anchor.Y + 19);
                    stage.Pan(target.X - markerScreen.X, target.Y - markerScreen.Y);
                    stage.ZoomAt(target, 1.35f, interactivePreview: true);
                    AssertLiveMarker(mirroredMarker);
                    Console.WriteLine("symbol_reference_mirror_zoom_pixels=ok");

                    var filteredParent = new VectorScene();
                    filteredParent.CreateEmpty();
                    var maskLayer = filteredParent.AddMaskLayer("Reference mask");
                    var artworkLayer = maskLayer + 1;
                    filteredParent.EditFrame = reference.Frame;
                    filteredParent.AddObject(artworkLayer, new PointF(12_000, 0), new SizeF(2000, 2000),
                        0, 0, Color.Red, 0, ShapeKind.Rectangle);
                    filteredParent.AddObject(maskLayer, new PointF(12_000, 0), new SizeF(800, 2000),
                        0, 0, Color.White, 0, ShapeKind.Rectangle);
                    filteredParent.SetLayerLocked(maskLayer, true);
                    filteredParent.CompleteDeferredBuild();
                    filteredParent.SetLayerSymbolFilters(artworkLayer, new SymbolFilters
                    {
                        FlashFilters = new([new SymbolFlashFilter
                        {
                            Kind = SymbolFlashFilterKind.AdjustColor, Enabled = true, Saturation = -100
                        }])
                    });
                    var maskComposition = new SceneCompositionResult
                    {
                        LayerMasks = new(new() { [artworkLayer] = [maskLayer] }, new() { [maskLayer] = [maskLayer] }, new())
                    };
                    var parentHost = new VectorScene();
                    parentHost.CreateEmpty();
                    stage.ZoomAt(target, 1.3f, interactivePreview: true);
                    var adjustedReference = mirrored with
                    {
                        Scene = parentHost, Underlay = filteredParent, UnderlayComposition = maskComposition,
                        UnderlayRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 2) },
                        Canvas = null, GridOpacity = 0
                    };
                    stage.SetSymbolEditingReference(adjustedReference);
                    stage.SymbolEditingVeilOpacityPercent = 0;
                    var filteredPixels = CaptureStageGpuPixels(stage);
                    AssertTimeline(renderer.LastSymbolReferenceDrawnLive,
                        $"Masked Flash color adjustment used a software parent raster (fixture={ReferenceEquals(stage.SymbolEditingReference, adjustedReference)}, parent={stage.PrepareLiveSymbolReference(out _) is not null}, veil={stage.SymbolEditingReferenceOpacity}).");
                    var software = stage.GetSymbolEditingReferenceRaster(out var softwareToScreen)!;
                    AssertTimeline(System.Numerics.Matrix3x2.Invert(softwareToScreen, out var toSoftware),
                        "Masked reference regression could not map the software capture.");
                    CheckPixel(12_000, inside: true);
                    CheckPixel(12_800, inside: false);
                    Console.WriteLine("symbol_reference_live_mask_and_flash_color_pixels=ok");

                    void CheckPixel(float x, bool inside)
                    {
                        var local = System.Numerics.Vector2.Transform(new(x, 0), mirrored.ParentToLocal);
                        var screen = stage.WorldToScreen(local.X, local.Y);
                        var point = Point.Round(screen);
                        AssertTimeline(stage.ClientRectangle.Contains(point), "Mask probe left the viewport.");
                        var source = System.Numerics.Vector2.Transform(new(point.X, point.Y), toSoftware);
                        var expected = software.GetPixel((int)MathF.Floor(source.X), (int)MathF.Floor(source.Y));
                        var index = (point.Y * stage.Width + point.X) * 4;
                        AssertTimeline(Math.Abs(filteredPixels[index] - expected.B) <= 2
                            && Math.Abs(filteredPixels[index + 1] - expected.G) <= 2
                            && Math.Abs(filteredPixels[index + 2] - expected.R) <= 2
                            && (expected.ToArgb() != stage.BackColor.ToArgb()) == inside,
                            $"Masked Flash color output differs at {point}, expected {expected}, got {filteredPixels[index + 2]},{filteredPixels[index + 1]},{filteredPixels[index]}.");
                    }
                }
                finally
                {
                    stage.SymbolEditingVeilOpacityPercent = 50;
                    stage.NavigationPreviewEnabled = true;
                    stage.RestoreViewState(entryView);
                    stage.SetSymbolEditingReference(reference);
                    renderer.ReleaseTarget();
                }
            });
        }

        if (reference.ReferenceScene?.LightingInitialized != true)
        {
            var denseParent = new VectorScene();
            denseParent.RestoreSnapshot(reference.Scene.CreateSnapshot());
            for (var i = 0; i < 512; i++)
                denseParent.AddObject(0, new PointF(100_000 + i * 100, 0), new SizeF(20, 20),
                    0, 0, Color.Blue, 4, ShapeKind.Rectangle);
            stage.SetSymbolEditingReference(reference with
            {
                Scene = denseParent,
                CompositionScene = ReferenceEquals(reference.CompositionScene, reference.Scene)
                    ? denseParent : reference.CompositionScene
            });
            var initial = stage.GetSymbolEditingReferenceRaster(out _)!;
            var anchor = new Point(stage.Width / 2, stage.Height / 2);
            var start = stage.Zoom;
            stage.ZoomAtSmooth(anchor, 2);
            stage.Refresh();
            var zoomFrame = rasterField.GetValue(stage);
            AssertTimeline(stage.Zoom > start && zoomFrame is Bitmap && !ReferenceEquals(initial, zoomFrame)
                && ReferenceEquals(zoomFrame, stage.GetSymbolEditingReferenceRaster(out _))
                && jobField.GetValue(stage) is null,
                "A complex parent reference was resampled from an older zoom during the first wheel frame.");
            var beforeReversal = stage.Zoom;
            stage.ZoomAtSmooth(anchor, .25f);
            AssertTimeline(stage.Zoom < beforeReversal, "Wheel reversal did not immediately change zoom direction.");
            WaitForSettledReference(initial);
            AssertTimeline(stage.Zoom == start * .5f
                && ReferenceEquals(rasterField.GetValue(stage), stage.GetSymbolEditingReferenceRaster(out _)),
                "The settled zoom did not publish a reference for the final viewport.");
            stage.RestoreViewState(entryView);
            stage.SetSymbolEditingReference(reference);
            Console.WriteLine("symbol_reference_software_zoom_and_reversal=ok");
        }

        void AssertLiveMarker(System.Numerics.Vector2? localMarker = null)
        {
            var pixels = CaptureStageGpuPixels(stage);
            var location = localMarker ?? marker;
            var point = Point.Round(stage.WorldToScreen(location.X, location.Y));
            AssertTimeline(renderer.LastSymbolReferenceDrawnLive && stage.ClientRectangle.Contains(point),
                "Parent artwork did not use the current viewport during symbol navigation.");
            var offset = (point.Y * stage.Width + point.X) * 4;
            AssertTimeline(pixels[offset + 1] > pixels[offset + 2] + 40,
                "The presented frame omitted newly visible parent artwork during symbol navigation.");
        }

        void WaitForSettledReference(Bitmap previous, bool live = false)
        {
            var timeout = Stopwatch.StartNew();
            while ((stage.SmoothZoomActive || !live && (ReferenceEquals(previous, rasterField.GetValue(stage))
                || jobField.GetValue(stage) is not null)) && timeout.Elapsed < TimeSpan.FromSeconds(10))
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            if (live)
            {
                AssertTimeline(!stage.SmoothZoomActive, "Live symbol zoom did not settle.");
                return;
            }
            var prepared = rasterField.GetValue(stage) as Bitmap;
            AssertTimeline(!stage.SmoothZoomActive && prepared is not null && !ReferenceEquals(previous, prepared)
                && jobField.GetValue(stage) is null,
                "Settled symbol navigation did not deliver a new reference raster.");
            AssertTimeline(ReferenceEquals(prepared, stage.GetSymbolEditingReferenceRaster(out _)),
                "The prepared reference did not match the settled viewport.");
        }

        static PointF ToPoint(System.Numerics.Vector2 value) => new(value.X, value.Y);
        var toolVisible = RequireMethod(typeof(MainForm), "IsToolVisibleForCurrentContext");
        AssertTimeline(Enum.GetValues<ToolMode>().Where(tool => tool is not (ToolMode.Transform3D or ToolMode.BlockPaint or ToolMode.BlockErase))
            .All(tool => toolVisible.Invoke(form, [tool]) is true),
            "In-place symbol editing did not restore all drawing tools.");
        var activate = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var down = RequireMethod(typeof(MainForm), "StageMouseDown");
        var move = RequireMethod(typeof(MainForm), "StageMouseMove");
        var up = RequireMethod(typeof(MainForm), "StageMouseUp");
        void DrawRectangle()
        {
            activate.Invoke(form, [ToolMode.Rectangle]);
            var start = Point.Round(stage.WorldToScreen(-550, -400));
            var end = Point.Round(stage.WorldToScreen(-250, -100));
            down.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0)]);
            move.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0)]);
            up.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0)]);
        }
        DrawRectangle();
        AssertTimeline(symbol.Scene.ObjectCount > sourceCount && ReferenceEquals(stage.SymbolEditingReference, reference),
            "In-place drawing did not edit the source or lost its scene reference.");
        RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null);
        AssertTimeline(symbol.Scene.ObjectCount == sourceCount && ReferenceEquals(stage.SymbolEditingReference, reference),
            "Undo did not restore source geometry while preserving the scene reference.");
        DrawRectangle();
        var editedCount = symbol.Scene.ObjectCount;
        AssertTimeline(RequireMethod(typeof(MainForm), "ExitSceneSymbolEditing").Invoke(form, null) is true
            && ReferenceEquals(timeline.Context, scene) && stage.SymbolEditingReference is null
            && stage.Frame == parentFrame && stage.CaptureViewState() == parentView,
            "Returning to scene did not restore the frame and view.");
        var composed = (VectorScene)RequireMethod(typeof(MainForm), "ActiveInstanceCompositionScene").Invoke(form, null)!;
        var owners = (SceneCompositionResult)RequireMethod(typeof(MainForm), "ActiveInstanceCompositionResult").Invoke(form, null)!;
        foreach (var placement in scene.Instances.Where(instance => instance.DrawingObjectId == symbol.Id))
        {
            var count = Enumerable.Range(0, composed.ObjectCount).Count(index =>
                owners.TryGetOwner(index, out var placementOwner) && placementOwner.RootInstanceId == placement.Id);
            AssertTimeline(count == editedCount, "Returning to scene did not rebuild a shared placement.");
        }
        AssertTimeline(toolVisible.Invoke(form, [ToolMode.Rectangle]) is true,
            "Returning to the 2D scene hid an available drawing tool.");
        var owner = new SceneCompositionObjectOwner(selected.Id, symbol.Id, selected.Id);
        AssertTimeline(RequireMethod(typeof(MainForm), "BeginSceneSymbolEditing").Invoke(form, [owner]) is true,
            "A second in-place session could not start.");
        RequireMethod(typeof(MainForm), "SelectScene").Invoke(form, [0]);
        AssertTimeline(ReferenceEquals(timeline.Context, scene) && stage.SymbolEditingReference is null,
            "Scene selection retained an obsolete in-place reference or symbol timeline.");
        Console.WriteLine("scene_symbol_editing=ok,shared_source=ok,reference_isolation=ok,local_transform=ok,drawing_undo=ok,return_context=ok");
    }

    private static void RunRecursiveSceneSymbolEditingRegression()
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000), Size = new Size(1280, 800)
        };
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var pathPanel = (FlowLayoutPanel)RequireField(typeof(MainForm), "_drawingObjectTabs").GetValue(form)!;
        var parent = project.AddDrawingObject("Character & props");
        var child = project.AddDrawingObject("Arm");
        var leaf = project.AddDrawingObject("Hand");
        var fill = leaf.Scene.AddPathObject(0,
            [new(-150, -150), new(150, -150), new(150, 150), new(-150, 150)], 0, Color.Red, Color.Transparent, 4);
        var stroke = leaf.Scene.AddFreehandStroke(0, [new(-150, 400), new(150, 400)], 30, Color.Black, false, 4);
        leaf.Scene.ObjectImportedComponent[fill] = leaf.Scene.ObjectImportedComponent[stroke] = 7;
        AssertTimeline(project.TryAddDrawingObjectInstance(parent.Id, child.Id, PointF.Empty, out var arm),
            "Recursive editing fixture could not create its parent placement.");
        AssertTimeline(project.TryAddDrawingObjectInstance(child.Id, leaf.Id, PointF.Empty, out var hand),
            "Recursive editing fixture could not create nested placements.");
        var scene = project.Scenes[0];
        scene.DrawingScene.AddObject(0, new PointF(0, -650), new SizeF(240, 240), 0, 0,
            Color.Blue, 4, ShapeKind.Rectangle);
        parent.Scene.AddObject(0, new PointF(-650, 0), new SizeF(240, 240), 0, 0,
            Color.Green, 4, ShapeKind.Rectangle);
        child.Scene.AddObject(0, new PointF(650, 0), new SizeF(240, 240), 0, 0,
            Color.Yellow, 4, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddSceneInstance(scene.Id, parent.Id, PointF.Empty, 0, out var root),
            "Recursive editing fixture could not place the parent symbol.");
        arm!.RotationZ = 25;
        arm.ScaleX = arm.ScaleY = 1.2f;
        form.Show();
        tabs.SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        var sceneView = stage.CaptureViewState();
        var sceneFrame = stage.Frame;
        var begin = RequireMethod(typeof(MainForm), "BeginSceneSymbolEditing");
        var doubleClick = RequireMethod(typeof(MainForm), "StageMouseDoubleClick");
        var command = RequireMethod(typeof(MainForm), "ProcessCmdKey");
        var parentExit = RequireMethod(typeof(MainForm), "ExitParentSymbolEditing");
        AssertTimeline(begin.Invoke(form, [new SceneCompositionObjectOwner(root!.Id, parent.Id, root.Id)]) is true,
            "Recursive editing fixture could not enter its root placement.");
        var parentReference = stage.SymbolEditingReference;
        var parentView = stage.CaptureViewState();
        var parentFrame = stage.Frame;
        void DoubleClickOrigin()
        {
            var point = Point.Round(stage.WorldToScreen(0, 0));
            doubleClick.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 2, point.X, point.Y, 0)]);
        }
        DoubleClickOrigin();
        AssertTimeline(tabs.SelectedView == WorkspaceView.SceneEditor && ReferenceEquals(timeline.Context, child)
            && stage.SymbolEditingReference is not null && !ReferenceEquals(stage.SymbolEditingReference, parentReference),
            "Double-clicking a nested placement left scene editing or lost its own reference.");
        var childReference = stage.SymbolEditingReference;
        var childRaster = stage.GetSymbolEditingReferenceRaster(out _)!;
        AssertTimeline(ContainsColor(childRaster, Color.Green) && !ContainsColor(childRaster, Color.Blue),
            "Third breadcrumb level retained scene artwork or lost its direct parent.");
        var childView = stage.CaptureViewState();
        var childFrame = stage.Frame;
        DoubleClickOrigin();
        var leafRaster = stage.GetSymbolEditingReferenceRaster(out _)!;
        AssertTimeline(ContainsColor(leafRaster, Color.Yellow)
            && !ContainsColor(leafRaster, Color.Green) && !ContainsColor(leafRaster, Color.Blue)
            && leafRaster.GetPixel(0, 0).ToArgb() == stage.BackColor.ToArgb(),
            "Deeper symbol editing did not isolate the direct parent over the workspace color.");
        var names = pathPanel.Controls.OfType<Button>().Where(button => button.Visible).Select(button => button.Text).ToArray();
        AssertTimeline(ReferenceEquals(timeline.Context, leaf)
            && names.SequenceEqual(new[] { scene.Name, $"› {parent.Name}", $"› {child.Name}", $"› {leaf.Name}" }),
            "Recursive editing did not show the complete ordered scene-to-leaf breadcrumb.");
        var select = RequireMethod(typeof(MainForm), "SetSelection", [typeof(DrawingElementHit), typeof(bool)]);
        void PickPart(PointF world, int index, DrawingElementKind kind)
        {
            var hit = MainForm.HitTestSelectionArrow(leaf.Scene, world, stage.Frame, 1);
            select.Invoke(form, [hit, false]);
            AssertTimeline(hit.IsValid && hit.Key.ObjectIndex == index && hit.Key.Kind == kind
                && stage.SelectedElement.Key == hit.Key && stage.SelectedObjects.SequenceEqual(new[] { index })
                && stage.ImportedComponentSelectionBoxes().Count == 0 && leaf.Scene.GetImportedComponent(index) == 7,
                $"Selecting an imported {kind} inside a nested symbol grouped or lost the editable part.");
        }
        PickPart(PointF.Empty, fill, DrawingElementKind.Fill);
        PickPart(new PointF(0, 400), stroke, DrawingElementKind.Stroke);
        RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]).Invoke(form, [fill, false]);
        AssertTimeline(stage.SelectedObjects.SequenceEqual(new[] { fill }),
            "Selecting a local path expanded to its imported siblings.");
        object?[] escapeArguments = [default(Message), Keys.Escape];
        AssertTimeline(command.Invoke(form, escapeArguments) is true
            && ReferenceEquals(timeline.Context, child) && ReferenceEquals(stage.SymbolEditingReference, childReference)
            && stage.Frame == childFrame && stage.CaptureViewState() == childView
            && Equals(RequireField(typeof(MainForm), "_selectedSceneInstanceId").GetValue(form), hand!.Id),
            "Esc did not restore exactly one parent level, reference, frame, view and placement selection.");
        DoubleClickOrigin();
        pathPanel.Controls.OfType<Button>().Single(button => button.Text == $"› {parent.Name}").PerformClick();
        AssertTimeline(ReferenceEquals(timeline.Context, parent) && ReferenceEquals(stage.SymbolEditingReference, parentReference)
            && stage.Frame == parentFrame && stage.CaptureViewState() == parentView
            && Equals(RequireField(typeof(MainForm), "_selectedSceneInstanceId").GetValue(form), arm.Id),
            "Ancestor breadcrumb did not return directly to the requested parent context.");
        DoubleClickOrigin();
        DoubleClickOrigin();
        var sceneButton = (Button)RequireField(typeof(MainForm), "_symbolEditingReturnButton").GetValue(form)!;
        sceneButton.PerformClick();
        AssertTimeline(ReferenceEquals(timeline.Context, scene) && stage.SymbolEditingReference is null
            && stage.Frame == sceneFrame && stage.CaptureViewState() == sceneView && !pathPanel.AutoScroll,
            "Scene breadcrumb did not exit all recursive editing levels and restore the scene.");
        begin.Invoke(form, [new SceneCompositionObjectOwner(root.Id, parent.Id, root.Id)]);
        DoubleClickOrigin();
        DoubleClickOrigin();
        tabs.SelectedView = WorkspaceView.BasicDrawing;
        AssertTimeline(stage.SymbolEditingReference is null && parentExit.Invoke(form, null) is false,
            "Workspace switch retained a recursive editing session or reference.");
        RequireField(typeof(MainForm), "_projectDirty").SetValue(form, false);
        form.Hide();
        Console.WriteLine("recursive_symbol_editing=ok,complete_breadcrumb=ok,parent_escape=ok,ancestor_return=ok,recursive_cleanup=ok");

        static bool ContainsColor(Bitmap bitmap, Color color)
        {
            for (var y = 0; y < bitmap.Height; y += 3)
                for (var x = 0; x < bitmap.Width; x += 3)
                    if (bitmap.GetPixel(x, y).ToArgb() == color.ToArgb()) return true;
            return false;
        }
    }

    private static void RunReferenceCameraRightLookPointerRegression()
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000),
            Size = new Size(1280, 800)
        };
        ConfigureExperimental3DForRegression(form);
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var workspace = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var dimension = (Button)RequireField(typeof(MainForm), "_sceneDimensionButton").GetValue(form)!;
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var menu = (AnimatedContextMenuStrip)RequireField(typeof(MainForm), "_scene3DContextMenu").GetValue(form)!;
        var dirty = RequireField(typeof(MainForm), "_projectDirty");
        var undo = RequireField(typeof(MainForm), "_sceneTimelineUndoStack").GetValue(form)!;
        var rightLookSession = RequireProperty(typeof(MainForm), "ReferenceCameraRightLookSessionActive");
        var command = RequireMethod(typeof(MainForm), "ProcessCmdKey");
        var formClosing = RequireMethod(typeof(MainForm), "OnFormClosing");
        var stageMouseMove = RequireMethod(
            typeof(Control),
            "OnMouseMove",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var menuOpenings = 0;
        menu.Opening += (_, _) => menuOpenings++;
        const uint WM_MOUSEMOVE = 0x0200;
        const uint WM_LBUTTONDOWN = 0x0201;
        const uint WM_LBUTTONUP = 0x0202;
        const uint WM_RBUTTONDOWN = 0x0204;
        const uint WM_RBUTTONUP = 0x0205;
        form.Show();
        Application.DoEvents();
        workspace.SelectedView = WorkspaceView.SceneEditor;
        if (stage.ReferenceDimension != SceneDimension.ThreeD) dimension.PerformClick();
        project.Scenes[0].Camera.Projection = CameraProjection.Perspective;
        stage.ConfigureReferenceView(project.Scenes[0], SceneDimension.ThreeD);
        stage.ResetReferenceCameraView();
        stage.SetReferenceCameraOrientation(0, 0);
        stage.Focus();
        Application.DoEvents();
        dirty.SetValue(form, false);
        var undoBefore = UndoCount();
        var start = new Point(stage.Width / 2, stage.Height / 2);
        var target = new Point(start.X + 80, start.Y - 35);
        var initialView = stage.CaptureViewState();
        var initialEye = Eye();

        if (!form.BeginReferenceCameraKeyboardNavigation(Keys.Up))
            throw new InvalidOperationException("The right-look fixture could not prepare keyboard handoff.");
        SendMouse(WM_RBUTTONDOWN, start, MouseButtons.Right);
        if (!stage.Capture || menuOpenings != 0 || stage.CaptureViewState() != initialView
            || form.ReferenceCameraKeyboardNavigationActive)
            throw new InvalidOperationException("Right press did not defer its menu without moving the camera.");
        SendMouse(WM_MOUSEMOVE, new Point(start.X + 1, start.Y), MouseButtons.Right);
        SendMouse(WM_MOUSEMOVE, target, MouseButtons.Right);
        if (stage.CaptureViewState() == initialView
            || Math.Abs(stage.ReferenceYaw - 0.8f) > 0.0001f
            || System.Numerics.Vector3.Distance(initialEye, Eye()) > 0.05f
            || !stage.Reference3DOpticalInteractionPreviewActive)
            throw new InvalidOperationException("Right drag did not look around the fixed camera position.");
        var beforeWheel = stage.CaptureViewState();
        RequireMethod(typeof(Control), "OnMouseWheel").Invoke(
            stage, [new MouseEventArgs(MouseButtons.None, 0, target.X, target.Y, 120)]);
        if (stage.CaptureViewState() != beforeWheel
            || form.BeginReferenceCameraKeyboardNavigation(Keys.Up))
            throw new InvalidOperationException("Wheel or keyboard navigation moved the eye during right-look navigation.");
        var beforeRelease = stage.CaptureViewState();
        SendMouse(WM_RBUTTONUP, new Point(target.X + 12, target.Y));
        if (stage.Capture || stage.Reference3DOpticalInteractionPreviewActive
            || stage.CaptureViewState() == beforeRelease || menuOpenings != 0
            || System.Numerics.Vector3.Distance(initialEye, Eye()) > 0.05f)
            throw new InvalidOperationException("Right release lost its final look sample or opened a drag menu.");

        var eyeAfterRelease = Eye();
        SendMouse(WM_RBUTTONDOWN, start, MouseButtons.Right);
        SendMouse(WM_MOUSEMOVE, target, MouseButtons.Right);
        if (!stage.Capture || !stage.Reference3DOpticalInteractionPreviewActive)
            throw new InvalidOperationException("The second-button fixture could not start a right-look gesture.");
        SendMouse(WM_LBUTTONDOWN, target, MouseButtons.Left | MouseButtons.Right);
        SendMouse(WM_LBUTTONUP, target, MouseButtons.Right);
        if (stage.Capture || stage.Reference3DOpticalInteractionPreviewActive
            || rightLookSession.GetValue(form) is true
            || menuOpenings != 0
            || System.Numerics.Vector3.Distance(eyeAfterRelease, Eye()) > 0.05f)
        {
            throw new InvalidOperationException(
                "A second mouse button did not cleanly end right-button look navigation without moving the eye.");
        }
        SendMouse(WM_RBUTTONUP, target);
        if (stage.Capture || stage.Reference3DOpticalInteractionPreviewActive
            || rightLookSession.GetValue(form) is true || menuOpenings != 0)
        {
            throw new InvalidOperationException("A right release after second-button cleanup opened a drag menu.");
        }

        var beforeClick = stage.CaptureViewState();
        var hiddenLocation = form.Location;
        var workingArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        form.Location = new Point(
            workingArea.Left + Math.Max(0, (workingArea.Width - form.Width) / 2),
            workingArea.Top + Math.Max(0, (workingArea.Height - form.Height) / 2));
        form.BringToFront();
        Application.DoEvents();
        SendMouse(WM_RBUTTONDOWN, start, MouseButtons.Right);
        SendMouse(WM_RBUTTONUP, start);
        if (menuOpenings != 1 || !menu.Visible || stage.Capture || stage.CaptureViewState() != beforeClick)
            throw new InvalidOperationException("A stationary right click did not show the 3D context menu.");
        menu.Close(ToolStripDropDownCloseReason.AppClicked);
        Application.DoEvents();
        if (menu.Visible)
            throw new InvalidOperationException("The right-look fixture could not close its visible context menu.");
        form.Location = hiddenLocation;
        Application.DoEvents();
        stage.Focus();

        SendMouse(WM_RBUTTONDOWN, start, MouseButtons.Right);
        stage.Capture = false;
        SendMouse(WM_RBUTTONUP, start);
        if (menuOpenings != 1)
            throw new InvalidOperationException("Losing capture on a pending right click opened a delayed menu.");

        AssertCleanup("capture loss", () => stage.Capture = false);
        AssertCleanup("Escape", () =>
        {
            object[] args = [Message.Create(form.Handle, 0x0100, IntPtr.Zero, IntPtr.Zero), Keys.Escape];
            if (command.Invoke(form, args) is not true)
                throw new InvalidOperationException("Escape did not handle an active right-look gesture.");
        });
        AssertCleanup("frame change", () =>
            RequireMethod(typeof(MainForm), "FinishPointerInteractionForFrameChange").Invoke(form, null));
        AssertCleanup("context change", () =>
            RequireMethod(typeof(MainForm), "FinishPointerInteractionForContextChange").Invoke(form, null));
        AssertCleanup("view shortcut", () =>
        {
            object[] args = [Message.Create(form.Handle, 0x0100, IntPtr.Zero, IntPtr.Zero), Keys.NumPad1];
            command.Invoke(form, args);
            stage.CompleteReferenceCameraTransition();
        });
        if (dirty.GetValue(form) is not false)
            throw new InvalidOperationException("Right-look navigation unexpectedly marked the project dirty before close.");
        FormClosingEventHandler cancelClosing = (_, e) => e.Cancel = true;
        form.FormClosing += cancelClosing;
        try
        {
            SendMouse(WM_RBUTTONDOWN, start, MouseButtons.Right);
            SendMouse(WM_MOUSEMOVE, target, MouseButtons.Right);
            if (rightLookSession.GetValue(form) is not true
                || !stage.Capture
                || !stage.Reference3DOpticalInteractionPreviewActive)
            {
                throw new InvalidOperationException("The close-cancellation fixture could not start a right-look gesture.");
            }

            var closeArgs = new FormClosingEventArgs(CloseReason.UserClosing, cancel: false);
            formClosing.Invoke(form, [closeArgs]);
            if (!closeArgs.Cancel
                || rightLookSession.GetValue(form) is not false
                || stage.Capture
                || stage.Reference3DOpticalInteractionPreviewActive)
            {
                throw new InvalidOperationException(
                    "Canceling FormClosing did not clear the right-look session, capture, or optical preview.");
            }
        }
        finally
        {
            form.FormClosing -= cancelClosing;
        }
        AssertCleanup("deactivation", () =>
            RequireMethod(typeof(Form), "OnDeactivate").Invoke(form, [EventArgs.Empty]));
        AssertCleanup("focus loss", () => dimension.Focus());
        if (UndoCount() != undoBefore || dirty.GetValue(form) is not false)
            throw new InvalidOperationException("Right-look navigation modified project history or dirty state.");

        SendMouse(WM_RBUTTONDOWN, start, MouseButtons.Right);
        SendMouse(WM_MOUSEMOVE, target, MouseButtons.Right);
        workspace.SelectedView = WorkspaceView.BasicDrawing;
        if (stage.Capture || stage.Reference3DOpticalInteractionPreviewActive || menuOpenings != 1)
            throw new InvalidOperationException("Leaving Scene Building retained a right-look pointer session.");
        Console.WriteLine("reference_camera_right_look_pointer=ok");

        int UndoCount() => (int)undo.GetType().GetProperty("Count")!.GetValue(undo)!;

        System.Numerics.Vector3 Eye()
        {
            if (!stage.TryGetReferenceRay(start, out var ray))
                throw new InvalidOperationException("The right-look fixture could not resolve a camera ray.");
            return ray.Origin;
        }

        void SendMouse(uint message, Point point, MouseButtons heldButtons = MouseButtons.None)
        {
            if (message == WM_MOUSEMOVE)
            {
                // WinForms may derive WM_MOUSEMOVE button state from thread input rather than
                // synthetic wParam flags. Keep down/up on the real Stage HWND, but provide the
                // held-button event state explicitly so this fixture does not depend on the
                // user's physical mouse state.
                stageMouseMove.Invoke(stage, [new MouseEventArgs(heldButtons, 0, point.X, point.Y, 0)]);
                return;
            }
            var wParam = 0;
            if ((heldButtons & MouseButtons.Left) != 0) wParam |= 0x0001;
            if ((heldButtons & MouseButtons.Right) != 0) wParam |= 0x0002;
            var coordinates = (point.X & 0xffff) | ((point.Y & 0xffff) << 16);
            SendLassoMouseMessage(stage.Handle, message, (nint)wParam, coordinates);
        }

        void AssertCleanup(string reason, Action finish)
        {
            SendMouse(WM_RBUTTONDOWN, start, MouseButtons.Right);
            SendMouse(WM_MOUSEMOVE, target, MouseButtons.Right);
            if (!stage.Capture) throw new InvalidOperationException($"{reason} could not start a right-look gesture.");
            finish();
            if (stage.Capture || stage.Reference3DOpticalInteractionPreviewActive || menuOpenings != 1)
                throw new InvalidOperationException($"{reason} did not end right-look navigation without a menu.");
            var finishedView = stage.CaptureViewState();
            SendMouse(WM_MOUSEMOVE, new Point(target.X + 25, target.Y), MouseButtons.Right);
            SendMouse(WM_RBUTTONUP, target);
            if (stage.CaptureViewState() != finishedView || menuOpenings != 1)
                throw new InvalidOperationException($"{reason} left a pending right-look gesture after cleanup.");
        }
    }

    private static void RunSpatialTransformMathRegression()
    {
        static InstanceFrameState State(float x, float y, float z) => new(
            true,
            0,
            0,
            0,
            x,
            y,
            z,
            0,
            0,
            1,
            1,
            1,
            30m,
            DrawingObjectPlaybackMode.PlayOnce,
            0);

        var precisionRaw = 0f;
        var precisionEffective = 0f;
        var fullDelta = MainForm.ApplySpatialPrecisionDelta(
            ref precisionRaw,
            ref precisionEffective,
            100f,
            precision: false);
        var fineDelta = MainForm.ApplySpatialPrecisionDelta(
            ref precisionRaw,
            ref precisionEffective,
            110f,
            precision: true);
        var resumedDelta = MainForm.ApplySpatialPrecisionDelta(
            ref precisionRaw,
            ref precisionEffective,
            120f,
            precision: false);
        var finePathReturnedDelta = MainForm.ApplySpatialPrecisionDelta(
            ref precisionRaw,
            ref precisionEffective,
            0f,
            precision: false);
        var nonFineRaw = 0f;
        var nonFineEffective = 0f;
        MainForm.ApplySpatialPrecisionDelta(
            ref nonFineRaw,
            ref nonFineEffective,
            100f,
            precision: false);
        var nonFineReturnedDelta = MainForm.ApplySpatialPrecisionDelta(
            ref nonFineRaw,
            ref nonFineEffective,
            0f,
            precision: false);
        var scaleRaw = 1f;
        var scaleEffective = 1f;
        var scaleFull = MainForm.ApplySpatialPrecisionDelta(
            ref scaleRaw,
            ref scaleEffective,
            1.5f,
            precision: false);
        var scaleReturned = MainForm.ApplySpatialPrecisionDelta(
            ref scaleRaw,
            ref scaleEffective,
            1f,
            precision: false);
        var moveRaw = System.Numerics.Vector3.Zero;
        var moveEffective = System.Numerics.Vector3.Zero;
        var moveFine = MainForm.ApplySpatialPrecisionDelta(
            ref moveRaw,
            ref moveEffective,
            new System.Numerics.Vector3(50, -20, 8),
            precision: true);
        var largeRaw = System.Numerics.Vector3.Zero;
        var largeEffective = System.Numerics.Vector3.Zero;
        foreach (var value in new[] { 1_000_000f, 0.01f, 0f })
        {
            MainForm.ApplySpatialPrecisionDelta(
                ref largeRaw,
                ref largeEffective,
                new System.Numerics.Vector3(value),
                precision: false);
        }
        if (Math.Abs(fullDelta - 100f) > 0.0001f
            || Math.Abs(fineDelta - 101f) > 0.0001f
            || Math.Abs(resumedDelta - 111f) > 0.0001f
            || Math.Abs(finePathReturnedDelta + 9f) > 0.0001f
            || Math.Abs(nonFineReturnedDelta) > 0.0001f
            || Math.Abs(scaleFull - 1.5f) > 0.0001f
            || Math.Abs(scaleReturned - 1f) > 0.0001f
            || largeEffective != System.Numerics.Vector3.Zero
            || System.Numerics.Vector3.Distance(
                moveFine,
                new System.Numerics.Vector3(5, -2, 0.8f)) > 0.0001f)
        {
            throw new InvalidOperationException(
                "Spatial Shift precision did not apply 10% to each incremental delta or return a non-fine drag to zero.");
        }
        Console.WriteLine("scene_3d_transform_precision_incremental=ok");

        static void AssertRotationEquivalent(
            System.Numerics.Matrix4x4 expected,
            System.Numerics.Matrix4x4 actual,
            string checkpoint)
        {
            foreach (var axis in new[]
                     {
                         System.Numerics.Vector3.UnitX,
                         System.Numerics.Vector3.UnitY,
                         System.Numerics.Vector3.UnitZ
                     })
            {
                var left = System.Numerics.Vector3.TransformNormal(axis, expected);
                var right = System.Numerics.Vector3.TransformNormal(axis, actual);
                if (System.Numerics.Vector3.Distance(left, right) > 0.0006f)
                {
                    throw new InvalidOperationException(
                        $"Spatial rotation {checkpoint} changed orientation during Euler decomposition.");
                }
            }
        }

        static float DistanceToSegment(PointF point, PointF start, PointF end)
        {
            var dx = end.X - start.X;
            var dy = end.Y - start.Y;
            var lengthSquared = dx * dx + dy * dy;
            if (lengthSquared <= 0.000001f)
            {
                return MathF.Sqrt(
                    (point.X - start.X) * (point.X - start.X)
                    + (point.Y - start.Y) * (point.Y - start.Y));
            }
            var amount = Math.Clamp(
                ((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared,
                0f,
                1f);
            var distanceX = point.X - (start.X + dx * amount);
            var distanceY = point.Y - (start.Y + dy * amount);
            return MathF.Sqrt(distanceX * distanceX + distanceY * distanceY);
        }

        static float DistanceToRing(PointF point, IReadOnlyList<PointF> ring)
        {
            var minimum = float.MaxValue;
            for (var index = 0; index < ring.Count; index++)
            {
                minimum = Math.Min(
                    minimum,
                    DistanceToSegment(point, ring[index], ring[(index + 1) % ring.Count]));
            }
            return minimum;
        }

        static float PointDistance(PointF first, PointF second)
        {
            var dx = first.X - second.X;
            var dy = first.Y - second.Y;
            return MathF.Sqrt(dx * dx + dy * dy);
        }

        var floatingSpringPosition = 1f;
        var floatingSpringVelocity = 0f;
        var floatingSpringOvershot = false;
        var floatingSpringSettled = false;
        for (var step = 0; step < 240 && !floatingSpringSettled; step++)
        {
            floatingSpringSettled = SpatialTransformPanel.StepFloatingSpring(
                ref floatingSpringPosition,
                ref floatingSpringVelocity,
                target: 0f,
                deltaSeconds: 1f / 60f);
            floatingSpringOvershot |= floatingSpringPosition < 0;
        }
        if (!floatingSpringSettled
            || !floatingSpringOvershot
            || floatingSpringPosition != 0
            || floatingSpringVelocity != 0)
        {
            throw new InvalidOperationException(
                "The Transform floating-panel spring did not overshoot elastically and settle exactly.");
        }

        var basisState = State(37, -54, 123);
        var localBasis = SpatialTransformMath.CreateBasis(basisState);
        if (!localBasis.IsValid
            || Math.Abs(System.Numerics.Vector3.Dot(
                System.Numerics.Vector3.Cross(localBasis.X, localBasis.Y),
                localBasis.Z) - 1f) > 0.001f
            || localBasis == SpatialGizmoBasis.Identity)
        {
            throw new InvalidOperationException("Spatial local coordinates did not produce a finite right-handed basis.");
        }

        var pivotState = State(19, -27, 41) with
        {
            X = 240,
            Y = -130,
            Z = 70,
            ScaleX = 1.5f,
            ScaleY = 0.75f,
            ScaleZ = 2,
            RotationPivot = new System.Numerics.Vector3(32, -18, 7),
            ScalePivot = new System.Numerics.Vector3(-14, 26, -5)
        };
        var rotationLocalDelta = new System.Numerics.Vector3(12, -8, 4);
        var rotationWorldDelta = System.Numerics.Vector3.TransformNormal(
            rotationLocalDelta,
            SpatialTransformMath.CreateRotation(pivotState));
        var rotationPivotStart = DrawingObjectInstanceDefinition.RotationPivotScenePosition(pivotState);
        if (!MainForm.TryMoveSpatialPivot(
                pivotState,
                SpatialPivotKind.Rotation,
                rotationWorldDelta,
                out var movedRotationPivot)
            || System.Numerics.Vector3.Distance(
                DrawingObjectInstanceDefinition.RotationPivotScenePosition(movedRotationPivot),
                rotationPivotStart + rotationWorldDelta) > 0.01f
            || !CompositionRegressionMatricesNear(
                DrawingObjectInstanceDefinition.CreateSpatialTransform(movedRotationPivot),
                DrawingObjectInstanceDefinition.CreateSpatialTransform(pivotState)))
        {
            throw new InvalidOperationException(
                "Moving the rotation pivot did not preserve the instance transform or follow the requested world delta.");
        }

        var zeroThicknessPivotState = pivotState with { ScaleZ = 0 };
        var scaleLocalDelta = new System.Numerics.Vector3(9, -6, 0);
        var invertibleScaleMapping = DrawingObjectInstanceDefinition.CreateSpatialLinearTransform(
            zeroThicknessPivotState with { ScaleZ = 1 });
        var scaleWorldDelta = System.Numerics.Vector3.TransformNormal(scaleLocalDelta, invertibleScaleMapping);
        if (!MainForm.TryMoveSpatialPivot(
                zeroThicknessPivotState,
                SpatialPivotKind.Scale,
                scaleWorldDelta,
                out var movedScalePivot)
            || movedScalePivot.ScalePivot.Z != zeroThicknessPivotState.ScalePivot.Z
            || movedScalePivot.ScalePivot == zeroThicknessPivotState.ScalePivot
            || !CompositionRegressionMatricesNear(
                DrawingObjectInstanceDefinition.CreateSpatialTransform(movedScalePivot),
                DrawingObjectInstanceDefinition.CreateSpatialTransform(zeroThicknessPivotState)))
        {
            throw new InvalidOperationException(
                "Moving a zero-thickness scale pivot did not preserve the transform or isolate its singular Z component.");
        }

        foreach (var singularState in new[]
                 {
                     State(89.999f, 28, -41),
                     State(90, 28, -41),
                     State(-89.999f, -67, 32),
                     State(-90, -67, 32)
                 })
        {
            var expected = SpatialTransformMath.CreateRotation(singularState);
            if (!SpatialTransformMath.TryDecomposeRotation(
                    expected,
                    new System.Numerics.Vector3(
                        singularState.RotationX,
                        singularState.RotationY,
                        singularState.RotationZ),
                    out var euler))
            {
                throw new InvalidOperationException("Spatial rotation could not decompose a gimbal singularity.");
            }
            AssertRotationEquivalent(
                expected,
                SpatialTransformMath.CreateRotation(euler.X, euler.Y, euler.Z),
                $"singularity {singularState.RotationX:0.###}");
        }

        var reference = new System.Numerics.Vector3(89.999f, 15, -22);
        var accumulated = SpatialTransformMath.CreateRotation(reference.X, reference.Y, reference.Z);
        var worldRotations = new[]
        {
            (System.Numerics.Vector3.UnitY, 0.37f),
            (System.Numerics.Vector3.UnitZ, -0.81f),
            (System.Numerics.Vector3.UnitX, 1.14f),
            (System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(1, 1, 0)), 0.29f)
        };
        foreach (var (axis, radians) in worldRotations)
        {
            accumulated *= System.Numerics.Matrix4x4.CreateFromAxisAngle(axis, radians);
            if (!SpatialTransformMath.TryDecomposeRotation(accumulated, reference, out reference))
            {
                throw new InvalidOperationException("Spatial mixed-axis rotation could not be decomposed continuously.");
            }
            AssertRotationEquivalent(
                accumulated,
                SpatialTransformMath.CreateRotation(reference.X, reference.Y, reference.Z),
                "mixed-axis sequence");
        }

        var springPosition = 0f;
        var springVelocity = 0f;
        var springOvershot = false;
        var springSettled = false;
        for (var step = 0; step < 240; step++)
        {
            springSettled = StageControl.StepSpatialTransformGizmoSpring(
                ref springPosition,
                ref springVelocity,
                1f,
                1f / 60f);
            springOvershot |= springPosition > 1f;
            if (springSettled) break;
        }
        if (!springSettled
            || !springOvershot
            || springPosition != 1f
            || springVelocity != 0f)
        {
            throw new InvalidOperationException(
                "The spatial gizmo spring did not overshoot and settle exactly at its target.");
        }

        var scene = new VectorScene();
        scene.CreateEmpty();
        using var stage = new StageControl(scene)
        {
            Size = new Size(960, 640),
            BackColor = Color.FromArgb(24, 28, 30),
            WorldGridOpacity = 0
        };
        var definition = new SceneDefinition { Dimension = SceneDimension.ThreeD };
        stage.ConfigureReferenceView(definition, SceneDimension.ThreeD);
        stage.ResetReferenceCameraView();
        stage.SetSpatialTransformGizmo(
            System.Numerics.Vector3.Zero,
            SpatialTransformMode.Rotate,
            basis: localBasis);
        if (!stage.TryGetSpatialGizmoScreenGeometry(out var geometry)
            || geometry.Basis != localBasis)
        {
            throw new InvalidOperationException("Spatial gizmo geometry did not retain the shared local basis.");
        }

        for (var axisIndex = 0; axisIndex < geometry.Rings.Length; axisIndex++)
        {
            var ring = geometry.Rings[axisIndex];
            var bestPoint = PointF.Empty;
            var bestSeparation = float.NegativeInfinity;
            foreach (var point in ring)
            {
                var separation = float.MaxValue;
                for (var other = 0; other < geometry.Rings.Length; other++)
                {
                    if (other == axisIndex) continue;
                    separation = Math.Min(separation, DistanceToRing(point, geometry.Rings[other]));
                }
                if (separation <= bestSeparation) continue;
                bestSeparation = separation;
                bestPoint = point;
            }
            if (bestSeparation > 3f
                && stage.HitTestSpatialTransformGizmo(Point.Round(bestPoint)).Axis
                    != (SpatialTransformAxis)(axisIndex + 1))
            {
                throw new InvalidOperationException("Spatial rotation-ring hit testing did not choose the nearest ring.");
            }
        }

        var drawGdi = RequireMethod(
            typeof(StageControl),
            "DrawGdi",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        using var normalGizmo = new Bitmap(stage.Width, stage.Height);
        using (var graphics = Graphics.FromImage(normalGizmo)) drawGdi.Invoke(stage, [graphics]);

        var hover = new SpatialTransformHandleHit(SpatialTransformMode.Rotate, SpatialTransformAxis.X);
        stage.SetSpatialTransformHover(hover);
        using var hoveredGizmo = new Bitmap(stage.Width, stage.Height);
        using (var graphics = Graphics.FromImage(hoveredGizmo)) drawGdi.Invoke(stage, [graphics]);
        var amberPixels = 0;
        for (var y = 0; y < hoveredGizmo.Height; y++)
        {
            for (var x = 0; x < hoveredGizmo.Width; x++)
            {
                var before = normalGizmo.GetPixel(x, y);
                var after = hoveredGizmo.GetPixel(x, y);
                if (after.R >= 225
                    && after.G is >= 135 and <= 225
                    && after.B <= 115
                    && Math.Abs(after.R - before.R)
                        + Math.Abs(after.G - before.G)
                        + Math.Abs(after.B - before.B) >= 35)
                {
                    amberPixels++;
                }
            }
        }
        if (amberPixels < 4)
        {
            throw new InvalidOperationException("Spatial gizmo hover did not produce a visible GDI amber halo.");
        }

        var active = new SpatialTransformHandleHit(SpatialTransformMode.Rotate, SpatialTransformAxis.Y);
        stage.SetSpatialTransformActive(active);
        if (stage.SpatialTransformHighlightedHandle != active)
        {
            throw new InvalidOperationException("Spatial active-handle highlight did not override hover.");
        }
        stage.SetSpatialTransformActive(SpatialTransformHandleHit.None);
        if (stage.SpatialTransformHighlightedHandle != hover)
        {
            throw new InvalidOperationException("Spatial hover highlight did not resume after active drag.");
        }
        stage.ClearSpatialTransformGizmo();
        if (stage.SpatialTransformHighlightedHandle.IsValid
            || stage.SpatialTransformHoveredHandle.IsValid
            || stage.SpatialTransformActiveHandle.IsValid
            || !MainForm.BlocksModelCommandDuringPointerInteraction(Keys.F)
            || !ShortcutProfiles.HasContextualFixedShortcutConflict(Keys.F))
        {
            throw new InvalidOperationException("Spatial handle or F-focus shortcut lifecycle did not clear deterministically.");
        }

        var motionGeneration = stage.SpatialTransformGizmoMotionGeneration;
        stage.SetSpatialTransformGizmo(
            System.Numerics.Vector3.Zero,
            SpatialTransformMode.Move,
            basis: localBasis,
            motion: SpatialGizmoMotion.Animated);
        if (stage.SpatialTransformGizmoMotionGeneration <= motionGeneration
            || !stage.SpatialTransformGizmoVisible
            || !stage.SpatialTransformGizmoPresented
            || !stage.TryGetSpatialGizmoScreenGeometry(out var canonicalMotionGeometry))
        {
            throw new InvalidOperationException("The animated spatial gizmo did not establish its logical presentation state.");
        }

        if (UiMotion.AnimationsEnabled)
        {
            if (!stage.SpatialTransformGizmoMotionActive
                || stage.SpatialTransformGizmoMotionPosition != 0
                || !stage.TryGetSpatialGizmoRenderGeometry(
                    out var initialRenderGeometry,
                    out var initialOpacity,
                    out var initialScale)
                || initialOpacity != 0
                || initialScale >= 1
                || PointDistance(initialRenderGeometry.Origin, initialRenderGeometry.Endpoints[0])
                    >= PointDistance(canonicalMotionGeometry.Origin, canonicalMotionGeometry.Endpoints[0])
                || !stage.HitTestSpatialTransformGizmo(
                    Point.Round(initialRenderGeometry.Endpoints[0])).IsValid)
            {
                throw new InvalidOperationException("The spatial gizmo entry motion did not start from its compact hidden pose.");
            }

            stage.AdvanceSpatialTransformGizmoMotion(32);
            if (!stage.TryGetSpatialGizmoRenderGeometry(
                    out _,
                    out var partialOpacity,
                    out var partialScale)
                || partialOpacity is <= 0 or >= 1
                || partialScale is <= 0.68f or >= 1f)
            {
                throw new InvalidOperationException("The spatial gizmo entry motion did not expose a visible intermediate pose.");
            }

            using var animatedGizmo = new Bitmap(stage.Width, stage.Height);
            using (var graphics = Graphics.FromImage(animatedGizmo)) drawGdi.Invoke(stage, [graphics]);
            var animatedPixels = 0;
            for (var y = 0; y < animatedGizmo.Height && animatedPixels < 4; y++)
            {
                for (var x = 0; x < animatedGizmo.Width && animatedPixels < 4; x++)
                {
                    if (animatedGizmo.GetPixel(x, y).ToArgb() != stage.BackColor.ToArgb()) animatedPixels++;
                }
            }
            if (animatedPixels < 4)
            {
                throw new InvalidOperationException("The animated spatial gizmo produced a blank GDI presentation.");
            }

            var entryPosition = stage.SpatialTransformGizmoMotionPosition;
            var entryGeneration = stage.SpatialTransformGizmoMotionGeneration;
            stage.SetSpatialTransformGizmo(
                new System.Numerics.Vector3(25, -10, 5),
                SpatialTransformMode.Scale,
                basis: localBasis,
                motion: SpatialGizmoMotion.Animated);
            if (stage.SpatialTransformGizmoMotionPosition != entryPosition
                || stage.SpatialTransformGizmoMotionGeneration != entryGeneration)
            {
                throw new InvalidOperationException("Updating spatial gizmo geometry restarted its entry motion.");
            }

            stage.CompleteSpatialTransformGizmoMotion();
            if (stage.SpatialTransformGizmoMotionActive
                || stage.SpatialTransformGizmoMotionPosition != 1
                || stage.SpatialTransformGizmoRenderScale != 1
                || stage.SpatialTransformGizmoRenderOpacity != 1)
            {
                throw new InvalidOperationException("The spatial gizmo did not settle at its exact final render pose.");
            }

            stage.ClearSpatialTransformGizmo(SpatialGizmoMotion.Animated);
            if (stage.SpatialTransformGizmoVisible
                || !stage.SpatialTransformGizmoPresented
                || !stage.SpatialTransformGizmoMotionActive
                || stage.TryGetSpatialGizmoScreenGeometry(out _)
                || stage.HitTestSpatialTransformGizmo(Point.Round(canonicalMotionGeometry.Endpoints[0])).IsValid
                || !stage.TryGetSpatialGizmoRenderGeometry(out _, out _, out _))
            {
                throw new InvalidOperationException(
                    "Spatial gizmo exit motion did not separate interaction state from its render snapshot.");
            }

            stage.AdvanceSpatialTransformGizmoMotion(32);
            var reversingPosition = stage.SpatialTransformGizmoMotionPosition;
            var reversingGeneration = stage.SpatialTransformGizmoMotionGeneration;
            stage.SetSpatialTransformGizmo(
                System.Numerics.Vector3.Zero,
                SpatialTransformMode.Move,
                basis: localBasis,
                motion: SpatialGizmoMotion.Animated);
            if (stage.SpatialTransformGizmoMotionPosition != reversingPosition
                || stage.SpatialTransformGizmoMotionGeneration <= reversingGeneration
                || !stage.SpatialTransformGizmoMotionActive)
            {
                throw new InvalidOperationException("Reversing spatial gizmo exit motion introduced a visual jump.");
            }
            stage.CompleteSpatialTransformGizmoMotion();
        }
        else if (stage.SpatialTransformGizmoMotionActive
            || stage.SpatialTransformGizmoMotionPosition != 1
            || stage.SpatialTransformGizmoRenderScale != 1)
        {
            throw new InvalidOperationException("Reduced-motion spatial gizmo presentation did not settle immediately.");
        }

        stage.ClearSpatialTransformGizmo(SpatialGizmoMotion.Animated);
        stage.CompleteSpatialTransformGizmoMotion();
        if (stage.SpatialTransformGizmoPresented
            || stage.SpatialTransformGizmoMotionActive
            || stage.TryGetSpatialGizmoRenderGeometry(out _, out _, out _))
        {
            throw new InvalidOperationException("The spatial gizmo retained a render snapshot after exit completion.");
        }
    }

    private static DrawingObjectInstanceDefinition RunSpatialTransformKeyboardRegression(
        MainForm form,
        StageControl stage,
        SceneDefinition scene,
        string instanceId)
    {
        var keyboardActiveField = RequireField(typeof(MainForm), "_spatialTransformKeyboardActive");
        var keyboardAxisField = RequireField(typeof(MainForm), "_spatialTransformKeyboardAxis");
        var pointerSessionField = RequireField(typeof(MainForm), "_spatialTransformPointerSession");
        var editSessionField = RequireField(typeof(MainForm), "_spatialTransformEditSession");
        var playingField = RequireField(typeof(MainForm), "_playing");
        var toolField = RequireField(typeof(MainForm), "_tool");
        var undoStackField = RequireField(typeof(MainForm), "_sceneTimelineUndoStack");
        var processCmdKey = RequireMethod(
            typeof(MainForm),
            "ProcessCmdKey",
            [typeof(Message).MakeByRefType(), typeof(Keys)]);
        var setSceneInstanceSelection = RequireMethod(
            typeof(MainForm),
            "SetSceneInstanceSelection",
            [typeof(DrawingObjectInstanceDefinition), typeof(bool)]);
        var clearSelection = RequireMethod(typeof(MainForm), "ClearSelection", [typeof(bool)]);
        var stageMouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var stageMouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var stageMouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");
        var tickLineDragPreview = RequireMethod(typeof(MainForm), "TickLineDragPreview");
        var pendingSpatialTransformScreenField = RequireField(typeof(MainForm), "_pendingSpatialTransformScreen");
        var lineDragPreviewTimerField = RequireField(typeof(MainForm), "_lineDragPreviewTimer");
        var activateTool = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var setSpatialTransformMode = RequireMethod(
            typeof(MainForm),
            "SetSpatialTransformMode",
            [typeof(SpatialTransformMode), typeof(bool)]);
        var setSpatialPivotKind = RequireMethod(
            typeof(MainForm),
            "SetSpatialPivotKind",
            [typeof(SpatialPivotKind), typeof(bool)]);
        var beginSpatialTransformEdit = RequireMethod(typeof(MainForm), "BeginSpatialTransformEdit", [typeof(bool)]);
        var togglePlayback = RequireMethod(typeof(MainForm), "TogglePlayback", Type.EmptyTypes);
        var spatialTransformPanelField = RequireField(typeof(MainForm), "_spatialTransformPanel");
        var rotationPivotModeField = RequireField(typeof(SpatialTransformPanel), "_rotationPivotMode");
        var scalePivotModeField = RequireField(typeof(SpatialTransformPanel), "_scalePivotMode");
        var resetRotationPivotField = RequireField(typeof(SpatialTransformPanel), "_resetRotationPivot");
        var finishFrameInteraction = RequireMethod(
            typeof(MainForm),
            "FinishPointerInteractionForFrameChange",
            Type.EmptyTypes);
        var finishContextInteraction = RequireMethod(
            typeof(MainForm),
            "FinishPointerInteractionForContextChange",
            Type.EmptyTypes);
        var finishLostPointerCapture = RequireMethod(typeof(MainForm), "FinishLostPointerCapture", Type.EmptyTypes);
        var undoLastEdit = RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes);
        var onDeactivate = RequireMethod(
            typeof(Form),
            "OnDeactivate",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        DrawingObjectInstanceDefinition CurrentInstance() => scene.Instances.FirstOrDefault(instance =>
                string.Equals(instance.Id, instanceId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException("Spatial keyboard regression lost its Scene instance.");
        InstanceFrameState CurrentState() => CurrentInstance().EvaluateState(0);
        var lineDragPreviewTimer = lineDragPreviewTimerField.GetValue(form) as System.Windows.Forms.Timer
            ?? throw new InvalidOperationException("Spatial pointer regression lost the shared frame timer.");
        var spatialTransformPanel = spatialTransformPanelField.GetValue(form) as SpatialTransformPanel
            ?? throw new InvalidOperationException("Spatial pivot regression lost the Transform panel.");
        var rotationPivotMode = rotationPivotModeField.GetValue(spatialTransformPanel) as Button
            ?? throw new InvalidOperationException("Spatial pivot regression lost the rotation-pivot button.");
        var scalePivotMode = scalePivotModeField.GetValue(spatialTransformPanel) as Button
            ?? throw new InvalidOperationException("Spatial pivot regression lost the scale-pivot button.");
        var resetRotationPivot = resetRotationPivotField.GetValue(spatialTransformPanel) as Button
            ?? throw new InvalidOperationException("Spatial pivot regression lost the reset button.");
        if (lineDragPreviewTimer.Interval != 16)
        {
            throw new InvalidOperationException("Spatial pointer updates were not limited to the 16 ms frame cadence.");
        }
        int UndoCount()
        {
            var stack = undoStackField.GetValue(form)
                ?? throw new InvalidOperationException("Spatial keyboard regression lost the Scene undo stack.");
            return stack.GetType().GetProperty("Count")?.GetValue(stack) is int count
                ? count
                : throw new InvalidOperationException("Spatial keyboard regression could not read the Scene undo count.");
        }
        bool InvokeKey(Keys keyData)
        {
            object[] arguments =
            [
                Message.Create(form.Handle, 0, IntPtr.Zero, IntPtr.Zero),
                keyData
            ];
            return processCmdKey.Invoke(form, arguments) is true;
        }
        void MovePointer(Point point) => stageMouseMove.Invoke(
            form,
            [stage, new MouseEventArgs(MouseButtons.None, 0, point.X, point.Y, 0)]);
        void QueueDragPointer(Point point) => stageMouseMove.Invoke(
            form,
            [stage, new MouseEventArgs(MouseButtons.Left, 0, point.X, point.Y, 0)]);
        void DragPointer(Point point)
        {
            QueueDragPointer(point);
            tickLineDragPreview.Invoke(form, null);
        }
        void PressPointer(MouseButtons button, Point point) => stageMouseDown.Invoke(
            form,
            [stage, new MouseEventArgs(button, 1, point.X, point.Y, 0)]);
        void ReleasePointer(MouseButtons button, Point point) => stageMouseUp.Invoke(
            form,
            [stage, new MouseEventArgs(button, 1, point.X, point.Y, 0)]);
        void SelectInstance()
        {
            setSceneInstanceSelection.Invoke(form, [CurrentInstance(), false]);
            stage.Select();
            stage.Focus();
            Application.DoEvents();
            stage.CompleteSpatialTransformGizmoMotion();
        }
        void WaitForFloatingMotion(string checkpoint)
        {
            var started = Stopwatch.GetTimestamp();
            while ((spatialTransformPanel.FloatingMotionActive
                    || stage.SpatialTransformGizmoMotionActive)
                && Stopwatch.GetElapsedTime(started).TotalMilliseconds < 2_000)
            {
                Application.DoEvents();
                Thread.Sleep(2);
            }
            Application.DoEvents();
            if (spatialTransformPanel.FloatingMotionActive
                || stage.SpatialTransformGizmoMotionActive)
            {
                throw new InvalidOperationException(
                    $"The Transform panel or gizmo did not settle after {checkpoint}.");
            }
        }
        Point FindEmptyProjectedPointerTarget()
        {
            for (var y = 8; y < stage.Height - 8; y += 8)
            {
                for (var x = 8; x < stage.Width - 8; x += 8)
                {
                    var point = new Point(x, y);
                    if (!stage.TryHitTestProjectedObject(point, 2f, out _)) return point;
                }
            }

            throw new InvalidOperationException(
                "Spatial selection regression could not find an empty Stage point.");
        }
        static bool SameTransform(InstanceFrameState left, InstanceFrameState right)
        {
            const float epsilon = 0.001f;
            return Math.Abs(left.X - right.X) <= epsilon
                && Math.Abs(left.Y - right.Y) <= epsilon
                && Math.Abs(left.Z - right.Z) <= epsilon
                && Math.Abs(left.RotationX - right.RotationX) <= epsilon
                && Math.Abs(left.RotationY - right.RotationY) <= epsilon
                && Math.Abs(left.RotationZ - right.RotationZ) <= epsilon
                && Math.Abs(left.ScaleX - right.ScaleX) <= epsilon
                && Math.Abs(left.ScaleY - right.ScaleY) <= epsilon
                && Math.Abs(left.ScaleZ - right.ScaleZ) <= epsilon
                && System.Numerics.Vector3.Distance(left.RotationPivot, right.RotationPivot) <= epsilon
                && System.Numerics.Vector3.Distance(left.ScalePivot, right.ScalePivot) <= epsilon;
        }
        bool ModalActive() => keyboardActiveField.GetValue(form) is true;
        SpatialTransformAxis ModalAxis() => keyboardAxisField.GetValue(form) is SpatialTransformAxis axis
            ? axis
            : SpatialTransformAxis.None;
        StageControl.SpatialGizmoScreenGeometry GizmoGeometry()
        {
            if (!stage.TryGetSpatialGizmoScreenGeometry(out var geometry))
            {
                throw new InvalidOperationException("Spatial keyboard regression could not resolve gizmo screen geometry.");
            }
            return geometry;
        }
        static Point AxisDragTarget(
            StageControl.SpatialGizmoScreenGeometry geometry,
            SpatialTransformAxis axis)
        {
            var origin = Point.Round(geometry.Origin);
            var endpoint = geometry.Endpoints[(int)axis - 1];
            var dx = endpoint.X - geometry.Origin.X;
            var dy = endpoint.Y - geometry.Origin.Y;
            var length = MathF.Sqrt(dx * dx + dy * dy);
            if (length >= 4f) return Point.Round(endpoint);
            // The pointer session preserves the direction of short projected
            // axes; only an effectively zero projection falls back to up.
            // Moving up for every short axis can instead request negative
            // thickness, which correctly clamps to zero in the product.
            return length > 0.001f
                ? Point.Round(new PointF(geometry.Origin.X + dx / length * 72f,
                    geometry.Origin.Y + dy / length * 72f))
                : new Point(origin.X, origin.Y - 72);
        }
        void BeginMovedPointerGesture()
        {
            SelectInstance();
            var start = CurrentState();
            if (!InvokeKey(Keys.G) || !InvokeKey(Keys.X))
            {
                throw new InvalidOperationException("Spatial keyboard regression could not begin a lifecycle gesture.");
            }
            var geometry = GizmoGeometry();
            MovePointer(Point.Round(geometry.Origin));
            MovePointer(Point.Round(geometry.Endpoints[(int)SpatialTransformAxis.X - 1]));
            if (!ModalActive()
                || pointerSessionField.GetValue(form) is null
                || SameTransform(CurrentState(), start))
            {
                throw new InvalidOperationException("Spatial keyboard regression did not establish a changed lifecycle preview.");
            }
        }

        SelectInstance();
        var selectedState = CurrentState();
        if (!stage.TryProjectScenePosition(
                new System.Numerics.Vector3(selectedState.X, selectedState.Y, selectedState.Z),
                out var projectedInstanceCenter,
                out _)
            || !stage.TryHitTestProjectedObject(Point.Round(projectedInstanceCenter), 2f, out _))
        {
            throw new InvalidOperationException(
                "Spatial selection regression could not hit the selected Scene instance center.");
        }
        var projectedInstancePoint = Point.Round(projectedInstanceCenter);
        var emptyStagePoint = FindEmptyProjectedPointerTarget();
        clearSelection.Invoke(form, [false]);
        activateTool.Invoke(form, [ToolMode.Select]);
        PressPointer(MouseButtons.Left, emptyStagePoint);
        ReleasePointer(MouseButtons.Left, emptyStagePoint);
        Application.DoEvents();
        WaitForFloatingMotion("clearing the 3D selection");
        if (toolField.GetValue(form) is not ToolMode.Select
            || stage.Reference3DSelectedObjects.Count != 0
            || spatialTransformPanel.FloatingVisibilityRequested
            || spatialTransformPanel.Visible
            || spatialTransformPanel.Location != spatialTransformPanel.FloatingTargetLocation
            || stage.SpatialTransformGizmoPresented)
        {
            throw new InvalidOperationException(
                "Clicking empty 3D Stage space switched tools, retained a selection, or left the Transform panel visible.");
        }

        var showMotionGeneration = spatialTransformPanel.FloatingMotionGeneration;
        var gizmoShowMotionGeneration = stage.SpatialTransformGizmoMotionGeneration;
        PressPointer(MouseButtons.Left, projectedInstancePoint);
        ReleasePointer(MouseButtons.Left, projectedInstancePoint);
        Application.DoEvents();
        if (toolField.GetValue(form) is not ToolMode.Transform3D
            || stage.Reference3DSelectedObjects.Count == 0
            || !spatialTransformPanel.FloatingVisibilityRequested
            || !spatialTransformPanel.Visible
            || spatialTransformPanel.FloatingMotionGeneration <= showMotionGeneration
            || (UiMotion.AnimationsEnabled && !spatialTransformPanel.FloatingMotionActive)
            || stage.SpatialTransformGizmoMotionGeneration <= gizmoShowMotionGeneration
            || !stage.SpatialTransformGizmoPresented
            || (UiMotion.AnimationsEnabled && !stage.SpatialTransformGizmoMotionActive)
            || !stage.TryGetSpatialGizmoScreenGeometry(out _)
            || pointerSessionField.GetValue(form) is not null
            || editSessionField.GetValue(form) is not null)
        {
            throw new InvalidOperationException(
                "Selecting a Scene instance in 3D did not activate the idle 3D Transform tool and gizmo.");
        }
        if (UiMotion.AnimationsEnabled)
        {
            var motionRenderPlanBuilds = stage.Reference3DRenderPlanBuildCount;
            stage.AdvanceSpatialTransformGizmoMotion(32);
            stage.Update();
            Application.DoEvents();
            if (!stage.LastFrameUsedDirect2D
                || !stage.GpuAccelerationActive
                || !stage.SpatialTransformGizmoMotionActive
                || stage.Reference3DRenderPlanBuildCount != motionRenderPlanBuilds)
            {
                throw new InvalidOperationException(
                    "The animated spatial gizmo did not render as a Direct2D overlay without rebuilding the 3D plan.");
            }
        }
        WaitForFloatingMotion("selecting a 3D instance");
        if (!spatialTransformPanel.Visible
            || spatialTransformPanel.Location != spatialTransformPanel.FloatingTargetLocation
            || stage.SpatialTransformGizmoMotionActive
            || stage.SpatialTransformGizmoMotionPosition != 1
            || stage.SpatialTransformGizmoRenderScale != 1)
        {
            throw new InvalidOperationException(
                "The Transform floating panel did not finish at its Stage anchor after selection.");
        }

        var hideMotionGeneration = spatialTransformPanel.FloatingMotionGeneration;
        var gizmoHideMotionGeneration = stage.SpatialTransformGizmoMotionGeneration;
        PressPointer(MouseButtons.Left, emptyStagePoint);
        ReleasePointer(MouseButtons.Left, emptyStagePoint);
        // Inspect the transient exit before pumping messages, which can already finish it.
        var gizmoExitPresented = stage.TryGetSpatialGizmoRenderGeometry(
            out var gizmoExitGeometry,
            out _,
            out _);
        if (spatialTransformPanel.FloatingVisibilityRequested
            || spatialTransformPanel.FloatingMotionGeneration <= hideMotionGeneration
            || stage.SpatialTransformGizmoVisible
            || stage.SpatialTransformGizmoMotionGeneration <= gizmoHideMotionGeneration
            || (UiMotion.AnimationsEnabled
                && (!spatialTransformPanel.Visible
                    || !spatialTransformPanel.FloatingMotionActive
                    || !stage.SpatialTransformGizmoPresented
                    || !stage.SpatialTransformGizmoMotionActive
                    || !gizmoExitPresented
                    || stage.HitTestSpatialTransformGizmo(
                        Point.Round(gizmoExitGeometry.Endpoints[0])).IsValid))
            || (!UiMotion.AnimationsEnabled && stage.SpatialTransformGizmoPresented))
        {
            throw new InvalidOperationException(
                "Canceling the 3D selection did not begin the Transform panel exit motion.");
        }
        WaitForFloatingMotion("canceling the selected 3D instance");
        if (spatialTransformPanel.Visible
            || spatialTransformPanel.Location != spatialTransformPanel.FloatingTargetLocation
            || stage.SpatialTransformGizmoPresented
            || stage.TryGetSpatialGizmoRenderGeometry(out _, out _, out _))
        {
            throw new InvalidOperationException(
                "The Transform floating panel did not hide cleanly after selection was canceled.");
        }

        PressPointer(MouseButtons.Left, projectedInstancePoint);
        ReleasePointer(MouseButtons.Left, projectedInstancePoint);
        Application.DoEvents();
        WaitForFloatingMotion("restoring the 3D selection");
        if (!spatialTransformPanel.Visible
            || !spatialTransformPanel.FloatingVisibilityRequested
            || toolField.GetValue(form) is not ToolMode.Transform3D)
        {
            throw new InvalidOperationException(
                "Restoring the 3D selection did not restore the Transform panel and 3D Transform tool.");
        }
        Console.WriteLine("scene_3d_selection_auto_transform=ok");
        Console.WriteLine("scene_3d_transform_panel_motion=ok");
        Console.WriteLine("scene_3d_transform_gizmo_motion=ok");

        if (MainForm.ApplySpatialThicknessDelta(0, 250) <= 0
            || MainForm.ApplySpatialThicknessDelta(0, 0.6f) != 1
            || MainForm.ApplySpatialThicknessDelta(25, -100) != 0
            || MainForm.ApplySpatialThicknessDelta(5_000_000, 100) != 5_000_000)
        {
            throw new InvalidOperationException("Scale Z thickness did not clamp and grow additively in vector units.");
        }

        SelectInstance();
        var focusUndoStart = UndoCount();
        if (!stage.TryGetReference3DFocusPoints(stage.Reference3DSelectedObjects.ToArray(), out var focusPoints)
            || focusPoints.Length == 0
            || !InvokeKey(Keys.F))
        {
            throw new InvalidOperationException("The 3D F shortcut did not focus the selected Scene instance.");
        }
        stage.CompleteReferenceCameraTransition();
        AssertReferenceCameraFocusVisible(stage, focusPoints, "selected-instance F focus");
        if (UndoCount() != focusUndoStart)
        {
            throw new InvalidOperationException("Focusing the 3D camera created a model undo entry.");
        }
        stage.ResetReferenceCameraView(ReferenceCameraMotion.Immediate);

        var savedCursorPosition = Cursor.Position;
        try
        {
            // Keep axis selection in its waiting state until the synthetic Stage move establishes a baseline.
            var stageScreenBounds = stage.RectangleToScreen(stage.ClientRectangle);
            Cursor.Position = Screen.AllScreens.SelectMany(screen => new[]
                {
                    screen.Bounds.Location,
                    new Point(screen.Bounds.Right - 1, screen.Bounds.Bottom - 1)
                })
                .First(point => !stageScreenBounds.Contains(point));
            clearSelection.Invoke(form, [false]);
            stage.Select();
            stage.Focus();
            Application.DoEvents();
            if (!InvokeKey(Keys.G)
                || !InvokeKey(Keys.R)
                || !InvokeKey(Keys.S)
                || ModalActive()
                || pointerSessionField.GetValue(form) is not null
                || editSessionField.GetValue(form) is not null)
            {
                throw new InvalidOperationException(
                    "G/R/S without a selected Scene instance did not remain mode-only shortcuts.");
            }

            SelectInstance();
            var initial = CurrentState();
            var undoStart = UndoCount();
            if (Math.Abs(initial.ScaleZ) > 0.001f
                || !InvokeKey(Keys.G)
                || !ModalActive()
                || ModalAxis() != SpatialTransformAxis.None
                || editSessionField.GetValue(form) is null)
            {
                throw new InvalidOperationException(
                    "G did not enter a zero-thickness 3D transform session that waits for an axis.");
            }

            var modalCamera = stage.CaptureReferenceCameraFrameForPersistence();
            if (!InvokeKey(Keys.Left)
                || stage.CaptureReferenceCameraFrameForPersistence() != modalCamera
                || !SameTransform(CurrentState(), initial))
            {
                throw new InvalidOperationException(
                    "A camera arrow changed the camera or model during an active 3D Transform keyboard session.");
            }

            var waitingEdit = editSessionField.GetValue(form);
            if (!InvokeKey(Keys.G)
                || !ReferenceEquals(waitingEdit, editSessionField.GetValue(form))
                || !InvokeKey(Keys.X)
                || ModalAxis() != SpatialTransformAxis.X)
            {
                throw new InvalidOperationException("Repeated G or the X constraint restarted an idempotent modal session.");
            }

            var moveGeometry = GizmoGeometry();
            MovePointer(Point.Round(moveGeometry.Origin));
            var movePointer = pointerSessionField.GetValue(form);
            if (movePointer is null || !SameTransform(CurrentState(), initial))
            {
                throw new InvalidOperationException(
                    "The first no-button mouse move did not establish an unchanged modal transform baseline: "
                    + $"pointer={movePointer is not null}, modal={ModalActive()}, axis={ModalAxis()}, initial={initial}, actual={CurrentState()}, "
                    + $"navigation={RequireField(typeof(MainForm), "_transientViewNavigationActive").GetValue(form)}, "
                    + $"tablet={RequireField(typeof(MainForm), "_tabletPressurePointerId").GetValue(form)}, cursor={Cursor.Position}, stage={stage.RectangleToScreen(stage.ClientRectangle)}.");
            }
            MovePointer(Point.Round(moveGeometry.Endpoints[(int)SpatialTransformAxis.X - 1]));
            var moved = CurrentState();
            if (Math.Abs(moved.X - initial.X) <= 0.001f
                || UndoCount() != undoStart
                || !InvokeKey(Keys.X)
                || !ReferenceEquals(movePointer, pointerSessionField.GetValue(form)))
            {
                throw new InvalidOperationException(
                    "G X did not update from no-button mouse movement or repeated X restarted the gesture.");
            }
            if (!InvokeKey(Keys.Enter)
                || ModalActive()
                || pointerSessionField.GetValue(form) is not null
                || editSessionField.GetValue(form) is not null
                || UndoCount() != undoStart + 1)
            {
                throw new InvalidOperationException("Enter did not commit the modal transform as exactly one undo edit.");
            }
            if (undoLastEdit.Invoke(form, null) is not true || !SameTransform(CurrentState(), initial))
            {
                throw new InvalidOperationException("Undo did not restore the Enter-committed spatial transform.");
            }

            SelectInstance();
            var axisRestartStart = CurrentState();
            var undoBeforeAxisRestart = UndoCount();
            if (!InvokeKey(Keys.G) || !InvokeKey(Keys.X))
            {
                throw new InvalidOperationException("Spatial keyboard regression could not begin its axis-restart gesture.");
            }
            moveGeometry = GizmoGeometry();
            MovePointer(Point.Round(moveGeometry.Origin));
            MovePointer(Point.Round(moveGeometry.Endpoints[(int)SpatialTransformAxis.X - 1]));
            var firstAxisEdit = editSessionField.GetValue(form);
            if (SameTransform(CurrentState(), axisRestartStart)
                || !InvokeKey(Keys.Y)
                || !ModalActive()
                || ModalAxis() != SpatialTransformAxis.Y
                || ReferenceEquals(firstAxisEdit, editSessionField.GetValue(form))
                || !SameTransform(CurrentState(), axisRestartStart)
                || !InvokeKey(Keys.Space)
                || !InvokeKey(Keys.Escape)
                || ModalActive()
                || !SameTransform(CurrentState(), axisRestartStart)
                || UndoCount() != undoBeforeAxisRestart)
            {
                throw new InvalidOperationException(
                    "Changing axes did not restore and restart the modal edit, or Space/Escape broke cancel semantics.");
            }

            SelectInstance();
            var rightCancelStart = CurrentState();
            var undoBeforeRightCancel = UndoCount();
            if (!InvokeKey(Keys.G) || !InvokeKey(Keys.X))
            {
                throw new InvalidOperationException("Spatial keyboard regression could not begin its right-click gesture.");
            }
            moveGeometry = GizmoGeometry();
            MovePointer(Point.Round(moveGeometry.Origin));
            MovePointer(Point.Round(moveGeometry.Endpoints[(int)SpatialTransformAxis.X - 1]));
            PressPointer(MouseButtons.Right, Point.Round(moveGeometry.Endpoints[(int)SpatialTransformAxis.X - 1]));
            if (ModalActive()
                || !SameTransform(CurrentState(), rightCancelStart)
                || UndoCount() != undoBeforeRightCancel)
            {
                throw new InvalidOperationException("Right-click did not cancel and restore the modal transform without undo.");
            }

            SelectInstance();
            var depthMoveStart = CurrentState();
            var undoBeforeDepthMove = UndoCount();
            if (!InvokeKey(Keys.G))
            {
                throw new InvalidOperationException("G Z could not begin a depth-move gesture.");
            }
            var depthMoveGeometry = GizmoGeometry();
            var depthMoveOrigin = Point.Round(depthMoveGeometry.Origin);
            Cursor.Position = stage.PointToScreen(depthMoveOrigin);
            if (!InvokeKey(Keys.Z) || ModalAxis() != SpatialTransformAxis.Z)
            {
                throw new InvalidOperationException("G Z did not constrain movement to the world Z axis.");
            }
            MovePointer(depthMoveOrigin);
            MovePointer(AxisDragTarget(depthMoveGeometry, SpatialTransformAxis.Z));
            if (Math.Abs(CurrentState().Z - depthMoveStart.Z) <= 0.001f
                || !InvokeKey(Keys.Escape)
                || ModalActive()
                || !SameTransform(CurrentState(), depthMoveStart)
                || UndoCount() != undoBeforeDepthMove)
            {
                throw new InvalidOperationException(
                    "G Z did not move along a camera-aligned axis or Escape failed to restore it without undo.");
            }

            SelectInstance();
            var pivotTransformStart = CurrentState();
            var rotateStart = DrawingObjectInstanceDefinition.PreserveSpatialTransformForPivotChange(
                pivotTransformStart,
                pivotTransformStart with
                {
                    RotationPivot = new System.Numerics.Vector3(64, -38, 17),
                    ScalePivot = new System.Numerics.Vector3(-26, 44, -9)
                });
            if (!CurrentInstance().SetStateAtFrame(0, rotateStart))
            {
                throw new InvalidOperationException("Spatial transform regression could not install nonzero pivots.");
            }
            SelectInstance();
            var undoBeforeRotate = UndoCount();
            if (!InvokeKey(Keys.R) || !InvokeKey(Keys.Z) || ModalAxis() != SpatialTransformAxis.Z)
            {
                throw new InvalidOperationException("R Z did not begin a Z-axis rotation gesture.");
            }
            var rotateGeometry = GizmoGeometry();
            var rotateRing = rotateGeometry.Rings[(int)SpatialTransformAxis.Z - 1];
            if (rotateRing.Length < 4)
            {
                throw new InvalidOperationException("R Z did not expose a usable projected rotation ring.");
            }
            MovePointer(Point.Round(rotateRing[0]));
            MovePointer(Point.Round(rotateRing[rotateRing.Length / 4]));
            var rotatePreview = CurrentState();
            if (Math.Abs(rotatePreview.RotationZ - rotateStart.RotationZ) <= 0.001f
                || rotatePreview.X != rotateStart.X
                || rotatePreview.Y != rotateStart.Y
                || rotatePreview.Z != rotateStart.Z
                || !InvokeKey(Keys.Escape)
                || ModalActive()
                || !SameTransform(CurrentState(), rotateStart)
                || UndoCount() != undoBeforeRotate)
            {
                throw new InvalidOperationException("R Z did not preview rotation or Escape failed to restore it without undo.");
            }

            SelectInstance();
            var thicknessStart = CurrentState();
            var undoBeforeThickness = UndoCount();
            if (Math.Abs(thicknessStart.ScaleZ) > 0.001f
                || !InvokeKey(Keys.S))
            {
                throw new InvalidOperationException("S Z did not begin from the 2D instance's zero thickness.");
            }
            var scaleGeometry = GizmoGeometry();
            var scaleOrigin = Point.Round(scaleGeometry.Origin);
            Cursor.Position = stage.PointToScreen(scaleOrigin);
            if (!InvokeKey(Keys.Z) || ModalAxis() != SpatialTransformAxis.Z)
            {
                throw new InvalidOperationException("S Z did not constrain the thickness gesture to its world axis.");
            }
            MovePointer(scaleOrigin);
            var scaleZEndpoint = AxisDragTarget(scaleGeometry, SpatialTransformAxis.Z);
            MovePointer(scaleZEndpoint);
            if (CurrentState().ScaleZ <= 0)
            {
                var pointer = pointerSessionField.GetValue(form);
                object? PointerValue(string name) => pointer?.GetType().GetProperty(name)?.GetValue(pointer);
                throw new InvalidOperationException(
                    $"S Z did not extend the selected 2D instance thickness in vector units. "
                    + $"ScaleZ={CurrentState().ScaleZ}, origin={scaleOrigin}, endpoint={scaleZEndpoint}, "
                    + $"cursor={stage.PointToClient(Cursor.Position)}, modal={ModalActive()}/{ModalAxis()}, "
                    + $"start={PointerValue("StartScreen")}, axis={PointerValue("ScreenAxis")}, "
                    + $"axisLength={PointerValue("ScreenAxisLength")}, worldLength={PointerValue("AxisWorldLength")}. ");
            }
            ReleasePointer(MouseButtons.Left, scaleZEndpoint);
            if (ModalActive()
                || editSessionField.GetValue(form) is not null
                || UndoCount() != undoBeforeThickness + 1)
            {
                throw new InvalidOperationException("Left click did not commit Scale Z thickness as exactly one undo edit.");
            }
            if (undoLastEdit.Invoke(form, null) is not true || !SameTransform(CurrentState(), thicknessStart))
            {
                throw new InvalidOperationException("Undo did not restore zero thickness after an S Z commit.");
            }

            SelectInstance();
            var scalePivotStart = CurrentState();
            var undoBeforeScalePivot = UndoCount();
            if (!InvokeKey(Keys.S) || !InvokeKey(Keys.X) || ModalAxis() != SpatialTransformAxis.X)
            {
                throw new InvalidOperationException("S X could not begin a pivot-aware scale gesture.");
            }
            var scalePivotGeometry = GizmoGeometry();
            MovePointer(Point.Round(scalePivotGeometry.Origin));
            MovePointer(AxisDragTarget(scalePivotGeometry, SpatialTransformAxis.X));
            var scalePivotPreview = CurrentState();
            if (Math.Abs(scalePivotPreview.ScaleX - scalePivotStart.ScaleX) <= 0.001f
                || scalePivotPreview.X != scalePivotStart.X
                || scalePivotPreview.Y != scalePivotStart.Y
                || scalePivotPreview.Z != scalePivotStart.Z
                || !InvokeKey(Keys.Escape)
                || ModalActive()
                || !SameTransform(CurrentState(), scalePivotStart)
                || UndoCount() != undoBeforeScalePivot)
            {
                throw new InvalidOperationException(
                    "Single-instance scaling did not remain fixed at its nonzero scale pivot or cancel cleanly.");
            }

            SelectInstance();
            var deactivateStart = CurrentState();
            var undoBeforeDeactivate = UndoCount();
            if (!InvokeKey(Keys.G) || !InvokeKey(Keys.X))
            {
                throw new InvalidOperationException("Spatial keyboard regression could not begin its deactivate gesture.");
            }
            moveGeometry = GizmoGeometry();
            MovePointer(Point.Round(moveGeometry.Origin));
            MovePointer(Point.Round(moveGeometry.Endpoints[(int)SpatialTransformAxis.X - 1]));
            onDeactivate.Invoke(form, [EventArgs.Empty]);
            if (ModalActive()
                || editSessionField.GetValue(form) is not null
                || !SameTransform(CurrentState(), deactivateStart)
                || UndoCount() != undoBeforeDeactivate)
            {
                throw new InvalidOperationException(
                    "Form deactivation did not cancel and restore the active spatial keyboard transform.");
            }

            var lifecycleStart = CurrentState();
            var undoBeforeLifecycle = UndoCount();
            BeginMovedPointerGesture();
            activateTool.Invoke(form, [ToolMode.Select]);
            if (ModalActive()
                || editSessionField.GetValue(form) is not null
                || !SameTransform(CurrentState(), lifecycleStart)
                || UndoCount() != undoBeforeLifecycle)
            {
                throw new InvalidOperationException("A tool switch did not cancel the spatial keyboard transform.");
            }
            BeginMovedPointerGesture();
            finishFrameInteraction.Invoke(form, null);
            if (ModalActive()
                || editSessionField.GetValue(form) is not null
                || !SameTransform(CurrentState(), lifecycleStart)
                || UndoCount() != undoBeforeLifecycle)
            {
                throw new InvalidOperationException("A frame switch did not cancel the spatial keyboard transform.");
            }
            BeginMovedPointerGesture();
            finishContextInteraction.Invoke(form, null);
            if (ModalActive()
                || editSessionField.GetValue(form) is not null
                || !SameTransform(CurrentState(), lifecycleStart)
                || UndoCount() != undoBeforeLifecycle)
            {
                throw new InvalidOperationException("A Scene context switch did not cancel the spatial keyboard transform.");
            }
            BeginMovedPointerGesture();
            clearSelection.Invoke(form, [false]);
            if (ModalActive()
                || editSessionField.GetValue(form) is not null
                || !SameTransform(CurrentState(), lifecycleStart)
                || UndoCount() != undoBeforeLifecycle)
            {
                throw new InvalidOperationException(
                    "Tool, frame, Scene context, or selection transitions did not preserve cancel-without-undo semantics.");
            }

            SelectInstance();
            var focusCancelStart = CurrentState();
            var undoBeforeFocusCancel = UndoCount();
            if (!InvokeKey(Keys.R) || !ModalActive())
            {
                throw new InvalidOperationException("Spatial keyboard regression could not begin its focus-cancel gesture.");
            }
            using var editor = new TextBox
            {
                Parent = form,
                Location = new Point(8, 8),
                Size = new Size(120, 24)
            };
            editor.BringToFront();
            editor.Select();
            editor.Focus();
            Application.DoEvents();
            var editorFocusedBeforeCancel = editor.Focused;
            InvokeKey(Keys.X);
            if (!editor.Focused
                || ModalActive()
                || editSessionField.GetValue(form) is not null
                || !SameTransform(CurrentState(), focusCancelStart)
                || UndoCount() != undoBeforeFocusCancel)
            {
                throw new InvalidOperationException(
                    "A focused editor did not receive its key after canceling the active spatial transform: "
                    + $"focusedBefore={editorFocusedBeforeCancel}, focusedAfter={editor.Focused}, "
                    + $"modal={ModalActive()}, editSession={editSessionField.GetValue(form) is not null}, "
                    + $"transformRestored={SameTransform(CurrentState(), focusCancelStart)}, "
                    + $"undoBefore={undoBeforeFocusCancel}, undoAfter={UndoCount()}, activeControl={form.ActiveControl?.GetType().Name}.");
            }
            InvokeKey(Keys.G);
            if (ModalActive() || editSessionField.GetValue(form) is not null)
            {
                throw new InvalidOperationException("A focused editor allowed G to restart a spatial transform.");
            }
        }
        finally
        {
            Cursor.Position = savedCursorPosition;
        }

        SelectInstance();
        activateTool.Invoke(form, [ToolMode.Transform3D]);
        setSpatialTransformMode.Invoke(form, [SpatialTransformMode.Move, true]);
        var savedYaw = stage.ReferenceYaw;
        var savedPitch = stage.ReferencePitch;
        try
        {
            stage.SetReferenceCameraOrientation(0.62f, -0.38f);
            SelectInstance();
            var physicalStart = CurrentState();
            var physicalUndoStart = UndoCount();
            var physicalGeometry = GizmoGeometry();
            var axisEndpoint = physicalGeometry.Endpoints[(int)SpatialTransformAxis.X - 1];
            var axisVector = new System.Numerics.Vector2(
                axisEndpoint.X - physicalGeometry.Origin.X,
                axisEndpoint.Y - physicalGeometry.Origin.Y);
            if (axisVector.LengthSquared() <= 16f)
            {
                throw new InvalidOperationException("The physical X gizmo axis collapsed in the oblique test view.");
            }
            axisVector = System.Numerics.Vector2.Normalize(axisVector);
            var axisStart = Point.Round(axisEndpoint);
            if (stage.HitTestSpatialTransformGizmo(axisStart).Axis != SpatialTransformAxis.X)
            {
                throw new InvalidOperationException("The visible X gizmo axis was not hit-testable.");
            }
            PressPointer(MouseButtons.Left, axisStart);
            lineDragPreviewTimer.Start();
            var physicalX = new List<float>();
            for (var step = 1; step <= 3; step++)
            {
                var target = Point.Round(new PointF(
                    axisEndpoint.X + axisVector.X * step * 18f,
                    axisEndpoint.Y + axisVector.Y * step * 18f));
                QueueDragPointer(target);
                physicalX.Add(CurrentState().X);
            }
            var axisPending = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 54f,
                axisEndpoint.Y + axisVector.Y * 54f));
            if (pendingSpatialTransformScreenField.GetValue(form) is not Point pendingScreen
                || pendingScreen != axisPending)
            {
                throw new InvalidOperationException(
                    "Spatial pointer moves did not coalesce to the latest pending screen position.");
            }
            tickLineDragPreview.Invoke(form, null);
            physicalX.Add(CurrentState().X);
            QueueDragPointer(axisPending);
            if (pendingSpatialTransformScreenField.GetValue(form) is not Point mouseUpPending
                || mouseUpPending != axisPending)
            {
                throw new InvalidOperationException(
                    "The spatial pointer fixture did not retain a stale update before MouseUp.");
            }
            var axisFinish = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 72f,
                axisEndpoint.Y + axisVector.Y * 72f));
            ReleasePointer(MouseButtons.Left, axisFinish);
            physicalX.Add(CurrentState().X);
            var physicalDirection = Math.Sign(physicalX[0] - physicalStart.X);
            if (physicalDirection == 0
                || Math.Abs(physicalX[1] - physicalX[0]) > 0.001f
                || Math.Abs(physicalX[2] - physicalX[0]) > 0.001f
                || physicalX.Zip(physicalX.Skip(1), (left, right) =>
                        (right - left) * physicalDirection >= -0.001f)
                    .Any(monotonic => !monotonic)
                || (physicalX[^2] - physicalX[0]) * physicalDirection <= 0.001f
                || (physicalX[^1] - physicalX[^2]) * physicalDirection <= 0.001f
                || pendingSpatialTransformScreenField.GetValue(form) is not null
                || UndoCount() != physicalUndoStart + 1)
            {
                throw new InvalidOperationException(
                    "A physical axis drag fed the moving gizmo origin back into its solver or broke single-undo commit semantics: "
                    + $"start={physicalStart.X:0.###}, samples=[{string.Join(',', physicalX.Select(value => value.ToString("0.###")))}].");
            }
            if (undoLastEdit.Invoke(form, null) is not true || !SameTransform(CurrentState(), physicalStart))
            {
                throw new InvalidOperationException("Undo did not restore the physical axis drag.");
            }

            SelectInstance();
            physicalGeometry = GizmoGeometry();
            axisEndpoint = physicalGeometry.Endpoints[(int)SpatialTransformAxis.X - 1];
            axisVector = System.Numerics.Vector2.Normalize(new System.Numerics.Vector2(
                axisEndpoint.X - physicalGeometry.Origin.X,
                axisEndpoint.Y - physicalGeometry.Origin.Y));
            axisStart = Point.Round(axisEndpoint);
            var captureStart = CurrentState();
            var captureUndoStart = UndoCount();
            PressPointer(MouseButtons.Left, axisStart);
            var captureFirst = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 18f,
                axisEndpoint.Y + axisVector.Y * 18f));
            var capturePending = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 54f,
                axisEndpoint.Y + axisVector.Y * 54f));
            QueueDragPointer(captureFirst);
            var captureFirstState = CurrentState();
            QueueDragPointer(capturePending);
            if (pendingSpatialTransformScreenField.GetValue(form) is not Point captureQueued
                || captureQueued != capturePending
                || !SameTransform(CurrentState(), captureFirstState))
            {
                throw new InvalidOperationException("The capture-loss fixture did not retain its final queued position.");
            }
            finishLostPointerCapture.Invoke(form, null);
            var captureFinalState = CurrentState();
            var captureDirection = Math.Sign(captureFirstState.X - captureStart.X);
            if (captureDirection == 0
                || (captureFinalState.X - captureFirstState.X) * captureDirection <= 0.001f
                || pointerSessionField.GetValue(form) is not null
                || editSessionField.GetValue(form) is not null
                || pendingSpatialTransformScreenField.GetValue(form) is not null
                || UndoCount() != captureUndoStart + 1)
            {
                throw new InvalidOperationException(
                    "Capture loss discarded the final coalesced spatial pointer update or broke single-undo commit semantics.");
            }
            if (undoLastEdit.Invoke(form, null) is not true || !SameTransform(CurrentState(), captureStart))
            {
                throw new InvalidOperationException("Undo did not restore the capture-loss spatial drag.");
            }

            SelectInstance();
            physicalGeometry = GizmoGeometry();
            axisEndpoint = physicalGeometry.Endpoints[(int)SpatialTransformAxis.X - 1];
            axisVector = System.Numerics.Vector2.Normalize(new System.Numerics.Vector2(
                axisEndpoint.X - physicalGeometry.Origin.X,
                axisEndpoint.Y - physicalGeometry.Origin.Y));
            axisStart = Point.Round(axisEndpoint);
            var nonLeftReleaseStart = CurrentState();
            var nonLeftReleaseUndoStart = UndoCount();
            PressPointer(MouseButtons.Left, axisStart);
            var nonLeftReleaseFirst = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 18f,
                axisEndpoint.Y + axisVector.Y * 18f));
            var nonLeftReleasePending = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 54f,
                axisEndpoint.Y + axisVector.Y * 54f));
            QueueDragPointer(nonLeftReleaseFirst);
            var nonLeftReleaseFirstState = CurrentState();
            QueueDragPointer(nonLeftReleasePending);
            ReleasePointer(MouseButtons.Right, axisStart);
            var nonLeftReleaseFinalState = CurrentState();
            var nonLeftReleaseDirection = Math.Sign(nonLeftReleaseFirstState.X - nonLeftReleaseStart.X);
            if (nonLeftReleaseDirection == 0
                || pointerSessionField.GetValue(form) is not null
                || pendingSpatialTransformScreenField.GetValue(form) is not null
                || !SameTransform(nonLeftReleaseFinalState, nonLeftReleaseStart)
                || UndoCount() != nonLeftReleaseUndoStart)
            {
                throw new InvalidOperationException(
                    "A right MouseUp did not cancel and restore the active spatial drag without an undo entry.");
            }

            SelectInstance();
            physicalGeometry = GizmoGeometry();
            axisEndpoint = physicalGeometry.Endpoints[(int)SpatialTransformAxis.X - 1];
            axisVector = System.Numerics.Vector2.Normalize(new System.Numerics.Vector2(
                axisEndpoint.X - physicalGeometry.Origin.X,
                axisEndpoint.Y - physicalGeometry.Origin.Y));
            axisStart = Point.Round(axisEndpoint);
            var rightDownCancelStart = CurrentState();
            var rightDownCancelUndoStart = UndoCount();
            PressPointer(MouseButtons.Left, axisStart);
            var rightDownCancelTarget = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 36f,
                axisEndpoint.Y + axisVector.Y * 36f));
            QueueDragPointer(rightDownCancelTarget);
            if (SameTransform(CurrentState(), rightDownCancelStart))
            {
                throw new InvalidOperationException("The right-button spatial cancellation fixture did not establish a preview.");
            }
            PressPointer(MouseButtons.Right, rightDownCancelTarget);
            if (pointerSessionField.GetValue(form) is not null
                || editSessionField.GetValue(form) is not null
                || !SameTransform(CurrentState(), rightDownCancelStart)
                || UndoCount() != rightDownCancelUndoStart)
            {
                throw new InvalidOperationException(
                    "Right MouseDown did not cancel and restore an active spatial gizmo drag without an undo entry.");
            }
            Console.WriteLine("scene_3d_spatial_pointer_right_cancel=ok");

            SelectInstance();
            physicalGeometry = GizmoGeometry();
            axisEndpoint = physicalGeometry.Endpoints[(int)SpatialTransformAxis.X - 1];
            axisVector = System.Numerics.Vector2.Normalize(new System.Numerics.Vector2(
                axisEndpoint.X - physicalGeometry.Origin.X,
                axisEndpoint.Y - physicalGeometry.Origin.Y));
            axisStart = Point.Round(axisEndpoint);
            var modeSwitchStart = CurrentState();
            var modeSwitchUndoStart = UndoCount();
            PressPointer(MouseButtons.Left, axisStart);
            var modeSwitchFirst = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 18f,
                axisEndpoint.Y + axisVector.Y * 18f));
            var modeSwitchPending = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 54f,
                axisEndpoint.Y + axisVector.Y * 54f));
            QueueDragPointer(modeSwitchFirst);
            var modeSwitchFirstState = CurrentState();
            QueueDragPointer(modeSwitchPending);
            setSpatialTransformMode.Invoke(form, [SpatialTransformMode.Rotate, true]);
            var modeSwitchFinalState = CurrentState();
            var modeSwitchDirection = Math.Sign(modeSwitchFirstState.X - modeSwitchStart.X);
            if (modeSwitchDirection == 0
                || (modeSwitchFinalState.X - modeSwitchFirstState.X) * modeSwitchDirection <= 0.001f
                || pointerSessionField.GetValue(form) is not null
                || editSessionField.GetValue(form) is not null
                || pendingSpatialTransformScreenField.GetValue(form) is not null
                || UndoCount() != modeSwitchUndoStart + 1)
            {
                throw new InvalidOperationException(
                    "Changing spatial modes discarded the final coalesced pointer update or broke commit semantics.");
            }
            if (undoLastEdit.Invoke(form, null) is not true || !SameTransform(CurrentState(), modeSwitchStart))
            {
                throw new InvalidOperationException("Undo did not restore the mode-switch spatial drag.");
            }
            setSpatialTransformMode.Invoke(form, [SpatialTransformMode.Move, true]);

            SelectInstance();
            physicalGeometry = GizmoGeometry();
            axisEndpoint = physicalGeometry.Endpoints[(int)SpatialTransformAxis.X - 1];
            axisVector = System.Numerics.Vector2.Normalize(new System.Numerics.Vector2(
                axisEndpoint.X - physicalGeometry.Origin.X,
                axisEndpoint.Y - physicalGeometry.Origin.Y));
            axisStart = Point.Round(axisEndpoint);
            var frameCancelStart = CurrentState();
            var frameCancelUndoStart = UndoCount();
            PressPointer(MouseButtons.Left, axisStart);
            QueueDragPointer(Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 18f,
                axisEndpoint.Y + axisVector.Y * 18f)));
            QueueDragPointer(Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 54f,
                axisEndpoint.Y + axisVector.Y * 54f)));
            finishFrameInteraction.Invoke(form, null);
            if (!SameTransform(CurrentState(), frameCancelStart)
                || pointerSessionField.GetValue(form) is not null
                || editSessionField.GetValue(form) is not null
                || pendingSpatialTransformScreenField.GetValue(form) is not null
                || UndoCount() != frameCancelUndoStart)
            {
                throw new InvalidOperationException(
                    "A frame switch did not discard queued spatial pointer work and restore the edit snapshot.");
            }

            SelectInstance();
            physicalGeometry = GizmoGeometry();
            axisEndpoint = physicalGeometry.Endpoints[(int)SpatialTransformAxis.X - 1];
            axisVector = System.Numerics.Vector2.Normalize(new System.Numerics.Vector2(
                axisEndpoint.X - physicalGeometry.Origin.X,
                axisEndpoint.Y - physicalGeometry.Origin.Y));
            axisStart = Point.Round(axisEndpoint);
            var roundTripStart = CurrentState();
            var roundTripUndoStart = UndoCount();
            PressPointer(MouseButtons.Left, axisStart);
            var roundTripTarget = Point.Round(new PointF(
                axisEndpoint.X + axisVector.X * 36f,
                axisEndpoint.Y + axisVector.Y * 36f));
            DragPointer(roundTripTarget);
            if (SameTransform(CurrentState(), roundTripStart))
            {
                throw new InvalidOperationException("The spatial round-trip fixture did not leave its start state.");
            }
            DragPointer(axisStart);
            if (!SameTransform(CurrentState(), roundTripStart))
            {
                throw new InvalidOperationException(
                    "Returning a spatial axis drag to its press point retained the previous preview transform.");
            }
            ReleasePointer(MouseButtons.Left, axisStart);
            if (UndoCount() != roundTripUndoStart || !SameTransform(CurrentState(), roundTripStart))
            {
                throw new InvalidOperationException(
                    "A net-zero spatial axis drag committed an empty transform or undo entry.");
            }

            foreach (var planeAxis in new[]
                     {
                         SpatialTransformAxis.XY,
                         SpatialTransformAxis.XZ,
                         SpatialTransformAxis.YZ
                     })
            {
                SelectInstance();
                physicalGeometry = GizmoGeometry();
                var planeIndex = planeAxis switch
                {
                    SpatialTransformAxis.XY => 0,
                    SpatialTransformAxis.XZ => 1,
                    _ => 2
                };
                var polygon = physicalGeometry.PlaneHandles[planeIndex];
                if (polygon.Length != 4)
                {
                    throw new InvalidOperationException($"The {planeAxis} move plane was not visible in an oblique view.");
                }
                var planeCenter = new Point(
                    (int)MathF.Round(polygon.Average(point => point.X)),
                    (int)MathF.Round(polygon.Average(point => point.Y)));
                if (stage.HitTestSpatialTransformGizmo(planeCenter).Axis != planeAxis)
                {
                    throw new InvalidOperationException($"The visible {planeAxis} move plane was not hit-testable.");
                }

                var planeStart = CurrentState();
                var planeUndoStart = UndoCount();
                PressPointer(MouseButtons.Left, planeCenter);
                if (pointerSessionField.GetValue(form) is null)
                {
                    throw new InvalidOperationException(
                        $"The {planeAxis} Transform handle was occluded before its pointer session began.");
                }
                var planeTarget = new Point(planeCenter.X + 21, planeCenter.Y + 14);
                DragPointer(planeTarget);
                var moved = CurrentState();
                ReleasePointer(MouseButtons.Left, planeTarget);
                var changedX = Math.Abs(moved.X - planeStart.X) > 0.001f;
                var changedY = Math.Abs(moved.Y - planeStart.Y) > 0.001f;
                var changedZ = Math.Abs(moved.Z - planeStart.Z) > 0.001f;
                var constrained = planeAxis switch
                {
                    SpatialTransformAxis.XY => !changedZ && (changedX || changedY),
                    SpatialTransformAxis.XZ => !changedY && (changedX || changedZ),
                    SpatialTransformAxis.YZ => !changedX && (changedY || changedZ),
                    _ => false
                };
                if (!constrained || UndoCount() != planeUndoStart + 1)
                {
                    throw new InvalidOperationException(
                        $"The {planeAxis} handle did not keep movement on its fixed world plane: "
                        + $"delta=({moved.X - planeStart.X:0.###},{moved.Y - planeStart.Y:0.###},{moved.Z - planeStart.Z:0.###}).");
                }
                if (undoLastEdit.Invoke(form, null) is not true || !SameTransform(CurrentState(), planeStart))
                {
                    throw new InvalidOperationException($"Undo did not restore the {planeAxis} plane drag.");
                }

                SelectInstance();
                var planeRoundTripUndoStart = UndoCount();
                PressPointer(MouseButtons.Left, planeCenter);
                DragPointer(planeTarget);
                if (SameTransform(CurrentState(), planeStart))
                {
                    throw new InvalidOperationException(
                        $"The {planeAxis} round-trip fixture did not leave its start state.");
                }
                DragPointer(planeCenter);
                if (!SameTransform(CurrentState(), planeStart))
                {
                    throw new InvalidOperationException(
                        $"Returning a {planeAxis} plane drag to its press point retained the previous preview.");
                }
                ReleasePointer(MouseButtons.Left, planeCenter);
                if (UndoCount() != planeRoundTripUndoStart || !SameTransform(CurrentState(), planeStart))
                {
                    throw new InvalidOperationException(
                        $"A net-zero {planeAxis} plane drag committed an empty transform or undo entry.");
                }
            }
        }
        finally
        {
            stage.SetReferenceCameraOrientation(savedYaw, savedPitch);
        }

        SelectInstance();
        var pivotEditStart = CurrentState();
        var pivotEditTransform = DrawingObjectInstanceDefinition.CreateSpatialTransform(pivotEditStart);
        var pivotEditUndoStart = UndoCount();
        rotationPivotMode.PerformClick();
        Application.DoEvents();
        var expectedRotationPivotOrigin = DrawingObjectInstanceDefinition.RotationPivotScenePosition(pivotEditStart);
        if (spatialTransformPanel.PivotKind != SpatialPivotKind.Rotation
            || stage.SpatialTransformGizmoMode != SpatialTransformMode.Move
            || System.Numerics.Vector3.Distance(
                stage.SpatialTransformGizmoOrigin,
                expectedRotationPivotOrigin) > 0.001f)
        {
            throw new InvalidOperationException(
                "Rotation-pivot mode did not expose a move gizmo at the selected instance pivot.");
        }
        var pivotGeometry = GizmoGeometry();
        var pivotEndpoint = pivotGeometry.Endpoints[(int)SpatialTransformAxis.X - 1];
        var pivotAxis = new System.Numerics.Vector2(
            pivotEndpoint.X - pivotGeometry.Origin.X,
            pivotEndpoint.Y - pivotGeometry.Origin.Y);
        if (pivotAxis.LengthSquared() <= 16f)
        {
            throw new InvalidOperationException("The rotation-pivot X axis collapsed in the visible gizmo.");
        }
        pivotAxis = System.Numerics.Vector2.Normalize(pivotAxis);
        var pivotPress = Point.Round(pivotEndpoint);
        var pivotTarget = Point.Round(new PointF(
            pivotEndpoint.X + pivotAxis.X * 42,
            pivotEndpoint.Y + pivotAxis.Y * 42));
        PressPointer(MouseButtons.Left, pivotPress);
        DragPointer(pivotTarget);
        var pivotMoved = CurrentState();
        ReleasePointer(MouseButtons.Left, pivotTarget);
        if (pivotMoved.RotationPivot == pivotEditStart.RotationPivot
            || !CompositionRegressionMatricesNear(
                DrawingObjectInstanceDefinition.CreateSpatialTransform(pivotMoved),
                pivotEditTransform)
            || UndoCount() != pivotEditUndoStart + 1)
        {
            throw new InvalidOperationException(
                "Dragging the rotation pivot moved visible content or failed single-undo commit semantics.");
        }
        if (undoLastEdit.Invoke(form, null) is not true || !SameTransform(CurrentState(), pivotEditStart))
        {
            throw new InvalidOperationException("Undo did not restore the rotation-pivot drag.");
        }

        SelectInstance();
        var resetUndoStart = UndoCount();
        spatialTransformPanel.SetState(CurrentState(), enabled: true);
        if (!resetRotationPivot.Enabled)
        {
            throw new InvalidOperationException("Rotation-pivot reset was disabled for one selected 3D instance.");
        }
        resetRotationPivot.PerformClick();
        Application.DoEvents();
        var resetState = CurrentState();
        var resetTransform = DrawingObjectInstanceDefinition.CreateSpatialTransform(resetState);
        var resetTransformPreserved = CompositionRegressionMatricesNear(resetTransform, pivotEditTransform);
        if (resetState.RotationPivot != System.Numerics.Vector3.Zero
            || !resetTransformPreserved
            || UndoCount() != resetUndoStart + 1)
        {
            throw new InvalidOperationException(
                "Resetting the rotation pivot did not preserve visible content as one undoable edit: "
                + $"pivot={resetState.RotationPivot}, position=({resetState.X:0.###},{resetState.Y:0.###},{resetState.Z:0.###}), "
                + $"matrixPreserved={resetTransformPreserved}, undo={resetUndoStart}->{UndoCount()}.");
        }
        resetRotationPivot.PerformClick();
        Application.DoEvents();
        if (UndoCount() != resetUndoStart + 1)
        {
            throw new InvalidOperationException("Resetting an already-zero rotation pivot created an empty undo edit.");
        }
        if (undoLastEdit.Invoke(form, null) is not true || !SameTransform(CurrentState(), pivotEditStart))
        {
            throw new InvalidOperationException("Undo did not restore the reset rotation pivot.");
        }

        SelectInstance();
        var scalePivotCancelStart = CurrentState();
        var scalePivotCancelUndoStart = UndoCount();
        spatialTransformPanel.SetState(scalePivotCancelStart, enabled: true);
        if (!scalePivotMode.Enabled)
        {
            throw new InvalidOperationException("Scale-pivot mode was disabled for one selected 3D instance.");
        }
        scalePivotMode.PerformClick();
        Application.DoEvents();
        if (spatialTransformPanel.PivotKind != SpatialPivotKind.Scale
            || stage.SpatialTransformGizmoMode != SpatialTransformMode.Move
            || System.Numerics.Vector3.Distance(
                stage.SpatialTransformGizmoOrigin,
                DrawingObjectInstanceDefinition.ScalePivotScenePosition(scalePivotCancelStart)) > 0.001f)
        {
            throw new InvalidOperationException(
                "Scale-pivot mode did not expose a move gizmo at the selected instance pivot.");
        }
        pivotGeometry = GizmoGeometry();
        pivotEndpoint = pivotGeometry.Endpoints[(int)SpatialTransformAxis.Y - 1];
        pivotAxis = new System.Numerics.Vector2(
            pivotEndpoint.X - pivotGeometry.Origin.X,
            pivotEndpoint.Y - pivotGeometry.Origin.Y);
        if (pivotAxis.LengthSquared() <= 16f)
        {
            throw new InvalidOperationException("The scale-pivot Y axis collapsed in the visible gizmo.");
        }
        pivotAxis = System.Numerics.Vector2.Normalize(pivotAxis);
        pivotPress = Point.Round(pivotEndpoint);
        pivotTarget = Point.Round(new PointF(
            pivotEndpoint.X + pivotAxis.X * 36,
            pivotEndpoint.Y + pivotAxis.Y * 36));
        PressPointer(MouseButtons.Left, pivotPress);
        DragPointer(pivotTarget);
        if (CurrentState().ScalePivot == scalePivotCancelStart.ScalePivot)
        {
            throw new InvalidOperationException("Dragging the scale pivot did not update its preview state.");
        }
        finishFrameInteraction.Invoke(form, null);
        if (!SameTransform(CurrentState(), scalePivotCancelStart)
            || pointerSessionField.GetValue(form) is not null
            || editSessionField.GetValue(form) is not null
            || UndoCount() != scalePivotCancelUndoStart)
        {
            throw new InvalidOperationException(
                "Canceling a scale-pivot drag did not restore its state without an undo entry.");
        }

        SelectInstance();
        var playbackCancelStart = CurrentState();
        var playbackCancelUndoStart = UndoCount();
        pivotGeometry = GizmoGeometry();
        pivotEndpoint = pivotGeometry.Endpoints[(int)SpatialTransformAxis.Y - 1];
        pivotAxis = new System.Numerics.Vector2(
            pivotEndpoint.X - pivotGeometry.Origin.X,
            pivotEndpoint.Y - pivotGeometry.Origin.Y);
        if (pivotAxis.LengthSquared() <= 16f)
        {
            throw new InvalidOperationException("The playback-cancel scale-pivot axis collapsed in the visible gizmo.");
        }
        pivotAxis = System.Numerics.Vector2.Normalize(pivotAxis);
        pivotPress = Point.Round(pivotEndpoint);
        pivotTarget = Point.Round(new PointF(
            pivotEndpoint.X + pivotAxis.X * 36,
            pivotEndpoint.Y + pivotAxis.Y * 36));
        PressPointer(MouseButtons.Left, pivotPress);
        DragPointer(pivotTarget);
        if (CurrentState().ScalePivot == playbackCancelStart.ScalePivot)
        {
            throw new InvalidOperationException("Playback cancellation regression could not start a scale-pivot drag.");
        }
        var playbackMotionGeneration = spatialTransformPanel.FloatingMotionGeneration;
        togglePlayback.Invoke(form, null);
        if (playingField.GetValue(form) is not true
            || !SameTransform(CurrentState(), playbackCancelStart)
            || pointerSessionField.GetValue(form) is not null
            || editSessionField.GetValue(form) is not null
            || !spatialTransformPanel.Visible
            || rotationPivotMode.Enabled
            || scalePivotMode.Enabled
            || spatialTransformPanel.FloatingMotionGeneration != playbackMotionGeneration
            || UndoCount() != playbackCancelUndoStart)
        {
            throw new InvalidOperationException(
                "Starting playback did not cancel and restore the active pivot edit without an undo entry.");
        }
        beginSpatialTransformEdit.Invoke(form, [false]);
        if (editSessionField.GetValue(form) is not null)
        {
            throw new InvalidOperationException("Playback allowed a new spatial pivot edit session to begin.");
        }
        togglePlayback.Invoke(form, null);
        if (playingField.GetValue(form) is not false
            || !rotationPivotMode.Enabled
            || !scalePivotMode.Enabled
            || spatialTransformPanel.FloatingMotionGeneration != playbackMotionGeneration)
        {
            throw new InvalidOperationException(
                "Spatial pivot regression could not stop playback or restore the Transform panel state.");
        }
        setSpatialPivotKind.Invoke(form, [SpatialPivotKind.None, false]);

        SelectInstance();
        Console.WriteLine("scene_3d_spatial_keyboard_transform=ok");
        Console.WriteLine("scene_3d_spatial_pointer_planes=ok");
        Console.WriteLine("scene_3d_spatial_pivot_edit=ok");
        return CurrentInstance();
    }

    private static void RunReferenceWheelDollyDirectionRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        using var stage = new StageControl(scene);
        stage.Size = new Size(800, 600);
        var perspectiveScene = new SceneDefinition { Dimension = SceneDimension.ThreeD };
        perspectiveScene.Camera.Projection = CameraProjection.Perspective;
        stage.ConfigureReferenceView(perspectiveScene, SceneDimension.ThreeD);
        var initialDistance = stage.ReferenceDistance;
        var initialZoom = stage.ReferenceZoomScale;

        stage.DollyReferenceCamera(120);
        var closerDistance = stage.ReferenceDistance;
        stage.ResetReferenceCameraView();
        stage.DollyReferenceCamera(-120);
        var fartherDistance = stage.ReferenceDistance;
        stage.ResetReferenceCameraView();
        stage.DollyReferenceCamera(0);
        var zeroDistance = stage.ReferenceDistance;
        for (var index = 0; index < 128; index++) stage.DollyReferenceCamera(120);
        var minimumDistance = stage.ReferenceDistance;
        for (var index = 0; index < 256; index++) stage.DollyReferenceCamera(-120);
        var maximumDistance = stage.ReferenceDistance;

        if (closerDistance >= initialDistance
            || fartherDistance <= initialDistance
            || zeroDistance != initialDistance
            || maximumDistance != 80_000
            || minimumDistance != 2_000
            || stage.ReferenceZoomScale != initialZoom)
        {
            throw new InvalidOperationException(
                "The 3D mouse wheel did not preserve the expected camera-distance direction, clamps, and zoom scale.");
        }

        stage.ConfigureReferenceView(perspectiveScene, SceneDimension.ThreeD);
        stage.ResetReferenceCameraView();
        stage.SetReferenceCameraOrientation(0, 0);
        var initialPerspectiveSpan = ReferenceProjectedHorizontalSpan(stage, sceneZ: 0);
        stage.Size = new Size(800, 900);
        var resizedPerspectiveSpan = ReferenceProjectedHorizontalSpan(stage, sceneZ: 0);
        stage.Size = new Size(800, 600);

        stage.DollyReferenceCamera(120);
        var closerCameraSpan = ReferenceProjectedHorizontalSpan(stage, sceneZ: 0);
        stage.ResetReferenceCameraView();
        stage.SetReferenceCameraOrientation(0, 0);
        stage.DollyReferenceCamera(-120);
        var fartherCameraSpan = ReferenceProjectedHorizontalSpan(stage, sceneZ: 0);

        stage.ResetReferenceCameraView();
        stage.SetReferenceCameraOrientation(0, 0);
        var nearerObjectSpan = ReferenceProjectedHorizontalSpan(stage, sceneZ: -2_000);
        var fartherObjectSpan = ReferenceProjectedHorizontalSpan(stage, sceneZ: 2_000);
        var projectedScenePoint = new System.Numerics.Vector3(750, -300, 1_000);
        if (!stage.TryProjectScenePosition(projectedScenePoint, out var projectedScreenPoint, out _)
            || !stage.TryGetReferenceRay(Point.Round(projectedScreenPoint), out var projectedRay)
            || projectedRay.Direction.Z <= 0)
        {
            throw new InvalidOperationException("The 3D perspective projection did not produce a matching pick ray.");
        }
        var rayAmount = (projectedScenePoint.Z - projectedRay.Origin.Z) / projectedRay.Direction.Z;
        var rayHit = projectedRay.Origin + projectedRay.Direction * rayAmount;
        stage.SetSpatialTransformGizmo(System.Numerics.Vector3.Zero, SpatialTransformMode.Move);
        if (!stage.TryGetSpatialGizmoScreenGeometry(out var gizmoGeometry))
        {
            throw new InvalidOperationException("The 3D perspective camera could not project the Transform gizmo.");
        }
        var gizmoSpan = MathF.Sqrt(
            MathF.Pow(gizmoGeometry.Endpoints[0].X - gizmoGeometry.Origin.X, 2)
            + MathF.Pow(gizmoGeometry.Endpoints[0].Y - gizmoGeometry.Origin.Y, 2));

        perspectiveScene.Camera.Projection = CameraProjection.Orthographic;
        stage.ConfigureReferenceView(perspectiveScene, SceneDimension.ThreeD);
        stage.ResetReferenceCameraView();
        stage.SetReferenceCameraOrientation(0, 0);
        var initialOrthographicSpan = ReferenceProjectedHorizontalSpan(stage, sceneZ: 0);
        stage.DollyReferenceCamera(120);
        var closerOrthographicSpan = ReferenceProjectedHorizontalSpan(stage, sceneZ: 0);

        if (closerCameraSpan <= initialPerspectiveSpan
            || fartherCameraSpan >= initialPerspectiveSpan
            || nearerObjectSpan <= fartherObjectSpan
            || Math.Abs(resizedPerspectiveSpan - initialPerspectiveSpan) > 0.01f
            || System.Numerics.Vector2.Distance(
                new System.Numerics.Vector2(rayHit.X, rayHit.Y),
                new System.Numerics.Vector2(projectedScenePoint.X, projectedScenePoint.Y)) > 25f
            || Math.Abs(gizmoSpan - 72f) > 1f
            || closerOrthographicSpan <= initialOrthographicSpan)
        {
            throw new InvalidOperationException(
                "The 3D reference camera did not preserve perspective Dolly scaling, depth foreshortening, pick rays, and orthographic zoom direction.");
        }
        Console.WriteLine("scene_reference_wheel_dolly_direction=ok");
        Console.WriteLine("scene_reference_perspective_dolly_scale=ok");
    }

    private static float ReferenceProjectedHorizontalSpan(StageControl stage, float sceneZ)
    {
        if (!stage.TryProjectScenePosition(
                new System.Numerics.Vector3(-500, 0, sceneZ),
                out var left,
                out _)
            || !stage.TryProjectScenePosition(
                new System.Numerics.Vector3(500, 0, sceneZ),
                out var right,
                out _))
        {
            throw new InvalidOperationException("The 3D reference camera could not project the regression span.");
        }
        return Math.Abs(right.X - left.X);
    }

    private static void RunFilteredSelectionOccluderRegression()
    {
        var exposed = RequireMethod(typeof(VectorScene), "IsSelectionPointExposed",
            [typeof(int), typeof(PointF), typeof(int), typeof(bool), typeof(Func<int, bool>)]);
        foreach (var visibleFirst in new[] { false, true })
        {
            var scene = new VectorScene();
            scene.CreateEmpty(frameCount: 1);
            var lower = AddFill(Color.SteelBlue);
            var visible = visibleFirst ? AddFill(Color.IndianRed) : -1;
            for (var index = 0; index < 70; index++) AddFill(Color.White);
            if (!visibleFirst) visible = AddFill(Color.IndianRed);
            foreach (var prepared in new[] { false, true })
            {
                if (prepared) scene.PrepareSelectionOutlineBatch(Enumerable.Range(0, scene.ObjectCount).ToArray(), 0);
                Func<int, bool> lowerOnly = candidate => candidate == lower;
                Func<int, bool> withOccluder = candidate => candidate == lower || candidate == visible;
                AssertTimeline(scene.HitTestElement(PointF.Empty, 0, 1, lowerOnly).Key.ObjectIndex == lower
                    && exposed.Invoke(scene, [lower, PointF.Empty, 0, false, withOccluder]) is false,
                    "Filtered occluders hid visible geometry or consumed the visible occluder budget.");
            }

            int AddFill(Color color) => scene.AddObject(scene.ActiveLayer, PointF.Empty,
                new SizeF(100, 100), 0, 0, color, 4, ShapeKind.Rectangle);
        }
        Console.WriteLine("filtered_selection_occluders=ok,prepared=covered,budget=preserved");
    }

    private static void RunSceneMaskSelectionRegression()
    {
        RunFilteredSelectionOccluderRegression();
        var composition = new VectorScene();
        composition.CreateEmpty(frameCount: 1);
        var layer = composition.ActiveLayer;
        var lowerObject = composition.AddObject(
            layer,
            PointF.Empty,
            new SizeF(100, 100),
            0,
            0,
            Color.SteelBlue,
            4,
            ShapeKind.Ellipse);
        var topObject = composition.AddObject(
            layer,
            PointF.Empty,
            new SizeF(100, 100),
            0,
            0,
            Color.IndianRed,
            4,
            ShapeKind.Rectangle);
        var lowerInstance = new DrawingObjectInstanceDefinition
        {
            Id = "mask-selection-lower",
            DrawingObjectId = "mask-selection-lower-object"
        };
        var topInstance = new DrawingObjectInstanceDefinition
        {
            Id = "mask-selection-top",
            DrawingObjectId = "mask-selection-top-object"
        };
        DrawingObjectInstanceDefinition[] instances = [lowerInstance, topInstance];
        var compositionResult = new SceneCompositionResult(
        [
            new SceneCompositionObjectOwner(lowerInstance.Id, lowerInstance.DrawingObjectId),
            new SceneCompositionObjectOwner(topInstance.Id, topInstance.DrawingObjectId)
        ]);

        var emptyMask = new VectorScene();
        emptyMask.CreateEmpty(frameCount: 1);
        var centerMask = new VectorScene();
        centerMask.CreateEmpty(frameCount: 1);
        centerMask.AddObject(
            centerMask.ActiveLayer,
            PointF.Empty,
            new SizeF(40, 40),
            0,
            0,
            Color.White,
            4,
            ShapeKind.Rectangle);
        var hiddenTopClip = new SceneCompositionMaskClip(
            composition,
            emptyMask,
            0,
            new HashSet<int> { topObject });
        var clippedLowerClip = new SceneCompositionMaskClip(
            composition,
            centerMask,
            0,
            new HashSet<int> { lowerObject });

        var unmaskedCenterResolved = MainForm.TryResolveCompositionInstance(
                composition,
                compositionResult,
                instances,
                PointF.Empty,
                0,
                1,
                out var unmaskedCenter);
        var maskedCenterResolved = MainForm.TryResolveCompositionInstance(
                composition,
                compositionResult,
                instances,
                PointF.Empty,
                0,
                1,
                out var maskedCenter,
                [hiddenTopClip]);
        if (!unmaskedCenterResolved
            || !ReferenceEquals(unmaskedCenter, topInstance)
            || !maskedCenterResolved
            || !ReferenceEquals(maskedCenter, lowerInstance))
        {
            throw new InvalidOperationException(
                "Scene Mask point selection did not skip a clipped top instance while preserving unmasked stack order: "
                + $"unmasked={unmaskedCenterResolved}/{unmaskedCenter?.Id}, masked={maskedCenterResolved}/{maskedCenter?.Id}, "
                + $"lowerObject={lowerObject}, topObject={topObject}.");
        }

        if (MainForm.TryResolveCompositionInstance(
                composition,
                compositionResult,
                instances,
                new PointF(45, 45),
                0,
                1,
                out _,
                [hiddenTopClip]))
        {
            throw new InvalidOperationException(
                "Scene Mask point selection used a lower object's bounds instead of its precise visible geometry.");
        }

        var unclippedMarquee = MainForm.FindCompositionInstancesInsideBounds(
            composition,
            compositionResult,
            instances,
            new RectangleF(-21, -21, 42, 42));
        var clippedMarquee = MainForm.FindCompositionInstancesInsideBounds(
            composition,
            compositionResult,
            instances,
            new RectangleF(-21, -21, 42, 42),
            [hiddenTopClip, clippedLowerClip]);
        if (unclippedMarquee.Count != 0
            || clippedMarquee.Count != 1
            || !ReferenceEquals(clippedMarquee[0], lowerInstance))
        {
            throw new InvalidOperationException(
                "Scene Mask marquee selection did not use the fully enclosed visible clipped geometry.");
        }

        var strokeScene = new VectorScene();
        strokeScene.CreateEmpty(layers: 2);
        var coveredStroke = strokeScene.AddLineSegment(1, new PointF(-50, 0), new PointF(50, 0),
            4, Color.Transparent, Color.Black, 4);
        var opaqueCover = strokeScene.AddObject(0, PointF.Empty, new SizeF(100, 100),
            0, 0, Color.Red, 4, ShapeKind.Rectangle);
        var coveredHit = strokeScene.HitTestElement(PointF.Empty, 0, 1, _ => true);
        var revealedHit = strokeScene.HitTestElement(PointF.Empty, 0, 1, index => index != opaqueCover);
        if (!coveredHit.IsValid || coveredHit.Key.ObjectIndex != opaqueCover
            || !revealedHit.IsValid || revealedHit.Key.ObjectIndex != coveredStroke)
        {
            throw new InvalidOperationException(
                "Filtered selection must retain visible fill occlusion and reveal the stroke when its cover is clipped: "
                + $"covered={coveredHit.IsValid}/{coveredHit.Key}, revealed={revealedHit.IsValid}/{revealedHit.Key}, "
                + $"stroke={coveredStroke}, cover={opaqueCover}.");
        }
        Console.WriteLine("scene_mask_selection_filtered_occlusion=ok");
    }

    private static void RunMarqueeToolPolicyRegression()
    {
        var supportedTools = Enum.GetValues<ToolMode>()
            .Where(MainForm.SupportsMarqueeSelection)
            .ToHashSet();
        AssertTimeline(
            supportedTools.SetEquals([ToolMode.ObjectSelect, ToolMode.Select, ToolMode.Transform, ToolMode.Distort])
            && MainForm.ShouldShowFillEdgeBezierOverlay(ToolMode.Select, 1, hasEditableFillBoundarySelection: true)
            && !MainForm.ShouldShowFillEdgeBezierOverlay(ToolMode.Select, 2, hasEditableFillBoundarySelection: true)
            && !MainForm.ShouldShowFillEdgeBezierOverlay(ToolMode.Select, 1, hasEditableFillBoundarySelection: false)
            && !MainForm.ShouldShowFillEdgeBezierOverlay(ToolMode.Transform, 1, hasEditableFillBoundarySelection: true)
            && !ShortcutProfiles.Commands.Any(command =>
                string.Equals(command.Id, "tool.fill-edge-bezier", StringComparison.Ordinal))
            && MainForm.ShouldBeginTransformMarquee(TransformHandleKind.None, hasSelectableTarget: false)
            && !MainForm.ShouldBeginTransformMarquee(TransformHandleKind.None, hasSelectableTarget: true)
            && !MainForm.ShouldBeginTransformMarquee(TransformHandleKind.Move, hasSelectableTarget: false)
            && !MainForm.ShouldBeginTransformMarquee(TransformHandleKind.TopLeft, hasSelectableTarget: false)
            && !MainForm.HasActiveDistortHandle(TransformHandleKind.None, visualHandleActive: false)
            && MainForm.HasActiveDistortHandle(TransformHandleKind.None, visualHandleActive: true)
            && MainForm.HasActiveDistortHandle(TransformHandleKind.Move, visualHandleActive: false),
            "Selection tools did not preserve marquee priority or the integrated fill-edge Bezier policy.");

        RunLassoPreviewStateRegression();
        RunLassoMixedSelectionPointerRegression();
        RunLassoPartialSymbolPointerRegression();

        var source = TransformOverlayFrame.FromBounds(new RectangleF(-100, -60, 200, 120));
        var identity = DistortEnvelope.FromBounds(source.Bounds);
        var mappedCenter = identity.Map(source, source.Center);
        var warped = identity.WithHandle(
            TransformHandleKind.TopRight,
            identity.TopRight,
            new PointF(identity.TopRight.X + 40, identity.TopRight.Y + 25));
        var unrestricted = identity.WithHandle(
            TransformHandleKind.TopLeft,
            identity.TopLeft,
            new PointF(identity.BottomRight.X + 5, identity.BottomRight.Y + 5));
        var flattened = new DistortEnvelope(
            new PointF(source.Bounds.Left, source.Bounds.Bottom),
            new PointF(source.Bounds.Right, source.Bounds.Bottom),
            new PointF(source.Bounds.Right, source.Bounds.Bottom),
            new PointF(source.Bounds.Left, source.Bounds.Bottom));
        var unrestrictedSourceSample = new PointF(-38, -21);
        var unrestrictedMappedSample = unrestricted.Map(source, unrestrictedSourceSample);
        var unrestrictedInverse = unrestricted.TryInverseMap(
            source,
            unrestrictedMappedSample,
            out var unrestrictedResolvedSample);
        var unrestrictedRemappedSample = unrestricted.Map(source, unrestrictedResolvedSample);
        var unrestrictedRemapError = DistortPointDistance(
            unrestrictedMappedSample,
            unrestrictedRemappedSample);
        AssertTimeline(
            identity.IsValid
            && Math.Abs(mappedCenter.X - source.Center.X) <= 0.001f
            && Math.Abs(mappedCenter.Y - source.Center.Y) <= 0.001f
            && warped.IsValid
            && warped.TopRight.X > identity.TopRight.X
            && unrestricted.IsValid
            && unrestricted != identity
            && unrestricted.TopLeft.X > identity.BottomRight.X
            && unrestricted.TopLeft.Y > identity.BottomRight.Y
            && flattened.IsValid
            && flattened.Bounds.Width > 0
            && flattened.Bounds.Height <= 0.001f
            && unrestrictedInverse
            && unrestrictedRemapError <= 0.05f,
            "Distort envelope mapping did not preserve unrestricted crossing, folding, flattening, or stable inverse mapping: "
                + $"crossedValid={unrestricted.IsValid}, crossedChanged={unrestricted != identity}, "
                + $"crossedTopLeft={unrestricted.TopLeft}, flattenedValid={flattened.IsValid}, "
                + $"flattenedBounds={flattened.Bounds}, inverse={unrestrictedInverse}, "
                + $"remapError={unrestrictedRemapError:0.######}.");
        static float DistortPointDistance(PointF first, PointF second)
        {
            var dx = first.X - second.X;
            var dy = first.Y - second.Y;
            return MathF.Sqrt(dx * dx + dy * dy);
        }

        static float DistortDistanceToSegment(PointF point, PointF start, PointF end)
        {
            var dx = end.X - start.X;
            var dy = end.Y - start.Y;
            var lengthSquared = dx * dx + dy * dy;
            if (lengthSquared <= 0.000001f) return DistortPointDistance(point, start);
            var amount = Math.Clamp(
                ((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared,
                0f,
                1f);
            return DistortPointDistance(
                point,
                new PointF(start.X + dx * amount, start.Y + dy * amount));
        }

        var persistentWarp = new DistortWarp(source, identity);
        AssertTimeline(
            identity.TryInsertAnchor(
                DistortSide.Top,
                0.5f,
                out var insertedEnvelope,
                out var insertedHandle),
            "Ctrl insertion could not split a valid distort boundary.");
        var insertionPreservedBoundary = Enumerable.Range(0, 41).All(index =>
        {
            var t = index / 40f;
            var before = identity.BoundaryPoint(DistortSide.Top, t);
            var after = insertedEnvelope.BoundaryPoint(DistortSide.Top, t);
            return DistortPointDistance(before, after) <= 0.001f;
        });
        var controlHandle = insertedHandle with { Kind = DistortHandleKind.OutgoingControl };
        insertedEnvelope.TryGetHandlePosition(controlHandle, out var controlStart);
        var curvedEnvelope = insertedEnvelope.WithHandle(
            controlHandle,
            controlStart,
            new PointF(controlStart.X + 8, controlStart.Y - 12),
            preserveSmoothTangent: false);
        var curvedWarp = persistentWarp.WithEnvelope(curvedEnvelope);
        var sourceSample = new PointF(25, 18);
        var mappedSample = curvedWarp.Map(sourceSample);
        AssertTimeline(
            insertionPreservedBoundary
            && insertedEnvelope.GetAnchors(DistortSide.Top).Length == 3
            && curvedEnvelope.IsValid
            && mappedSample != sourceSample
            && curvedWarp.TryInverseMap(mappedSample, out var inverseSample)
            && DistortPointDistance(sourceSample, inverseSample) <= 0.05f,
            "Persistent cubic distortion did not preserve insertion geometry, editable handles, or stable inverse mapping.");

        var persistentScene = new VectorScene();
        persistentScene.CreateEmpty();
        var persistentObject = persistentScene.AddObject(
            0,
            PointF.Empty,
            new SizeF(200, 120),
            0,
            8,
            Color.Coral,
            Color.White,
            4,
            ShapeKind.Rectangle);
        var rawBounds = persistentScene.GetRawObjectWorldBounds(persistentObject);
        persistentScene.SetObjectDistortions(persistentObject, [curvedWarp]);
        var hasDistortedRectangleGeometry = persistentScene.TryBuildDistortedVectorGeometry(
            persistentObject,
            [curvedWarp],
            out var distortedRectangleGeometry);
        var rebuiltRectangleBoundary = persistentScene.GetDistortedObjectBoundaryContours(persistentObject)
            .FirstOrDefault() ?? [];
        var sourceRectangleBoundary = persistentScene.GetObjectBoundaryContours(persistentObject)
            .FirstOrDefault() ?? [];
        var maximumRectangleBoundaryError = 0f;
        for (var segment = 0; segment < sourceRectangleBoundary.Length - 1; segment++)
        {
            for (var sample = 0; sample <= 16; sample++)
            {
                var amount = sample / 16f;
                var sourcePoint = new PointF(
                    sourceRectangleBoundary[segment].X
                        + (sourceRectangleBoundary[segment + 1].X - sourceRectangleBoundary[segment].X) * amount,
                    sourceRectangleBoundary[segment].Y
                        + (sourceRectangleBoundary[segment + 1].Y - sourceRectangleBoundary[segment].Y) * amount);
                var expected = curvedWarp.Map(sourcePoint);
                var nearest = float.MaxValue;
                for (var edge = 0; edge < rebuiltRectangleBoundary.Length - 1; edge++)
                {
                    nearest = Math.Min(
                        nearest,
                        DistortDistanceToSegment(
                            expected,
                            rebuiltRectangleBoundary[edge],
                            rebuiltRectangleBoundary[edge + 1]));
                }
                maximumRectangleBoundaryError = Math.Max(maximumRectangleBoundaryError, nearest);
            }
        }
        var persistentSnapshot = persistentScene.CreateSnapshot();
        var restoredPersistentScene = new VectorScene();
        restoredPersistentScene.RestoreSnapshot(persistentSnapshot);
        var instanceWithDistortion = new DrawingObjectInstanceDefinition
        {
            DrawingObjectId = "distort-source",
            SceneLayerId = "distort-layer",
            Distortion = curvedWarp
        };
        var clonedInstance = instanceWithDistortion.Clone();
        AssertTimeline(
            restoredPersistentScene.TryGetObjectDistortions(persistentObject, out var restoredDistortions)
            && restoredDistortions.Length == 1
            && restoredDistortions[0] == curvedWarp
            && restoredPersistentScene.GetRawObjectWorldBounds(persistentObject) == rawBounds
            && restoredPersistentScene.ShapeKind[persistentObject] == ShapeKind.Rectangle
            && hasDistortedRectangleGeometry
            && distortedRectangleGeometry.ClosedContours.Length == 1
            && distortedRectangleGeometry.ClosedContours[0].Length >= 4
            && !distortedRectangleGeometry.HasOpenStroke
            && maximumRectangleBoundaryError <= 0.75f
            && clonedInstance.Distortion == curvedWarp,
            "Distortion parameters did not survive object snapshots and packaged-instance cloning without replacing source geometry.");

        var lineScene = new VectorScene();
        lineScene.CreateEmpty();
        var lineObject = lineScene.AddObject(
            0,
            PointF.Empty,
            new SizeF(200, 80),
            0,
            0,
            Color.Transparent,
            Color.White,
            10,
            ShapeKind.Line);
        var lineSource = TransformOverlayFrame.FromBounds(lineScene.GetRawObjectWorldBounds(lineObject));
        var lineEnvelope = DistortEnvelope.FromBounds(lineSource.Bounds);
        var lineWarp = new DistortWarp(
            lineSource,
            lineEnvelope.WithHandle(
                TransformHandleKind.TopRight,
                lineEnvelope.TopRight,
                new PointF(lineEnvelope.TopRight.X + 36, lineEnvelope.TopRight.Y - 28)));
        lineScene.SetObjectDistortions(lineObject, [lineWarp]);
        var lineStart = new PointF(
            lineScene.X[lineObject] - lineScene.Width[lineObject] * 0.5f,
            lineScene.Y[lineObject]);
        var lineEnd = new PointF(
            lineScene.X[lineObject] + lineScene.Width[lineObject] * 0.5f,
            lineScene.Y[lineObject]);
        var hasDistortedLineGeometry = lineScene.TryBuildDistortedVectorGeometry(
            lineObject,
            [lineWarp],
            out var distortedLineGeometry);
        var distortedLineContours = lineScene.GetDistortedObjectBoundaryContours(lineObject);
        using var distortedLineStage = new StageControl(lineScene) { Size = new Size(800, 600) };
        var lineProbeSegment = distortedLineGeometry.OpenStrokeSegments[
            distortedLineGeometry.OpenStrokeSegments.Length / 2];
        var lineProbe = new PointF(
            (lineProbeSegment.Start.X
                + 3 * lineProbeSegment.Control1.X
                + 3 * lineProbeSegment.Control2.X
                + lineProbeSegment.End.X) / 8,
            (lineProbeSegment.Start.Y
                + 3 * lineProbeSegment.Control1.Y
                + 3 * lineProbeSegment.Control2.Y
                + lineProbeSegment.End.Y) / 8);
        var rawLineHit = new DrawingElementHit(
            new DrawingElementKey(lineObject, DrawingElementKind.Stroke, 0),
            0,
            0,
            1);
        var presentedLineStart = PointF.Empty;
        var presentedLineControl1 = PointF.Empty;
        var presentedLineControl2 = PointF.Empty;
        var presentedLineEnd = PointF.Empty;
        var resolvedLineHover = distortedLineStage.TryResolveEditableBezierHit(
            Point.Round(distortedLineStage.WorldToScreen(lineProbe.X, lineProbe.Y)),
            rawLineHit,
            out var presentedLineHit);
        var exposedLineHover = resolvedLineHover
            && distortedLineStage.TryGetEditableBezierWorldPoints(
                presentedLineHit,
                out presentedLineStart,
                out presentedLineControl1,
                out presentedLineControl2,
                out presentedLineEnd);
        var selectedPresentedLine = exposedLineHover
            && (uint)presentedLineHit.PresentedBezierSegmentIndex
                < distortedLineGeometry.OpenStrokeSegments.Length
                ? distortedLineGeometry.OpenStrokeSegments[presentedLineHit.PresentedBezierSegmentIndex]
                : default;
        var sourceLineHover = StageControl.ResolvePresentedBezierSourceHit(presentedLineHit);
        var selectedLineProvenance = exposedLineHover
            && (uint)presentedLineHit.PresentedBezierSegmentIndex
                < distortedLineGeometry.OpenStrokeProvenance.Length
                ? distortedLineGeometry.OpenStrokeProvenance[presentedLineHit.PresentedBezierSegmentIndex]
                : default;
        var presentedLineControlHit = exposedLineHover
            ? distortedLineStage.HitTestLineElementHandle(
                Point.Round(distortedLineStage.WorldToScreen(
                    presentedLineControl1.X,
                    presentedLineControl1.Y)),
                presentedLineHit)
            : EditHandleKind.None;

        var fillPieces = persistentScene.GetExposedFillBezierSegmentPieces(
            persistentObject,
            0,
            includeCoincidentStrokes: true);
        using var distortedFillStage = new StageControl(persistentScene) { Size = new Size(800, 600) };
        distortedFillStage.SetFillEdgeBezierOverlay(
            persistentObject,
            fillPieces.Select(piece => new FillEdgeBezierOverlaySegment(
                piece.PieceIndex,
                piece.Start,
                piece.Control1,
                piece.Control2,
                piece.End)).ToArray(),
            fillPieces.Length > 0 ? fillPieces[0].PieceIndex : -1);
        var presentedFillEdges = distortedFillStage.FillEdgeBezierOverlaySegments.ToArray();
        var expectedFirstFillEdges = fillPieces.Length > 0
            ? VectorScene.BuildDistortedBezierSegmentsWithProvenance(
                [new CubicBoundarySegment(
                    fillPieces[0].Start,
                    fillPieces[0].Control1,
                    fillPieces[0].Control2,
                    fillPieces[0].End)],
                [curvedWarp])
            : [];
        var fillEdgeHit = presentedFillEdges.Length > 0
            ? distortedFillStage.HitTestFillEdgeBezierOverlay(
                Point.Round(distortedFillStage.WorldToScreen(
                    presentedFillEdges[0].Start.X,
                    presentedFillEdges[0].Start.Y)))
            : FillEdgeBezierOverlayHit.None;
        var inverseDisplayPoint = persistentScene.TryInverseMapObjectPoint(
            persistentObject,
            curvedWarp.Map(sourceSample),
            out var inverseObjectPoint);
        var sourceBoundaryMidpoint = sourceRectangleBoundary.Length >= 2
            ? new PointF(
                (sourceRectangleBoundary[0].X + sourceRectangleBoundary[1].X) * 0.5f,
                (sourceRectangleBoundary[0].Y + sourceRectangleBoundary[1].Y) * 0.5f)
            : PointF.Empty;
        var presentedBoundaryProbe = curvedWarp.Map(sourceBoundaryMidpoint);
        var rawBoundaryHit = persistentScene.HitTestElement(presentedBoundaryProbe, 0, toleranceWorld: 2);
        var hasSourceBoundary = persistentScene.TryGetBoundaryBezierSegment(
            rawBoundaryHit,
            0,
            out var sourceBoundarySegment);
        var expectedPresentedBoundary = hasSourceBoundary
            ? VectorScene.BuildDistortedBezierSegmentsWithProvenance(
                [sourceBoundarySegment],
                [curvedWarp])
            : [];
        var resolvedBoundaryHover = distortedFillStage.TryResolveEditableBezierHit(
            Point.Round(distortedFillStage.WorldToScreen(
                presentedBoundaryProbe.X,
                presentedBoundaryProbe.Y)),
            rawBoundaryHit,
            out var presentedBoundaryHit);
        var presentedBoundarySegments = distortedFillStage.GetPresentedEditableBezierWorldSegments(
            rawBoundaryHit);
        var presentedBoundaryControl1 = PointF.Empty;
        var exposedBoundaryHover = resolvedBoundaryHover
            && distortedFillStage.TryGetEditableBezierWorldPoints(
                presentedBoundaryHit,
                out _,
                out presentedBoundaryControl1,
                out _,
                out _);
        var boundaryControlHit = exposedBoundaryHover
            ? distortedFillStage.HitTestLineElementHandle(
                Point.Round(distortedFillStage.WorldToScreen(
                    presentedBoundaryControl1.X,
                    presentedBoundaryControl1.Y)),
                presentedBoundaryHit)
            : EditHandleKind.None;
        var sourceBoundaryHover = StageControl.ResolvePresentedBezierSourceHit(presentedBoundaryHit);
        var selectedBoundaryProvenance = resolvedBoundaryHover
            && (uint)presentedBoundaryHit.PresentedBezierSegmentIndex < expectedPresentedBoundary.Length
                ? expectedPresentedBoundary[presentedBoundaryHit.PresentedBezierSegmentIndex]
                : default;
        var expectedBoundarySourceStart = rawBoundaryHit.StartT
            + (rawBoundaryHit.EndT - rawBoundaryHit.StartT) * selectedBoundaryProvenance.SourceStartT;
        var expectedBoundarySourceEnd = rawBoundaryHit.StartT
            + (rawBoundaryHit.EndT - rawBoundaryHit.StartT) * selectedBoundaryProvenance.SourceEndT;
        AssertTimeline(
            hasDistortedLineGeometry
            && !distortedLineGeometry.HasClosedContours
            && distortedLineGeometry.OpenStrokeSegments.Length > 0
            && distortedLineGeometry.OpenStrokeProvenance.Length
                == distortedLineGeometry.OpenStrokeSegments.Length
            && DistortPointDistance(
                distortedLineGeometry.OpenStrokeSegments[0].Start,
                lineWarp.Map(lineStart)) <= 0.01f
            && DistortPointDistance(
                distortedLineGeometry.OpenStrokeSegments[^1].End,
                lineWarp.Map(lineEnd)) <= 0.01f
            && distortedLineContours.Length == 1
            && distortedLineContours[0].Length >= 2
            && distortedLineContours[0][0] != distortedLineContours[0][^1]
            && exposedLineHover
            && selectedPresentedLine == new CubicBoundarySegment(
                presentedLineStart,
                presentedLineControl1,
                presentedLineControl2,
                presentedLineEnd)
            && Math.Abs(sourceLineHover.StartT - selectedLineProvenance.SourceStartT) <= 0.0001f
            && Math.Abs(sourceLineHover.EndT - selectedLineProvenance.SourceEndT) <= 0.0001f
            && presentedLineControlHit != EditHandleKind.None
            && fillPieces.Length > 0
            && presentedFillEdges.Length >= fillPieces.Length
            && expectedFirstFillEdges.Length > 0
            && presentedFillEdges[0] == new FillEdgeBezierOverlaySegment(
                fillPieces[0].PieceIndex,
                expectedFirstFillEdges[0].Curve.Start,
                expectedFirstFillEdges[0].Curve.Control1,
                expectedFirstFillEdges[0].Curve.Control2,
                expectedFirstFillEdges[0].Curve.End,
                expectedFirstFillEdges[0].SourceStartT,
                expectedFirstFillEdges[0].SourceEndT)
            && fillEdgeHit.IsValid
            && fillEdgeHit.PartIndex == fillPieces[0].PieceIndex
            && inverseDisplayPoint
            && DistortPointDistance(sourceSample, inverseObjectPoint) <= 0.05f
            && rawBoundaryHit.Key.Kind == DrawingElementKind.BoundaryStroke
            && expectedPresentedBoundary.Length > 0
            && presentedBoundarySegments.SequenceEqual(
                expectedPresentedBoundary.Select(segment => segment.Curve))
            && exposedBoundaryHover
            && boundaryControlHit != EditHandleKind.None
            && Math.Abs(sourceBoundaryHover.StartT - expectedBoundarySourceStart) <= 0.0001f
            && Math.Abs(sourceBoundaryHover.EndT - expectedBoundarySourceEnd) <= 0.0001f,
            $"Distorted vector editing did not share rebuilt Bezier geometry across rendering, hover, fill-edge controls, boundary strokes, and inverse-mapped edits: hover={resolvedLineHover}/{exposedLineHover}, index={presentedLineHit.PresentedBezierSegmentIndex}, source={sourceLineHover.StartT:0.0000}-{sourceLineHover.EndT:0.0000}, expected={selectedLineProvenance.SourceStartT:0.0000}-{selectedLineProvenance.SourceEndT:0.0000}, handle={presentedLineControlHit}, fill={fillPieces.Length}/{presentedFillEdges.Length}/{expectedFirstFillEdges.Length}, fillHit={fillEdgeHit}, boundary={rawBoundaryHit.Key.Kind}/{resolvedBoundaryHover}/{presentedBoundarySegments.Length}/{expectedPresentedBoundary.Length}/{boundaryControlHit}, boundarySource={sourceBoundaryHover.StartT:0.0000}-{sourceBoundaryHover.EndT:0.0000}/{expectedBoundarySourceStart:0.0000}-{expectedBoundarySourceEnd:0.0000}, inverse={inverseDisplayPoint}.");
        Console.WriteLine("distort_envelope_regression=ok");
    }

    private static void RunLassoPreviewStateRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        using var stage = new StageControl(scene) { Size = new Size(320, 240) };
        var input = new List<Point>
        {
            new(24, 32),
            new(180, 36),
            new(164, 168),
            new(32, 152)
        };
        var expected = input.ToArray();

        stage.SetLassoPreview(input, closed: false);
        var firstSnapshot = stage.LassoPreviewPoints;
        input[0] = new Point(280, 220);
        if (!stage.LassoPreviewVisible
            || stage.LassoPreviewClosed
            || ReferenceEquals(firstSnapshot, input)
            || !firstSnapshot.SequenceEqual(expected))
        {
            throw new InvalidOperationException(
                "Lasso preview did not copy its input points or preserve the open preview state.");
        }

        stage.SetLassoPreview(expected, closed: false);
        if (!ReferenceEquals(firstSnapshot, stage.LassoPreviewPoints)
            || !stage.LassoPreviewPoints.SequenceEqual(expected)
            || stage.LassoPreviewClosed)
        {
            throw new InvalidOperationException(
                "An unchanged lasso preview input caused an unnecessary state replacement.");
        }

        stage.SetLassoPreview(expected, closed: true);
        if (!stage.LassoPreviewVisible
            || !stage.LassoPreviewClosed
            || !stage.LassoPreviewPoints.SequenceEqual(expected))
        {
            throw new InvalidOperationException("Lasso preview did not transition to its closed state.");
        }

        stage.ClearLassoPreview();
        if (stage.LassoPreviewVisible
            || stage.LassoPreviewClosed
            || stage.LassoPreviewPoints.Count != 0)
        {
            throw new InvalidOperationException("Clearing the lasso preview left stale points or visibility state.");
        }

        var incrementalPoints = new List<Point> { new(40, 48) };
        stage.SetIncrementalLassoPreview(incrementalPoints, cursor: null, closed: false);
        var incrementalSnapshot = stage.LassoPreviewPoints;
        if (stage.LassoPreviewVisible || incrementalSnapshot.Count != 1)
        {
            throw new InvalidOperationException("A one-point incremental lasso preview became visible.");
        }

        incrementalPoints.Add(new Point(132, 52));
        stage.SetIncrementalLassoPreview(
            incrementalPoints,
            cursor: new Point(148, 128),
            closed: true);
        if (!stage.LassoPreviewVisible
            || !stage.LassoPreviewClosed
            || !ReferenceEquals(incrementalSnapshot, stage.LassoPreviewPoints)
            || !stage.LassoPreviewPoints.SequenceEqual(
                [incrementalPoints[0], incrementalPoints[1], new Point(148, 128)]))
        {
            throw new InvalidOperationException(
                "Incremental lasso preview replaced its point view or failed to close with a transient cursor point.");
        }

        stage.SetIncrementalLassoPreview(
            incrementalPoints,
            cursor: new Point(156, 136),
            closed: true);
        if (!ReferenceEquals(incrementalSnapshot, stage.LassoPreviewPoints)
            || stage.LassoPreviewPoints.Count != 3
            || stage.LassoPreviewPoints[0] != incrementalPoints[0]
            || stage.LassoPreviewPoints[1] != incrementalPoints[1]
            || stage.LassoPreviewPoints[2] != new Point(156, 136))
        {
            throw new InvalidOperationException(
                "Updating the incremental lasso cursor did not replace only the transient endpoint.");
        }

        stage.ClearLassoPreview();

        Console.WriteLine("lasso_preview_state=ok");
    }

    private static void RunLassoMixedSelectionPointerRegression()
    {
        const System.Reflection.BindingFlags privateInstance =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var sceneField = RequireField(typeof(MainForm), "_scene");
        var stageField = RequireField(typeof(MainForm), "_stage");
        var selectedObjectsField = RequireField(typeof(MainForm), "_selectedObjects");
        var selectedObjectField = RequireField(typeof(MainForm), "_selectedObject");
        var selectedElementsField = RequireField(typeof(MainForm), "_selectedElements");
        var selectedElementField = RequireField(typeof(MainForm), "_selectedElement");
        var lassoPointerActiveField = RequireField(typeof(MainForm), "_lassoPointerActive");
        var activateTool = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");

        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.Show();
        Application.DoEvents();
        var project = (VectorProject)typeof(MainForm).GetField("_project", privateInstance)!.GetValue(form)!;
        var symbol = project.AddDrawingObject("Lasso symbol editor regression");
        if (typeof(MainForm).GetMethod("OpenDrawingObjectEditor", privateInstance)!
                .Invoke(form, [symbol.Id]) is not true)
            throw new InvalidOperationException("Lasso regression could not open the symbol editor.");
        Application.DoEvents();
        var scene = sceneField.GetValue(form) as VectorScene
            ?? throw new InvalidOperationException("Lasso pointer regression did not find the drawing scene.");
        var stage = stageField.GetValue(form) as StageControl
            ?? throw new InvalidOperationException("Lasso pointer regression did not find the Stage.");
        stage.Size = new Size(960, 640);
        stage.CreateControl();
        if (!ReferenceEquals(scene, symbol.Scene) || !ReferenceEquals(stage.Scene, symbol.Scene))
            throw new InvalidOperationException("Lasso regression is not bound to the opened symbol.");

        scene.CreateEmpty();
        var wholeObject = scene.AddObject(
            0,
            new PointF(2_500, -1_500),
            new SizeF(800, 800),
            0,
            50,
            Color.Teal,
            Color.Coral,
            8,
            ShapeKind.Rectangle);
        var splitStroke = AddTopologyLine(
            scene,
            0,
            new PointF(500, 0),
            new PointF(5_000, 0));
        AddTopologyLine(
            scene,
            0,
            new PointF(-4_000, -4_000),
            new PointF(-4_000, 4_000));
        scene.CompleteDeferredBuild();

        activateTool.Invoke(form, [ToolMode.FreehandLasso]);
        Application.DoEvents();
        Point ScreenPoint(PointF world) => Point.Round(stage.WorldToScreen(world.X, world.Y));
        var lasso = new[]
        {
            ScreenPoint(new PointF(-100, -3_000)),
            ScreenPoint(new PointF(5_200, -3_000)),
            ScreenPoint(new PointF(5_200, 1_000)),
            ScreenPoint(new PointF(-100, 1_000))
        };
        mouseDown.Invoke(
            form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, lasso[0].X, lasso[0].Y, 0)]);
        var hover = ScreenPoint(new PointF(-4_500, -4_500));
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.None, 0, hover.X, hover.Y, 0)]);
        AssertTimeline(stage.LassoPreviewPoints.SequenceEqual(new[] { lasso[0] }),
            "A buttonless move added a vertex to the active freehand lasso.");
        for (var index = 1; index < lasso.Length; index++)
        {
            mouseMove.Invoke(
                form,
                [stage, new MouseEventArgs(MouseButtons.Left, 0, lasso[index].X, lasso[index].Y, 0)]);
            Application.DoEvents();
        }
        mouseUp.Invoke(
            form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, lasso[0].X, lasso[0].Y, 0)]);
        Application.DoEvents();

        var selectedObjects = selectedObjectsField.GetValue(form) as IReadOnlyList<int>
            ?? throw new InvalidOperationException("Lasso pointer regression did not expose selected objects.");
        var selectedElements = selectedElementsField.GetValue(form) as IReadOnlyList<DrawingElementHit>
            ?? throw new InvalidOperationException("Lasso pointer regression did not expose selected elements.");
        var expectedElement = new DrawingElementKey(splitStroke, DrawingElementKind.Stroke, 0);
        var expectedFill = new DrawingElementKey(wholeObject, DrawingElementKind.Fill, 0);
        var expectedElements = scene.GetBoundaryParts(wholeObject, 0)
            .Select(part => new DrawingElementKey(wholeObject, DrawingElementKind.BoundaryStroke, part.PartIndex))
            .Append(expectedFill)
            .Append(expectedElement)
            .ToHashSet();
        if (selectedObjects.Count != 2
            || !selectedObjects.ToHashSet().SetEquals([wholeObject, splitStroke])
            || !selectedElements.Select(hit => hit.Key).ToHashSet().SetEquals(expectedElements)
            || !stage.SelectedElements.Select(hit => hit.Key).ToHashSet().SetEquals(expectedElements)
            || stage.GetSelectedFillPartContours(
                selectedElements.Single(hit => hit.Key == expectedFill)).Length == 0
            || selectedObjectField.GetValue(form) is not int primaryObject
            || primaryObject != splitStroke
            || selectedElementField.GetValue(form) is not DrawingElementHit primaryElement
            || primaryElement.Key != expectedElement
            || scene.ObjectCount != 3
            || lassoPointerActiveField.GetValue(form) is not false
            || stage.LassoPreviewVisible)
        {
            throw new InvalidOperationException(
                "Lasso selection did not retain the enclosed fill, its boundary, and a stroke together.");
        }

        var dragStart = ScreenPoint(new PointF(2_500, -1_500));
        var dragEnd = new Point(dragStart.X + 40, dragStart.Y + 32);
        var dragStartWorld = stage.ScreenToWorld(dragStart);
        var dragEndWorld = stage.ScreenToWorld(dragEnd);
        var offset = new PointF(dragEndWorld.X - dragStartWorld.X, dragEndWorld.Y - dragStartWorld.Y);
        activateTool.Invoke(form, [ToolMode.Select]);
        mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, dragStart.X, dragStart.Y, 0)]);
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, dragEnd.X, dragEnd.Y, 0)]);
        mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, dragEnd.X, dragEnd.Y, 0)]);
        var movedStroke = scene.HitTestElement(new PointF(2_500 + offset.X, offset.Y), 0, toleranceWorld: 1);
        var movedBoundary = scene.HitTestElement(new PointF(2_500 + offset.X, -1_900 + offset.Y), 0, toleranceWorld: 1);
        if (Math.Abs(scene.X[wholeObject] - (2_500 + offset.X)) > 1
            || Math.Abs(scene.Y[wholeObject] - (-1_500 + offset.Y)) > 1
            || !movedStroke.IsValid || !selectedObjects.Contains(movedStroke.Key.ObjectIndex)
            || !movedBoundary.IsValid || !selectedObjects.Contains(movedBoundary.Key.ObjectIndex)
            || selectedObjects.Count != expectedElements.Count)
        {
            throw new InvalidOperationException("Dragging a lasso selection lost its fill, boundary, or stroke.");
        }

        var undoLastEdit = RequireMethod(typeof(MainForm), "UndoLastEdit");
        if (undoLastEdit.Invoke(form, null) is not true
            || scene.ObjectCount != 3
            || scene.X[wholeObject] != 2_500 || scene.Y[wholeObject] != -1_500
            || scene.Stroke[wholeObject] != 50
            || scene.StrokeArgb[wholeObject] != Color.Coral.ToArgb())
        {
            throw new InvalidOperationException("Undo did not restore the lasso selection's original fill and stroke topology.");
        }

        Console.WriteLine("lasso_mixed_selection_pointer=ok");

        var commandKey = RequireMethod(typeof(MainForm), "HandleLassoCommandKey");
        var lassoPointsField = RequireField(typeof(MainForm), "_lassoScreenPoints");
        var lassoDownField = RequireField(typeof(MainForm), "_lassoPointerDown");
        var clearSelection = RequireMethod(typeof(MainForm), "ClearSelection", [typeof(bool)]);
        var points = (IReadOnlyList<Point>)lassoPointsField.GetValue(form)!;
        const uint mouseDownMessage = 0x0201;
        const uint mouseUpMessage = 0x0202;
        void SendMouse(uint message, Point point, bool pressed = false)
        {
            var coordinates = (point.X & 0xffff) | ((point.Y & 0xffff) << 16);
            SendLassoMouseMessage(stage.Handle, message, pressed ? 1 : 0, coordinates);
            Application.DoEvents();
        }
        void ClickVertex(Point point, int expectedCount)
        {
            SendMouse(mouseDownMessage, point, pressed: true);
            if (!stage.Capture || lassoDownField.GetValue(form) is not true)
                throw new InvalidOperationException("A polygon vertex press did not capture the Stage.");
            SendMouse(mouseUpMessage, point);
            if (stage.Capture || lassoDownField.GetValue(form) is not false
                || lassoPointerActiveField.GetValue(form) is not true || points.Count != expectedCount)
                throw new InvalidOperationException("Native mouse-up discarded polygon vertices when WinForms released capture.");
        }
        void AssertEnded(string context)
        {
            if (lassoPointerActiveField.GetValue(form) is not false
                || points.Count != 0 || stage.LassoPreviewVisible || stage.Capture)
                throw new InvalidOperationException(
                    $"Polygon lasso {context} left stale state: active={lassoPointerActiveField.GetValue(form)}, "
                    + $"points={points.Count}, preview={stage.LassoPreviewVisible}, capture={stage.Capture}.");
        }

        scene.CreateEmpty();
        var polygonFill = scene.AddObject(
            0, PointF.Empty, new SizeF(1_000, 1_000), 0, 0, Color.Teal, 8, ShapeKind.Rectangle);
        var vertices = new[]
        {
            ScreenPoint(new PointF(-2_000, -2_000)),
            ScreenPoint(new PointF(2_000, -2_000)),
            ScreenPoint(new PointF(2_000, 2_000)),
            ScreenPoint(new PointF(-2_000, 2_000))
        };
        var expectedPolygonFill = new DrawingElementKey(polygonFill, DrawingElementKind.Fill, 0);
        foreach (var completion in new[] { "enter", "start", "double-click" })
        {
            clearSelection.Invoke(form, [false]);
            activateTool.Invoke(form, [ToolMode.PolygonLasso]);
            for (var index = 0; index < vertices.Length; index++) ClickVertex(vertices[index], index + 1);
            var cursor = new Point(vertices[^1].X + 14, vertices[^1].Y + 9);
            SendMouse(0x0200, cursor);
            if (!stage.LassoPreviewVisible || stage.LassoPreviewPoints[^1] != cursor)
                throw new InvalidOperationException("Polygon lasso stopped previewing between clicks.");
            if (completion == "enter") commandKey.Invoke(form, [Keys.Enter]);
            else if (completion == "start")
            {
                SendMouse(mouseDownMessage, vertices[0], pressed: true);
                SendMouse(mouseUpMessage, vertices[0]);
            }
            else
            {
                SendMouse(mouseDownMessage, vertices[^1], pressed: true);
                // Native double-click recognition needs a visible desktop; route the Stage event explicitly.
                typeof(Control).GetMethod("OnMouseDoubleClick", privateInstance)!.Invoke(stage,
                    [new MouseEventArgs(MouseButtons.Left, 2, vertices[^1].X, vertices[^1].Y, 0)]);
                SendMouse(mouseUpMessage, vertices[^1]);
            }
            AssertEnded(completion);
            if (stage.SelectedElements.Count != 1 || stage.SelectedElement.Key != expectedPolygonFill
                || stage.GetSelectedFillPartContours().Length == 0)
                throw new InvalidOperationException($"Polygon lasso {completion} did not select the enclosed fill.");
        }

        foreach (var cancellation in new[] { "escape", "right", "capture", "tool", "frame", "context", "deactivate" })
        {
            activateTool.Invoke(form, [ToolMode.PolygonLasso]);
            ClickVertex(vertices[0], 1);
            ClickVertex(vertices[1], 2);
            if (cancellation == "escape") commandKey.Invoke(form, [Keys.Escape]);
            else if (cancellation == "right")
            {
                SendMouse(0x0204, vertices[1]);
                SendMouse(0x0205, vertices[1]);
            }
            else if (cancellation == "capture")
            {
                SendMouse(mouseDownMessage, vertices[2], pressed: true);
                stage.Capture = false;
                SendMouse(mouseUpMessage, vertices[2]);
            }
            else if (cancellation == "tool") activateTool.Invoke(form, [ToolMode.Select]);
            else
            {
                var method = cancellation switch
                {
                    "frame" => "FinishPointerInteractionForFrameChange",
                    "context" => "FinishPointerInteractionForContextChange",
                    _ => "OnDeactivate"
                };
                typeof(MainForm).GetMethod(method, privateInstance)!.Invoke(
                    form, cancellation == "deactivate" ? [EventArgs.Empty] : null);
            }
            AssertEnded(cancellation);
            if (stage.SelectedElement.Key != expectedPolygonFill)
                throw new InvalidOperationException($"Polygon lasso {cancellation} changed the previous selection.");
        }
        Console.WriteLine("polygon_lasso_native_pointer=ok");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendLassoMouseMessage(nint window, uint message, nint wParam, nint lParam);

    private static void RunLassoPartialSymbolPointerRegression()
    {
        const System.Reflection.BindingFlags privateInstance =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        object Field(MainForm form, string name) => typeof(MainForm).GetField(name, privateInstance)!.GetValue(form)!;
        object? Call(MainForm form, string name, params object?[] arguments) =>
            typeof(MainForm).GetMethod(name, privateInstance)!.Invoke(form, arguments);
        var activateTool = typeof(MainForm).GetMethod("ActivateTool", privateInstance, null, [typeof(ToolMode)], null)!;

        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.Show();
        Application.DoEvents();
        var project = (VectorProject)Field(form, "_project");
        var symbol = project.AddDrawingObject("Lasso partial symbol regression");
        if (Call(form, "OpenDrawingObjectEditor", symbol.Id) is not true)
            throw new InvalidOperationException("Partial lasso regression could not open the symbol editor.");
        Application.DoEvents();
        var stage = (StageControl)Field(form, "_stage");
        var scene = (VectorScene)Field(form, "_scene");
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 7.21f });
        var center = new Point(stage.Width / 2, stage.Height / 2 + 20);
        void SendMouse(uint message, Point point, bool pressed = false)
        {
            if (message == 0x0200)
            {
                // WinForms reads physical button state for WM_MOUSEMOVE, ignoring synthetic wParam.
                typeof(Control).GetMethod("OnMouseMove", privateInstance)!.Invoke(stage,
                    [new MouseEventArgs(pressed ? MouseButtons.Left : MouseButtons.None, 0, point.X, point.Y, 0)]);
            }
            else
            {
                SendLassoMouseMessage(stage.Handle, message, pressed ? 1 : 0,
                    (point.X & 0xffff) | ((point.Y & 0xffff) << 16));
            }
            Application.DoEvents();
        }
        void ActivateSelectionTool(ToolMode tool)
        {
            var group = Field(form, tool is ToolMode.PolygonLasso or ToolMode.FreehandLasso
                ? "_lassoToolGroup" : "_selectionToolGroup");
            var groupType = group.GetType();
            ((Button)groupType.GetProperty("ParentButton")!.GetValue(group)!).PerformClick();
            var buttons = (Dictionary<ToolMode, Button>)groupType.GetProperty("FlyoutButtons")!.GetValue(group)!;
            buttons[tool].PerformClick();
            Application.DoEvents();
            if (!Equals(Field(form, "_tool"), tool))
                throw new InvalidOperationException($"The selection flyout did not activate {tool}.");
        }
        var polygon = new[]
        {
            new Point(center.X, center.Y - 65),
            new Point(center.X + 75, center.Y),
            new Point(center.X, center.Y + 65),
            new Point(center.X - 75, center.Y)
        };
        void SelectPartialFill(ToolMode tool, Point[]? path = null, bool additive = false)
        {
            var selectionPolygon = path ?? polygon;
            ActivateSelectionTool(tool);
            SendMouse(0x0201, selectionPolygon[0], pressed: true);
            if (additive)
                typeof(MainForm).GetField("_lassoAdditiveSelection", privateInstance)!.SetValue(form, true);
            if (tool == ToolMode.FreehandLasso)
            {
                foreach (var point in selectionPolygon.Skip(1)) SendMouse(0x0200, point, pressed: true);
                SendMouse(0x0202, selectionPolygon[0]);
            }
            else
            {
                SendMouse(0x0202, selectionPolygon[0]);
                foreach (var point in selectionPolygon.Skip(1).Append(selectionPolygon[0]))
                {
                    SendMouse(0x0201, point, pressed: true);
                    SendMouse(0x0202, point);
                }
            }
        }

        activateTool.Invoke(form, [ToolMode.Rectangle]);
        SendMouse(0x0201, new Point(center.X - 140, center.Y - 100), pressed: true);
        SendMouse(0x0200, new Point(center.X + 140, center.Y + 100), pressed: true);
        SendMouse(0x0202, new Point(center.X + 140, center.Y + 100));
        if (!ReferenceEquals(stage.Scene, symbol.Scene) || scene.ObjectCount != 1)
            throw new InvalidOperationException("The symbol's native drawing gesture did not create a rectangle.");
        Call(form, "ClearSelection", false);
        var originalShape = scene.ShapeKind[0];
        var originalBounds = scene.GetObjectWorldBounds(0);
        var originalArgb = scene.Argb[0];
        var originalStrokeArgb = scene.StrokeArgb[0];
        var originalStroke = scene.Stroke[0];
        var originalFillPartCount = scene.GetFillParts(0, 0).Length;
        var centerWorld = stage.ScreenToWorld(center);
        var cornerWorld = stage.ScreenToWorld(new Point(center.X + 65, center.Y + 55));
        var outerWorld = stage.ScreenToWorld(new Point(center.X + 110, center.Y));
        foreach (var tool in new[] { ToolMode.FreehandLasso, ToolMode.PolygonLasso })
        {
            SelectPartialFill(tool);
            var selected = (IReadOnlyList<int>)Field(form, "_selectedObjects");
            var fill = selected.Where(index => scene.HasFill(index) && scene.FillContainsPoint(index, centerWorld))
                .SingleOrDefault(-1);
            if (fill < 0 || scene.ObjectCount <= 1
                || scene.FillContainsPoint(fill, cornerWorld)
                || scene.FillContainsPoint(fill, outerWorld)
                || !Enumerable.Range(0, scene.ObjectCount).Any(index =>
                    !selected.Contains(index) && scene.FillContainsPoint(index, cornerWorld))
                || !stage.SelectedObjects.Contains(fill)
                || stage.LassoPreviewVisible || stage.Capture)
                throw new InvalidOperationException($"{tool} did not select the actual interior polygon of a drawn symbol fill.");

            Call(form, "CancelStageSelection");
            if (scene.ObjectCount != 1 || scene.ShapeKind[0] != originalShape
                || scene.GetObjectWorldBounds(0) != originalBounds || stage.SelectedObjects.Count != 0)
                throw new InvalidOperationException($"Cancelling {tool} left the symbol's fill cut into pieces.");

            SelectPartialFill(tool);
            ActivateSelectionTool(ToolMode.Select);
            var destination = new Point(center.X + 240, center.Y);
            SendMouse(0x0201, center, pressed: true);
            SendMouse(0x0200, destination, pressed: true);
            SendMouse(0x0202, destination);
            var destinationWorld = stage.ScreenToWorld(destination);
            if (Enumerable.Range(0, scene.ObjectCount).Any(index => scene.FillContainsPoint(index, centerWorld))
                || !Enumerable.Range(0, scene.ObjectCount).Any(index => scene.FillContainsPoint(index, destinationWorld))
                || !Enumerable.Range(0, scene.ObjectCount).Any(index => scene.FillContainsPoint(index, outerWorld)))
                throw new InvalidOperationException($"Moving {tool}'s partial fill did not leave its unselected content in place. "
                    + $"Selection: {string.Join(',', stage.SelectedObjects)}; "
                    + string.Join("; ", Enumerable.Range(0, scene.ObjectCount).Select(index =>
                        $"{index}:{scene.ShapeKind[index]} bounds={scene.GetObjectWorldBounds(index)} "
                        + $"center={scene.FillContainsPoint(index, centerWorld)} "
                        + $"destination={scene.FillContainsPoint(index, destinationWorld)} "
                        + $"outer={scene.FillContainsPoint(index, outerWorld)}")));

            if (Call(form, "UndoLastEdit") is not true
                || scene.ObjectCount != 1
                || scene.ShapeKind[0] != originalShape
                || scene.GetObjectWorldBounds(0) != originalBounds
                || scene.Argb[0] != originalArgb
                || scene.StrokeArgb[0] != originalStrokeArgb
                || scene.Stroke[0] != originalStroke
                || scene.GetFillParts(0, 0).Length != originalFillPartCount
                || !Enumerable.Range(0, scene.ObjectCount).Any(index => scene.FillContainsPoint(index, centerWorld))
                || Enumerable.Range(0, scene.ObjectCount).Any(index => scene.FillContainsPoint(index, destinationWorld)))
                throw new InvalidOperationException($"Undo did not restore the original topology before {tool} selection.");
            Call(form, "ClearSelection", false);

            SelectPartialFill(tool);
            var shiftedPolygon = polygon.Select(point => new Point(point.X + 50, point.Y)).ToArray();
            SelectPartialFill(tool, shiftedPolygon, additive: true);
            var combined = (IReadOnlyList<int>)Field(form, "_selectedObjects");
            bool SelectedAt(Point point) => combined.Any(index =>
                scene.HasFill(index) && scene.FillContainsPoint(index, stage.ScreenToWorld(point)));
            if (!SelectedAt(new Point(center.X - 50, center.Y))
                || !SelectedAt(new Point(center.X + 100, center.Y))
                || SelectedAt(new Point(center.X + 110, center.Y + 55)))
                throw new InvalidOperationException($"Shift {tool} did not preserve exactly the two overlapping fill selections. "
                    + $"Left={SelectedAt(new Point(center.X - 50, center.Y))}, "
                    + $"right={SelectedAt(new Point(center.X + 100, center.Y))}, "
                    + $"outside={SelectedAt(new Point(center.X + 110, center.Y + 55))}, "
                    + $"selected=[{string.Join(',', combined)}], objects={scene.ObjectCount}. "
                    + $"Right probe={stage.ScreenToWorld(new Point(center.X + 100, center.Y))}. "
                    + string.Join(" | ", Enumerable.Range(0, scene.ObjectCount).Where(scene.HasFill)
                        .Select(index => $"{index}={scene.GetObjectWorldBounds(index)}")));
            Call(form, "CancelStageSelection");
            if (scene.ObjectCount != 1 || scene.ShapeKind[0] != originalShape)
                throw new InvalidOperationException($"Cancelling additive {tool} left temporary fill fragments.");
        }
        var concavePolygon = new[]
        {
            new Point(center.X - 100, center.Y - 70), new Point(center.X - 50, center.Y - 70),
            new Point(center.X - 50, center.Y + 35), new Point(center.X + 50, center.Y + 35),
            new Point(center.X + 50, center.Y - 70), new Point(center.X + 100, center.Y - 70),
            new Point(center.X + 100, center.Y + 70), new Point(center.X - 100, center.Y + 70)
        };
        foreach (var tool in new[] { ToolMode.FreehandLasso, ToolMode.PolygonLasso })
        foreach (var wholeObject in new[] { false, true })
        {
            scene.CreateEmpty();
            var line = scene.AddLineSegment(0,
                stage.ScreenToWorld(new Point(center.X - 140, center.Y)),
                stage.ScreenToWorld(new Point(center.X + 140, center.Y)),
                8, Color.Transparent, Color.Coral, 12);
            var hit = scene.HitTestElement(centerWorld, 0, 0);
            var selectionType = wholeObject ? typeof(int) : typeof(DrawingElementHit);
            typeof(MainForm).GetMethod("SetSelection", privateInstance, null, [selectionType, typeof(bool)], null)!
                .Invoke(form, [wholeObject ? (object)line : hit, false]);
            SelectPartialFill(tool, concavePolygon, additive: true);
            if (scene.ObjectCount < 5 || stage.SelectedObjects.Count != scene.ObjectCount
                || stage.SelectedElements.Select(element => element.Key.ObjectIndex).Distinct().Count() != scene.ObjectCount)
                throw new InvalidOperationException($"Shift {tool} lost an already selected line after concave splitting (whole={wholeObject}).");
            Call(form, "CancelStageSelection");
            if (scene.ObjectCount != 1 || scene.ShapeKind[0] != ShapeKind.Line)
                throw new InvalidOperationException($"Cancelling Shift {tool} did not restore the original line.");
        }
        Console.WriteLine("lasso_partial_symbol_native_pointer=ok");
    }

    private static void RunDistortBoundsCacheRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        scene.AppendObject(0, new PointF(7000, 0), new SizeF(200, 200), 0, 0,
            Color.Teal, Color.Transparent, 0, ShapeKind.Rectangle);
        var index = scene.AddBitmapObject(0, PointF.Empty, new BitmapObjectData
        {
            ImageAssetId = "bounds-cache-image", PlacedSize = new SizeF(4500, 3000)
        });
        scene.CompleteDeferredBuild();
        var raw = scene.GetRawObjectWorldBounds(index);
        var warp = new DistortWarp(TransformOverlayFrame.FromBounds(raw), new DistortEnvelope(
            new PointF(raw.Left - 400, raw.Top - 350), new PointF(raw.Right + 300, raw.Top + 100),
            new PointF(raw.Right - 100, raw.Bottom + 200), new PointF(raw.Left + 200, raw.Bottom - 100)));
        scene.SetObjectDistortions(index, [warp]);
        var rawBounds = RequireMethod(typeof(VectorScene), "GetObjectWorldBoundsCore", [typeof(int)]);
        var mapBounds = RequireMethod(typeof(VectorScene), "MapBoundsThroughDistortion", [typeof(RectangleF), typeof(DistortWarp)],
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        RectangleF UncachedBounds()
        {
            var bounds = (RectangleF)rawBounds.Invoke(scene, [index])!;
            scene.TryGetObjectDistortionsView(index, out var distortions);
            foreach (var distortion in distortions) bounds = (RectangleF)mapBounds.Invoke(null, [bounds, distortion])!;
            return bounds;
        }
        void Check(string context) => AssertTimeline(scene.GetObjectWorldBounds(index) == UncachedBounds(),
            $"Distort bounds cache changed {context} culling bounds.");
        Check("committed");
        var builds = scene.DistortBoundsCacheBuildCount;
        for (var iteration = 0; iteration < 20; iteration++) Check("stable");
        scene.CompleteDeferredBuild();
        AssertTimeline(scene.DistortBoundsCacheBuildCount == builds, "Scene rebuild repeated stable warp bounds mapping.");
        scene.X[index] += 17.25f;
        var expected = UncachedBounds();
        Parallel.For(0, 32, _ => AssertTimeline(scene.GetObjectWorldBounds(index) == expected,
            "Concurrent bounds requests returned stale warp bounds."));
        AssertTimeline(scene.DistortBoundsCacheBuildCount == builds + 1,
            "Concurrent cold bounds requests did not share one warp calculation.");
        scene.Y[index] += 20; scene.Width[index] += 90; scene.Angle[index] = 0.23f; scene.Stroke[index] = 110;
        Check("placement_and_stroke");
        var snapshot = scene.CreateSnapshot();
        scene.SetObjectDistortions(index, [warp.WithEnvelope(warp.Envelope.Transform(p => new PointF(p.X + 240, p.Y)))]);
        Check("changed_stack");
        scene.RestoreSnapshot(snapshot);
        Check("snapshot_restore");
        var beforeRemap = scene.GetObjectWorldBounds(index);
        scene.RemoveObjectAt(0);
        index = 0;
        Check("packed_remap");
        AssertTimeline(scene.GetObjectWorldBounds(index) == beforeRemap, "Packed remap changed the cached bitmap bounds.");
        scene.ClearObjectDistortions(index);
        Check("removed_stack");
        scene.SetObjectDistortions(index, [warp]);
        Check("restored_stack");
        AssertTimeline(scene.DistortBoundsCacheEntryCount <= 4096, "Warp bounds cache exceeded its entry budget.");
        Console.WriteLine("distort_bounds_cache=ok,stable_rebuild=ok,parallel_single_build=ok,placement_stack_snapshot_remap=ok");
    }

    private static void RunBitmapDistortNativeRasterRegression()
    {
        var source = new BitmapImageRaster(new BitmapImageRasterKey("distort-native-oracle", 32, 24));
        for (var y = 0; y < source.PixelHeight; y++)
        for (var x = 0; x < source.PixelWidth; x++)
        {
            var offset = y * source.Stride + x * 4;
            var alpha = x is >= 10 and < 14 && y is >= 8 and < 12 ? 0 : 128 + (x + y) % 100;
            source.Pixels[offset] = (byte)(x * 7 * alpha / 255);
            source.Pixels[offset + 1] = (byte)(y * 9 * alpha / 255);
            source.Pixels[offset + 2] = (byte)((230 - x * 3) * alpha / 255);
            source.Pixels[offset + 3] = (byte)alpha;
        }
        var scene = new VectorScene();
        scene.CreateEmpty();
        var data = new BitmapObjectData { ImageAssetId = "native-oracle", PlacedSize = new SizeF(800, 600) };
        var index = scene.AddBitmapObject(0, new PointF(400, 300), data);
        scene.CompleteDeferredBuild();
        // The envelope can cover several objects. Its source frame is deliberately
        // larger than the image placement; source pixels must use the placement.
        var frame = TransformOverlayFrame.FromBounds(new RectangleF(-300, -500, 1500, 1600));
        var envelope = new DistortEnvelope(frame.TopLeft, frame.TopRight, frame.BottomRight, frame.BottomLeft);
        var identity = new DistortWarp(frame, envelope);
        foreach (var sampling in new[] { BitmapSampling.Point, BitmapSampling.Linear })
        {
            Check([], sampling, (x, y) => new PointF((x + 0.5f) * 25, (y + 0.5f) * 25), "identity");
            Check([identity], sampling, (x, y) => new PointF((x + 0.5f) * 25, (y + 0.5f) * 25), "group_source_frame");
            var translateA = identity.WithEnvelope(envelope.Transform(p => new PointF(p.X + 75, p.Y - 25)));
            var translateB = identity.WithEnvelope(envelope.Transform(p => new PointF(p.X - 25, p.Y + 75)));
            Check([translateA, translateB], sampling,
                (x, y) => new PointF((x + 0.5f) * 25 + 50, (y + 0.5f) * 25 + 50), "stacked_translation");
            var flip = identity.WithEnvelope(envelope.Transform(p => new PointF(800 - p.X, p.Y)));
            Check([flip], sampling,
                (x, y) => new PointF(800 - (x + 0.5f) * 25, (y + 0.5f) * 25), "reversed_winding");
            scene.Angle[index] = MathF.PI / 2;
            Check([identity], sampling,
                (x, y) => new PointF(400 - ((y + 0.5f) * 25 - 300), 300 + (x + 0.5f) * 25 - 400), "rotated_placement");
            scene.Angle[index] = 0;
        }
        var clippedData = new BitmapObjectData
        {
            ImageAssetId = data.ImageAssetId, PlacedSize = data.PlacedSize,
            VisibleContours = [[new PointF(0, 0), new PointF(0.5f, 0), new PointF(0.5f, 1), new PointF(0, 1)]]
        };
        var clipped = BitmapImageRasterizer.ApplyObjectClip(source, clippedData);
        var erasedResult = BitmapDistortRasterizer.Rasterize(clipped, scene, index, [identity], BitmapSampling.Point, 1_000_000);
        AssertTimeline(erasedResult is not null, "Native erased-image fixture did not bake.");
        for (var y = 0; y < source.PixelHeight; y++)
        for (var x = 18; x < source.PixelWidth; x++)
        {
            var pixel = (y + 2) * erasedResult!.Raster.Stride + (x + 2) * 4;
            AssertTimeline(erasedResult.Raster.Pixels[pixel + 3] == 0, "Native distortion filled an erased pixel.");
        }
        AssertTimeline(BitmapDistortRasterizer.Rasterize(source, scene, index, [identity], BitmapSampling.Linear, 64) is null,
            "Native distortion ignored its byte budget or silently reduced the source pixel density.");
        var expand = identity.WithEnvelope(envelope.Transform(p => new PointF(p.X * 1e20f, p.Y * 1e20f)));
        AssertTimeline(BitmapDistortRasterizer.Rasterize(source, scene, index, [expand], BitmapSampling.Linear, 1_000_000) is null,
            "Extreme finite warp expansion did not reject its impossible allocation.");
        // x(u)=3200*u*(1-u), y(v)=600*v folds two complete source
        // regions onto the same rectangle. Its interior must composite twice,
        // while ordinary mesh edges must never introduce a third alpha layer.
        var flat = new BitmapImageRaster(new BitmapImageRasterKey("distort-fold-oracle", 32, 24));
        for (var offset = 0; offset < flat.Pixels.Length; offset += 4)
        {
            flat.Pixels[offset] = 20; flat.Pixels[offset + 1] = 60;
            flat.Pixels[offset + 2] = 100; flat.Pixels[offset + 3] = 128;
        }
        var tl = Guid.NewGuid(); var tr = Guid.NewGuid(); var bl = Guid.NewGuid(); var br = Guid.NewGuid();
        DistortBezierAnchor[] Horizontal(Guid start, Guid end, float y) =>
        [
            new(start, 0, new PointF(0, y), new PointF(0, y), new PointF(3200f / 3, y)),
            new(end, 1, new PointF(0, y), new PointF(3200f / 3, y), new PointF(0, y))
        ];
        DistortBezierAnchor[] Vertical(Guid start, Guid end) =>
        [
            new(start, 0, PointF.Empty, PointF.Empty, new PointF(0, 200)),
            new(end, 1, new PointF(0, 600), new PointF(0, 400), new PointF(0, 600))
        ];
        var folded = new DistortWarp(TransformOverlayFrame.FromBounds(new RectangleF(0, 0, 800, 600)),
            new DistortEnvelope(Horizontal(tl, tr, 0), Vertical(tr, br), Horizontal(bl, br, 600), Vertical(tl, bl)));
        AssertTimeline(folded.IsValid, "Analytic folded-alpha fixture is invalid.");
        var foldedResult = BitmapDistortRasterizer.Rasterize(flat, scene, index, [folded], BitmapSampling.Linear, 1_000_000);
        AssertTimeline(foldedResult is not null, "Analytic folded-alpha fixture did not bake.");
        var foldedPixels = foldedResult!.Raster;
        for (var y = 4; y < 20; y++)
        for (var x = 4; x < 28; x++)
        {
            var offset = (y + 2) * foldedPixels.Stride + (x + 2) * 4;
            AssertTimeline(foldedPixels.Pixels[offset + 3] == 192 && foldedPixels.Pixels[offset + 2] == 150,
                "Folded native pixels lost true overlap or double-composited a shared mesh edge.");
        }
        using (var stage = new StageControl(scene) { Size = new Size(100, 100) })
        using (var bitmap = new Bitmap(100, 100, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            var drawResult = RequireMethod(typeof(StageControl), "DrawBitmapDistortResult",
                [typeof(Graphics), typeof(BitmapDistortRaster), typeof(BitmapSampling), typeof(float)]);
            drawResult.Invoke(stage, [graphics, foldedResult, BitmapSampling.Point, 0.5f]);
            var pixel = bitmap.GetPixel(50, 50);
            AssertTimeline(Math.Abs(pixel.A - 96) <= 1,
                "Folded image opacity was applied per triangle instead of once to the cached object.");
        }
        Console.WriteLine("bitmap_distort_native_pixels=ok,point_linear=ok,transparent_hole=ok,shared_edge_alpha=ok,group_frame=ok,stack_rotation_flip=ok,erase_budget=ok");

        void Check(IReadOnlyList<DistortWarp> distortions, BitmapSampling sampling,
            Func<int, int, PointF> expectedWorldPoint, string context)
        {
            var result = BitmapDistortRasterizer.Rasterize(source, scene, index, distortions, sampling, 1_000_000);
            AssertTimeline(result is not null, $"Native {context}/{sampling} fixture did not bake.");
            var raster = result!.Raster;
            for (var y = 0; y < source.PixelHeight; y++)
            for (var x = 0; x < source.PixelWidth; x++)
            {
                var world = expectedWorldPoint(x, y);
                var px = (int)Math.Floor((world.X - result.WorldBounds.Left) / 25d);
                var py = (int)Math.Floor((world.Y - result.WorldBounds.Top) / 25d);
                AssertTimeline(px >= 0 && py >= 0 && px < raster.PixelWidth && py < raster.PixelHeight,
                    $"Native {context}/{sampling} clipped source pixel {x},{y}.");
                var expectedOffset = y * source.Stride + x * 4;
                var actualOffset = py * raster.Stride + px * 4;
                for (var channel = 0; channel < 4; channel++)
                    AssertTimeline(Math.Abs(source.Pixels[expectedOffset + channel] - raster.Pixels[actualOffset + channel]) <= 1,
                        $"Native {context}/{sampling} changed source pixel {x},{y} channel {channel}: "
                        + $"expected={source.Pixels[expectedOffset + channel]},actual={raster.Pixels[actualOffset + channel]}.");
            }
            // The two-pixel halo must remain transparent.
            for (var x = 0; x < raster.PixelWidth; x++)
                AssertTimeline(raster.Pixels[x * 4 + 3] == 0 && raster.Pixels[(raster.PixelHeight - 1) * raster.Stride + x * 4 + 3] == 0,
                    $"Native {context} leaked alpha into its halo.");
        }
    }

    private static void RunBitmapDistortResultCacheRegression()
    {
        var source = new BitmapImageRaster(new BitmapImageRasterKey("distort-cache-a", 32, 24));
        var replacement = new BitmapImageRaster(new BitmapImageRasterKey("distort-cache-b", 32, 24));
        for (var y = 0; y < source.PixelHeight; y++)
        for (var x = 0; x < source.PixelWidth; x++)
        {
            var offset = y * source.Stride + x * 4;
            var alpha = x < 8 && y < 8 ? 0 : 180;
            source.Pixels[offset] = (byte)(40 * alpha / 255);
            source.Pixels[offset + 1] = (byte)(100 * alpha / 255);
            source.Pixels[offset + 2] = (byte)(240 * alpha / 255);
            source.Pixels[offset + 3] = (byte)alpha;
            replacement.Pixels[offset] = (byte)(200 * alpha / 255);
            replacement.Pixels[offset + 1] = (byte)(200 * alpha / 255);
            replacement.Pixels[offset + 2] = (byte)(20 * alpha / 255);
            replacement.Pixels[offset + 3] = (byte)alpha;
        }
        var scene = new VectorScene();
        scene.CreateEmpty();
        var placedSize = new SizeF(VectorUnits.FromPixels(180), VectorUnits.FromPixels(120));
        var data = new BitmapObjectData { ImageAssetId = "cache-image", PlacedSize = placedSize };
        var index = scene.AddBitmapObject(0, PointF.Empty, data);
        scene.CompleteDeferredBuild();
        var raw = scene.GetRawObjectWorldBounds(index);
        var warp = new DistortWarp(TransformOverlayFrame.FromBounds(raw), new DistortEnvelope(
            new PointF(raw.Left - 400, raw.Top - 350), new PointF(raw.Right + 300, raw.Top + 100),
            new PointF(raw.Right - 100, raw.Bottom + 200), new PointF(raw.Left + 200, raw.Bottom - 100)));
        scene.SetObjectDistortions(index, [warp]);
        BitmapImageRaster? decoded = source;
        var sampling = BitmapSampling.Linear;
        using var stage = new StageControl(scene)
        {
            Size = new Size(400, 300),
            BitmapImageResolver = _ => decoded,
            BitmapImageSamplingProvider = _ => sampling
        };
        var draw = RequireMethod(typeof(StageControl), "DrawObjectUnclipped", [typeof(Graphics), typeof(int), typeof(SceneRenderPass)]);
        var frame = RequireMethod(typeof(StageControl), "DrawGdiFrame", [typeof(Graphics)]);
        var boundary = RequireMethod(typeof(StageControl), "GetObjectBoundaryContoursForRendering", [typeof(VectorScene), typeof(int)]);
        var getDistortions = RequireMethod(typeof(StageControl), "TryGetObjectDistortionsForRendering",
            [typeof(VectorScene), typeof(int), typeof(IReadOnlyList<DistortWarp>).MakeByRefType()]);
        var rasterize = RequireMethod(typeof(BitmapDistortRasterizer), "Rasterize",
            [typeof(BitmapImageRaster), typeof(VectorScene), typeof(int), typeof(IReadOnlyList<DistortWarp>), typeof(BitmapSampling), typeof(long)],
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var drawResult = RequireMethod(typeof(StageControl), "DrawBitmapDistortResult",
            [typeof(Graphics), typeof(BitmapDistortRaster), typeof(BitmapSampling), typeof(float)]);
        using var actual = new Bitmap(stage.Width, stage.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var expected = new Bitmap(stage.Width, stage.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(actual);
        using var reference = Graphics.FromImage(expected);
        void PaintCached() => draw.Invoke(stage, [graphics, index, SceneRenderPass.Fill]);
        void AssertPixels(string context)
        {
            var maximum = 0;
            for (var y = 0; y < actual.Height; y++)
            for (var x = 0; x < actual.Width; x++)
            {
                var a = actual.GetPixel(x, y); var b = expected.GetPixel(x, y);
                maximum = Math.Max(maximum, Math.Max(Math.Abs(a.A - b.A),
                    Math.Max(Math.Abs(a.R * a.A / 255 - b.R * b.A / 255),
                        Math.Max(Math.Abs(a.G * a.A / 255 - b.G * b.A / 255),
                            Math.Abs(a.B * a.A / 255 - b.B * b.A / 255)))));
            }
            AssertTimeline(maximum <= 2, $"Cached bitmap warp changed {context} pixels/alpha by {maximum}.");
            Console.WriteLine($"bitmap_distort_result_cache_{context}_pixel_delta={maximum}");
        }
        void PaintFreshReference(Graphics target)
        {
            object?[] distortionArguments = [scene, index, null];
            AssertTimeline(getDistortions.Invoke(stage, distortionArguments) is true, "Missing cache regression warp.");
            var distortions = (IReadOnlyList<DistortWarp>)distortionArguments[2]!;
            var sourceRaster = decoded ?? throw new InvalidOperationException("Fresh distortion reference requires a decoded source.");
            if (scene.TryGetBitmapObjectData(index, out var bitmapData))
                sourceRaster = BitmapImageRasterizer.ApplyObjectClip(sourceRaster, bitmapData);
            var result = stage.HasDistortPreview
                ? BitmapDistortRasterizer.Rasterize(sourceRaster, scene.Width[index], scene.Height[index],
                    scene.X[index], scene.Y[index], scene.Angle[index], distortions, sampling,
                    16L * 1024 * 1024, viewportDensity: stage.WorldLengthToScreen(1), viewportBounds: stage.VisibleWorldBounds())
                : (BitmapDistortRaster?)rasterize.Invoke(null,
                    [sourceRaster, scene, index, distortions, sampling, 64L * 1024 * 1024]);
            AssertTimeline(result is not null, "Fresh native-pixel distortion reference exceeded its fixture budget.");
            drawResult.Invoke(stage, [target, result!, sampling, Color.FromArgb(scene.Argb[index]).A / 255f]);
        }
        void PaintAndCompare(string context, Rectangle? clip = null, bool transformed = false, Color? backdrop = null,
            bool requireResultBuild = false)
        {
            foreach (var target in new[] { graphics, reference })
            {
                target.ResetClip(); target.ResetTransform();
                target.Clear(backdrop ?? Color.FromArgb(255, 35, 80, 130));
                if (clip is { } rectangle) target.SetClip(rectangle);
                if (transformed) target.TranslateTransform(0.5f, 1.25f);
            }
            var resultBuilds = stage.LastGdiDistortResultBuilds;
            PaintFreshReference(reference);
            PaintCached();
            if (requireResultBuild) AssertTimeline(stage.LastGdiDistortResultBuilds == resultBuilds + 1,
                $"Changed {context} did not rebuild the native-pixel bitmap warp result.");
            else AssertTimeline(stage.LastGdiDistortResultBuilds == resultBuilds,
                $"View-only change {context} rebuilt the native-pixel bitmap warp result.");
            AssertPixels(context);
        }
        PaintAndCompare("committed", requireResultBuild: true);
        var mesh = stage.DistortMeshBuildCount;
        var samples = new List<double>();
        for (var iteration = 0; iteration < 8; iteration++)
        {
            stage.Invalidate();
            graphics.Clear(Color.FromArgb(255, 35, 80, 130));
            var started = Stopwatch.GetTimestamp();
            PaintCached();
            if (iteration >= 2) samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        AssertTimeline(stage.DistortMeshBuildCount == mesh && stage.LastGdiDistortResultReuses >= 8,
            "Presentation refresh recomputed an unchanged bitmap warp mesh.");
        stage.ClearDistortPreview(); // Normal Select lifecycle cleanup with no active preview.
        graphics.Clear(Color.FromArgb(255, 35, 80, 130));
        PaintCached();
        AssertTimeline(stage.DistortMeshBuildCount == mesh, "An ordinary Select click evicted committed bitmap results.");
        var contours = boundary.Invoke(stage, [scene, index]);
        var boundaryBuilds = stage.DistortBoundaryBuildCount;
        for (var iteration = 0; iteration < 8; iteration++)
            AssertTimeline(ReferenceEquals(contours, boundary.Invoke(stage, [scene, index])), "Stable selection contours were rebuilt.");
        AssertTimeline(stage.DistortBoundaryBuildCount == boundaryBuilds, "Selection refresh repeated warp boundary mapping.");
        scene.AppendObject(0, new PointF(7000, 0), new SizeF(200, 200), 0, 0,
            Color.Teal, Color.Transparent, 0, ShapeKind.Rectangle);
        scene.CompleteDeferredBuild();
        graphics.Clear(Color.FromArgb(255, 35, 80, 130));
        PaintCached();
        AssertTimeline(stage.DistortMeshBuildCount == mesh, "Editing another object evicted the unchanged bitmap result.");
        PaintAndCompare("masked", new Rectangle(130, 90, 80, 70));
        graphics.Clear(Color.FromArgb(255, 35, 80, 130));
        var clippedMesh = stage.DistortMeshBuildCount;
        PaintCached();
        AssertTimeline(stage.DistortMeshBuildCount == clippedMesh, "The same mask repeated a stable image warp.");
        PaintAndCompare("unmasked");
        PaintAndCompare("changed_backdrop", backdrop: Color.FromArgb(255, 130, 80, 35));
        PaintAndCompare("transparent_backdrop", backdrop: Color.Transparent);
        graphics.Clear(Color.Transparent);
        var transparentMesh = stage.DistortMeshBuildCount;
        PaintCached();
        AssertTimeline(stage.DistortMeshBuildCount == transparentMesh, "Stable transparent backdrop repeated the image warp.");
        // Direct field edits and injected asset/provider changes can leave scene revisions unchanged.
        scene.Argb[index] = Color.FromArgb(110, 255, 255, 255).ToArgb();
        PaintAndCompare("opacity");
        decoded = replacement;
        PaintAndCompare("replaced_asset", requireResultBuild: true);
        sampling = BitmapSampling.Point;
        PaintAndCompare("sampling", requireResultBuild: true);
        decoded = null;
        graphics.Clear(Color.FromArgb(255, 35, 80, 130));
        var missingAssetBuilds = stage.LastGdiDistortResultBuilds;
        PaintCached();
        AssertTimeline(stage.LastGdiDistortResultBuilds == missingAssetBuilds,
            "A missing bitmap asset incorrectly generated a native distortion result.");
        decoded = replacement;
        var clippedData = new BitmapObjectData
        {
            ImageAssetId = data.ImageAssetId, PlacedSize = placedSize,
            VisibleContours = [[new PointF(0, 0), new PointF(0.5f, 0), new PointF(0.5f, 1), new PointF(0, 1)]]
        };
        scene.TryUpdateBitmapObject(index, clippedData);
        PaintAndCompare("erased", requireResultBuild: true);
        scene.X[index] += 25;
        PaintAndCompare("moved_placement", requireResultBuild: true);
        scene.Width[index] *= 1.1f;
        PaintAndCompare("resized_placement", requireResultBuild: true);
        scene.Angle[index] = 0.18f;
        PaintAndCompare("rotated_placement", requireResultBuild: true);
        PaintAndCompare("transformed_fallback", transformed: true);
        graphics.ResetTransform(); reference.ResetTransform();
        stage.Pan(3.5f, 2.5f);
        PaintAndCompare("pan");
        stage.ZoomAt(Point.Empty, 1.12f);
        PaintAndCompare("zoom");
        stage.SetDistortPreview(scene, new Dictionary<int, DistortWarp[]> { [index] = [warp] });
        PaintAndCompare("preview");
        var previewSourceBuilds = stage.DistortPreviewRasterBuildCount;
        graphics.Clear(Color.FromArgb(255, 35, 80, 130));
        PaintCached();
        AssertTimeline(stage.DistortPreviewRasterBuildCount == previewSourceBuilds,
            "Stable envelope preview repeated source rasterization.");
        stage.SetDistortPreview(scene, new Dictionary<int, DistortWarp[]>
        {
            [index] = [warp.WithEnvelope(warp.Envelope.Transform(p => new PointF(p.X + 240, p.Y)))]
        });
        PaintAndCompare("changed_preview");
        stage.ClearDistortPreview();
        PaintAndCompare("preview_cancel", requireResultBuild: true);
        var snapshot = scene.CreateSnapshot();
        scene.SetObjectDistortions(index, [warp.WithEnvelope(warp.Envelope.Transform(p => new PointF(p.X - 140, p.Y + 90)))]);
        PaintAndCompare("changed_stack", requireResultBuild: true);
        scene.RestoreSnapshot(snapshot);
        PaintAndCompare("snapshot_restore", requireResultBuild: true);
        stage.Frame = 1;
        PaintAndCompare("frame_change");
        graphics.Clear(Color.FromArgb(255, 35, 80, 130));
        var frameMesh = stage.DistortMeshBuildCount;
        PaintCached();
        AssertTimeline(stage.DistortMeshBuildCount == frameMesh, "Stable frame repeated bitmap warping.");
        stage.Frame = 0;
        stage.Size = new Size(430, 320);
        PaintAndCompare("resize");
        stage.Size = actual.Size;
        foreach (var zoom in new[] { 0.25f, 0.5f, 1f, 2f, 4f, 64f, 1f })
        {
            stage.ZoomAt(new Point(stage.Width / 2, stage.Height / 2), zoom / stage.Zoom);
            PaintAndCompare($"zoom_{zoom:0.##}");
        }
        graphics.ResetClip(); reference.ResetClip();
        frame.Invoke(stage, [graphics]);
        var warmedMesh = stage.DistortMeshBuildCount;
        for (var iteration = 0; iteration < 4; iteration++)
        {
            stage.Invalidate();
            frame.Invoke(stage, [graphics]);
            AssertTimeline(stage.LastGdiDistortResultReuses == 1 && stage.DistortMeshBuildCount == warmedMesh,
                "A rebuilt base frame repeated a stable image's distortion.");
        }
        using (var host = new Form
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-3000, -3000), ClientSize = new Size(760, 480)
        })
        using (var presented = new StageControl(scene)
        {
            Dock = DockStyle.Fill,
            BitmapImageResolver = stage.BitmapImageResolver,
            BitmapImageSamplingProvider = stage.BitmapImageSamplingProvider,
            SelectedObject = index
        })
        {
            host.Controls.Add(presented);
            host.Show();
            Application.DoEvents();
            presented.Invalidate(); presented.Update();
            AssertTimeline(presented.IsHandleCreated && !presented.LastFrameUsedDirect2D && presented.LastStats.DrawnObjects > 0,
                "Result cache fixture did not present visible distorted content on a real software HWND.");
            var windowMesh = presented.DistortMeshBuildCount;
            var windowBoundary = presented.DistortBoundaryBuildCount;
            var windowBounds = scene.DistortBoundsCacheBuildCount;
            AssertTimeline(windowMesh > 0 && windowBoundary > 0 && windowBounds > 0,
                "Real window fixture did not build its distorted image, selection outline and culling bounds.");
            var windowSamples = new List<double>();
            for (var iteration = 0; iteration < 8; iteration++)
            {
                var started = Stopwatch.GetTimestamp();
                presented.ClearDistortPreview(); presented.Invalidate(); presented.Update();
                windowSamples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                AssertTimeline(presented.LastGdiDistortResultReuses == 1 && presented.DistortMeshBuildCount == windowMesh
                    && presented.DistortBoundaryBuildCount == windowBoundary && scene.DistortBoundsCacheBuildCount == windowBounds,
                    "Real window selection/repaint repeated stable mesh, boundary or culling calculations.");
            }
            host.ClientSize = new Size(780, 500);
            presented.Invalidate(); presented.Update();
            AssertTimeline(presented.DistortMeshBuildCount == windowMesh,
                "Window resize recomputed the view-independent bitmap warp.");
            var resultCache = (System.Collections.IDictionary)RequireField(typeof(StageControl), "_distortResultCache").GetValue(presented)!;
            var cacheBytes = (long)RequireField(typeof(StageControl), "_distortResultCacheBytes").GetValue(presented)!;
            AssertTimeline(resultCache.Count <= 32 && cacheBytes <= 64L * 1024 * 1024, "Result cache exceeded its memory budget.");
            presented.BindScene(scene);
            AssertTimeline(resultCache.Count == 0
                && (long)RequireField(typeof(StageControl), "_distortResultCacheBytes").GetValue(presented)! == 0,
                "Scene rebinding retained retired distortion cache resources.");
            Console.WriteLine($"bitmap_distort_result_real_hwnd=ok,stable_mesh_boundary_bounds=ok,resize_and_lifecycle=ok,repaint_average_ms={windowSamples.Average():0.000},max_ms={windowSamples.Max():0.000}");
        }
        Console.WriteLine($"bitmap_distort_result_cached_repaint_average_ms={samples.Average():0.000},max_ms={samples.Max():0.000}");
        Console.WriteLine("bitmap_distort_result_cache=ok,stable_mesh=ok,stable_boundaries=ok,clip=ok,asset_sampling_opacity=ok,preview_invalidation=ok");
    }

    private static void RunBitmapDistortZoomCacheRegression()
    {
        var source = new BitmapImageRaster(new BitmapImageRasterKey("distort-native-zoom-1024x768", 1024, 768));
        for (var offset = 0; offset < source.Pixels.Length; offset += 4)
        {
            source.Pixels[offset] = 35; source.Pixels[offset + 1] = 85;
            source.Pixels[offset + 2] = 170; source.Pixels[offset + 3] = 200;
        }
        var scene = new VectorScene();
        scene.CreateEmpty();
        var index = scene.AddBitmapObject(0, PointF.Empty, new BitmapObjectData
        {
            ImageAssetId = "native-zoom", PlacedSize = new SizeF(VectorUnits.FromPixels(640), VectorUnits.FromPixels(480))
        });
        var raw = scene.GetRawObjectWorldBounds(index);
        scene.SetObjectDistortions(index, [new DistortWarp(TransformOverlayFrame.FromBounds(raw),
            new DistortEnvelope(new PointF(raw.Left - 300, raw.Top - 150), new PointF(raw.Right + 200, raw.Top + 400),
                new PointF(raw.Right - 100, raw.Bottom + 200), new PointF(raw.Left + 300, raw.Bottom - 100)))]);
        scene.CompleteDeferredBuild();
        using var stage = new StageControl(scene)
        {
            Size = new Size(760, 480), WorldGridOpacity = 0, BitmapImageResolver = _ => source,
            BitmapImageSamplingProvider = _ => BitmapSampling.Linear
        };
        using var bitmap = new Bitmap(stage.Width, stage.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        var frame = RequireMethod(typeof(StageControl), "DrawGdiFrame", [typeof(Graphics)]);
        var started = Stopwatch.GetTimestamp();
        frame.Invoke(stage, [graphics]);
        var firstBakeMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var meshBuilds = stage.DistortMeshBuildCount;
        var bakeAttempts = stage.DistortResultBakeAttemptCount;
        AssertTimeline(meshBuilds == 1 && stage.LastGdiDistortResultBuilds == 1,
            "Large-image zoom fixture did not build exactly one native-pixel result.");
        var center = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
        AssertTimeline(center.R > center.B + 60, "Large-image zoom fixture did not draw its warped pixels.");
        var samples = new List<double>();
        for (var iteration = 0; iteration < 3; iteration++)
        foreach (var zoom in new[] { 0.25f, 0.5f, 1f, 2f, 4f, 64f })
        {
            stage.ZoomAt(new Point(stage.Width / 2, stage.Height / 2), zoom / stage.Zoom, interactivePreview: true);
            stage.Pan(0.25f, -0.5f);
            started = Stopwatch.GetTimestamp();
            frame.Invoke(stage, [graphics]);
            samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            AssertTimeline(stage.DistortMeshBuildCount == meshBuilds && stage.DistortResultBakeAttemptCount == bakeAttempts
                && stage.LastGdiDistortResultBuilds == 0 && stage.LastGdiDistortResultReuses == 1,
                $"Large-image zoom {zoom} recomputed its native warp.");
        }
        samples.Sort();
        Console.WriteLine($"bitmap_distort_native_zoom_source=1024x768,target=760x480,gdi=software,warm_frames={samples.Count},"
            + $"mesh_builds={meshBuilds},first_bake_ms={firstBakeMilliseconds:0.000},"
            + $"average_ms={samples.Average():0.000},p95_ms={samples[(int)Math.Ceiling(samples.Count * 0.95) - 1]:0.000},max_ms={samples[^1]:0.000}");

        // Drawing on top of a committed warp must repaint the temporary
        // overlay without rasterizing the underlying bitmap again.
        using var form = new Form { ClientSize = stage.Size, ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var editor = new StageControl(scene) { Dock = DockStyle.Fill, WorldGridOpacity = 0,
            BitmapImageResolver = _ => source, BitmapImageSamplingProvider = _ => BitmapSampling.Linear };
        editor.SetSymbolEditingReference(editor.CaptureSymbolEditingReference("unplaced",
            System.Numerics.Matrix3x2.Identity, nested: false));
        editor.SymbolEditingVeilOpacityPercent = 100;
        form.Controls.Add(editor);
        form.Show();
        Application.DoEvents();
        editor.RestoreViewState(editor.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        editor.DrawSoftwareScene(graphics, null);
        var original = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
        AssertTimeline(editor.SceneRequiresSoftwareDistortion(scene) && original.R > original.B + 60,
            "The software symbol fixture did not draw the committed warp.");
        editor.Capture = true;
        editor.ShapeDrawingCapture = true;
        editor.DrawSoftwareScene(graphics, null);
        AssertTimeline(editor.Capture && editor.LastGdiBaseFrameCacheReuses == 1,
            "Beginning a drawing discarded the unchanged symbol frame.");
        var overlay = new VectorScene();
        overlay.CreateEmpty();
        overlay.AddObject(0, PointF.Empty, new SizeF(1000, 1000), 0, 0, Color.Lime, 4, ShapeKind.Rectangle);
        editor.BindDragPreviewScene(overlay, drawingPreview: true);
        editor.DrawSoftwareScene(graphics, null);
        var painted = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
        AssertTimeline(editor.LastGdiBaseFrameCacheReuses == 1 && painted.G > 240 && painted.R < 15,
            "Drawing over a warp rebuilt the base or omitted the preview.");
        editor.ClearDrawingPreview();
        editor.DrawSoftwareScene(graphics, null);
        AssertTimeline(original == bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2),
            "Clearing the drawing preview did not restore the warp.");
        editor.BindDragPreviewScene(overlay, scene, [index]);
        editor.DrawSoftwareScene(graphics, null);
        AssertTimeline(editor.LastGdiBaseFrameCacheReuses == 0,
            "A move that hides source artwork reused the drawing base.");
        editor.Capture = false;
        AssertTimeline(!editor.ShapeDrawingCapture, "Drawing state survived capture loss.");
        Console.WriteLine("symbol_distort_drawing_overlay=ok");
    }

    private static void RunBitmapDistortResultCacheBudgetRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        var image = new BitmapImageRaster(new BitmapImageRasterKey("distort-cache-budget", 1, 1));
        image.Pixels[0] = 40; image.Pixels[1] = 100; image.Pixels[2] = 240; image.Pixels[3] = 255;
        for (var objectIndex = 0; objectIndex < 36; objectIndex++)
        {
            var index = scene.AddBitmapObject(0, PointF.Empty, new BitmapObjectData
            {
                ImageAssetId = "budget-image", PlacedSize = new SizeF(300, 300)
            });
            var bounds = scene.GetRawObjectWorldBounds(index);
            scene.SetObjectDistortions(index, [new DistortWarp(TransformOverlayFrame.FromBounds(bounds),
                new DistortEnvelope(new PointF(bounds.Left - 20, bounds.Top - 20),
                    new PointF(bounds.Right + 20, bounds.Top), new PointF(bounds.Right, bounds.Bottom + 20),
                    new PointF(bounds.Left, bounds.Bottom)))]);
        }
        scene.CompleteDeferredBuild();
        using var stage = new StageControl(scene) { Size = new Size(64, 48), BitmapImageResolver = _ => image };
        using var bitmap = new Bitmap(stage.Width, stage.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        var draw = RequireMethod(typeof(StageControl), "DrawObjectUnclipped", [typeof(Graphics), typeof(int), typeof(SceneRenderPass)]);
        void Paint(int index)
        {
            graphics.Clear(Color.DarkGray);
            draw.Invoke(stage, [graphics, index, SceneRenderPass.Fill]);
        }
        for (var index = 0; index < 36; index++) Paint(index);
        var cache = (System.Collections.IDictionary)RequireField(typeof(StageControl), "_distortResultCache").GetValue(stage)!;
        AssertTimeline(cache.Count == 36
            && (long)RequireField(typeof(StageControl), "_distortResultCacheBytes").GetValue(stage)! <= 64L * 1024 * 1024,
            "Small distorted images were evicted despite fitting the memory budget.");
        var builds = stage.LastGdiDistortResultBuilds;
        for (var repetition = 0; repetition < 3; repetition++)
            for (var index = 0; index < 36; index++) Paint(index);
        AssertTimeline(stage.LastGdiDistortResultBuilds == builds,
            "A repeated frame rebaked small images because of cache thrashing.");
        // Exercise real byte pressure independently of native rasterization time.
        var entry = cache[(scene, 0)]!;
        var state = entry.GetType().GetProperty("State")!.GetValue(entry)!;
        var store = RequireMethod(typeof(StageControl), "StoreDistortResult");
        for (var index = 0; index < 5; index++)
            store.Invoke(stage, [(scene, index), state, new BitmapDistortRaster(
                new BitmapImageRaster(new BitmapImageRasterKey($"cache-pressure-{index}", 2048, 2048)), new RectangleF(0, 0, 300, 300))]);
        AssertTimeline(cache.Count == 4 && !cache.Contains((scene, 0)) && cache.Contains((scene, 4))
            && (long)RequireField(typeof(StageControl), "_distortResultCacheBytes").GetValue(stage)! == 64L * 1024 * 1024,
            "Native distortion cache did not evict its least recently used results at the byte budget.");
        stage.BindScene(scene);
        AssertTimeline(cache.Count == 0 && (long)RequireField(typeof(StageControl), "_distortResultCacheBytes").GetValue(stage)! == 0,
            "Result cache eviction/lifecycle accounting retained memory.");
        var raw = scene.GetRawObjectWorldBounds(0);
        var hugeWarp = new DistortWarp(TransformOverlayFrame.FromBounds(raw), new DistortEnvelope(
            new PointF(raw.Left * 5000, raw.Top * 5000), new PointF(raw.Right * 5000 + 1000, raw.Top * 5000),
            new PointF(raw.Right * 5000, raw.Bottom * 5000), new PointF(raw.Left * 5000, raw.Bottom * 5000)));
        scene.SetObjectDistortions(0, [hugeWarp]);
        Paint(0);
        var attempts = stage.DistortResultBakeAttemptCount;
        AssertTimeline(attempts > 0 && stage.LastGdiDistortResultBuilds == builds,
            "Over-budget fixture silently reduced native pixel precision.");
        stage.Pan(1, 2); stage.ZoomAt(Point.Empty, 0.5f);
        Paint(0);
        AssertTimeline(stage.DistortResultBakeAttemptCount == attempts,
            "Camera navigation retried a rejected native-pixel result.");
        Console.WriteLine("bitmap_distort_result_cache_budget=ok,small_working_set_reuse=ok,byte_eviction=ok,lru_reuse=ok,lifecycle_accounting=ok,rejected_bake_reuse=ok");
    }

    private static void RunDistortRasterPerformanceRegression()
    {
        using var source = new Bitmap(1024, 768, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(source))
        {
            graphics.Clear(Color.FromArgb(170, Color.CornflowerBlue));
            using var brush = new SolidBrush(Color.FromArgb(220, Color.OrangeRed));
            graphics.FillEllipse(brush, 100, 50, 600, 500);
        }
        var optimized = RequireMethod(typeof(StageControl), "DrawDistortedTriangle",
            [typeof(Graphics), typeof(Bitmap), typeof(PointF), typeof(PointF), typeof(PointF),
                typeof(PointF), typeof(PointF), typeof(PointF), typeof(bool)],
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .CreateDelegate<Action<Graphics, Bitmap, PointF, PointF, PointF, PointF, PointF, PointF, bool>>();
        var affine = RequireMethod(typeof(StageControl), "CreateAffineTransform",
            [typeof(PointF), typeof(PointF), typeof(PointF), typeof(PointF), typeof(PointF), typeof(PointF)],
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .CreateDelegate<Func<PointF, PointF, PointF, PointF, PointF, PointF, System.Drawing.Drawing2D.Matrix>>();
        void Legacy(Graphics target, Bitmap raster, PointF s0, PointF s1, PointF s2,
            PointF d0, PointF d1, PointF d2, bool preview)
        {
            using var clip = new System.Drawing.Drawing2D.GraphicsPath();
            clip.AddPolygon([d0, d1, d2]);
            var state = target.Save();
            try
            {
                target.SetClip(clip, System.Drawing.Drawing2D.CombineMode.Intersect);
                target.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                target.CompositingQuality = preview ? System.Drawing.Drawing2D.CompositingQuality.AssumeLinear
                    : System.Drawing.Drawing2D.CompositingQuality.HighQuality;
                target.InterpolationMode = preview ? System.Drawing.Drawing2D.InterpolationMode.Bilinear
                    : System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                target.PixelOffsetMode = preview ? System.Drawing.Drawing2D.PixelOffsetMode.Half
                    : System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                using var transform = affine(s0, s1, s2, d0, d1, d2);
                using var callerTransform = target.Transform;
                transform.Multiply(callerTransform, System.Drawing.Drawing2D.MatrixOrder.Append);
                target.Transform = transform;
                target.DrawImage(raster, 0, 0, raster.Width, raster.Height);
            }
            finally { target.Restore(state); }
        }
        using var expected = new Bitmap(800, 500, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var actual = new Bitmap(800, 500, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var expectedGraphics = Graphics.FromImage(expected);
        using var actualGraphics = Graphics.FromImage(actual);
        foreach (var preview in new[] { true, false })
        {
            expectedGraphics.Clear(Color.Transparent);
            actualGraphics.Clear(Color.Transparent);
            foreach (var target in new[] { expectedGraphics, actualGraphics })
            {
                target.ResetTransform();
                target.ResetClip();
                target.TranslateTransform(12, 9);
                target.SetClip(new Rectangle(25, 20, 720, 440));
            }
            // A skewed triangle covers only part of the image. Verify alpha, the caller's
            // transformed clip, and filter edges against the old full-raster operation.
            var s0 = new PointF(100, 70); var s1 = new PointF(800, 70); var s2 = new PointF(100, 650);
            var d0 = new PointF(-20, 30); var d1 = new PointF(760, 70); var d2 = new PointF(80, 470);
            Legacy(expectedGraphics, source, s0, s1, s2, d0, d1, d2, preview);
            optimized(actualGraphics, source, s0, s1, s2, d0, d1, d2, preview);
            var maximumDelta = 0;
            var changedPixels = 0;
            var worstPoint = Point.Empty;
            var worstExpected = Color.Empty;
            var worstActual = Color.Empty;
            for (var y = 0; y < actual.Height; y++)
            for (var x = 0; x < actual.Width; x++)
            {
                var a = actual.GetPixel(x, y); var b = expected.GetPixel(x, y);
                // Compare premultiplied channels: GetPixel unpremultiplies them and
                // can magnify one-byte interpolation rounding at transparent pixels.
                var delta = Math.Max(Math.Abs(a.A - b.A),
                    Math.Max(Math.Abs(a.R * a.A / 255 - b.R * b.A / 255),
                        Math.Max(Math.Abs(a.G * a.A / 255 - b.G * b.A / 255),
                            Math.Abs(a.B * a.A / 255 - b.B * b.A / 255))));
                if (delta > 0) changedPixels++;
                if (delta <= maximumDelta) continue;
                maximumDelta = delta;
                worstPoint = new Point(x, y);
                worstExpected = b;
                worstActual = a;
            }
            Console.WriteLine($"distort_triangle_preview={preview},max_pixel_delta={maximumDelta},"
                + $"changed_pixels={changedPixels},worst={worstPoint},expected={worstExpected},actual={worstActual}");
            AssertTimeline(maximumDelta <= 2, $"Bounded Distort triangle sampling changed pixels or alpha: {maximumDelta}.");
        }
        actualGraphics.ResetTransform(); actualGraphics.ResetClip();
        double Measure(Action<Graphics, Bitmap, PointF, PointF, PointF, PointF, PointF, PointF, bool> draw,
            bool preview)
        {
            var samples = new List<double>();
            for (var frame = 0; frame < 8; frame++)
            {
                actualGraphics.Clear(Color.Transparent);
                var started = Stopwatch.GetTimestamp();
                for (var row = 0; row < 24; row++)
                for (var column = 0; column < 24; column++)
                {
                    var s0 = new PointF(column * source.Width / 24f, row * source.Height / 24f);
                    var s1 = new PointF((column + 1) * source.Width / 24f, s0.Y);
                    var s2 = new PointF(s0.X, (row + 1) * source.Height / 24f);
                    PointF Destination(PointF p) => new(p.X * 0.65f + p.Y * 0.08f, p.Y * 0.55f + p.X * 0.03f);
                    draw(actualGraphics, source, s0, s1, s2, Destination(s0), Destination(s1), Destination(s2), preview);
                }
                if (frame >= 3) samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            return samples.Average();
        }
        // Captured Select/camera movement previously paid the committed HQ filter cost.
        // Both modes keep the same dense mesh here to isolate the interaction policy;
        // the real Stage also reuses its existing lighter envelope-preview mesh.
        var before = Measure(Legacy, preview: false);
        var after = Measure(optimized, preview: true);
        Console.WriteLine($"distort_raster_committed_legacy_average_ms={before:0.000}");
        Console.WriteLine($"distort_raster_preview_bounded_average_ms={after:0.000}");
        Console.WriteLine($"distort_raster_speedup={before / after:0.00}");
        AssertTimeline(after < before * 0.65, "Interactive Distort rendering retained committed-frame resampling cost.");
        Console.WriteLine("distort_raster_performance=ok,transformed_clip=ok,pixels_alpha=ok");
    }

    private static void RunBitmapDistortRegression()
    {
        var temporaryRoot = CreateTemporaryDirectory("bitmap-distort");
        var sourcePath = Path.Combine(temporaryRoot, "image.png");
        using (var image = new Bitmap(120, 80, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.Clear(Color.CornflowerBlue);
            using var orange = new SolidBrush(Color.OrangeRed);
            graphics.FillRectangle(orange, 0, 0, 60, 40);
            graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            using var transparent = new SolidBrush(Color.Transparent);
            graphics.FillRectangle(transparent, 70, 50, 20, 20);
            image.Save(sourcePath, System.Drawing.Imaging.ImageFormat.Png);
        }
        try
        {
            using var form = new MainForm { Size = new Size(1280, 800) };
            form.CreateControl();
            form.PerformLayout();
            var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
            var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
            var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
            stage.Size = new Size(760, 480);
            stage.CreateControl();
            stage.ZoomAt(new Point(stage.Width / 2, stage.Height / 2), 1f / stage.Zoom);
            AssertTimeline(project.TryAddImageAssetFromSource("Bitmap Distort", sourcePath,
                BitmapImageRasterizer.ComputeSha256(sourcePath), 120, 80, 96,
                BitmapImageImportSettings.Default with { PixelsPerUnit = 96 }, out var asset)
                && asset is not null, "Bitmap Distort could not register its image.");
            var center = new PointF(stage.CameraX, stage.CameraY);
            var index = scene.AddBitmapObject(scene.ActiveLayer, center,
                new BitmapObjectData { ImageAssetId = asset!.Id, PlacedSize = new SizeF(3000, 2000) });
            center = new PointF(scene.X[index], scene.Y[index]);
            RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]).Invoke(form, [index, false]);
            RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Distort]);
            RequireMethod(typeof(MainForm), "UpdateTransformOverlay").Invoke(form, null);
            AssertTimeline(scene.SupportsDistortion(index) && stage.DistortBoundsVisible,
                "A placed image did not expose its Distort envelope.");
            var sourceEnvelope = stage.DistortFrame;
            var start = Point.Round(stage.WorldToScreen(sourceEnvelope.TopLeft.X, sourceEnvelope.TopLeft.Y));
            var targetWorld = new PointF(sourceEnvelope.TopLeft.X - 1000, sourceEnvelope.TopLeft.Y - 650);
            var end = Point.Round(stage.WorldToScreen(targetWorld.X, targetWorld.Y));
            var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
            var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");
            var draw = RequireMethod(typeof(StageControl), "DrawObjectUnclipped",
                [typeof(Graphics), typeof(int), typeof(SceneRenderPass)]);
            Bitmap Paint()
            {
                var bitmap = new Bitmap(stage.Width, stage.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using var graphics = Graphics.FromImage(bitmap);
                graphics.Clear(Color.Transparent);
                draw.Invoke(stage, [graphics, index, SceneRenderPass.Fill]);
                return bitmap;
            }
            using var before = Paint();
            var revision = scene.GeometryRevision;
            mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0)]);
            RequireMethod(typeof(MainForm), "ApplyDistortFromPointer").Invoke(form, [targetWorld]);
            AssertTimeline(stage.HasDistortPreview && scene.GeometryRevision == revision
                && !scene.TryGetObjectDistortions(index, out _),
                "Bitmap Distort preview changed source geometry before commit.");
            using var preview = Paint();
            var coloredOutsideOriginal = 0;
            var rawBounds = scene.GetRawObjectWorldBounds(index);
            for (var y = 0; y < preview.Height; y++)
            for (var x = 0; x < preview.Width; x++)
            {
                if (preview.GetPixel(x, y).A > 180 && before.GetPixel(x, y).A == 0
                    && !rawBounds.Contains(stage.ScreenToWorld(new Point(x, y)))) coloredOutsideOriginal++;
            }
            AssertTimeline(coloredOutsideOriginal > 60, "Bitmap Distort preview changed handles without warping image pixels.");
            mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0)]);
            var hasWarp = scene.TryGetObjectDistortions(index, out var warps);
            AssertTimeline(!stage.HasDistortPreview && hasWarp
                && warps.Length == 1 && scene.ShapeKind[index] == ShapeKind.Bitmap
                && scene.TryGetBitmapObjectData(index, out var data) && data.ImageAssetId == asset.Id,
                "Bitmap Distort did not commit the placement warp or replaced the shared asset.");
            using var committed = Paint();
            var interior = new PointF(center.X - 750, center.Y - 500);
            var mapped = scene.MapObjectPoint(index, interior);
            var screen = Point.Round(stage.WorldToScreen(mapped.X, mapped.Y));
            var pixel = committed.GetPixel(screen.X, screen.Y);
            AssertTimeline(pixel.R > 180 && pixel.G < 140 && scene.HitTest(mapped, 0, 1) == index,
                "Distorted image pixels and model hit testing disagreed.");
            var transparentWorld = scene.MapObjectPoint(index, new PointF(center.X + 500, center.Y + 500));
            var transparentScreen = Point.Round(stage.WorldToScreen(transparentWorld.X, transparentWorld.Y));
            AssertTimeline(committed.GetPixel(transparentScreen.X, transparentScreen.Y).A < 20,
                "Bitmap Distort filled a transparent image region.");

            var setSelection = RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]);
            var activateTool = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
            var selectedObject = RequireField(typeof(MainForm), "_selectedObject");
            var selectedElements = RequireField(typeof(MainForm), "_selectedElements");
            activateTool.Invoke(form, [ToolMode.Select]);
            void Click(Point point)
            {
                mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
                mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
                AssertTimeline((int)selectedObject.GetValue(form)! == index
                    && ((ICollection<DrawingElementHit>)selectedElements.GetValue(form)!).Count == 0,
                    "Select could not reselect the distorted image as a whole object.");
            }
            setSelection.Invoke(form, [-1, false]);
            Click(screen);
            AssertTimeline(stage.HitTestHandle(screen, index) == EditHandleKind.None,
                "An invisible source-corner handle intercepted the distorted image body.");
            var moveEnd = new Point(screen.X + 144, screen.Y + 26);
            var moveStartWorld = stage.ScreenToWorld(screen);
            var moveEndWorld = stage.ScreenToWorld(moveEnd);
            var dx = moveEndWorld.X - moveStartWorld.X;
            var dy = moveEndWorld.Y - moveStartWorld.Y;
            mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0)]);
            var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
            // Multiple samples must translate from pointer-down, without accumulating
            // the already moved envelope or leaving it at its original world position.
            mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, screen.X + 72, screen.Y + 13, 0)]);
            mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, moveEnd.X, moveEnd.Y, 0)]);
            mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, moveEnd.X, moveEnd.Y, 0)]);
            var movedSource = new PointF(interior.X + dx, interior.Y + dy);
            var movedMapped = scene.MapObjectPoint(index, movedSource);
            AssertTimeline(Math.Abs(movedMapped.X - mapped.X - dx) < 1
                && Math.Abs(movedMapped.Y - mapped.Y - dy) < 1
                && scene.TryGetObjectDistortions(index, out var movedWarps)
                && Math.Abs(movedWarps[0].Source.TopLeft.X - warps[0].Source.TopLeft.X - dx) < 1
                && Math.Abs(movedWarps[0].Envelope.TopLeft.Y - warps[0].Envelope.TopLeft.Y - dy) < 1
                && scene.HitTest(movedMapped, 0, 1) == index,
                "Select moved image coordinates without translating the distortion source and envelope.");
            using (var movedImage = Paint())
            {
                var movedScreen = Point.Round(stage.WorldToScreen(movedMapped.X, movedMapped.Y));
                var movedPixel = movedImage.GetPixel(movedScreen.X, movedScreen.Y);
                AssertTimeline(movedPixel.R > 180 && movedPixel.G < 140,
                    "Select dragging changed the distorted image's appearance.");
                setSelection.Invoke(form, [-1, false]);
                Click(movedScreen);
            }
            AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
                && scene.TryGetObjectDistortions(index, out var undoneWarps) && undoneWarps.SequenceEqual(warps)
                && scene.X[index] == center.X && scene.Y[index] == center.Y,
                "Undo failed to restore the image position and its distortion together.");
            var drawFrame = RequireMethod(typeof(StageControl), "DrawGdiFrame", [typeof(Graphics)]);
            using (var frameBitmap = new Bitmap(stage.Width, stage.Height,
                System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            using (var frameGraphics = Graphics.FromImage(frameBitmap))
            {
                stage.Capture = true;
                drawFrame.Invoke(stage, [frameGraphics]);
                var interactiveSamples = new List<double>();
                for (var sample = 0; sample < 8; sample++)
                {
                    var started = Stopwatch.GetTimestamp();
                    drawFrame.Invoke(stage, [frameGraphics]);
                    if (sample >= 2) interactiveSamples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }
                AssertTimeline(stage.LastGdiBaseFrameCacheBuilds == 0,
                    "Captured image movement incorrectly cached a committed-quality frame.");
                stage.Capture = false;
                drawFrame.Invoke(stage, [frameGraphics]);
                AssertTimeline(stage.LastGdiBaseFrameCacheBuilds == 1,
                    "Releasing the image pointer did not restore the committed-quality frame.");
                drawFrame.Invoke(stage, [frameGraphics]);
                AssertTimeline(stage.LastGdiBaseFrameCacheReuses == 1,
                    "A stable distorted image frame was rebuilt instead of reusing its cache.");
                Console.WriteLine($"bitmap_distort_interactive_760x480_average_ms={interactiveSamples.Average():0.000},"
                    + $"max_ms={interactiveSamples.Max():0.000},final_frame_cache=ok");
            }
            using (var host = new Form
            {
                ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                Location = new Point(-3000, -3000), ClientSize = new Size(760, 480)
            })
            using (var presented = new StageControl(scene)
            {
                Dock = DockStyle.Fill,
                BitmapImageResolver = stage.BitmapImageResolver,
                BitmapImageSamplingProvider = stage.BitmapImageSamplingProvider
            })
            {
                host.Controls.Add(presented);
                host.Show();
                Application.DoEvents();
                presented.Capture = true;
                presented.Invalidate();
                presented.Update();
                AssertTimeline(presented.IsHandleCreated && !presented.LastFrameUsedDirect2D
                    && presented.LastGdiBaseFrameCacheBuilds == 0,
                    "The captured bitmap warp did not present its software preview on a real HWND.");
                presented.Capture = false;
                presented.Update();
                AssertTimeline(presented.LastGdiBaseFrameCacheBuilds == 1,
                    "Capture loss did not repaint the committed bitmap warp on a real HWND.");
                Console.WriteLine("bitmap_distort_real_hwnd_preview_and_capture_loss=ok");

                var settledFrameBuilds = 0;
                presented.FrameRendered += (_, _) => settledFrameBuilds += presented.LastGdiBaseFrameCacheBuilds;
                var nativeMeshBuilds = presented.DistortMeshBuildCount;
                presented.ZoomAt(new Point(presented.Width / 2, presented.Height / 2), 1.12f, interactivePreview: true);
                presented.Update();
                AssertTimeline(!presented.Capture && !presented.ZoomLodPreviewActive
                    && presented.LastGdiBaseFrameCacheBuilds == 0 && settledFrameBuilds == 0
                    && presented.LastGdiDistortResultReuses > 0 && presented.DistortMeshBuildCount == nativeMeshBuilds,
                    "Wheel zoom recomputed a single warped bitmap or enabled object LOD.");
                var distortZoomPreview = RequireField(typeof(StageControl), "_distortZoomPreviewActive");
                var zoomStarted = Stopwatch.GetTimestamp();
                while (((bool)distortZoomPreview.GetValue(presented)! || settledFrameBuilds == 0)
                    && Stopwatch.GetElapsedTime(zoomStarted).TotalSeconds < 2)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(10);
                }
                AssertTimeline(!(bool)distortZoomPreview.GetValue(presented)! && settledFrameBuilds == 1
                    && presented.DistortMeshBuildCount == nativeMeshBuilds,
                    "Zoom idle recomputed the native bitmap result or failed to restore one committed frame.");
                presented.InvalidateOverlay();
                presented.Update();
                AssertTimeline(presented.LastGdiBaseFrameCacheReuses == 1,
                    "The settled bitmap zoom frame was not cached.");
                Console.WriteLine("bitmap_distort_real_hwnd_wheel_preview_idle_and_cache=ok");

                presented.ZoomAt(Point.Empty, 1.12f, interactivePreview: true);
                AssertTimeline((bool)distortZoomPreview.GetValue(presented)!,
                    "Handle recreation regression did not start in the bitmap zoom preview.");
                var beforeRecreateBuilds = settledFrameBuilds;
                RequireMethod(typeof(Control), "RecreateHandle").Invoke(presented, null);
                presented.InvalidateOverlay();
                presented.Update();
                var recreateStarted = Stopwatch.GetTimestamp();
                while (settledFrameBuilds == beforeRecreateBuilds
                    && Stopwatch.GetElapsedTime(recreateStarted).TotalSeconds < 2)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(10);
                }
                AssertTimeline(!(bool)distortZoomPreview.GetValue(presented)!
                    && !presented.ZoomLodPreviewActive && settledFrameBuilds == beforeRecreateBuilds + 1
                    && presented.LastGdiBaseFrameCacheBuilds + presented.LastGdiBaseFrameCacheReuses == 1,
                    "Handle recreation did not restore a committed bitmap frame: "
                    + $"distortPreview={distortZoomPreview.GetValue(presented)},objectLod={presented.ZoomLodPreviewActive},"
                    + $"builds={presented.LastGdiBaseFrameCacheBuilds},reuses={presented.LastGdiBaseFrameCacheReuses},"
                    + $"recreateBuilds={settledFrameBuilds - beforeRecreateBuilds},"
                    + $"handle={presented.IsHandleCreated},visible={presented.Visible},capture={presented.Capture}.");
                Console.WriteLine("bitmap_distort_real_hwnd_recreate_restores_final=ok");
            }
            var manifestPath = Path.Combine(temporaryRoot, "Distorted.v2dProject");
            ProjectVaultStore.Save(project, manifestPath);
            var reopened = ProjectVaultStore.Load(manifestPath);
            var restoredScene = reopened.DrawingObjects.Single(item => item.Id == project.DrawingObjects[0].Id).Scene;
            AssertTimeline(restoredScene.TryGetObjectDistortions(index, out var restoredWarps)
                && restoredWarps.SequenceEqual(warps) && restoredScene.TryGetBitmapObjectData(index, out _),
                "Save/Open lost the bitmap placement distortion.");
            AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
                && !scene.TryGetObjectDistortions(index, out _) && scene.ShapeKind[index] == ShapeKind.Bitmap
                && project.ImageAssets.Count == 1,
                "Undo failed to restore the unwarped image without deleting its asset.");
            RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]).Invoke(form, [index, false]);
            activateTool.Invoke(form, [ToolMode.Distort]);
            RequireMethod(typeof(MainForm), "UpdateTransformOverlay").Invoke(form, null);
            start = Point.Round(stage.WorldToScreen(stage.DistortFrame.TopLeft.X, stage.DistortFrame.TopLeft.Y));
            mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0)]);
            RequireMethod(typeof(MainForm), "ApplyDistortFromPointer").Invoke(form, [targetWorld]);
            RequireMethod(typeof(MainForm), "CancelDistortPointerPreview").Invoke(form, null);
            AssertTimeline(!stage.HasDistortPreview && !scene.TryGetObjectDistortions(index, out _),
                "Cancel left a bitmap distortion preview or committed warp.");
            RequireMethod(typeof(MainForm), "FinishPointerInteraction").Invoke(form, null);
        }
        finally { DeleteTemporaryDirectory(temporaryRoot); }
        Console.WriteLine("bitmap_distort=ok,pointer_preview=ok,warped_pixels=ok,alpha=ok,hit_test=ok,select_reselect=ok,select_move=ok,save_open=ok,undo_cancel=ok");
    }

    private static void RunDistortPointerRegression()
    {
        var sceneField = RequireField(typeof(MainForm), "_scene");
        var projectField = RequireField(typeof(MainForm), "_project");
        var stageField = RequireField(typeof(MainForm), "_stage");
        var visualHandleActiveField = RequireField(typeof(MainForm), "_distortVisualHandleActive");
        var currentEnvelopeField = RequireField(typeof(MainForm), "_distortCurrentEnvelope");
        var startEnvelopeField = RequireField(typeof(MainForm), "_distortStartEnvelope");
        var startPointerField = RequireField(typeof(MainForm), "_drawingTransformStartPointer");
        var pendingPointerField = RequireField(typeof(MainForm), "_pendingDrawingTransformWorld");
        var setSelection = RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]);
        var activateTool = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var updateOverlay = RequireMethod(typeof(MainForm), "UpdateTransformOverlay");
        var updateSelectionHighlightAnimation = RequireMethod(
            typeof(StageControl),
            "UpdateSelectionHighlightAnimation");
        var setInstanceSelection = RequireMethod(
            typeof(MainForm),
            "SetSceneInstanceSelection",
            [typeof(DrawingObjectInstanceDefinition), typeof(bool)]);
        var rebuildUnderlay = RequireMethod(typeof(MainForm), "RebuildDrawingObjectUnderlay");
        var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");
        var applyDistortPointer = RequireMethod(typeof(MainForm), "ApplyDistortFromPointer");
        var drawGdi = RequireMethod(typeof(StageControl), "DrawGdi");
        var drawBufferedGdi = RequireMethod(typeof(StageControl), "DrawBufferedGdi");
        var basePresentationPendingField = RequireField(
            typeof(StageControl),
            "_basePresentationInvalidationPending");

        using var form = new MainForm { Size = new Size(1280, 800) };
        form.CreateControl();
        form.PerformLayout();
        var scene = sceneField.GetValue(form) as VectorScene
            ?? throw new InvalidOperationException("Distort pointer regression did not find the scene.");
        var stage = stageField.GetValue(form) as StageControl
            ?? throw new InvalidOperationException("Distort pointer regression did not find the Stage.");
        stage.Size = new Size(960, 640);
        stage.CreateControl();

        var objectIndex = scene.AppendObject(
            scene.ActiveLayer,
            PointF.Empty,
            new SizeF(240, 160),
            0,
            2,
            Color.CornflowerBlue,
            Color.Black,
            8,
            ShapeKind.Rectangle);
        scene.CompleteDeferredBuild();
        setSelection.Invoke(form, [objectIndex, false]);
        activateTool.Invoke(form, [ToolMode.Distort]);
        updateOverlay.Invoke(form, null);
        if (!stage.DistortBoundsVisible || !stage.DistortFrame.IsValid)
        {
            throw new InvalidOperationException("Distort pointer regression did not expose the selected-object envelope.");
        }

        var originalShape = scene.CreateSnapshot();
        var originalGuide = stage.DistortFrame;
        var startWorld = stage.DistortFrame.TopLeft;
        var endWorld = new PointF(startWorld.X - 32, startWorld.Y - 24);
        var start = Point.Round(stage.WorldToScreen(startWorld.X, startWorld.Y));
        var end = Point.Round(stage.WorldToScreen(endWorld.X, endWorld.Y));
        if (!stage.TryHitTestDistortVisualHandle(start, out var hitHandle)
            || hitHandle.Kind != DistortHandleKind.Anchor)
        {
            throw new InvalidOperationException("The visible Distort anchor was not hit-testable.");
        }

        mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0)]);
        if (visualHandleActiveField.GetValue(form) is not true)
        {
            throw new InvalidOperationException("The hit Distort anchor did not start a pointer session.");
        }

        var geometryBuildsBeforePreview = scene.GeometryIndexBuildCount;
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0)]);
        var movedEnvelope = currentEnvelopeField.GetValue(form) is DistortEnvelope current
            ? current
            : default;
        if (!movedEnvelope.IsValid || movedEnvelope.TopLeft == startWorld)
        {
            var startEnvelope = startEnvelopeField.GetValue(form) is DistortEnvelope captured
                ? captured
                : default;
            var startPointer = startPointerField.GetValue(form) is PointF pointer
                ? pointer
                : PointF.Empty;
            var currentPointer = stage.ScreenToWorld(end);
            var candidate = startEnvelope.WithHandle(hitHandle, startPointer, currentPointer);
            var oppositeCandidate = startEnvelope.WithHandle(
                hitHandle,
                startPointer,
                new PointF(startPointer.X + 32, startPointer.Y + 24));
            var genericCandidate = startEnvelope.WithHandle(
                TransformHandleKind.TopLeft,
                startPointer,
                currentPointer);
            var pending = pendingPointerField.GetValue(form) is PointF;
            throw new InvalidOperationException(
                $"Dragging a Distort anchor did not produce an updated envelope. "
                + $"candidateChanged={candidate != startEnvelope}, "
                + $"oppositeChanged={oppositeCandidate != startEnvelope}, "
                + $"genericChanged={genericCandidate != startEnvelope}, pending={pending}, "
                + $"start=({start.X},{start.Y}), end=({end.X},{end.Y}), "
                + $"worldDelta=({currentPointer.X - startPointer.X:0.###},{currentPointer.Y - startPointer.Y:0.###}).");
        }

        if (scene.TryGetObjectDistortions(objectIndex, out _)
            || scene.GeometryIndexBuildCount != geometryBuildsBeforePreview
            || !stage.HasDistortPreview)
        {
            throw new InvalidOperationException(
                "Distort preview mutated the object model or rebuilt the geometry index before commit.");
        }

        var previewUpdateStarted = Stopwatch.GetTimestamp();
        const int previewUpdateCount = 64;
        for (var update = 0; update < previewUpdateCount; update++)
        {
            applyDistortPointer.Invoke(
                form,
                [new PointF(
                    endWorld.X - update % 8 * 0.5f,
                    endWorld.Y - update % 5 * 0.5f)]);
        }
        var previewUpdateAverage = Stopwatch.GetElapsedTime(previewUpdateStarted).TotalMilliseconds
            / previewUpdateCount;
        if (previewUpdateAverage > 8)
        {
            throw new InvalidOperationException(
                $"Distort pointer preview exceeded its update budget: {previewUpdateAverage:0.000} ms.");
        }

        var previewRasterBuilds = 0;
        var previewRasterReuses = 0;
        var previewRasterReuseMilliseconds = 0d;
        using (var previewBitmap = new Bitmap(
            stage.Width,
            stage.Height,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        using (var previewGraphics = Graphics.FromImage(previewBitmap))
        {
            drawGdi.Invoke(stage, [previewGraphics]);
            var buildsAfterFirstFrame = stage.DistortPreviewRasterBuildCount;
            applyDistortPointer.Invoke(
                form,
                [new PointF(endWorld.X - 4, endWorld.Y - 3)]);
            var rasterReuseStarted = Stopwatch.GetTimestamp();
            drawGdi.Invoke(stage, [previewGraphics]);
            previewRasterReuseMilliseconds = Stopwatch.GetElapsedTime(rasterReuseStarted).TotalMilliseconds;
            var vectorBuilds = stage.DistortVectorBuildCount;
            drawGdi.Invoke(stage, [previewGraphics]);
            AssertTimeline(vectorBuilds > 0 && stage.DistortVectorBuildCount == vectorBuilds,
                "Painting the same Distort pointer sample twice re-fitted its geometry.");
            if (buildsAfterFirstFrame != 0
                || stage.DistortPreviewRasterBuildCount != 0
                || stage.DistortPreviewRasterReuseCount != 0)
            {
                throw new InvalidOperationException(
                    "A solid primitive Distort preview unexpectedly created a source raster instead of rebuilt Bezier geometry.");
            }
            previewRasterBuilds = stage.DistortPreviewRasterBuildCount;
            previewRasterReuses = stage.DistortPreviewRasterReuseCount;
        }

        mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0)]);

        AssertTimeline(!stage.HasDistortPreview && !scene.HasObjectDistortions
            && scene.ShapeKind[objectIndex] == ShapeKind.Path && !stage.SceneRequiresSoftwareDistortion(scene),
            "The committed drawing retained a warp or still requires software distortion.");
        var legacyWarp = new DistortWarp(TransformOverlayFrame.FromBounds(originalGuide.Bounds), movedEnvelope);
        var releasedCorner = VectorUnits.Quantize(legacyWarp.Map(new PointF(-120, -80)));
        if (!scene.TryGetPathBezierWorldContours(objectIndex, out var committed)
            || committed.Length != 1 || !committed[0].Any(node => node.Anchor == releasedCorner))
            throw new InvalidOperationException("The released anchor was not committed as editable geometry.");
        if (scene.GeometryIndexBuildCount != geometryBuildsBeforePreview + 1)
        {
            throw new InvalidOperationException(
                "Distort commit did not rebuild the object geometry index exactly once.");
        }
        updateSelectionHighlightAnimation.Invoke(stage, null);
        if (stage.SelectionHighlightAnimating)
        {
            throw new InvalidOperationException(
                "Persistent Distort rendering left the continuous selection highlight timer running.");
        }

        var committedBuilds = stage.DistortVectorBuildCount;
        using (var buffer = new Bitmap(stage.Width, stage.Height))
        using (var graphics = Graphics.FromImage(buffer))
        {
            for (var frame = 0; frame < 8; frame++) drawGdi.Invoke(stage, [graphics]);
            AssertTimeline(stage.DistortVectorBuildCount == committedBuilds && stage.LastGdiDistortRasterBuilds == 0,
                "A committed path performed distortion work during redraw.");
        }
        var project = (VectorProject)projectField.GetValue(form)!;
        var temporaryRoot = CreateTemporaryDirectory("committed-vector-distort");
        try
        {
            var path = Path.Combine(temporaryRoot, "Paths.v2dProject");
            ProjectVaultStore.Save(project, path);
            var reopened = ProjectVaultStore.Load(path).DrawingObjects.Single(o => o.Id == project.DrawingObjects[0].Id).Scene;
            AssertTimeline(!reopened.HasObjectDistortions && reopened.TryGetPathBezierWorldContours(objectIndex, out var saved)
                && saved.Length == 1 && saved[0].SequenceEqual(committed[0]), "Save/Open changed the committed Distort curve.");
        }
        finally { DeleteTemporaryDirectory(temporaryRoot); }
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
            && scene.ShapeKind[objectIndex] == ShapeKind.Rectangle && !scene.HasObjectDistortions,
            "Undo failed to restore the original primitive.");
        AssertTimeline(RequireMethod(typeof(MainForm), "RedoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
            && scene.TryGetPathBezierWorldContours(objectIndex, out var redone)
            && redone[0].SequenceEqual(committed[0]) && !scene.HasObjectDistortions,
            "Redo changed a committed Distort path or restored an envelope.");
        Console.WriteLine("distort_committed_path_redraw_builds=0,save_open=ok,undo_redo=ok");

        // Legacy parameterized documents must still satisfy every raster and idle budget.
        scene.RestoreSnapshot(originalShape);
        AssertTimeline(scene.SetObjectDistortions(objectIndex, [legacyWarp]), "Could not restore a legacy warp.");
        setSelection.Invoke(form, [objectIndex, false]);
        activateTool.Invoke(form, [ToolMode.Distort]);
        updateOverlay.Invoke(form, null);

        var persistentIdleAverageMilliseconds = 0d;
        var persistentRasterBuilds = 0;
        var persistentRasterReuses = 0;
        var persistentBaseFrameReuses = 0;
        using (var persistentBitmap = new Bitmap(
            stage.Width,
            stage.Height,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        using (var persistentGraphics = Graphics.FromImage(persistentBitmap))
        {
            drawBufferedGdi.Invoke(stage, [persistentGraphics]);
            basePresentationPendingField.SetValue(stage, false);
            if (stage.LastGdiBaseFrameCacheBuilds != 1
                || stage.LastGdiBaseFrameCacheReuses != 0
                || stage.LastGdiDistortRasterBuilds != 0)
            {
                throw new InvalidOperationException(
                    "The first persistent primitive Distort frame did not build a vector-backed reusable base frame.");
            }
            persistentRasterBuilds = stage.LastGdiDistortRasterBuilds;

            drawGdi.Invoke(stage, [persistentGraphics]);
            if (stage.LastGdiDistortRasterBuilds != 0
                || stage.LastGdiDistortRasterReuses != 0)
            {
                throw new InvalidOperationException(
                    "Persistent primitive Distort rendering unexpectedly used a source raster.");
            }
            persistentRasterReuses = stage.LastGdiDistortRasterReuses;

            const int persistentIdleFrameCount = 8;
            var idleStarted = Stopwatch.GetTimestamp();
            for (var frame = 0; frame < persistentIdleFrameCount; frame++)
            {
                stage.InvalidateOverlay();
                drawBufferedGdi.Invoke(stage, [persistentGraphics]);
                basePresentationPendingField.SetValue(stage, false);
                persistentBaseFrameReuses += stage.LastGdiBaseFrameCacheReuses;
                if (stage.LastGdiBaseFrameCacheBuilds != 0
                    || stage.LastGdiBaseFrameCacheReuses != 1
                    || stage.LastGdiDistortRasterBuilds != 0)
                {
                    throw new InvalidOperationException(
                        "A persistent Distort overlay frame rebuilt the warped scene instead of reusing its GDI base frame.");
                }
            }
            persistentIdleAverageMilliseconds = Stopwatch.GetElapsedTime(idleStarted).TotalMilliseconds
                / persistentIdleFrameCount;
            if (persistentIdleAverageMilliseconds > 12)
            {
                throw new InvalidOperationException(
                    $"Persistent Distort idle redraw exceeded its 12 ms budget: {persistentIdleAverageMilliseconds:0.000} ms.");
            }

            scene.Argb[objectIndex] = Color.MediumPurple.ToArgb();
            stage.Invalidate();
            drawBufferedGdi.Invoke(stage, [persistentGraphics]);
            basePresentationPendingField.SetValue(stage, false);
            if (stage.LastGdiBaseFrameCacheBuilds != 1
                || stage.LastGdiDistortRasterBuilds != 0)
            {
                throw new InvalidOperationException(
                    "A persistent primitive Distort material change did not rebuild its vector base frame.");
            }

            var changedEnvelope = legacyWarp.Envelope.Transform(point =>
                new PointF(point.X + 1, point.Y));
            scene.SetObjectDistortions(objectIndex, [legacyWarp.WithEnvelope(changedEnvelope)]);
            stage.Invalidate();
            drawBufferedGdi.Invoke(stage, [persistentGraphics]);
            basePresentationPendingField.SetValue(stage, false);
            if (stage.LastGdiBaseFrameCacheBuilds != 1
                || stage.LastGdiBaseFrameCacheReuses != 0
                || stage.LastGdiDistortRasterBuilds != 0)
            {
                throw new InvalidOperationException(
                    "A persistent primitive Distort geometry change did not rebuild the vector GDI base frame exactly once.");
            }

            scene.SetLinearGradient(
                objectIndex,
                Color.CornflowerBlue,
                Color.MediumPurple,
                new PointF(-120, 0),
                new PointF(120, 0));
            stage.Invalidate();
            drawGdi.Invoke(stage, [persistentGraphics]);
            persistentRasterBuilds = stage.LastGdiDistortRasterBuilds;
            drawGdi.Invoke(stage, [persistentGraphics]);
            persistentRasterReuses = stage.LastGdiDistortRasterReuses;
            if (persistentRasterBuilds <= 0 || persistentRasterReuses < persistentRasterBuilds)
            {
                throw new InvalidOperationException(
                    "A distorted gradient primitive did not retain its clipped source-raster fallback and cache reuse.");
            }
        }

        var container = project.DrawingObjects[0];
        var child = project.AddDrawingObject("Distort Regression Child");
        child.Scene.AppendObject(
            child.Scene.ActiveLayer,
            PointF.Empty,
            new SizeF(180, 120),
            0,
            2,
            Color.MediumSeaGreen,
            Color.Black,
            8,
            ShapeKind.Rectangle);
        child.Scene.CompleteDeferredBuild();
        if (!project.TryAddDrawingObjectInstance(
                container.Id,
                child.Id,
                new PointF(320, 0),
                out var instance)
            || instance is null)
        {
            throw new InvalidOperationException("Distort pointer regression could not create a drawing-object instance.");
        }

        rebuildUnderlay.Invoke(form, null);
        setInstanceSelection.Invoke(form, [instance, false]);
        updateOverlay.Invoke(form, null);
        if (!stage.DistortBoundsVisible || !stage.DistortFrame.IsValid)
        {
            throw new InvalidOperationException("The selected drawing-object instance did not expose a Distort envelope.");
        }

        var instanceStartWorld = stage.DistortFrame.TopRight;
        var instanceEndWorld = new PointF(instanceStartWorld.X + 28, instanceStartWorld.Y - 20);
        var instanceStart = Point.Round(stage.WorldToScreen(instanceStartWorld.X, instanceStartWorld.Y));
        var instanceEnd = Point.Round(stage.WorldToScreen(instanceEndWorld.X, instanceEndWorld.Y));
        mouseDown.Invoke(
            form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, instanceStart.X, instanceStart.Y, 0)]);
        mouseMove.Invoke(
            form,
            [stage, new MouseEventArgs(MouseButtons.Left, 0, instanceEnd.X, instanceEnd.Y, 0)]);
        if (instance.EvaluateState(0).Distortion is not null || !stage.HasDistortPreview)
        {
            throw new InvalidOperationException(
                "Drawing-object Distort preview persisted or recomposed the instance before pointer commit.");
        }
        mouseUp.Invoke(
            form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, instanceEnd.X, instanceEnd.Y, 0)]);
        if (instance.EvaluateState(0).Distortion is not { IsValid: true } instanceDistortion
            || instanceDistortion.Envelope == DistortEnvelope.FromBounds(instanceDistortion.Source.Bounds))
        {
            throw new InvalidOperationException("Dragging a drawing-object instance anchor did not persist its warp.");
        }

        Console.WriteLine($"distort_preview_raster_builds={previewRasterBuilds}");
        Console.WriteLine($"distort_preview_raster_reuses={previewRasterReuses}");
        Console.WriteLine($"distort_preview_update_avg_ms={previewUpdateAverage:0.000}");
        Console.WriteLine($"distort_preview_cached_frame_ms={previewRasterReuseMilliseconds:0.000}");
        Console.WriteLine($"distort_persistent_raster_builds={persistentRasterBuilds}");
        Console.WriteLine($"distort_persistent_raster_reuses={persistentRasterReuses}");
        Console.WriteLine($"distort_persistent_base_frame_reuses={persistentBaseFrameReuses}");
        Console.WriteLine($"distort_persistent_idle_frame_avg_ms={persistentIdleAverageMilliseconds:0.000}");
        Console.WriteLine("distort_pointer_regression=ok");
    }

    private static void RunImportedSvgRasterizerRegression()
    {
        const string source = """
            <svg xmlns="http://www.w3.org/2000/svg" width="120" height="80" viewBox="0 0 120 80">
              <defs><linearGradient id="g"><stop stop-color="#ff3355"/><stop offset="1" stop-color="#2277ee" stop-opacity=".45"/></linearGradient></defs>
              <rect x="4" y="4" width="112" height="72" rx="10" fill="url(#g)"/>
            </svg>
            """;
        var temporaryRoot = Path.Combine(
            Path.GetTempPath(),
            "Vector2DAnimationEngine",
            $"imported-svg-regression-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryRoot);
        try
        {
            var validPath = Path.Combine(temporaryRoot, "valid.svg");
            File.WriteAllText(validPath, source);
            var droppedSvg = new DataObject(DataFormats.FileDrop, new[] { validPath });
            var droppedMultiple = new DataObject(DataFormats.FileDrop, new[] { validPath, validPath });
            var droppedNonSvg = new DataObject(DataFormats.FileDrop, new[] { Path.Combine(temporaryRoot, "valid.png") });
            AssertTimeline(
                MainForm.TryResolveDroppedSvgFile(droppedSvg, out var droppedPath)
                && droppedPath == validPath
                && MainForm.ImportedSvgDisplayName(validPath) == "valid"
                && !MainForm.TryResolveDroppedSvgFile(droppedMultiple, out _)
                && !MainForm.TryResolveDroppedSvgFile(droppedNonSvg, out _),
                "Stage file-drop routing did not accept exactly one SVG file.");
            var loaded = ImportedSvgRasterizer.Load(validPath);
            var raster = ImportedSvgRasterizer.Rasterize(loaded.Source, 240, 160);
            foreach (var requestedSize in new[]
                     {
                         new SizeF(15, 10),
                         new SizeF(60, 40),
                         new SizeF(300, 200),
                         new SizeF(12_000, 8_000)
                     })
            {
                var zoomRaster = ImportedSvgRasterizer.Rasterize(
                    loaded.Source,
                    requestedSize.Width,
                    requestedSize.Height);
                var aspectCrossError = Math.Abs(
                    zoomRaster.PixelWidth * (double)requestedSize.Height
                    - zoomRaster.PixelHeight * (double)requestedSize.Width);
                AssertTimeline(
                    aspectCrossError <= Math.Max(requestedSize.Width, requestedSize.Height)
                    && zoomRaster.PixelWidth <= ImportedSvgRasterizer.MaxRasterDimension
                    && zoomRaster.PixelHeight <= ImportedSvgRasterizer.MaxRasterDimension
                    && (long)zoomRaster.PixelWidth * zoomRaster.PixelHeight <= ImportedSvgRasterizer.MaxRasterPixels,
                    $"Imported SVG raster quantization changed the target aspect ratio at {requestedSize.Width}x{requestedSize.Height}: " +
                    $"{zoomRaster.PixelWidth}x{zoomRaster.PixelHeight}.");
            }
            var visiblePixels = 0;
            var visibleLeft = raster.PixelWidth;
            var visibleTop = raster.PixelHeight;
            var visibleRight = -1;
            var visibleBottom = -1;
            for (var y = 0; y < raster.PixelHeight; y++)
            {
                for (var x = 0; x < raster.PixelWidth; x++)
                {
                    var alphaOffset = y * raster.Stride + x * 4 + 3;
                    if (raster.Pixels[alphaOffset] == 0) continue;
                    visiblePixels++;
                    visibleLeft = Math.Min(visibleLeft, x);
                    visibleTop = Math.Min(visibleTop, y);
                    visibleRight = Math.Max(visibleRight, x);
                    visibleBottom = Math.Max(visibleBottom, y);
                }
            }
            var visibleWidth = Math.Max(0, visibleRight - visibleLeft + 1);
            var visibleHeight = Math.Max(0, visibleBottom - visibleTop + 1);

            var scene = new VectorScene();
            scene.CreateEmpty();
            scene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Black, 3, ShapeKind.Rectangle);
            var imported = scene.AddImportedSvgObject(
                0,
                new PointF(30, 40),
                new SizeF(120, 80),
                0.2f,
                loaded.Source,
                "valid");
            var snapshot = scene.CreateSnapshot();
            AssertTimeline(
                imported == 1
                && scene.ObjectCount == 2
                && scene.ShapeKind[imported] == ShapeKind.ImportedSvg
                && scene.TryGetImportedSvgSource(imported, out var addedSource)
                && addedSource == loaded.Source
                && scene.TryGetImportedSvgName(imported, out var addedName)
                && addedName == "valid"
                && visiblePixels > 0
                && visibleWidth >= raster.PixelWidth * 0.85f
                && visibleHeight >= raster.PixelHeight * 0.85f,
                $"Imported SVG load did not create one opaque object or a target-sized visible raster: " +
                $"raster={raster.PixelWidth}x{raster.PixelHeight}, visible={visibleWidth}x{visibleHeight}.");

            scene.RemoveObjectAt(0);
            AssertTimeline(
                scene.ObjectCount == 1
                && scene.ShapeKind[0] == ShapeKind.ImportedSvg
                && scene.TryGetImportedSvgSource(0, out var remappedSource)
                && remappedSource == loaded.Source
                && scene.TryGetImportedSvgName(0, out var remappedName)
                && remappedName == "valid",
                "Imported SVG payload did not follow object-index compaction.");
            scene.RestoreSnapshot(snapshot);
            AssertTimeline(
                scene.TryGetImportedSvgSource(imported, out var restoredSource)
                && restoredSource == loaded.Source
                && scene.TryGetImportedSvgName(imported, out var restoredName)
                && restoredName == "valid",
                "Imported SVG payload did not survive snapshot restore.");
            var legacySnapshot = scene.CreateSnapshot();
            legacySnapshot.ImportedSvgNames.Clear();
            scene.RestoreSnapshot(legacySnapshot);
            AssertTimeline(
                scene.TryGetImportedSvgSource(imported, out _)
                && !scene.TryGetImportedSvgName(imported, out _),
                "An older imported SVG snapshot without name metadata was rejected.");
            scene.RestoreSnapshot(snapshot);

            var emptyDrawingObject = VectorProject.CreateEmpty().DrawingObjects[0];
            AssertTimeline(
                MainForm.ShouldRenameEmptyDrawingObjectForSvgImport(emptyDrawingObject),
                "A completely empty drawing object was not eligible for SVG import naming.");
            emptyDrawingObject.Scene.AddObject(
                0,
                PointF.Empty,
                new SizeF(20, 20),
                0,
                0,
                Color.Black,
                3,
                ShapeKind.Rectangle);
            AssertTimeline(
                !MainForm.ShouldRenameEmptyDrawingObjectForSvgImport(emptyDrawingObject),
                "A populated drawing object remained eligible for SVG import naming.");

            var project = VectorProject.CreateEmpty();
            var drawingObject = project.DrawingObjects[0];
            drawingObject.Scene.CreateEmpty();
            drawingObject.Scene.AddImportedSvgObject(
                0,
                new PointF(20, -10),
                new SizeF(120, 80),
                0.2f,
                loaded.Source,
                "Composed Logo");
            AssertTimeline(
                project.TryAddSceneInstance(project.Scenes[0].Id, drawingObject.Id, PointF.Empty, 0, out var instance)
                && instance is not null,
                "Imported SVG composition setup rejected a valid instance.");
            var instanceState = instance!.EvaluateState(0);
            instance.SetStateAtFrame(0, instanceState with
            {
                ScaleX = -1.2f,
                ScaleY = 0.8f,
                SkewX = 24
            });
            var compositionScene = new VectorScene();
            var composition = SceneCompositionBuilder.Build(
                compositionScene,
                project.Scenes[0],
                project.DrawingObjects,
                0);
            var composedImported = Enumerable.Range(0, compositionScene.ObjectCount)
                .Single(index => compositionScene.ShapeKind[index] == ShapeKind.ImportedSvg);
            AssertTimeline(
                compositionScene.TryGetImportedSvgSource(composedImported, out var composedSource)
                && compositionScene.TryGetImportedSvgName(composedImported, out var composedName)
                && composedName == "Composed Logo",
                "Imported SVG composition lost its transformed payload.");
            var transformedRaster = ImportedSvgRasterizer.Rasterize(composedSource, 240, 160);
            AssertTimeline(
                composition.ObjectOwners.Count == 1
                && composedSource != loaded.Source
                && composedSource.Contains("matrix(", StringComparison.Ordinal)
                && transformedRaster.Pixels
                    .Where((_, offset) => offset % 4 == 3)
                    .Any(alpha => alpha > 0),
                "Imported SVG composition did not preserve a reflected skew transform as visible content.");

            var tint = Color.FromArgb(255, 128, 192, 224);
            instance.SetStateAtFrame(0, instance.EvaluateState(0) with
            {
                Alpha = 0.5f,
                TintArgb = tint.ToArgb()
            });
            var appearanceScene = new VectorScene();
            SceneCompositionBuilder.Build(
                appearanceScene,
                project.Scenes[0],
                project.DrawingObjects,
                0);
            var appearanceImported = Enumerable.Range(0, appearanceScene.ObjectCount)
                .Single(index => appearanceScene.ShapeKind[index] == ShapeKind.ImportedSvg);
            AssertTimeline(
                appearanceScene.TryGetImportedSvgSource(appearanceImported, out var appearanceSource),
                "Imported SVG appearance composition lost its wrapped payload.");
            var appearanceRaster = ImportedSvgRasterizer.Rasterize(appearanceSource, 240, 160);
            var comparisonPixel = -1;
            for (var pixel = 0; pixel < transformedRaster.PixelWidth * transformedRaster.PixelHeight; pixel++)
            {
                if (transformedRaster.Pixels[pixel * 4 + 3] < 240) continue;
                comparisonPixel = pixel;
                break;
            }

            var appearanceMatches = comparisonPixel >= 0
                && appearanceRaster.PixelWidth == transformedRaster.PixelWidth
                && appearanceRaster.PixelHeight == transformedRaster.PixelHeight;
            var actualAppearance = new byte[4];
            var expectedAppearance = new int[4];
            if (appearanceMatches)
            {
                var offset = comparisonPixel * 4;
                for (var channel = 0; channel < 4; channel++) actualAppearance[channel] = appearanceRaster.Pixels[offset + channel];
                expectedAppearance[0] = (transformedRaster.Pixels[offset] * tint.B + 127) / 255;
                expectedAppearance[1] = (transformedRaster.Pixels[offset + 1] * tint.G + 127) / 255;
                expectedAppearance[2] = (transformedRaster.Pixels[offset + 2] * tint.R + 127) / 255;
                expectedAppearance[3] = transformedRaster.Pixels[offset + 3];
                appearanceMatches = Math.Abs(actualAppearance[3] - expectedAppearance[3]) <= 2
                    && Math.Abs(actualAppearance[0] - expectedAppearance[0]) <= 3
                    && Math.Abs(actualAppearance[1] - expectedAppearance[1]) <= 3
                    && Math.Abs(actualAppearance[2] - expectedAppearance[2]) <= 3;
            }
            var expectedObjectArgb = ApplyInstanceAppearanceForRegression(
                Color.FromArgb(128, 128, 128).ToArgb(),
                1f,
                tint.ToArgb());
            var appearanceLayer = appearanceScene.GetLayerParentIndex(appearanceScene.ObjectLayer[appearanceImported]);
            AssertTimeline(
                appearanceMatches
                && appearanceScene.Argb[appearanceImported] == expectedObjectArgb
                && appearanceLayer >= 0
                && appearanceScene.GetLayerKind(appearanceLayer) == DrawingLayerKind.Folder
                && appearanceScene.LayerBlendModes[appearanceLayer] == LayerBlendMode.Isolate
                && appearanceScene.LayerOpacity[appearanceLayer] == 0.5f
                && appearanceScene.LayerOpacity[appearanceScene.ObjectLayer[appearanceImported]] == 1f,
                "Imported SVG composition did not apply instance Alpha and multiply tint to its rendered appearance: "
                + $"pixel={comparisonPixel}, actualBGRA=[{string.Join(',', actualAppearance)}], "
                + $"expectedBGRA=[{string.Join(',', expectedAppearance)}], "
                + $"object=0x{appearanceScene.Argb[appearanceImported]:X8}, expectedObject=0x{expectedObjectArgb:X8}.");

            var dtdPath = Path.Combine(temporaryRoot, "dtd.svg");
            File.WriteAllText(
                dtdPath,
                "<!DOCTYPE svg [<!ENTITY xxe SYSTEM 'file:///does-not-exist'>]><svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><text>&xxe;</text></svg>");
            var dtdRejected = false;
            try
            {
                _ = ImportedSvgRasterizer.Load(dtdPath);
            }
            catch (InvalidDataException)
            {
                dtdRejected = true;
            }

            var malformedPath = Path.Combine(temporaryRoot, "malformed.svg");
            File.WriteAllText(malformedPath, "<svg xmlns='http://www.w3.org/2000/svg'><path>");
            var malformedRejected = false;
            try
            {
                _ = ImportedSvgRasterizer.Load(malformedPath);
            }
            catch (InvalidDataException)
            {
                malformedRejected = true;
            }

            AssertTimeline(
                dtdRejected && malformedRejected,
                "Imported SVG validation accepted DTD or malformed XML content.");
            RunImportedSvgConcurrencyRegression(source);
            Console.WriteLine("imported_svg_file_drop_regression=ok");
            Console.WriteLine("imported_svg_zoom_alignment_regression=ok");
            Console.WriteLine("imported_svg_target_size_regression=ok");
            Console.WriteLine("imported_svg_rasterizer_regression=ok");
        }
        finally
        {
            ImportedSvgRasterizer.ClearCache();
            if (Directory.Exists(temporaryRoot)) Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    private static void RunImportedSvgLocalReferenceRegression()
    {
        const string source = """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"
                 width="100" height="80" viewBox="0 0 100 80">
              <defs>
                <g id="body">
                  <path fill="#1a1b28" fill-rule="evenodd"
                        d="M0 0 Q5 -2 10 0 L10 10 H0 Z M3 3 H7 V7 H3 Z"/>
                  <path fill="none" stroke="#000000" stroke-width="2" d="M0 12 H10"/>
                </g>
                <g id="nested"><use xlink:href="#body" x="2" y="3" transform="scale(2)"/></g>
                <path id="inherited" fill-opacity="0.5" d="M0 0 H10 V10 H0 Z"/>
                <rect id="unused" width="100" height="80" fill="#ff0000"/>
              </defs>
              <g transform="translate(10 20)"><use xlink:href="#nested"/></g>
              <use href="#body" x="50"/>
              <use href="#inherited" x="70" fill="#228844" opacity="0.5"/>
            </svg>
            """;
        var extracted = ImportedSvgBreakApart.Extract(source);
        var fills = extracted.Parts.OfType<ImportedSvgBreakFill>().ToArray();
        var firstBounds = RectangleF.FromLTRB(
            fills[0].Contours.SelectMany(contour => contour).Min(point => point.X),
            fills[0].Contours.SelectMany(contour => contour).Min(point => point.Y),
            fills[0].Contours.SelectMany(contour => contour).Max(point => point.X),
            fills[0].Contours.SelectMany(contour => contour).Max(point => point.Y));
        AssertTimeline(
            extracted.Approximations == ImportedSvgBreakApproximation.FlattenedGroupOpacity
            && fills.Length == 3
            && extracted.Parts.OfType<ImportedSvgBreakStroke>().Count() == 2
            && fills[0].Contours.Length == 2
            && Math.Abs(firstBounds.Left - 14f) < 0.01f
            && Math.Abs(firstBounds.Right - 34f) < 0.01f
            && Math.Abs(firstBounds.Top - 24f) < 0.1f
            && Math.Abs(firstBounds.Bottom - 46f) < 0.01f
            && fills[1].Contours.SelectMany(contour => contour).Min(point => point.X) == 50f
            && extracted.Parts.Select(part => part.Paint.Color.ToArgb()).SequenceEqual(
            [
                Color.FromArgb(255, 26, 27, 40).ToArgb(), Color.Black.ToArgb(),
                Color.FromArgb(255, 26, 27, 40).ToArgb(), Color.Black.ToArgb(),
                Color.FromArgb(64, 34, 136, 68).ToArgb()
            ]),
            "Local SVG references lost nested transforms, compound holes, inherited paint, opacity or paint order.");

        var scene = new VectorScene();
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(2_500, 2_000), source, "Animate artwork");
        var before = scene.CreateSnapshot();
        var result = scene.BreakApartImportedSvgObjects([0]);
        AssertTimeline(
            result.ProducedObjects.Length == 5
            && result.Approximations == ImportedSvgBreakApproximation.FlattenedGroupOpacity
            && result.ProducedObjects.Count(index => scene.HasFill(index)) == 3
            && result.ProducedObjects.Count(index => scene.HasStroke(index)) == 2,
            "Animate-style defs/use artwork did not materialize editable local paths.");
        scene.RestoreSnapshot(before);
        AssertTimeline(scene.ObjectCount == 1 && scene.TryGetImportedSvgSource(0, out var restored) && restored == source,
            "Local-reference SVG break-apart did not restore the intact source on undo.");

        const string visibleReferenceSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="40" height="20">
              <defs><rect id="shape" width="5" height="5" fill="#228844"/></defs>
              <use id="placed" href="#shape" x="2"/>
              <use href="#placed" x="10"/>
              <use href="#placed" x="20"/>
            </svg>
            """;
        var repeated = ImportedSvgBreakApart.Extract(visibleReferenceSource);
        AssertTimeline(repeated.Parts.Length == 3
            && repeated.Approximations == ImportedSvgBreakApproximation.None
            && repeated.Parts.OfType<ImportedSvgBreakFill>()
                .Select(part => part.Contours.SelectMany(contour => contour).Min(point => point.X))
                .SequenceEqual([2f, 12f, 22f]),
            "A reference to an already placed SVG use duplicated or changed its source geometry.");

        const string cyclicSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="20" height="20">
              <defs><g id="a"><use href="#b"/></g><g id="b"><use href="#a"/></g></defs>
              <use href="#a"/>
            </svg>
            """;
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(500, 500), cyclicSource);
        var rejectedCycle = false;
        try { scene.BreakApartImportedSvgObjects([0]); }
        catch (InvalidDataException) { rejectedCycle = true; }
        AssertTimeline(rejectedCycle && scene.ObjectCount == 1 && scene.LayerCount == 1
            && scene.TryGetImportedSvgSource(0, out restored) && restored == cyclicSource,
            "Cyclic SVG references did not fail safely while preserving the original object.");

        var explosiveSource = new System.Text.StringBuilder(
            "<svg xmlns='http://www.w3.org/2000/svg' width='20' height='20'><defs><rect id='r0' width='5' height='5'/>");
        for (var level = 1; level <= 17; level++)
        {
            explosiveSource.Append($"<g id='r{level}'><use href='#r{level - 1}'/><use href='#r{level - 1}'/></g>");
        }
        explosiveSource.Append("</defs><use href='#r17'/></svg>");
        var rejectedExpansion = false;
        try { ImportedSvgBreakApart.Extract(explosiveSource.ToString()); }
        catch (InvalidDataException) { rejectedExpansion = true; }
        AssertTimeline(rejectedExpansion, "SVG use expansion did not enforce its bounded geometry budget.");
    }

    private static void RunImportedSvgPathSelectionRegression()
    {
        const string source = """
            <svg xmlns="http://www.w3.org/2000/svg" width="220" height="180" viewBox="0 0 220 180">
              <path fill="#2f3445" fill-rule="evenodd"
                    d="M10 170 L110 10 L210 170 Z M85 110 L110 70 L135 110 Z"/>
            </svg>
            """;
        var scene = new VectorScene();
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(5_500, 4_500), source);
        var path = scene.BreakApartImportedSvgObjects([0]).ProducedObjects.Single();
        using var stage = new StageControl(scene) { Size = new Size(400, 300) };
        var drawGdiSelection = RequireMethod(typeof(StageControl), "DrawSelection", [typeof(Graphics)]);
        var drawD2dSelection = RequireMethod(typeof(Direct2DStageRenderer), "DrawSelection", [typeof(StageControl)]);
        var fillHit = scene.HitTestElement(new PointF(-1_625, 1_375), 0, toleranceWorld: 0);
        AssertTimeline(fillHit.IsValid && fillHit.Key.Kind == DrawingElementKind.Fill,
            "The imported SVG selection fixture did not expose its native fill.");

        foreach (var direct2d in new[] { false, true })
        foreach (var selectFillPart in new[] { false, true })
        {
            var label = $"{(direct2d ? "Direct2D" : "GDI")} {(selectFillPart ? "fill-part" : "whole-object")}";
            stage.SetSelection([path], path);
            if (selectFillPart) stage.SetSelectedElement(fillHit);
            RequireField(typeof(StageControl), "_selectionHighlightPhase").SetValue(stage, 0f);
            using var bitmap = new Bitmap(stage.Width, stage.Height);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Black);
                DrawOverlay(stage, bitmap, graphics, direct2d);
            }
            if (selectFillPart)
            {
                AssertCyan(new PointF(0, 2_000), "outer contour");
                AssertCyan(new PointF(0, 500), "hole contour");
            }
            else
            {
                // Whole-object selection of an editable path follows its authored contours, exactly
                // like the fill-part case and like the Direct2D renderer, instead of boxing it.
                AssertCyan(new PointF(0, 2_000), "whole-object outer contour");
                AssertCyan(new PointF(1_250, 0), "whole-object outer contour");
                AssertCyan(new PointF(0, 500), "whole-object hole contour");
            }
            AssertNativeOverlayParity(stage, bitmap, direct2d);
            var fillInterior = SampleBitmap(bitmap, stage.WorldToScreen(-1_625, 1_375));
            AssertTimeline(fillInterior.ToArgb() == Color.Black.ToArgb(),
                $"SVG Path {label} selection changed the fill instead of drawing an overlay.");

            void AssertCyan(PointF world, string contourLabel)
            {
                var screen = Point.Round(stage.WorldToScreen(world.X, world.Y));
                var cyan = false;
                for (var y = screen.Y - 3; y <= screen.Y + 3; y++)
                for (var x = screen.X - 3; x <= screen.X + 3; x++)
                {
                    var color = bitmap.GetPixel(x, y);
                    cyan |= color.G > 100 && color.B > 100 && color.R < color.G;
                }
                AssertTimeline(cyan, $"SVG Path {label} did not use native fill UI for {contourLabel} "
                    + $"(screen={screen}, bounds={scene.GetObjectWorldBounds(path)}, shape={scene.ShapeKind[path]}, "
                    + $"centerPixel={bitmap.GetPixel(screen.X, screen.Y).ToArgb():X8}, active={scene.IsObjectActive(path, stage.Frame)}).");
            }
        }

        // Selection must use the native stroke UI at every zoom without mutating
        // the imported centerline, width or material.
        const string thinStrokeSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="220" height="180" viewBox="0 0 220 180">
              <path fill="none" stroke="#101820" stroke-width="0.4" d="M60 90 H160"/>
            </svg>
            """;
        var strokeScene = new VectorScene();
        strokeScene.CreateEmpty();
        strokeScene.AddImportedSvgObject(0, PointF.Empty, new SizeF(5_500, 4_500), thinStrokeSource);
        var strokePath = strokeScene.BreakApartImportedSvgObjects([0], createDrawingLayers: false).ProducedObjects.Single();
        AssertTimeline(strokeScene.TryGetFreehandBezierWorldNodes(strokePath, out var originalNodes)
            && originalNodes.Length == 2 && Math.Abs(strokeScene.Stroke[strokePath] - 10f) < 0.01f
            && !strokeScene.HasFill(strokePath),
            "The thin SVG stroke did not retain its centerline and 0.4 px = 10 vu width.");
        var originalBounds = strokeScene.GetObjectWorldBounds(strokePath);
        var originalColor = strokeScene.Argb[strokePath];
        var originalStroke = strokeScene.Stroke[strokePath];
        var strokeFillHit = strokeScene.HitTestElement(PointF.Empty, 0, toleranceWorld: 0);
        AssertTimeline(strokeFillHit.IsValid && strokeFillHit.Key.Kind == DrawingElementKind.Stroke,
            "The thin SVG stroke-outline fixture did not expose an editable filled region.");
        using var strokeStage = new StageControl(strokeScene) { Size = new Size(400, 300) };
        foreach (var worldWidth in new[] { 4_000f, 8_000f, 16_000f })
        foreach (var direct2d in new[] { false, true })
        foreach (var selectFillPart in new[] { false, true })
        {
            strokeStage.SetVisibleWorldWidth(worldWidth);
            strokeStage.SetSelection([strokePath], strokePath);
            if (selectFillPart) strokeStage.SetSelectedElement(strokeFillHit);
            RequireField(typeof(StageControl), "_selectionHighlightPhase").SetValue(strokeStage, 0f);
            using var bitmap = new Bitmap(strokeStage.Width, strokeStage.Height);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Black);
                DrawOverlay(strokeStage, bitmap, graphics, direct2d);
            }
            var center = Point.Round(strokeStage.WorldToScreen(0, 0));
            var footprint = 0;
            for (var y = center.Y - 20; y <= center.Y + 20; y++)
            {
                if (bitmap.GetPixel(center.X, y).ToArgb() != Color.Black.ToArgb()) footprint++;
            }
            AssertTimeline(footprint > 0, "SVG stroke selection did not draw the native stroke overlay.");
            AssertNativeOverlayParity(strokeStage, bitmap, direct2d);
            AssertTimeline(strokeScene.TryGetFreehandBezierWorldNodes(strokePath, out var selectedNodes)
                && originalNodes.SequenceEqual(selectedNodes)
                && strokeScene.GetObjectWorldBounds(strokePath) == originalBounds
                && strokeScene.Argb[strokePath] == originalColor
                && strokeScene.Stroke[strokePath] == originalStroke,
                "SVG selection changed the stroke-outline geometry or material.");
        }
        scene.AddImportedSvgObject(0, new PointF(3500, 0), new SizeF(1000, 800), thinStrokeSource);
        var importedStroke = scene.BreakApartImportedSvgObjects([scene.ObjectCount - 1]).ProducedObjects.Single();
        var importedStrokeHit = scene.HitTestElement(new PointF(3500, 0), 0, toleranceWorld: 0);
        AssertTimeline(importedStrokeHit.IsValid && importedStrokeHit.Key.ObjectIndex == importedStroke,
            "SVG multi-selection fixture lost its editable stroke.");
        stage.SetVisibleWorldWidth(12000);
        foreach (var direct2d in new[] { false, true })
        foreach (var selectParts in new[] { false, true })
        {
            stage.SetSelection([path, importedStroke], importedStroke);
            if (selectParts) stage.SetSelectedElements([fillHit, importedStrokeHit], importedStrokeHit);
            RequireField(typeof(StageControl), "_selectionHighlightPhase").SetValue(stage, 0f);
            using var bitmap = new Bitmap(stage.Width, stage.Height);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Black);
                DrawOverlay(stage, bitmap, graphics, direct2d);
            }
            AssertNativeOverlayParity(stage, bitmap, direct2d);
        }
        Console.WriteLine("imported_svg_path_selection=ok,gdi=ok,direct2d=ok,native_ui_parity=ok,multi_selection=ok,whole_object=ok,fill_part=ok,holes=ok,stroke_part=ok,zoom=ok,selection_nonmutating=ok");

        void AssertNativeOverlayParity(StageControl importedStage, Bitmap importedBitmap, bool direct2d)
        {
            var nativeScene = new VectorScene();
            var snapshot = importedStage.Scene.CreateSnapshot();
            // Identical native geometry without any SVG paint metadata must produce
            // identical selection pixels; source provenance cannot select a UI style.
            snapshot.SvgStrokeStyles.Clear();
            nativeScene.RestoreSnapshot(snapshot);
            using var nativeStage = new StageControl(nativeScene) { Size = importedStage.Size };
            nativeStage.SetVisibleWorldWidth(importedStage.ScreenLengthToWorld(importedStage.Width));
            nativeStage.SetSelection(importedStage.SelectedObjects, importedStage.SelectedObject);
            nativeStage.SetSelectedElements(importedStage.SelectedElements, importedStage.SelectedElement);
            RequireField(typeof(StageControl), "_selectionHighlightPhase").SetValue(nativeStage, 0f);
            using var nativeBitmap = new Bitmap(nativeStage.Width, nativeStage.Height);
            using (var graphics = Graphics.FromImage(nativeBitmap))
            {
                graphics.Clear(Color.Black);
                DrawOverlay(nativeStage, nativeBitmap, graphics, direct2d);
            }
            for (var y = 0; y < nativeBitmap.Height; y++)
            for (var x = 0; x < nativeBitmap.Width; x++)
                AssertTimeline(nativeBitmap.GetPixel(x, y) == importedBitmap.GetPixel(x, y),
                    $"Imported/native selection UI differs at ({x},{y}), Direct2D={direct2d}.");
        }

        void DrawOverlay(StageControl selectedStage, Bitmap bitmap, Graphics graphics, bool direct2d)
        {
            if (!direct2d)
            {
                drawGdiSelection.Invoke(selectedStage, [graphics]);
                return;
            }
            // A DC target exercises the actual Direct2D overlay without requiring
            // foreground desktop ownership or capturing another application's pixels.
            using var renderer = new Direct2DStageRenderer();
            var factory = Vortice.Direct2D1.D2D1.D2D1CreateFactory<Vortice.Direct2D1.ID2D1Factory1>(
                Vortice.Direct2D1.FactoryType.SingleThreaded, Vortice.Direct2D1.DebugLevel.None);
            RequireField(typeof(Direct2DStageRenderer), "_factory").SetValue(renderer, factory);
            var target = factory.CreateDCRenderTarget(new Vortice.Direct2D1.RenderTargetProperties(
                Vortice.Direct2D1.RenderTargetType.Software,
                new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore),
                96, 96, Vortice.Direct2D1.RenderTargetUsage.None, Vortice.Direct2D1.FeatureLevel.Default));
            RequireField(typeof(Direct2DStageRenderer), "_target").SetValue(renderer, target);
            var hdc = graphics.GetHdc();
            try
            {
                target.BindDC(hdc, new Vortice.RawRect(0, 0, bitmap.Width, bitmap.Height));
                target.BeginDraw();
                drawD2dSelection.Invoke(renderer, [selectedStage]);
                target.EndDraw().CheckError();
            }
            finally { graphics.ReleaseHdc(hdc); }
        }
    }

    // Use the same object draw entry points as the stage, with a software DC
    // target so SVG paint validation does not need foreground desktop ownership.
    private static Bitmap RenderSvgNativePaintFixture(StageControl stage, bool direct2d)
    {
        var bitmap = new Bitmap(stage.Width, stage.Height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.White);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var renderer = new Direct2DStageRenderer();
        Vortice.Direct2D1.ID2D1DCRenderTarget? target = null;
        var hdc = IntPtr.Zero;
        try
        {
            if (direct2d)
            {
                var factory = Vortice.Direct2D1.D2D1.D2D1CreateFactory<Vortice.Direct2D1.ID2D1Factory1>(
                    Vortice.Direct2D1.FactoryType.SingleThreaded, Vortice.Direct2D1.DebugLevel.None);
                RequireField(typeof(Direct2DStageRenderer), "_factory").SetValue(renderer, factory);
                target = factory.CreateDCRenderTarget(new Vortice.Direct2D1.RenderTargetProperties(
                    Vortice.Direct2D1.RenderTargetType.Software,
                    new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore),
                    96, 96, Vortice.Direct2D1.RenderTargetUsage.None, Vortice.Direct2D1.FeatureLevel.Default));
                RequireField(typeof(Direct2DStageRenderer), "_target").SetValue(renderer, target);
                hdc = graphics.GetHdc();
                target.BindDC(hdc, new Vortice.RawRect(0, 0, bitmap.Width, bitmap.Height));
                target.BeginDraw();
            }
            var draw = direct2d
                ? RequireMethod(typeof(Direct2DStageRenderer), "DrawObject", [typeof(StageControl), typeof(int), typeof(SceneRenderPass)])
                : RequireMethod(typeof(StageControl), "DrawObject", [typeof(Graphics), typeof(int), typeof(SceneRenderPass)]);
            var scene = stage.Scene;
            for (var layer = scene.LayerCount - 1; layer >= 0; layer--)
            {
                var objects = Enumerable.Range(0, scene.ObjectCount)
                    .Where(index => scene.ObjectLayer[index] == layer)
                    .OrderBy(index => scene.ObjectOrder[index]).ToArray();
                foreach (var pass in new[] { SceneRenderPass.Fill, SceneRenderPass.Stroke })
                foreach (var index in objects)
                {
                    if (pass == SceneRenderPass.Fill && !SceneRenderOrder.HasFill(scene.ShapeKind[index])
                        || pass == SceneRenderPass.Stroke && !SceneRenderOrder.HasStroke(scene.ShapeKind[index], scene.Stroke[index])) continue;
                    if (direct2d) draw.Invoke(renderer, [stage, index, pass]);
                    else draw.Invoke(stage, [graphics, index, pass]);
                }
            }
            target?.EndDraw().CheckError();
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
        finally { if (hdc != IntPtr.Zero) graphics.ReleaseHdc(hdc); }
    }

    private static void RunSvgNativePaintRegression()
    {
        RunSvgNativeThinStrokeRegression();
        const string source = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">
              <path d="M20 20 H40" fill="none" stroke="black" stroke-width="4" stroke-linecap="butt"/>
              <path d="M60 20 H80" fill="none" stroke="black" stroke-width="4" stroke-linecap="square"/>
              <path d="M10 70 Q50 30 90 70" fill="none" stroke="black" stroke-width="4" stroke-linecap="round" stroke-linejoin="bevel"/>
            </svg>
            """;
        var scene = new VectorScene();
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(2500, 2500), source, "SVG stroke paint");
        var parts = scene.BreakApartImportedSvgObjects([0], true).ProducedObjects;
        using var stage = new StageControl(scene) { Size = new Size(400, 400), WorldGridOpacity = 0 };
        stage.SetVisibleWorldWidth(2500);
        AssertTimeline(parts.Length == 3, "SVG paint fixture lost a stroke.");
        var butt = parts.Single(index => scene.GetSvgStrokeStyle(index)?.Cap == SvgNativeCap.Butt);
        var square = parts.Single(index => scene.GetSvgStrokeStyle(index)?.Cap == SvgNativeCap.Square);
        var curved = parts.Single(index => scene.GetSvgStrokeStyle(index)?.Cap == SvgNativeCap.Round);
        scene.TryGetFreehandBezierWorldNodes(butt, out var buttNodes);
        scene.TryGetFreehandBezierWorldNodes(square, out var squareNodes);
        scene.TryGetFreehandBezierWorldNodes(curved, out var curveNodes);
        var curveStart = curveNodes[0];
        var curveEnd = curveNodes[1];
        var curveMid = new PointF(
            (curveStart.Anchor.X + 3 * curveStart.OutgoingControl.X + 3 * curveEnd.IncomingControl.X + curveEnd.Anchor.X) / 8,
            (curveStart.Anchor.Y + 3 * curveStart.OutgoingControl.Y + 3 * curveEnd.IncomingControl.Y + curveEnd.Anchor.Y) / 8);
        foreach (var direct2d in new[] { false, true })
        {
            using var bitmap = RenderSvgNativePaintFixture(stage, direct2d);
            var buttStart = Point.Round(stage.WorldToScreen(buttNodes[0].Anchor.X, buttNodes[0].Anchor.Y));
            var squareStart = Point.Round(stage.WorldToScreen(squareNodes[0].Anchor.X, squareNodes[0].Anchor.Y));
            var midpoint = Point.Round(stage.WorldToScreen(curveMid.X, curveMid.Y));
            AssertTimeline(bitmap.GetPixel(buttStart.X - 5, buttStart.Y).R > 220
                && bitmap.GetPixel(squareStart.X - 5, squareStart.Y).R < 40
                && bitmap.GetPixel(midpoint.X, midpoint.Y).R < 40
                && bitmap.GetPixel(midpoint.X, midpoint.Y + 14).R > 220,
                $"SVG {(direct2d ? "Direct2D" : "GDI")} paint did not retain butt/square caps or the quadratic curve centerline.");
        }
        Console.WriteLine("svg_native_paint=ok,gdi=ok,direct2d=ok,butt=ok,square=ok,quadratic=ok");
    }

    private static void RunSvgNativeThinStrokeRegression()
    {
        const string source = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">
              <path d="M20 50 H80" fill="none" stroke="black" stroke-width="0.125" stroke-linecap="butt"/>
            </svg>
            """;
        var scene = new VectorScene();
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(2500, 2500), source, "Thin stroke");
        var part = scene.BreakApartImportedSvgObjects([0], true).ProducedObjects.Single();
        using var stage = new StageControl(scene) { Size = new Size(400, 400), WorldGridOpacity = 0 };
        stage.SetVisibleWorldWidth(2500);
        foreach (var direct2d in new[] { false })
        {
            using var bitmap = RenderSvgNativePaintFixture(stage, direct2d);
            var coverage = 0d;
            for (var y = 0; y < bitmap.Height; y++)
                coverage += (255 - bitmap.GetPixel(200, y).R) / 255d;
            // GDI+ rasterizes a subpixel pen at this alignment into one pixel.
            // The former 1.5 px minimum covers more than one pixel.
            AssertTimeline(coverage > 0.25 && coverage <= 1.1,
                $"SVG {(direct2d ? "Direct2D" : "GDI")} thin stroke was enlarged to a native tool minimum: {coverage}.");
        }
        scene.Stroke[part] = 100;
        var bounds = scene.GetObjectWorldBounds(part);
        scene.SetObjectDistortions(part, [new DistortWarp(TransformOverlayFrame.FromBounds(bounds),
            DistortEnvelope.FromBounds(bounds).Transform(point => new PointF(point.X + 100, point.Y)))]);
        scene.TryGetFreehandBezierWorldNodes(part, out var nodes);
        using var distorted = RenderSvgNativePaintFixture(stage, false);
        var start = Point.Round(stage.WorldToScreen(nodes[0].Anchor.X + 100, nodes[0].Anchor.Y));
        AssertTimeline(distorted.GetPixel(start.X - 5, start.Y).R > 220
            && distorted.GetPixel(start.X + 5, start.Y).R < 40,
            "SVG GDI distorted stroke lost its butt cap.");
        Console.WriteLine("svg_native_thin_stroke=ok,gdi=ok,distorted_butt_cap=ok");
    }

    private static void RunSvgFillBoundaryEditingRegression()
    {
        const string source = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">
              <path fill="#cccccc" d="M10 10 Q50 0 90 10 L90 90 L10 90 Z"/>
              <path fill="none" stroke="black" stroke-width="8" d="M10 10 Q50 0 90 10"/>
              <path fill="black" fill-rule="evenodd" d="M7 7 H93 V93 H7 Z M13 13 H87 V87 H13 Z"/>
            </svg>
            """;
        var scene = new VectorScene();
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(2500, 2500), source, "Boundary editing");
        var parts = scene.BreakApartImportedSvgObjects([0], true).ProducedObjects;
        var fill = parts.Single(index => scene.Argb[index] == Color.FromArgb(204, 204, 204).ToArgb());
        var stroke = parts.Single(index => scene.GetSvgStrokeStyle(index) is not null);
        var original = scene.CreateSnapshot();
        var hiddenPieces = scene.GetExposedFillBezierSegmentPieces(fill, 0);
        var editablePieces = scene.GetExposedFillBezierSegmentPieces(fill, 0, includeCoincidentStrokes: true);
        AssertTimeline(editablePieces.Select(piece => piece.SourcePartIndex).Distinct().Count()
            == scene.GetPathBezierSegmentParts(fill).Length
            && hiddenPieces.Length < editablePieces.Length,
            "An explicitly selected SVG fill lost its closed boundary under the black outline.");
        // Stroke tolerance overlaps this visible fill point. The fill tool must
        // still edit the fill, while Select keeps the native stroke priority.
        var nearStroke = new PointF(0, -875);
        AssertTimeline(scene.HitTestFillElement(nearStroke, 0, 250).Key.ObjectIndex == fill,
            "SVG fill-tool hit testing was captured by the overlapping outline.");
        var links = scene.CaptureFillBoundaryLineLinks(stroke, 0);
        AssertTimeline(links.Any(link => link.FillObjectIndex == fill && link.StrokeSegmentIndex == 0),
            "SVG Bezier stroke was not linked to its fill boundary across paint layers.");
        scene.TryGetFreehandBezierWorldNodes(stroke, out var nodes);
        nodes[0] = nodes[0] with { OutgoingControl = new PointF(nodes[0].OutgoingControl.X, nodes[0].OutgoingControl.Y - 200) };
        nodes[1] = nodes[1] with { IncomingControl = new PointF(nodes[1].IncomingControl.X, nodes[1].IncomingControl.Y - 200) };
        AssertTimeline(scene.TrySetFreehandBezierWorldNodes(stroke, nodes)
            && scene.UpdateFillBoundaryLineLinks(links), "SVG stroke editing failed to update the linked fill.");
        var segment = scene.GetPathBezierSegmentParts(fill).Single(part => part.PartIndex == links.Single(link => link.FillObjectIndex == fill).BezierSegmentIndex);
        AssertTimeline(segment.Control1 == nodes[0].OutgoingControl && segment.Control2 == nodes[1].IncomingControl,
            "Linked SVG fill did not retain the edited exact stroke controls.");
        var reverseLinks = scene.CaptureFillBoundaryStrokeLinks(fill, segment.PartIndex, 0);
        var raisedControl1 = new PointF(segment.Control1.X, segment.Control1.Y - 100);
        AssertTimeline(reverseLinks.Any(link => link.LineObjectIndex == stroke)
            && scene.SetPathBezierSegment(fill, segment.PartIndex, segment.Start, raisedControl1, segment.Control2, segment.End)
            && scene.UpdateFillBoundaryStrokeLinks(reverseLinks, segment.Start, raisedControl1, segment.Control2, segment.End),
            "SVG fill-boundary editing failed to update the associated stroke.");
        scene.TryGetFreehandBezierWorldNodes(stroke, out var updated);
        AssertTimeline(updated[0].OutgoingControl == raisedControl1, "SVG stroke lost the fill-boundary control edit.");
        // A materialized short stroke may cover only part of a source cubic.
        // Editing it must leave the rest of the contour intact and every preview
        // must be relative to the same pointer-down geometry.
        scene.RestoreSnapshot(original);
        var top = scene.GetPathBezierSegmentParts(fill)[0];
        var partCurve = VectorScene.CubicSubcurve(top.Start, top.Control1, top.Control2, top.End, 0.25f, 0.75f);
        var partial = scene.AddCubicCurveSegment(scene.ObjectLayer[stroke], partCurve.Start,
            partCurve.Control1, partCurve.Control2, partCurve.End, 10, Color.Transparent, Color.Black, 6);
        scene.SetSvgStrokeStyle(partial, scene.GetSvgStrokeStyle(stroke)!.Value);
        scene.CompleteDeferredBuild();
        var partialLinks = scene.CaptureFillBoundaryLineLinks(partial, 0).Where(link => link.FillObjectIndex == fill).ToArray();
        AssertTimeline(partialLinks.Length == 1 && partialLinks[0].BoundaryStartT > 0.2f
            && partialLinks[0].BoundaryEndT < 0.8f,
            "A short imported stroke was not matched to its exact fill subcurve.");
        scene.TryGetPathBezierWorldContours(fill, out var beforePartial);
        scene.UpdateFillBoundaryLineLinks(partialLinks);
        scene.TryGetPathBezierWorldContours(fill, out var noMove);
        AssertTimeline(beforePartial.Zip(noMove).All(pair => pair.First.SequenceEqual(pair.Second)),
            "An unchanged imported stroke modified fill controls during link capture.");
        static PointF Offset(PointF value, float dx) => new(value.X + dx, value.Y);
        var applyMove = RequireMethod(typeof(VectorScene), "SetLineCurve");
        applyMove.Invoke(scene, [partial, Offset(partCurve.Start, 100), Offset(partCurve.Control1, 100),
            Offset(partCurve.Control2, 100), Offset(partCurve.End, 100)]);
        AssertTimeline(scene.UpdateFillBoundaryLineLinks(partialLinks), "Partial imported stroke move did not update its fill.");
        scene.TryGetPathBezierWorldContours(fill, out var once);
        scene.UpdateFillBoundaryLineLinks(partialLinks);
        scene.TryGetPathBezierWorldContours(fill, out var twice);
        AssertTimeline(once.Zip(twice).All(pair => pair.First.SequenceEqual(pair.Second))
            && once[0][0].Anchor == beforePartial[0][0].Anchor
            && once[0][3].Anchor == beforePartial[0][1].Anchor,
            "Partial stroke translation accumulated or moved the full boundary endpoints.");
        applyMove.Invoke(scene, [partial, partCurve.Start, partCurve.Control1, partCurve.Control2, partCurve.End]);
        scene.UpdateFillBoundaryLineLinks(partialLinks);
        scene.TryGetPathBezierWorldContours(fill, out var returned);
        AssertTimeline(beforePartial.Zip(returned).All(pair => pair.First.SequenceEqual(pair.Second)),
            "Returning a partial stroke did not restore its exact original fill.");
        AssertTimeline(scene.SplitLineAt(partial, 0.5f, out var split)
            && scene.GetSvgStrokeStyle(split.SecondObjectIndex) is not null,
            "Splitting an imported line lost its SVG boundary-link provenance.");
        var splitLinks = scene.CaptureFillBoundaryLineLinks(split.FirstObjectIndex, 0)
            .Concat(scene.CaptureFillBoundaryLineLinks(split.SecondObjectIndex, 0))
            .Where(link => link.FillObjectIndex == fill).ToArray();
        AssertTimeline(splitLinks.Length == 2, "Split imported stroke halves lost their fill subcurve links.");
        scene.TryGetLineCubic(split.FirstObjectIndex, out var a, out var b, out var c, out var d);
        applyMove.Invoke(scene, [split.FirstObjectIndex, a, b, Offset(c, 40), Offset(d, 40)]);
        scene.TryGetLineCubic(split.SecondObjectIndex, out a, out b, out c, out d);
        applyMove.Invoke(scene, [split.SecondObjectIndex, Offset(a, 40), Offset(b, 40), c, d]);
        AssertTimeline(scene.UpdateFillBoundaryLineLinks(splitLinks), "Moving a split anchor did not update its fill.");
        scene.TryGetPathBezierWorldContours(fill, out var splitMoved);
        AssertTimeline(splitMoved[0][0].Anchor == beforePartial[0][0].Anchor
            && splitMoved[0][4].Anchor == beforePartial[0][1].Anchor,
            "Moving a split anchor replaced the entire imported fill edge.");
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var editorScene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        editorScene.RestoreSnapshot(original);
        stage.Size = new Size(640, 640);
        stage.CreateControl();
        stage.SetVisibleWorldWidth(3000);
        var activate = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        activate.Invoke(form, [ToolMode.Select]);
        RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]).Invoke(form, [fill, false]);
        AssertTimeline(stage.FillEdgeBezierOverlayTargetObject == fill
            && stage.FillEdgeBezierOverlaySegments.Count == editablePieces.Length,
            "The editor still displayed only the exposed half of the selected SVG fill boundary.");
        using (var bitmap = new Bitmap(stage.Width, stage.Height))
        {
            using var graphics = Graphics.FromImage(bitmap);
            RequireMethod(typeof(StageControl), "DrawGdi", [typeof(Graphics)]).Invoke(stage, [graphics]);
            var output = Path.Combine(Environment.CurrentDirectory, "artifacts", "validation", "svg-fill-boundary.png");
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            bitmap.Save(output, System.Drawing.Imaging.ImageFormat.Png);
        }
        var hit = new DrawingElementHit(new DrawingElementKey(stroke, DrawingElementKind.Stroke, 0), 0, 0, 1)
            { BezierSegmentIndex = 0 };
        RequireMethod(typeof(MainForm), "SetSelection", [typeof(DrawingElementHit), typeof(bool)]).Invoke(form, [hit, false]);
        editorScene.TryGetFreehandBezierWorldNodes(stroke, out var editorNodes);
        var press = editorNodes[0].OutgoingControl;
        RequireField(typeof(MainForm), "_activeHandle").SetValue(form, EditHandleKind.BezierControl);
        RequireField(typeof(MainForm), "_startWorld").SetValue(form, press);
        RequireMethod(typeof(MainForm), "CaptureEditStart").Invoke(form, [stroke]);
        ((DrawSettings)RequireField(typeof(MainForm), "_drawSettings").GetValue(form)!).SnapEnabled = false;
        var move = RequireMethod(typeof(MainForm), "MoveSelectedFromPointer");
        move.Invoke(form, [new PointF(press.X, press.Y - 100), true, false]);
        var editorCurve = editorScene.GetPathBezierSegmentParts(fill)[0];
        editorScene.TryGetFreehandBezierWorldNodes(stroke, out var changedNodes);
        AssertTimeline(editorCurve.Control1 == changedNodes[0].OutgoingControl,
            "The actual editor Bezier handle drag failed to synchronize imported fill geometry.");
        move.Invoke(form, [press, true, false]);
        editorScene.TryGetPathBezierWorldContours(fill, out var editorReturned);
        AssertTimeline(editorReturned[0].SequenceEqual(beforePartial[0]),
            "Returning the actual editor Bezier handle did not restore the imported fill.");
        RequireMethod(typeof(MainForm), "FinishPointerInteraction").Invoke(form, null);
        editorScene.RestoreSnapshot(original);
        var editorPartial = editorScene.AddCubicCurveSegment(editorScene.ObjectLayer[stroke], partCurve.Start,
            partCurve.Control1, partCurve.Control2, partCurve.End, 10, Color.Transparent, Color.Black, 6);
        editorScene.SetSvgStrokeStyle(editorPartial, editorScene.GetSvgStrokeStyle(stroke)!.Value);
        editorScene.CompleteDeferredBuild();
        var partialArcFixture = editorScene.CreateSnapshot();
        var setObject = RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]);
        setObject.Invoke(form, [editorPartial, false]);
        RequireField(typeof(MainForm), "_activeHandle").SetValue(form, EditHandleKind.None);
        RequireField(typeof(MainForm), "_startWorld").SetValue(form, PointF.Empty);
        RequireMethod(typeof(MainForm), "CaptureEditStart").Invoke(form, [editorPartial]);
        AssertTimeline(editorScene.TryGetLineCubic(editorPartial, out var partialStart, out _, out _, out var partialEnd),
            "The partial imported stroke lost its cubic geometry before translation.");
        move.Invoke(form, [new PointF(100, 0), true, false]);
        editorScene.TryGetPathBezierWorldContours(fill, out var movedFill);
        AssertTimeline(movedFill[0].SequenceEqual(beforePartial[0])
            && editorScene.TryGetLineCubic(editorPartial, out var movedStart, out _, out _, out var movedEnd)
            && movedStart == Offset(partialStart, 100) && movedEnd == Offset(partialEnd, 100),
            "Moving an independent partial imported stroke changed its coincident fill or lost the stroke translation.");
        move.Invoke(form, [PointF.Empty, true, false]);
        editorScene.TryGetPathBezierWorldContours(fill, out var unmovedFill);
        AssertTimeline(unmovedFill[0].SequenceEqual(beforePartial[0]),
            "Returning the editor stroke translation did not restore the fill.");
        RequireMethod(typeof(MainForm), "FinishPointerInteraction").Invoke(form, null);
        var arcWorld = new PointF((partCurve.Start.X + partCurve.End.X) / 2,
            (partCurve.Start.Y + 3 * partCurve.Control1.Y + 3 * partCurve.Control2.Y + partCurve.End.Y) / 8);
        // The preceding edit now commits topology and can compact/split strokes.
        // Start this independent arc-drag check from its original fixture instead
        // of reusing object indices from before that topology transaction.
        editorScene.RestoreSnapshot(partialArcFixture);
        setObject.Invoke(form, [editorPartial, false]);
        var arcScreen = Point.Round(stage.WorldToScreen(arcWorld.X, arcWorld.Y));
        arcWorld = stage.ScreenToWorld(arcScreen);
        RequireField(typeof(MainForm), "_startWorld").SetValue(form, arcWorld);
        AssertTimeline(RequireMethod(typeof(MainForm), "BeginArcDrag").Invoke(form, [arcWorld, editorPartial]) is true,
            "The editor could not begin an imported partial stroke arc drag.");
        var arcSession = RequireField(typeof(MainForm), "_arcDragSession").GetValue(form)!;
        arcSession.GetType().GetProperty("DragExceeded")!.SetValue(arcSession, true);
        var updateArc = RequireMethod(typeof(MainForm), "UpdateArcDrag");
        updateArc.Invoke(form, [new Point(arcScreen.X, arcScreen.Y - 20)]);
        editorScene.TryGetPathBezierWorldContours(fill, out var bentFill);
        AssertTimeline(bentFill[0][0].Anchor == beforePartial[0][0].Anchor
            && bentFill[0][3].Anchor == beforePartial[0][1].Anchor
            && !bentFill[0].SequenceEqual(beforePartial[0]),
            "The editor arc drag failed to bend only the corresponding imported fill subcurve.");
        updateArc.Invoke(form, [arcScreen]);
        editorScene.TryGetPathBezierWorldContours(fill, out var unbentFill);
        AssertTimeline(unbentFill[0].SequenceEqual(beforePartial[0]),
            "Returning the editor arc drag accumulated fill deformation.");
        RequireMethod(typeof(MainForm), "CancelArcDrag").Invoke(form, [true]);
        RequireMethod(typeof(MainForm), "FinishPointerInteraction").Invoke(form, null);
        editorScene.RestoreSnapshot(partialArcFixture);
        setObject.Invoke(form, [editorPartial, false]);
        activate.Invoke(form, [ToolMode.Fill]);
        stage.SetVisibleWorldWidth(16000);
        var screen = Point.Round(stage.WorldToScreen(nearStroke.X, nearStroke.Y));
        RequireMethod(typeof(MainForm), "UpdateFillHoverPreview").Invoke(form, [screen]);
        var preview = (PointF[][])RequireField(typeof(MainForm), "_fillHoverPreviewContours").GetValue(form)!;
        AssertTimeline(preview.Length > 0 && RequireMethod(typeof(MainForm), "PointInFillPreview", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, [PointF.Empty, preview]) is true,
            "The editor fill preview targeted the outline instead of the visible colored fill.");
        var color = (Color)RequireMethod(typeof(MainForm), "ActiveColor").Invoke(form, null)!;
        RequireMethod(typeof(MainForm), "StageMouseDown").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0)]);
        RequireMethod(typeof(MainForm), "StageMouseUp").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0)]);
        AssertTimeline(editorScene.Argb[fill] == color.ToArgb(),
            "The editor fill click did not recolor the visible imported fill.");
        Console.WriteLine("svg_fill_boundary_editing=ok,closed_overlay=ok,fill_hit=ok,stroke_to_fill=ok,fill_to_stroke=ok,editor_overlay=ok,editor_fill_preview=ok,editor_fill_click=ok,partial_curve_move=ok,split_anchor=ok,editor_bezier_drag=ok,editor_partial_move=ok,editor_arc_drag=ok");
    }

    private static void RunSvgVisibleSelectionRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        var lower = scene.AppendPathObjectContours(0,
            [[new PointF(0, 0), new PointF(100, 0), new PointF(100, 100), new PointF(0, 100)]],
            0, Color.Gray, Color.Transparent, 4);
        var upper = scene.AppendPathObjectContours(0,
            [[new PointF(-10, -10), new PointF(110, -10), new PointF(110, 110), new PointF(-10, 110)],
             [new PointF(20, 20), new PointF(80, 20), new PointF(80, 80), new PointF(20, 80)]],
            0, Color.Blue, Color.Transparent, 8);
        scene.RebuildGeometryIndex();
        var lowerSnapshot = scene.CreateSnapshot();
        AssertTimeline(!scene.IsSelectionPointExposed(lower, new PointF(5, 5), 0)
            && scene.IsSelectionPointExposed(lower, new PointF(50, 50), 0)
            && scene.GetVisiblePathSelectionPolylines(lower, 0).Length == 0
            && scene.GetExposedFillBezierSegmentPieces(lower, 0).Length == 0
            && scene.HitTest(new PointF(50, 50), 0, 0) == lower,
            "Opaque clothes did not suppress covered body paths, or compound holes hid visible content.");
        scene.SetLayerLocked(0, true);
        AssertTimeline(!scene.IsSelectionPointExposed(lower, new PointF(5, 5), 0),
            "Locking the clothes exposed covered body paths.");
        scene.SetLayerLocked(0, false);
        scene.Argb[upper] = Color.FromArgb(128, Color.Blue).ToArgb();
        AssertTimeline(scene.IsSelectionPointExposed(lower, new PointF(5, 5), 0)
            && scene.GetVisiblePathSelectionPolylines(lower, 0).Length > 0,
            "Transparent clothes incorrectly suppressed visible underlying paths.");
        scene.Argb[upper] = Color.Blue.ToArgb();
        AssertTimeline(scene.GetVisiblePathSelectionPolylines(lower, 0).Length == 0,
            "Restoring opaque paint reused the transparent selection outline.");
        scene.TransformObjects([upper], point => new PointF(point.X + 500, point.Y));
        AssertTimeline(scene.IsSelectionPointExposed(lower, new PointF(5, 5), 0),
            "Moved occluders left stale selection visibility.");
        scene.RestoreSnapshot(lowerSnapshot);
        var after = scene.CreateSnapshot();
        AssertTimeline(after.PathLocalContours[lower].SelectMany(contour => contour)
            .SequenceEqual(lowerSnapshot.PathLocalContours[lower].SelectMany(contour => contour)),
            "Visibility queries modified hidden source geometry.");
        var batchTargets = new List<int> { lower, upper };
        for (var index = 0; index < 6; index++)
        {
            batchTargets.Add(scene.AddObject(0, new PointF(400 + index * 120, 0), new SizeF(40, 40),
                0, 0, Color.Teal, Color.Transparent, 4, ShapeKind.Rectangle));
        }
        scene.PrepareSelectionOutlineBatch(batchTargets, 0);
        AssertTimeline(scene.GetVisiblePathSelectionPolylines(lower, 0).Length == 0,
            "Prepared selection did not retain opaque occlusion.");
        scene.Argb[upper] = Color.FromArgb(128, Color.Blue).ToArgb();
        AssertTimeline(scene.IsSelectionPointExposed(lower, new PointF(5, 5), 0)
            && scene.GetVisiblePathSelectionPolylines(lower, 0).Length > 0,
            "Prepared selection retained stale opaque paint.");
        scene.Argb[upper] = Color.Blue.ToArgb();
        AssertTimeline(!scene.IsSelectionPointExposed(lower, new PointF(5, 5), 0)
            && scene.GetVisiblePathSelectionPolylines(lower, 0).Length == 0,
            "Prepared selection retained stale transparent paint.");
        Console.WriteLine("svg_visible_selection=ok,opaque=ok,holes=ok,transparent=ok,locked=ok,move=ok,nonmutating=ok,prepared_paint_changes=ok");
    }

    private static void RunMultiLayerSelectionRegression()
    {
        RunOutsideStageBitmapSelectionRegression();
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        stage.Size = new Size(960, 640);
        stage.CreateControl();
        stage.SetVisibleWorldWidth(1600);
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
        scene.CreateEmpty(layers: 2);
        var upper = scene.AddObject(0, new PointF(-250, 0), new SizeF(200, 200), 0, 0,
            Color.Teal, Color.Transparent, 4, ShapeKind.Rectangle);
        var lower = scene.AddObject(1, new PointF(250, 0), new SizeF(200, 200), 0, 0,
            Color.Coral, Color.Transparent, 4, ShapeKind.Rectangle);
        scene.CompleteDeferredBuild();
        scene.ActiveLayer = 0;
        var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");
        var clearSelection = RequireMethod(typeof(MainForm), "ClearSelection", [typeof(bool)]);

        void Click(PointF world)
        {
            var screen = Point.Round(stage.WorldToScreen(world.X, world.Y));
            mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0)]);
            mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0)]);
        }

        Click(new PointF(250, 0));
        AssertTimeline(stage.SelectedObjects.SequenceEqual([lower]) && scene.ActiveLayer == 1,
            "Clicking visible content on a non-active layer did not select it and focus its timeline layer.");
        clearSelection.Invoke(form, [false]);
        var start = Point.Round(stage.WorldToScreen(-450, -200));
        var end = Point.Round(stage.WorldToScreen(450, 200));
        mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0)]);
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0)]);
        mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0)]);
        AssertTimeline(stage.SelectedObjects.Order().SequenceEqual(new[] { upper, lower }.Order()),
            "Marquee selection omitted visible content from another layer.");

        clearSelection.Invoke(form, [false]);
        scene.TransformObjects([upper], point => new PointF(point.X + 500, point.Y));
        scene.Argb[upper] = Color.FromArgb(128, Color.Teal).ToArgb();
        scene.SetLayerLocked(0, true);
        AssertTimeline(scene.HitTest(new PointF(250, 0), 0, 0) == lower,
            "A locked translucent upper layer blocked hit testing of visible unlocked lower-layer content.");
        Click(new PointF(250, 0));
        AssertTimeline(stage.SelectedObjects.SequenceEqual([lower]) && scene.ActiveLayer == 1,
            "A locked upper layer blocked the actual Stage pointer selection of lower-layer content.");
        scene.Argb[upper] = Color.Teal.ToArgb();
        AssertTimeline(scene.HitTest(new PointF(250, 0), 0, 0) < 0,
            "Skipping locked hits exposed lower-layer content hidden by an opaque upper layer.");
        scene.SetLayerLocked(0, false);
        AssertTimeline(scene.HitTest(new PointF(250, 0), 0, 0) == upper,
            "Unlocked upper-layer content lost its normal hit priority.");
        Console.WriteLine("multi_layer_selection=ok,pointer=ok,marquee=ok,locked_fallback=ok,opaque_occlusion=ok");
    }

    private static void RunOutsideStageBitmapSelectionRegression()
    {
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        scene.CreateEmpty(layers: 2);
        var data = new BitmapObjectData { ImageAssetId = "outside-stage-image", PlacedSize = new SizeF(3000, 4000) };
        scene.AddBitmapObject(0, PointF.Empty, data);
        var right = scene.StageWidth * 0.5f + 6000;
        var bottom = scene.StageHeight * 0.5f + 6000;
        var centers = new[]
        {
            new PointF(right, 0), new PointF(-right, 0),
            new PointF(0, bottom), new PointF(0, -bottom),
            new PointF(right, bottom), new PointF(-right, -bottom),
            new PointF(scene.StageWidth * 0.5f, 0)
        };
        var objects = centers.Select(center => scene.AddBitmapObject(1, center, data)).ToArray();
        void CheckQueries(VectorScene target)
        {
            for (var index = 0; index < centers.Length; index++)
            {
                var center = centers[index];
                AssertTimeline(target.HitTest(center, 0, 0) == objects[index]
                    && target.HasSelectableObjectAt(center, 0, 0)
                    && target.QueryDrawingObjects(new RectangleF(center.X - 2000, center.Y - 2500, 4000, 5000), 0)
                        .SequenceEqual([objects[index]]),
                    $"Visible bitmap outside the Stage bounds was omitted from hit/marquee queries at {center}.");
            }
        }
        CheckQueries(scene);
        scene.RebuildGeometryIndex();
        CheckQueries(scene);
        var restored = new VectorScene();
        restored.RestoreSnapshot(scene.CreateSnapshot());
        CheckQueries(restored);
        stage.Size = new Size(960, 640);
        stage.CreateControl();
        stage.SetVisibleWorldWidth(scene.StageWidth * 3);
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
        scene.ActiveLayer = 0;
        var screen = Point.Round(stage.WorldToScreen(right, 0));
        RequireMethod(typeof(MainForm), "StageMouseDown").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0)]);
        RequireMethod(typeof(MainForm), "StageMouseUp").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0)]);
        AssertTimeline(stage.SelectedObjects.SequenceEqual([objects[0]]) && scene.ActiveLayer == 1,
            "The visible off-Stage bitmap on layer 0001 could not be selected by the Stage pointer.");
        RequireMethod(typeof(MainForm), "ClearSelection", [typeof(bool)]).Invoke(form, [false]);
        var start = Point.Round(stage.WorldToScreen(right - 2500, -3000));
        var end = Point.Round(stage.WorldToScreen(right + 2500, 3000));
        RequireMethod(typeof(MainForm), "StageMouseDown").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0)]);
        RequireMethod(typeof(MainForm), "StageMouseMove").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0)]);
        RequireMethod(typeof(MainForm), "StageMouseUp").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0)]);
        AssertTimeline(stage.SelectedObjects.SequenceEqual([objects[0]]),
            "The visible off-Stage bitmap could not be selected by a Stage marquee.");
        Console.WriteLine("outside_stage_bitmap_selection=ok,incremental=ok,rebuild=ok,snapshot=ok,pointer=ok,marquee=ok");
    }

    private static void RunSvgVariableWidthTopologyRegression()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">
              <path d="M10 50 L90 50" fill="none" stroke="#123456" stroke-width="0.1"/>
              <path d="M50 10 L50 90" fill="none" stroke="#654321" stroke-width="2"/>
            </svg>
            """;
        var scene = new VectorScene(); scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(2500, 2500), svg);
        var converted = scene.BreakApartImportedSvgObjects([0], createDrawingLayers: false);
        AssertTimeline(converted.Approximations == ImportedSvgBreakApproximation.None
            && converted.ProducedObjects.Length == 2
            && converted.ProducedObjects.All(index => !scene.HasFill(index)
                && scene.TryGetFreehandBezierWorldNodes(index, out var nodes) && nodes.Length == 2),
            "SVG strokes were raster traced or lost editable centerlines.");
        var parts = scene.MaterializeLineIntersections(converted.ProducedObjects, 0);
        AssertTimeline(parts.Success && scene.ObjectCount == 4
            && Enumerable.Range(0, scene.ObjectCount).Count(index => Math.Abs(scene.Stroke[index] - 2.5f) < 0.001f) == 2
            && Enumerable.Range(0, scene.ObjectCount).Count(index => Math.Abs(scene.Stroke[index] - 50f) < 0.001f) == 2
            && Enumerable.Range(0, scene.ObjectCount).All(index => !scene.HasFill(index)
                && scene.GetSvgStrokeStyle(index) is not null),
            "Different-width SVG strokes did not split at their centerline intersection while retaining width and style.");
        Console.WriteLine("svg_variable_width_topology=passed");
    }

    private static void RunImportedSvgBreakApartRegression()
    {
        RunSvgVariableWidthTopologyRegression();
        RunImportedSvgLocalReferenceRegression();
        RunSvgVisibleSelectionRegression();
        RunSvgFillBoundaryEditingRegression();
        RunSvgNativePaintRegression();
        RunImportedSvgPathSelectionRegression();
        const string source = """
            <svg xmlns="http://www.w3.org/2000/svg" width="120" height="80" viewBox="0 0 120 80">
              <path fill="#d93654" fill-rule="evenodd" d="M5 5 H115 V75 H5 Z M35 25 H85 V55 H35 Z"/>
              <path d="M10 65 C35 10 85 10 110 65" fill="none" stroke="#2474c6" stroke-width="4" stroke-linecap="round" stroke-linejoin="round"/>
            </svg>
            """;
        var scene = new VectorScene();
        scene.CreateEmpty();
        var breakLayerColor = Color.FromArgb(255, 42, 156, 124);
        scene.SetLayerColor(0, breakLayerColor);
        var imported = scene.AddImportedSvgObject(
            0,
            new PointF(80, 40),
            new SizeF(240, 160),
            0.2f,
            source,
            "Logo Sheet");
        var original = scene.CreateSnapshot();
        var result = scene.BreakApartImportedSvgObjects([imported]);
        if (result.ProducedObjects.Length != 2)
        {
            throw new InvalidOperationException(
                $"SVG Break Apart produced unexpected parts: {string.Join(',', result.ProducedObjects.Select(index => scene.ShapeKind[index]))}.");
        }
        var fill = result.ProducedObjects.Single(index => scene.Argb[index] == Color.FromArgb(unchecked((int)0xffd93654)).ToArgb());
        var strokeOutline = result.ProducedObjects.Single(index => scene.StrokeArgb[index] == Color.FromArgb(unchecked((int)0xff2474c6)).ToArgb());
        var basicResultLayers = result.ProducedObjects.Select(index => (int)scene.ObjectLayer[index]).Distinct().ToArray();
        AssertTimeline(
            result.ProducedObjects.Length == 2
            && result.Approximations == ImportedSvgBreakApproximation.None
            && scene.LayerCount == 3
            && basicResultLayers.Length == 1
            && scene.LayerNames[basicResultLayers[0]] == "SVG Layer 01"
            && scene.GetLayerKind(1) == DrawingLayerKind.Folder
            && scene.LayerNames[1] == "Logo Sheet"
            && scene.LayerParentIds[basicResultLayers[0]] == scene.LayerIds[1]
            && scene.GetLayerColor(basicResultLayers[0]).ToArgb() == breakLayerColor.ToArgb()
            && !Enumerable.Range(0, scene.ObjectCount).Any(index => scene.ShapeKind[index] == ShapeKind.ImportedSvg)
            && scene.TryGetPathWorldContours(fill, out var contours)
            && contours.Length == 2
            && scene.TryGetFreehandBezierWorldNodes(strokeOutline, out var strokeNodes)
            && strokeNodes.Length == 2
            && scene.Argb[fill] == Color.FromArgb(unchecked((int)0xffd93654)).ToArgb()
            && scene.StrokeArgb[strokeOutline] == Color.FromArgb(unchecked((int)0xff2474c6)).ToArgb()
            && scene.Stroke[fill] == 0
            && Math.Abs(scene.Stroke[strokeOutline] - 8f) < 0.01f
            && scene.ObjectSubOrder[fill] < scene.ObjectSubOrder[strokeOutline]
            && scene.ShapeKind[fill] == ShapeKind.Path
            && scene.ShapeKind[strokeOutline] == ShapeKind.Freeform
            && scene.FillAutoMergeProtected[fill],
            "SVG Break Apart did not preserve editable fill and native cubic stroke geometry.");

        var semantic = ImportedSvgBreakApart.Extract("""
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">
              <path fill="#ff0000" stroke="#000000" stroke-width="2" stroke-linecap="square" stroke-linejoin="bevel"
                    d="M10 10 Q30 50 50 10 L50 60 L10 60 M70 10 L90 10 L90 30"/>
            </svg>
            """);
        AssertTimeline(semantic.Parts.OfType<ImportedSvgBreakStroke>().Count() == 2
            && semantic.Parts.OfType<ImportedSvgBreakStroke>().All(part => !part.Closed
                && part.Style is { Cap: SvgNativeCap.Square, Join: SvgNativeJoin.Bevel })
            && semantic.Parts.OfType<ImportedSvgBreakStroke>().First().BezierNodes.Length == 4
            && semantic.Parts.OfType<ImportedSvgBreakFill>().Single().Contours.Length == 2,
            "SVG implicit fill closing incorrectly closed stroke subpaths or discarded quadratic controls/styles.");

        var strokeSnapshot = scene.CreateSnapshot();
        var strokeAssetPath = Path.Combine(Path.GetTempPath(), $"v2d-svg-stroke-{Guid.NewGuid():N}.svg");
        try
        {
            DrawingObjectSvgCodec.Write(strokeAssetPath, "svg-stroke-regression", strokeSnapshot);
            var decoded = DrawingObjectSvgCodec.Read(strokeAssetPath, "svg-stroke-regression");
            scene.RestoreSnapshot(decoded);
            AssertTimeline(scene.GetSvgStrokeStyle(strokeOutline) == strokeSnapshot.SvgStrokeStyles[strokeOutline]
                && scene.TryGetFreehandBezierWorldNodes(strokeOutline, out var roundTripNodes)
                && decoded.FreehandBezierLocalNodes[strokeOutline].SequenceEqual(strokeSnapshot.FreehandBezierLocalNodes[strokeOutline])
                && scene.Stroke[strokeOutline] == strokeSnapshot.Stroke[strokeOutline],
                "SVG asset save/open changed centerline curves, width or stroke presentation.");
        }
        finally { if (File.Exists(strokeAssetPath)) File.Delete(strokeAssetPath); }

        var strokeSymbol = new DrawingObjectDefinition { Name = "SVG stroke composition" };
        strokeSymbol.Scene.RestoreSnapshot(strokeSnapshot);
        var composedStroke = new VectorScene();
        SceneCompositionBuilder.BuildDrawingObjectPreview(composedStroke, strokeSymbol, [strokeSymbol], PointF.Empty, 0, 1f);
        AssertTimeline(composedStroke.CreateSnapshot().SvgStrokeStyles.Values
            .SequenceEqual(strokeSnapshot.SvgStrokeStyles.Values),
            "Scene composition lost SVG stroke cap/join presentation.");

        scene.RestoreSnapshot(original);
        AssertTimeline(
            scene.ObjectCount == 1
            && scene.LayerCount == 1
            && scene.GetLayerColor(0).ToArgb() == breakLayerColor.ToArgb()
            && scene.ShapeKind[0] == ShapeKind.ImportedSvg
            && scene.TryGetImportedSvgSource(0, out var restoredSource)
            && restoredSource == source
            && scene.TryGetImportedSvgName(0, out var restoredName)
            && restoredName == "Logo Sheet",
            "Undo snapshot did not restore an opaque imported SVG after Break Apart.");

        const string paintOrderSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="40" viewBox="0 0 100 40">
              <g stroke="#111111" stroke-linecap="butt" stroke-linejoin="miter" stroke-miterlimit="10">
                <rect x="8" y="6" width="50" height="28" fill="#d93654" stroke-width="8"/>
                <rect x="8" y="6" width="50" height="28" fill="#f5f5f5" stroke-width="0.1"/>
              </g>
            </svg>
            """;
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(2_500, 1_000), paintOrderSource);
        var paintOrderResult = scene.BreakApartImportedSvgObjects([0]);
        var paintOrderObjects = paintOrderResult.ProducedObjects
            .OrderBy(index => scene.ObjectOrder[index])
            .ThenBy(index => scene.ObjectSubOrder[index])
            .ToArray();
        var paintOrderColors = paintOrderObjects.Select(index => scene.HasFill(index) ? scene.Argb[index] : scene.StrokeArgb[index]).ToArray();
        var wideOutlineBounds = scene.GetObjectWorldBounds(paintOrderObjects[1]);
        var thinOutlineBounds = scene.GetObjectWorldBounds(paintOrderObjects[3]);
        AssertTimeline(
            paintOrderObjects.Length == 4
            && paintOrderResult.Approximations == ImportedSvgBreakApproximation.None
            && paintOrderObjects.All(index => scene.ShapeKind[index] == ShapeKind.Path)
            && scene.Stroke[paintOrderObjects[1]] == 200f
            && Math.Abs(scene.Stroke[paintOrderObjects[3]] - 2.5f) < 0.01f
            && scene.ObjectLayer[paintOrderObjects[2]] < scene.ObjectLayer[paintOrderObjects[1]]
            && scene.GetSvgStrokeStyle(paintOrderObjects[1]) is { Cap: SvgNativeCap.Butt, Join: SvgNativeJoin.Miter, MiterLimit: 10 }
            && paintOrderColors.SequenceEqual(
            [
                Color.FromArgb(unchecked((int)0xffd93654)).ToArgb(),
                Color.FromArgb(unchecked((int)0xff111111)).ToArgb(),
                Color.FromArgb(unchecked((int)0xfff5f5f5)).ToArgb(),
                Color.FromArgb(unchecked((int)0xff111111)).ToArgb()
            ])
            && wideOutlineBounds.Width > thinOutlineBounds.Width
            && wideOutlineBounds.Height > thinOutlineBounds.Height
            ,
            "SVG Break Apart did not preserve per-element fill/stroke paint order with exact stroke outlines.");

        const string nonZeroFillSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="60" height="60" viewBox="0 0 60 60">
              <path fill="#2474c6" d="M5 5 H55 V55 H5 Z M15 15 H45 V45 H15 Z"/>
            </svg>
            """;
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(1_500, 1_500), nonZeroFillSource);
        var nonZeroFillResult = scene.BreakApartImportedSvgObjects([0]);
        AssertTimeline(
            nonZeroFillResult.ProducedObjects.Length == 1
            && nonZeroFillResult.Approximations == ImportedSvgBreakApproximation.None
            && scene.TryGetPathWorldContours(nonZeroFillResult.ProducedObjects[0], out var nonZeroContours)
            && nonZeroContours.Length == 1,
            "SVG Break Apart did not normalize nonzero fill geometry to an equivalent editable contour.");

        const string layeredSource = """
            <svg xmlns="http://www.w3.org/2000/svg"
                 xmlns:inkscape="http://www.inkscape.org/namespaces/inkscape"
                 width="100" height="60" viewBox="0 0 100 60">
              <g inkscape:groupmode="layer" inkscape:label="Back plate">
                <rect x="5" y="5" width="70" height="50" fill="#d93654"/>
              </g>
              <g inkscape:groupmode="layer" inkscape:label="Front plate">
                <rect x="35" y="15" width="60" height="30" fill="#2474c6"/>
              </g>
            </svg>
            """;
        scene.CreateEmpty();
        scene.SetLayerColor(0, breakLayerColor);
        AssertTimeline(
            scene.InsertTimelineBlankKeyframe(0, 4),
            "Layered SVG regression could not prepare its nonzero source keyframe.");
        scene.EditFrame = 4;
        var layeredImported = scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(2_500, 1_500), layeredSource);
        var layeredSnapshot = scene.CreateSnapshot();
        var layeredResult = scene.BreakApartImportedSvgObjects([layeredImported]);
        var redLayerObject = layeredResult.ProducedObjects.Single(index => scene.Argb[index] == Color.FromArgb(unchecked((int)0xffd93654)).ToArgb());
        var blueLayerObject = layeredResult.ProducedObjects.Single(index => scene.Argb[index] == Color.FromArgb(unchecked((int)0xff2474c6)).ToArgb());
        var redLayer = scene.ObjectLayer[redLayerObject];
        var blueLayer = scene.ObjectLayer[blueLayerObject];
        AssertTimeline(
            layeredResult.ProducedObjects.Length == 2
            && scene.LayerCount == 4
            && blueLayer < redLayer
            && scene.LayerNames[blueLayer] == "Front plate"
            && scene.LayerNames[redLayer] == "Back plate"
            && scene.GetLayerColor(blueLayer).ToArgb() == breakLayerColor.ToArgb()
            && scene.GetLayerColor(redLayer).ToArgb() == breakLayerColor.ToArgb()
            && scene.ActiveLayer == blueLayer
            && scene.GetLayerKind(1) == DrawingLayerKind.Folder
            && scene.LayerNames[1] == "SVG"
            && scene.LayerParentIds[blueLayer] == scene.LayerIds[1]
            && scene.LayerParentIds[redLayer] == scene.LayerIds[1]
            && !scene.Timeline.EvaluateTargetExposure(scene.LayerIds[blueLayer], 0).HasContent
            && !scene.Timeline.EvaluateTargetExposure(scene.LayerIds[redLayer], 0).HasContent
            && scene.Timeline.EvaluateTargetExposure(scene.LayerIds[blueLayer], 4).SourceKeyframeFrame == 4
            && scene.Timeline.EvaluateTargetExposure(scene.LayerIds[redLayer], 4).SourceKeyframeFrame == 4,
            "SVG Break Apart did not preserve source layers, stacking, layer color, or nonzero-frame ownership.");
        scene.RestoreSnapshot(layeredSnapshot);
        AssertTimeline(
            scene.LayerCount == 1
            && scene.ObjectCount == 1
            && scene.ShapeKind[0] == ShapeKind.ImportedSvg
            && scene.ObjectKeyframeFrame[0] == 4,
            "Undo snapshot did not restore SVG layer creation atomically.");

        const string ordinaryLayerSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="60" viewBox="0 0 100 60">
              <g id="rear"><rect x="5" y="5" width="70" height="50" fill="#d93654"/></g>
              <path d="M20 10 H80 V50 H20 Z" fill="#59a14f"/>
              <g id="front"><rect x="35" y="15" width="60" height="30" fill="#2474c6"/></g>
            </svg>
            """;
        scene.CreateEmpty();
        scene.SetLayerColor(0, breakLayerColor);
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(2_500, 1_500), ordinaryLayerSource);
        var ordinaryLayerResult = scene.BreakApartImportedSvgObjects([0]);
        var ordinaryResultLayers = ordinaryLayerResult.ProducedObjects
            .Select(index => (int)scene.ObjectLayer[index])
            .Distinct()
            .Order()
            .ToArray();
        AssertTimeline(
            ordinaryLayerResult.ProducedObjects.Length == 3
            && scene.LayerCount == 5
            && ordinaryResultLayers.SequenceEqual([2, 3, 4])
            && scene.GetLayerKind(1) == DrawingLayerKind.Folder
            && scene.LayerNames[2] == "front"
            && scene.LayerNames[3] == "SVG Layer 01"
            && scene.LayerNames[4] == "rear"
            && ordinaryResultLayers.All(layer => scene.GetLayerColor(layer).ToArgb() == breakLayerColor.ToArgb()),
            "SVG Break Apart did not create deterministic layers for ordinary groups and loose geometry.");

        const string nonOverlappingLayerSource = """
            <svg xmlns="http://www.w3.org/2000/svg"
                 xmlns:inkscape="http://www.inkscape.org/namespaces/inkscape"
                 width="120" height="40" viewBox="0 0 120 40">
              <g inkscape:groupmode="layer" inkscape:label="Left">
                <rect x="0" y="5" width="30" height="30" fill="#d93654"/>
              </g>
              <g inkscape:groupmode="layer" inkscape:label="Middle">
                <circle cx="60" cy="20" r="14" fill="#59a14f"/>
              </g>
              <g inkscape:groupmode="layer" inkscape:label="Right">
                <rect x="90" y="5" width="30" height="30" fill="#2474c6"/>
              </g>
            </svg>
            """;
        scene.CreateEmpty();
        scene.SetLayerColor(0, breakLayerColor);
        scene.AddImportedSvgObject(
            0,
            PointF.Empty,
            new SizeF(3_000, 1_000),
            nonOverlappingLayerSource,
            "Separated Parts");
        var nonOverlappingResult = scene.BreakApartImportedSvgObjects([0]);
        var nonOverlappingLayers = nonOverlappingResult.ProducedObjects
            .Select(index => (int)scene.ObjectLayer[index])
            .Distinct()
            .ToArray();
        AssertTimeline(
            nonOverlappingResult.ProducedObjects.Length == 3
            && scene.LayerCount == 3
            && scene.GetLayerKind(1) == DrawingLayerKind.Folder
            && scene.LayerNames[1] == "Separated Parts"
            && nonOverlappingLayers.SequenceEqual([2])
            && scene.LayerNames[2] == "Left + Middle + Right"
            && scene.LayerParentIds[2] == scene.LayerIds[1]
            && scene.GetLayerColor(2).ToArgb() == breakLayerColor.ToArgb(),
            "SVG Break Apart did not coalesce non-overlapping source layers into one named folder layer.");

        const string rootGradientSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">
              <linearGradient id="paint" gradientUnits="userSpaceOnUse" x1="10" y1="50" x2="90" y2="50">
                <stop offset="0%" stop-color="#ff0000"/>
                <stop offset="100%" stop-color="#0000ff"/>
              </linearGradient>
              <circle cx="50" cy="50" r="38" fill="none" stroke="url(#paint)" stroke-width="12"/>
            </svg>
            """;
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(100, 100), rootGradientSource);
        AssertVectorOnlyRejection(rootGradientSource);

        const string adjacentFillSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="40" viewBox="0 0 100 40">
              <rect x="0" y="0" width="50" height="40" fill="#d93654"/>
              <rect x="50" y="0" width="50" height="40" fill="#d93654"/>
            </svg>
            """;
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(100, 40), adjacentFillSource);
        var adjacentResult = scene.BreakApartImportedSvgObjects([0]);
        var adjacentFills = adjacentResult.ProducedObjects
            .Where(index => scene.ShapeKind[index] == ShapeKind.Path)
            .ToArray();
        var protectedMergeCount = scene.ObjectCount;
        var protectedMerge = scene.MergeSameColorFillsAround(adjacentFills[0], connectNearby: true, frame: 0);
        var ordinaryFill = scene.AddPathObjectContours(
            0,
            [
                [
                    new PointF(50, -20),
                    new PointF(70, -20),
                    new PointF(70, 20),
                    new PointF(50, 20)
                ]
            ],
            0,
            Color.FromArgb(unchecked((int)0xffd93654)),
            Color.Transparent,
            4);
        var reverseMergeCount = scene.ObjectCount;
        var reverseMerge = scene.MergeSameColorFillsAround(ordinaryFill, connectNearby: true, frame: 0);
        var protectedSnapshot = scene.CreateSnapshot();
        scene.RestoreSnapshot(protectedSnapshot);
        AssertTimeline(
            adjacentFills.Length == 2
            && adjacentFills.All(index => scene.FillAutoMergeProtected[index])
            && protectedMerge == adjacentFills[0]
            && protectedMergeCount == adjacentFills.Length
            && reverseMerge == ordinaryFill
            && scene.ObjectCount == reverseMergeCount
            && protectedSnapshot.FillAutoMergeProtected.Length == protectedSnapshot.ObjectCount
            && adjacentFills.All(index => protectedSnapshot.FillAutoMergeProtected[index]),
            "SVG Break Apart fills were unexpectedly merged during later geometry or material normalization.");

        const string degeneratePartSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="40" viewBox="0 0 100 40">
              <rect x="0" y="0" width="40" height="40" fill="#d93654"/>
              <path d="M80 20 L85 20 L90 20 L85 20 Z" fill="#2474c6"/>
            </svg>
            """;
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(2_500, 1_000), degeneratePartSource);
        var degeneratePartResult = scene.BreakApartImportedSvgObjects([0]);
        AssertTimeline(
            degeneratePartResult.ProducedObjects.Length == 1
            && degeneratePartResult.Approximations.HasFlag(ImportedSvgBreakApproximation.SkippedInvalidGeometry)
            && scene.ShapeKind[degeneratePartResult.ProducedObjects[0]] == ShapeKind.Path
            && scene.Argb[degeneratePartResult.ProducedObjects[0]] == Color.FromArgb(unchecked((int)0xffd93654)).ToArgb()
            && !Enumerable.Range(0, scene.ObjectCount).Any(index => scene.ShapeKind[index] == ShapeKind.ImportedSvg),
            "SVG Break Apart rejected valid geometry because another SVG part was degenerate.");

        const string textSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="120" height="48" viewBox="0 0 120 48">
              <text x="6" y="36" font-family="Arial" font-size="32" fill="#3a7bd5"><tspan>SVG</tspan></text>
            </svg>
            """;
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(120, 48), textSource);
        var textResult = scene.BreakApartImportedSvgObjects([0]);
        AssertTimeline(
            textResult.ProducedObjects.Length > 0
            && !textResult.Approximations.HasFlag(ImportedSvgBreakApproximation.RasterizedContent)
            && textResult.ProducedObjects.All(index => scene.ShapeKind[index] == ShapeKind.Path)
            && textResult.ProducedObjects.All(index => scene.TryGetPathWorldContours(index, out var glyphs) && glyphs.Length > 0),
            "SVG Break Apart did not preserve text as editable vector glyph outlines.");

        var embeddedImage = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("""
            <svg xmlns="http://www.w3.org/2000/svg" width="24" height="24">
              <rect width="24" height="24" rx="5" fill="#f05a47"/>
              <circle cx="12" cy="12" r="6" fill="#ffd166"/>
            </svg>
            """));
        var complexSource = $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="120" height="80" viewBox="0 0 120 80">
              <defs>
                <path id="tile" d="M0 0 H28 V28 H0 Z"/>
                <clipPath id="crop"><ellipse cx="60" cy="40" rx="54" ry="34"/></clipPath>
              </defs>
              <g clip-path="url(#crop)">
                <use href="#tile" x="8" y="8" fill="#4e79a7"/>
                <path d="M8 64 C36 8 84 8 112 64" fill="none" stroke="#59a14f" stroke-width="6" stroke-dasharray="9 5"/>
                <image x="72" y="18" width="36" height="36" href="data:image/svg+xml;base64,{embeddedImage}"/>
              </g>
            </svg>
            """;
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(240, 160), complexSource);
        AssertVectorOnlyRejection(complexSource);

        const string transparentSource = """
            <svg xmlns="http://www.w3.org/2000/svg" width="40" height="20">
              <rect width="40" height="20" fill="none"/>
            </svg>
            """;
        scene.CreateEmpty();
        scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(40, 20), transparentSource);
        AssertVectorOnlyRejection(transparentSource);

        void AssertVectorOnlyRejection(string original)
        {
            scene.CreateEmpty();
            // A valid earlier target must also survive rollback if a later
            // SVG cannot be converted. No layers or partial geometry may leak.
            scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(100, 40), adjacentFillSource);
            scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(120, 80), original);
            var rejected = false;
            try { scene.BreakApartImportedSvgObjects([0, 1]); }
            catch (InvalidDataException) { rejected = true; }
            AssertTimeline(rejected && scene.ObjectCount == 2 && scene.LayerCount == 1
                && scene.TryGetImportedSvgSource(0, out var first) && first == adjacentFillSource
                && scene.TryGetImportedSvgSource(1, out var second) && second == original,
                "Unsupported SVG was raster traced or failed to roll back the complete Break Apart transaction.");
        }

        var project = VectorProject.CreateEmpty();
        var svgAsset = project.DrawingObjects[0];
        svgAsset.Scene.CreateEmpty();
        svgAsset.Scene.LayerOpacity[0] = 0.5f;
        svgAsset.Scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(120, 80), source);
        var nestedContainer = project.AddDrawingObject("Nested opacity host");
        nestedContainer.Scene.CreateEmpty();
        nestedContainer.Scene.LayerOpacity[0] = 0.5f;
        AssertTimeline(
            project.TryAddDrawingObjectInstance(nestedContainer.Id, svgAsset.Id, PointF.Empty, out _),
            "Break Apart regression could not create its nested opacity source.");
        var container = project.AddDrawingObject("Break Apart host");
        container.Scene.CreateEmpty();
        AssertTimeline(
            project.TryAddDrawingObjectInstance(container.Id, nestedContainer.Id, new PointF(300, 180), out var instance)
            && instance is not null,
            "Break Apart regression could not create a nested SVG instance.");
        instance!.ScaleX = 1.5f;
        instance.ScaleY = 0.75f;
        instance.RotationZ = 18;

        var flattened = new VectorScene();
        SceneCompositionBuilder.BuildDrawingObjectInstanceForBreakApart(
            flattened,
            container,
            instance,
            project.DrawingObjects,
            0);
        var existing = container.Scene.AddObject(
            0,
            PointF.Empty,
            new SizeF(20, 20),
            0,
            0,
            Color.Black,
            3,
            ShapeKind.Rectangle);
        var materialized = container.Scene.AppendFlattenedSceneToLayer(flattened, 0, 0);
        AssertTimeline(
            flattened.ObjectCount == 2
            && !Enumerable.Range(0, flattened.ObjectCount).Any(index => flattened.ShapeKind[index] == ShapeKind.ImportedSvg)
            && Enumerable.Range(0, flattened.ObjectCount)
                .Where(index => flattened.ShapeKind[index] == ShapeKind.Path)
                .All(index => flattened.FillAutoMergeProtected[index])
            && materialized.Length == 2
            && materialized.All(index => container.Scene.ObjectLayer[index] == 0)
            && materialized.All(index => container.Scene.ObjectOrder[index] < container.Scene.ObjectOrder[existing])
            && materialized
                .Where(index => container.Scene.ShapeKind[index] == ShapeKind.Path)
                .All(index => container.Scene.FillAutoMergeProtected[index])
            && materialized.Any(index => ((container.Scene.Argb[index] >>> 24) & 0xff) is >= 62 and <= 64)
            && materialized.Select(container.Scene.GetObjectWorldBounds).Aggregate(RectangleF.Union).Contains(300, 180),
            "Nested-instance Break Apart did not preserve transform, opacity, host layer, or underlay stack placement.");

        var frameSafetySceneSnapshot = container.Scene.CreateSnapshot();
        var frameSafetyInstanceSnapshot = container.CreateInstanceSnapshot();
        var objectCountBeforeFrameSafety = container.Scene.ObjectCount;
        var hostTrack = container.Scene.Timeline.FindTrackByTargetId(container.Scene.LayerIds[0])
            ?? throw new InvalidOperationException("Break Apart frame-safety regression lost its host track.");
        container.Scene.Timeline.SetTrackDuration(hostTrack.Id, 8);
        AssertTimeline(
            container.Scene.MaterializeAutoKeyframeInPlace(0, 5),
            "Break Apart did not materialize an isolated current-frame host cel.");
        var currentFrameObjects = container.Scene.AppendFlattenedSceneToLayer(flattened, 0, 5);
        AssertTimeline(
            instance.SetStateAtFrame(5, instance.EvaluateState(5) with { Visible = false })
            && instance.EvaluateState(4).Visible
            && !instance.EvaluateState(5).Visible
            && currentFrameObjects.All(index => container.Scene.ObjectKeyframeFrame[index] == 5),
            "Current-frame Break Apart changed an earlier instance frame or wrote into its held source cel.");
        container.RestoreInstanceSnapshot(frameSafetyInstanceSnapshot);
        container.Scene.RestoreSnapshot(frameSafetySceneSnapshot);
        AssertTimeline(
            container.Instances.Single().EvaluateState(5).Visible
            && container.Scene.ObjectCount == objectCountBeforeFrameSafety,
            "Break Apart undo snapshots did not restore instance visibility and current-frame geometry atomically.");
        Console.WriteLine("imported_svg_break_apart_regression=ok");
        Console.WriteLine("nested_instance_break_apart_regression=ok");
    }

    private static void RunTemporaryCanvasPanRegression()
    {
        RunDenseSelectionPanRenderRegression();
        RunDenseSelectionWheelRegression();
        RunCanvasNavigationPreparationRegression();
        RunDenseToolNavigationRegression();
        RunDenseToolWheelNavigationRegression();
        RunSmoothWheelZoomRegression();
        RunSelectedBoundaryPanCacheRegression();
        RunLargeSelectionFrameRateRegression();
        RunLineEditingPointerRegression();
        RunSelectionMoveCursorRegression();
        AssertTimeline(
            MainForm.CanStartTemporaryCanvasPan(
                editorFocused: false,
                stageFocused: false,
                pointerOverStage: true,
                pointerInteractionActive: false),
            "Temporary canvas pan did not activate while the pointer was over the stage.");
        AssertTimeline(
            MainForm.CanStartTemporaryCanvasPan(
                editorFocused: false,
                stageFocused: true,
                pointerOverStage: false,
                pointerInteractionActive: false),
            "Temporary canvas pan did not activate for a focused stage.");
        AssertTimeline(
            !MainForm.CanStartTemporaryCanvasPan(true, true, true, false)
            && !MainForm.CanStartTemporaryCanvasPan(false, false, false, false)
            && !MainForm.CanStartTemporaryCanvasPan(false, true, true, true),
            "Temporary canvas pan captured space from an editor or active pointer interaction.");

        var scene = new VectorScene();
        scene.CreateEmpty();
        using var stage = new StageControl(scene)
        {
            Size = new Size(640, 480)
        };
        var originBefore = stage.WorldToScreen(0, 0);
        stage.Pan(37, -19);
        var originAfter = stage.WorldToScreen(0, 0);
        AssertTimeline(
            Math.Abs(originAfter.X - originBefore.X - 37) < 0.01f
            && Math.Abs(originAfter.Y - originBefore.Y + 19) < 0.01f,
            "Stage pan did not preserve the pointer drag delta in screen space.");
    }

    private static void RunTemporaryEyedropperRegression()
    {
        RunTemporaryEyedropperPolicyRegression();
    }

    // Holding Alt over the Fill tool borrows the Eyedropper without switching tools: the press must
    // sample, releasing Alt returns to Fill painting, and a running pointer gesture keeps the button.
    private static void RunTemporaryEyedropperPolicyRegression()
    {
        // Only the Fill tool owns the Alt borrow; the dedicated Eyedropper tool is not affected.
        var altTools = Enum.GetValues<ToolMode>()
            .Where(tool => MainForm.IsAltEyedropperTool(tool))
            .ToArray();
        AssertTimeline(
            altTools.Length == 1 && altTools[0] == ToolMode.Fill,
            "Alt borrowed the eyedropper from a tool other than Fill.");

        // Routing: Alt-down on Fill samples as the Eyedropper, Alt-up paints as Fill again, and the
        // borrow never leaks into another tool.
        AssertTimeline(
            MainForm.EffectiveToolForAltEyedropper(ToolMode.Fill, eyedropperHeld: true) == ToolMode.Eyedropper
            && MainForm.EffectiveToolForAltEyedropper(ToolMode.Fill, eyedropperHeld: false) == ToolMode.Fill
            && MainForm.EffectiveToolForAltEyedropper(ToolMode.Eyedropper, eyedropperHeld: true) == ToolMode.Eyedropper
            && MainForm.EffectiveToolForAltEyedropper(ToolMode.Select, eyedropperHeld: true) == ToolMode.Select
            && MainForm.EffectiveToolForAltEyedropper(ToolMode.Pen, eyedropperHeld: true) == ToolMode.Pen,
            "Alt eyedropper routing did not swap Fill for Eyedropper and back.");

        // Preconditions: a held Alt with no editor focus and an idle pointer starts the borrow.
        AssertTimeline(
            MainForm.CanStartTemporaryEyedropper(
                tool: ToolMode.Fill,
                altKeyDown: true,
                editorFocused: false,
                windowVisible: true,
                pointerInteractionActive: false),
            "Alt over the Fill tool did not start the temporary eyedropper.");

        // Alt without the key, a focused text editor, a hidden window, or a gesture that already
        // owns the button must all keep painting.
        AssertTimeline(
            !MainForm.CanStartTemporaryEyedropper(ToolMode.Fill, altKeyDown: false, false, true, false)
            && !MainForm.CanStartTemporaryEyedropper(ToolMode.Fill, true, true, true, false)
            && !MainForm.CanStartTemporaryEyedropper(ToolMode.Fill, true, false, false, false)
            && !MainForm.CanStartTemporaryEyedropper(ToolMode.Fill, true, false, true, true)
            && !MainForm.CanStartTemporaryEyedropper(ToolMode.Pen, true, false, true, false),
            "The temporary eyedropper stole the Alt key from an editor, a hidden window, a running gesture, or another tool.");

        Console.WriteLine("alt_eyedropper_policy=ok");
        RunEyedropperGradientAndAlphaSampleRegression();
    }

    // The eyedropper must bring back a whole gradient (kind plus every stop position and color,
    // alpha included) and the press point's alpha, not only the object's nominal fill color.
    private static void RunEyedropperGradientAndAlphaSampleRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        // A square whose fill is the gradient and whose stroke stays a plain alpha color.
        var square = new PointF[]
        {
            new(-40, -40), new(40, -40), new(40, 40), new(-40, 40), new(-40, -40)
        };
        var objectIndex = scene.AddPathObject(
            0,
            square,
            stroke: 2f,
            color: Color.FromArgb(96, 200, 40, 90),
            strokeColor: Color.FromArgb(64, 20, 60, 220),
            atoms: 16);
        AssertTimeline(objectIndex >= 0, "The eyedropper sample fixture could not be created.");

        var stops = new[]
        {
            new GradientStop(0f, Color.FromArgb(200, 240, 90, 30)),
            new GradientStop(0.35f, Color.FromArgb(128, 240, 220, 60)),
            new GradientStop(1f, Color.FromArgb(40, 30, 60, 220))
        };
        scene.SetGradientPaint(objectIndex, GradientKind.Linear, stops);

        var noImportedSvg = new Func<int, bool>(_ => false);
        var fillSample = MainForm.SampleEyedropperMaterial(
            scene, frame: 0, world: PointF.Empty, tolerance: 4f, noImportedSvg);
        AssertTimeline(fillSample.IsValid && !fillSample.StrokeTarget,
            "The eyedropper did not sample the fill slot of the hit object.");

        var sampledStops = fillSample.Stops;
        var gradientKept = fillSample.Kind == GradientKind.Linear
            && sampledStops.Length == stops.Length
            && sampledStops.Select(stop => stop.Position).SequenceEqual(stops.Select(stop => stop.Position))
            && sampledStops.Select(stop => stop.Argb).SequenceEqual(stops.Select(stop => stop.Argb));
        AssertTimeline(gradientKept,
            $"The eyedropper lost the gradient profile: kind={fillSample.Kind}, stops={string.Join(", ", sampledStops.Select(stop => $"@{stop.Position:0.##}:{stop.Argb:X8}"))}.");

        // Alpha rides along with each stop, and the representative color is the first stop including
        // its alpha, so the Fill tool can keep painting the sampled material.
        AssertTimeline(
            Color.FromArgb(fillSample.Color.ToArgb()).ToArgb() == stops[0].Argb
            && Color.FromArgb(fillSample.Color.ToArgb()).A == 200
            && sampledStops.All(stop => Color.FromArgb(stop.Argb).A is > 0 and < 255),
            "The eyedropper dropped the sampled alpha channel.");

        // A miss must not fabricate a sample; the Fill tool keeps its current material.
        var miss = MainForm.SampleEyedropperMaterial(
            scene, frame: 0, world: new PointF(2_000, 2_000), tolerance: 4f, noImportedSvg);
        AssertTimeline(!miss.IsValid,
            "The eyedropper reported a sample where no object was hit.");

        // Imported SVG objects stay out of the sample because their paint is not a native material.
        var importedSvgSample = MainForm.SampleEyedropperMaterial(
            scene, frame: 0, world: PointF.Empty, tolerance: 4f, _ => true);
        AssertTimeline(!importedSvgSample.IsValid,
            "The eyedropper sampled an imported SVG object instead of leaving the material untouched.");

        Console.WriteLine("alt_eyedropper_gradient_alpha=ok");
    }

    private static void RunDenseSelectionWheelRegression()
    {
        var previousGpuPolicy = Environment.GetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU");
        try
        {
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU", null);
            using var form = new MainForm
            {
                ClientSize = new Size(1920, 1080), ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Location = new Point(-30_000, -30_000)
            };
            var settingsField = RequireField(typeof(MainForm), "_applicationSettings");
            var settings = (ApplicationSettings)settingsField.GetValue(form)!;
            settingsField.SetValue(form, settings with { SelectionArrows = new SelectionArrowSettings() });
            var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
            scene.CreateEmpty();
            var owners = new List<int>();
            var hits = new List<DrawingElementHit>();
            for (var index = 0; index < 373; index++)
            {
                var center = new PointF(index % 24 * 420 - 4800, index / 24 * 300 - 2250);
                var owner = scene.AddCurveSegment(0,
                    new PointF(center.X - 150, center.Y),
                    new PointF(center.X, center.Y - 160),
                    new PointF(center.X + 150, center.Y), 12, Color.Transparent, Color.Black, 6);
                owners.Add(owner);
                hits.Add(new DrawingElementHit(new DrawingElementKey(owner, DrawingElementKind.Stroke, 0), 0, 0.1f, 0.9f));
            }
            scene.CompleteDeferredBuild();
            form.Show();
            Application.DoEvents();
            var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
            RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
            stage.BindScene(scene);
            stage.SetVisibleWorldWidth(14000);
            stage.SimpleSelectionHighlightEnabled = false;
            stage.SetSelectionState(owners, owners[^1], hits, hits[^1]);
            stage.Refresh();
            var wheel = typeof(Control).GetMethod("OnMouseWheel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var anchor = new Point(stage.Width / 2 + 40, stage.Height / 2 - 20);
            var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
            AssertTimeline(stage.LastFrameUsedDirect2D && renderer.SelectionCommandBuilds > 0
                && !stage.UsesObjectSelectionOverlay && stage.SelectionHighlightAnimating,
                "Dense wheel zoom did not start with cached, animated path selection.");
            var pulse = stage.SelectionHighlightPulse;
            var builds = renderer.SelectionGeometryBuilds;
            var selectionCommandBuilds = renderer.SelectionCommandBuilds;
            var selectionCommandReuses = renderer.SelectionCommandReuses;
            var timings = new List<double>();
            var inputTimings = new List<double>();
            var firstFrameTotalMilliseconds = 0d;
            var firstFrameInputMilliseconds = 0d;
            var firstFrameRenderMilliseconds = 0d;
            var previewRetainedContent = true;
            for (var frame = 0; frame < 72; frame++)
            {
                var before = stage.ScreenToWorld(anchor);
                var started = Stopwatch.GetTimestamp();
                wheel.Invoke(stage, [new MouseEventArgs(MouseButtons.None, 0, anchor.X, anchor.Y, frame % 2 == 0 ? 120 : -120)]);
                var inputTime = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                var overlayStarted = Stopwatch.GetTimestamp();
                stage.Refresh();
                previewRetainedContent &= stage.LastStats.DrawnObjects == owners.Count;
                var refreshMilliseconds = Stopwatch.GetElapsedTime(overlayStarted).TotalMilliseconds;
                Application.DoEvents();
                AssertTimeline(stage.SelectionZoomPreviewActive && !stage.SelectionHighlightAnimating
                    && stage.SelectionHighlightPulse == pulse,
                    "Dense wheel zoom did not keep the selection highlight paused.");
                var totalMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (frame == 12)
                {
                    firstFrameTotalMilliseconds = totalMilliseconds;
                    firstFrameInputMilliseconds = inputTime;
                    firstFrameRenderMilliseconds = refreshMilliseconds;
                }
                if (frame >= 12)
                {
                    timings.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    inputTimings.Add(inputTime);
                }
                var after = stage.ScreenToWorld(anchor);
                AssertTimeline(PointsWithin(before, after, 0.05f), "Wheel input moved the world anchor.");
            }
            timings.Sort();
            Console.WriteLine($"dense_line_wheel:avg_ms={timings.Average():F3},p95_ms={timings[56]:F3},max_ms={timings[^1]:F3},input_avg_ms={inputTimings.Average():F3},drawn={stage.LastStats.DrawnObjects},size={stage.Width}x{stage.Height},gpu={renderer.GpuAdapterName}");
            Console.WriteLine($"dense_line_wheel_first_frame:total_ms={firstFrameTotalMilliseconds:F3},input_ms={firstFrameInputMilliseconds:F3},render_ms={firstFrameRenderMilliseconds:F3}");
            Console.WriteLine($"dense_line_wheel_geometry_builds={renderer.SelectionGeometryBuilds - builds},reuses={renderer.SelectionGeometryReuses}");
            Console.WriteLine($"dense_line_wheel_command_builds={renderer.SelectionCommandBuilds - selectionCommandBuilds},reuses={renderer.SelectionCommandReuses - selectionCommandReuses}");
            AssertTimeline(previewRetainedContent && renderer.SelectionGeometryBuilds == builds,
                "Dense wheel zoom omitted scene content or rebuilt stable selection geometry.");
            AssertTimeline(renderer.SelectionCommandBuilds == selectionCommandBuilds
                && renderer.SelectionCommandReuses - selectionCommandReuses >= 60,
                "Dense wheel zoom rebuilt its selection command instead of reusing the cached overlay.");
            RequireMethod(typeof(StageControl), "CancelSmoothZoom").Invoke(stage, null);
            RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
            stage.Refresh();
            AssertTimeline(stage.LastFrameUsedDirect2D && stage.LastStats.DrawnObjects == 373 && !stage.LastStats.TileLod,
                "Wheel zoom did not restore the full-detail Direct2D scene after preview.");
            AssertTimeline(stage.SelectionHighlightAnimating, "Wheel zoom did not resume the selection highlight.");
        }
        finally { Environment.SetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU", previousGpuPolicy); }
    }

    private static void RunCanvasNavigationPreparationRegression()
    {
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var pending = RequireField(typeof(MainForm), "_pendingPresentationRefresh");
        var overlays = Enum.Parse(pending.FieldType, "Overlays");
        pending.SetValue(form, overlays);
        var started = Stopwatch.GetTimestamp();
        RequireMethod(typeof(MainForm), "StageMouseDown").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Middle, 1, 200, 160, 0)]);
        AssertTimeline(pending.GetValue(form)!.Equals(overlays),
            "Canvas navigation eagerly prepared overlays for object hit testing.");
        AssertTimeline((bool)RequireField(typeof(MainForm), "_viewPanning").GetValue(form)!,
            "Middle-button navigation did not enter canvas pan.");
        RequireMethod(typeof(MainForm), "StageMouseMove").Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Middle, 0, 204, 163, 0)]);
        Console.WriteLine($"canvas_navigation_first_input_ms={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F3}");
        RequireMethod(typeof(MainForm), "EndGlobalViewDrag").Invoke(form, null);
        Console.WriteLine("canvas_navigation_deferred_overlays=passed");
    }

    private static void RunDenseSelectionPanRenderRegression()
    {
        var previousGpuPolicy = Environment.GetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU");
        try
        {
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU", null);
            RunDenseSelectionPanRenderRegressionCore();
        }
        finally { Environment.SetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU", previousGpuPolicy); }
    }

    private static bool NavigationTipMatches(StageControl stage, ToolMode tool, Point? zoomPointer)
    {
        if (zoomPointer is not { } pointer
            || tool is not (ToolMode.Brush or ToolMode.PressureBrush or ToolMode.MixingBrush or ToolMode.Eraser))
            return !stage.BrushTipCursorVisible && stage.LineCursor is null;
        return stage.BrushTipCursorVisible && stage.BrushTipCursorScreen == pointer
            && stage.BrushTipCursorShape is not null && stage.BrushTipCursorIsEraser == (tool == ToolMode.Eraser);
    }

    private static void RunDenseToolNavigationRegression()
    {
        using var form = new MainForm
        {
            Size = new Size(1280, 800), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-30_000, -30_000)
        };
        ConfigureExperimental3DForRegression(form);
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        scene.CreateEmpty();
        for (var index = 0; index < 8000; index++)
        {
            scene.AddObject(0, new PointF(index % 100 * 160 - 8000, index / 100 * 160 - 6400),
                new SizeF(120, 120), 0, 0, Color.Coral, Color.Black, 6, ShapeKind.Rectangle);
        }
        scene.CompleteDeferredBuild();
        form.Show();
        Application.DoEvents();
        stage.BindScene(scene);
        stage.SetVisibleWorldWidth(16000);
        var view = stage.CaptureViewState();
        var toolField = RequireField(typeof(MainForm), "_tool");
        var panField = RequireField(typeof(MainForm), "_viewPanning");
        var zoomField = RequireField(typeof(MainForm), "_viewZooming");
        var spaceHeld = RequireField(typeof(MainForm), "_spacePanHeld");
        var pendingHover = RequireField(typeof(MainForm), "_pendingHoverScreen");
        var down = RequireMethod(typeof(MainForm), "StageMouseDown");
        var move = RequireMethod(typeof(MainForm), "StageMouseMove");
        var up = RequireMethod(typeof(MainForm), "StageMouseUp");
        var hover = RequireMethod(typeof(MainForm), "ApplyPendingHoverFeedback");
        var start = new Point(stage.Width / 2, stage.Height / 2);
        var revision = scene.GeometryRevision;
        var timings = new List<double>();
        void Pointer(System.Reflection.MethodInfo method, MouseButtons button, Point point) =>
            method.Invoke(form, [stage, new MouseEventArgs(button, 1, point.X, point.Y, 0)]);
        void AssertNavigationFeedback(string operation, Point? zoomPointer = null) => AssertTimeline(
            !stage.FillPreviewVisible && !stage.FillToolCursorVisible
            && NavigationTipMatches(stage, (ToolMode)toolField.GetValue(form)!, zoomPointer)
            && RequireField(typeof(MainForm), "_snapPointCandidate").GetValue(form) is null,
            $"{operation} showed unexpected navigation feedback or lost the zoom brush tip.");
        try
        {
            foreach (var tool in Enum.GetValues<ToolMode>())
            {
                toolField.SetValue(form, tool);
                foreach (var mode in new[] { "middle-pan", "middle-zoom", "space-pan" })
                {
                    stage.RestoreViewState(view);
                    // Seed feedback so navigation must clear stale visuals as well as skip queries.
                    stage.SetFillPreview([[new PointF(-100, -100), new PointF(100, -100), new PointF(0, 100)]], Color.Coral);
                    stage.SetFillToolCursor(start, Color.Coral);
                    pendingHover.SetValue(form, start);
                    var button = mode == "space-pan" ? MouseButtons.Left : MouseButtons.Middle;
                    spaceHeld.SetValue(form, mode == "space-pan");
                    Pointer(down, button, start);
                    if (mode == "middle-zoom")
                    {
                        panField.SetValue(form, false);
                        zoomField.SetValue(form, true);
                    }
                    AssertNavigationFeedback($"{tool}/{mode} start");
                    var origin = stage.WorldToScreen(0, 0);
                    var zoom = stage.CaptureViewState().Zoom;
                    for (var step = 1; step <= 64; step++)
                    {
                        var point = new Point(start.X + step, start.Y + step);
                        var started = Stopwatch.GetTimestamp();
                        Pointer(move, button, point);
                        timings.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                        Point? zoomPointer = mode == "middle-zoom" ? point : null;
                        AssertNavigationFeedback($"{tool}/{mode} move", zoomPointer);
                        // Simulate a delayed feedback callback that was queued before navigation.
                        pendingHover.SetValue(form, point);
                        AssertTimeline(hover.Invoke(form, null) is false,
                            $"{tool}/{mode} executed deferred tool hit testing.");
                        RequireMethod(typeof(MainForm), "ApplyToolCursor").Invoke(form, null);
                        RequireMethod(typeof(MainForm), "UpdateInteractionCursor").Invoke(form, [start]);
                        RequireMethod(typeof(MainForm), "UpdateFillHoverPreview").Invoke(form, [point]);
                        AssertNavigationFeedback($"{tool}/{mode} callback", zoomPointer);
                    }
                    var after = stage.WorldToScreen(0, 0);
                    AssertTimeline(mode == "middle-zoom"
                        ? stage.CaptureViewState().Zoom < zoom
                        : Math.Abs(after.X - origin.X - 64) < 0.05f && Math.Abs(after.Y - origin.Y - 64) < 0.05f,
                        $"{tool}/{mode} did not apply the navigation delta.");
                    Pointer(up, button, new Point(start.X + 64, start.Y + 64));
                    spaceHeld.SetValue(form, false);
                    AssertTimeline(RequireField(typeof(MainForm), "_lastMouse").GetValue(form) is null
                        && !stage.Capture && panField.GetValue(form) is false && zoomField.GetValue(form) is false,
                        $"{tool}/{mode} did not release its navigation session.");
                }
            }
            toolField.SetValue(form, ToolMode.Fill);
            stage.RestoreViewState(view);
            var fillScreen = Point.Round(stage.WorldToScreen(scene.X[0], scene.Y[0]));
            RequireMethod(typeof(MainForm), "UpdateInteractionCursor").Invoke(form, [fillScreen]);
            AssertTimeline(stage.FillPreviewVisible && stage.FillToolCursorVisible,
                "Fill hover did not resume after navigation.");
            Pointer(down, MouseButtons.Middle, start);
            stage.Capture = false;
            RequireMethod(typeof(MainForm), "FinishLostPointerCapture").Invoke(form, null);
            AssertTimeline(panField.GetValue(form) is false
                && RequireField(typeof(MainForm), "_lastMouse").GetValue(form) is null,
                "Capture loss left tool navigation active.");
            AssertTimeline(scene.GeometryRevision == revision && scene.ObjectCount == 8000,
                "Tool navigation modified the dense scene.");
            var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
            tabs.SelectedView = WorkspaceView.SceneEditor;
            Application.DoEvents();
            var dimensionButton = (Button)RequireField(typeof(MainForm), "_sceneDimensionButton").GetValue(form)!;
            dimensionButton.PerformClick();
            Application.DoEvents();
            AssertTimeline(stage.ReferenceDimension == SceneDimension.ThreeD,
                "Navigation fixture did not switch the workspace to 3D.");
            var orbitBefore = stage.CaptureViewState();
            Pointer(down, MouseButtons.Middle, start);
            AssertTimeline(RequireField(typeof(MainForm), "_viewOrbiting").GetValue(form) is true,
                "Middle navigation did not enter reference orbit.");
            Pointer(move, MouseButtons.Middle, new Point(start.X + 20, start.Y + 10));
            var orbitAfter = stage.CaptureViewState();
            AssertTimeline(Math.Abs(orbitAfter.ReferenceYaw - orbitBefore.ReferenceYaw - 0.2f) < 0.001f
                && Math.Abs(orbitAfter.ReferencePitch - orbitBefore.ReferencePitch - 0.1f) < 0.001f,
                "Reference orbit did not retain its pointer delta.");
            Pointer(up, MouseButtons.Middle, start);
            dimensionButton.PerformClick();
            Application.DoEvents();
            Pointer(down, MouseButtons.Middle, start);
            AssertTimeline(RequireField(typeof(MainForm), "_viewReferencePanning").GetValue(form) is true,
                "Middle navigation did not enter 2D reference pan.");
            var referenceBefore = stage.CaptureViewState();
            Pointer(move, MouseButtons.Middle, new Point(start.X + 20, start.Y + 10));
            var referenceAfter = stage.CaptureViewState();
            AssertTimeline(referenceAfter.ReferenceTargetX != referenceBefore.ReferenceTargetX
                || referenceAfter.ReferenceTargetY != referenceBefore.ReferenceTargetY
                || referenceAfter.ReferenceTargetZ != referenceBefore.ReferenceTargetZ,
                "Reference pan was intercepted by tool routing.");
            Pointer(up, MouseButtons.Middle, start);
            timings.Sort();
            Console.WriteLine($"dense_tool_navigation=ok,objects=8000,tools={Enum.GetValues<ToolMode>().Length},input_avg_ms={timings.Average():F3},input_p95_ms={timings[(int)(timings.Count * 0.95)]:F3},input_max_ms={timings[^1]:F3}");
        }
        finally
        {
            spaceHeld.SetValue(form, false);
            RequireMethod(typeof(MainForm), "EndGlobalViewDrag").Invoke(form, null);
        }
    }

    private static void RunDenseToolWheelNavigationRegression()
    {
        using var form = new MainForm
        {
            Size = new Size(1280, 800), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-30_000, -30_000)
        };
        ConfigureExperimental3DForRegression(form);
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        scene.CreateEmpty();
        for (var index = 0; index < 8000; index++)
            scene.AddObject(0, new PointF(index % 100 * 160 - 8000, index / 100 * 160 - 6400),
                new SizeF(120, 120), 0, 0, Color.Coral, Color.Black, 6, ShapeKind.Rectangle);
        scene.CompleteDeferredBuild();
        form.Show();
        Application.DoEvents();
        stage.BindScene(scene);
        stage.SetVisibleWorldWidth(16000);
        var view = stage.CaptureViewState();
        var revision = scene.GeometryRevision;
        var anchor = new Point(stage.Width / 2 + 40, stage.Height / 2 - 20);
        var tool = RequireField(typeof(MainForm), "_tool");
        var active = RequireField(typeof(MainForm), "_transientViewNavigationActive");
        var pending = RequireField(typeof(MainForm), "_pendingHoverScreen");
        var lastInput = RequireField(typeof(MainForm), "_lastViewNavigationInput");
        var wheel = RequireMethod(typeof(Control), "OnMouseWheel");
        var move = RequireMethod(typeof(MainForm), "StageMouseMove");
        var tick = RequireMethod(typeof(MainForm), "TickViewNavigationIdle");
        var end = RequireMethod(typeof(MainForm), "EndTransientViewNavigation");
        var zoomTarget = RequireField(typeof(StageControl), "_smoothZoomTarget");
        var timings = new List<double>();
        float IntendedZoom() => stage.SmoothZoomActive ? (float)zoomTarget.GetValue(stage)! : stage.Zoom;
        void Scroll(int delta) => wheel.Invoke(stage, [new MouseEventArgs(MouseButtons.None, 0, anchor.X, anchor.Y, delta)]);
        void AssertSuspended(string label, Point? zoomPointer = null) => AssertTimeline(active.GetValue(form) is true
            && !stage.FillPreviewVisible && !stage.FillToolCursorVisible
            && NavigationTipMatches(stage, (ToolMode)tool.GetValue(form)!, zoomPointer)
            && RequireField(typeof(MainForm), "_snapPointCandidate").GetValue(form) is null,
            $"{label} showed unexpected wheel feedback or lost the zoom brush tip.");
        try
        {
            foreach (var mode in Enum.GetValues<ToolMode>())
            {
                tool.SetValue(form, mode);
                stage.RestoreViewState(view);
                stage.SetFillPreview([[new PointF(-100, -100), new PointF(100, -100), new PointF(0, 100)]], Color.Coral);
                stage.SetFillToolCursor(anchor, Color.Coral);
                var pointer = anchor;
                for (var step = 0; step < 64; step++)
                {
                    var world = stage.ScreenToWorld(anchor);
                    var started = Stopwatch.GetTimestamp();
                    Scroll(step % 2 == 0 ? 120 : -120);
                    var wheelTipCorrect = NavigationTipMatches(stage, mode, anchor);
                    pointer = new Point(anchor.X + step % 2, anchor.Y);
                    move.Invoke(form, [stage, new MouseEventArgs(MouseButtons.None, 0, pointer.X, pointer.Y, 0)]);
                    pending.SetValue(form, anchor);
                    RequireMethod(typeof(MainForm), "ApplyPendingHoverFeedback").Invoke(form, null);
                    RequireMethod(typeof(MainForm), "UpdateInteractionCursor").Invoke(form, [anchor]);
                    RequireMethod(typeof(MainForm), "ApplyToolCursor").Invoke(form, null);
                    timings.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    AssertTimeline(wheelTipCorrect, $"{mode} wheel input did not update the tip at the anchor.");
                    AssertSuspended(mode.ToString(), pointer);
                    AssertTimeline(PointsWithin(world, stage.ScreenToWorld(anchor), 0.05f),
                        "Wheel zoom moved its world anchor.");
                }
                AssertTimeline(Math.Abs(IntendedZoom() - view.Zoom) < 0.001f, "Reverse wheel steps changed the zoom target.");
                lastInput.SetValue(form, Stopwatch.GetTimestamp());
                tick.Invoke(form, null);
                AssertSuspended("early idle tick", pointer);
                Scroll(120);
                AssertTimeline(stage.SmoothZoomActive, "The wheel test must start a smooth zoom.");
                lastInput.SetValue(form, Stopwatch.GetTimestamp() - Stopwatch.Frequency);
                tick.Invoke(form, null);
                AssertSuspended("idle tick during smooth zoom", anchor);
                stage.RestoreViewState(view);
                tick.Invoke(form, null);
                AssertTimeline(active.GetValue(form) is false, "Wheel idle did not release tool feedback.");
            }
            tool.SetValue(form, ToolMode.Brush);
            Scroll(120);
            RequireMethod(typeof(Control), "OnMouseLeave").Invoke(stage, [EventArgs.Empty]);
            AssertSuspended("pointer left stage");
            move.Invoke(form, [stage, new MouseEventArgs(MouseButtons.None, 0, anchor.X, anchor.Y, 0)]);
            AssertSuspended("pointer returned to stage", anchor);
            end.Invoke(form, [false]);
            AssertTimeline(!stage.BrushTipCursorVisible, "Cancelled wheel navigation retained its brush tip.");
            var settings = (DrawSettings)RequireField(typeof(MainForm), "_drawSettings").GetValue(form)!;
            tool.SetValue(form, ToolMode.Eraser);
            settings.PointEraser = true;
            Scroll(120);
            AssertSuspended("point eraser");
            end.Invoke(form, [false]);
            settings.PointEraser = false;
            stage.RestoreViewState(view);
            Scroll(60);
            Scroll(60);
            var split = IntendedZoom();
            stage.RestoreViewState(view);
            Scroll(120);
            AssertTimeline(Math.Abs(IntendedZoom() - split) < 0.001f, "Partial wheel deltas did not compose.");
            Scroll(-120);
            Scroll(0);
            end.Invoke(form, [false]);
            Scroll(0);
            AssertTimeline(active.GetValue(form) is false, "Zero wheel delta started navigation.");
            tool.SetValue(form, ToolMode.Fill);
            Scroll(120);
            var deferred = RequireField(typeof(MainForm), "_pendingPresentationRefresh");
            var overlays = Enum.Parse(deferred.FieldType, "Overlays");
            deferred.SetValue(form, overlays);
            RequireMethod(typeof(MainForm), "PostDeferredPresentationRefresh").Invoke(form, null);
            var generation = RequireField(typeof(MainForm), "_presentationRefreshGeneration").GetValue(form)!;
            RequireMethod(typeof(MainForm), "ApplyDeferredPresentationRefresh").Invoke(form, [generation]);
            AssertTimeline(deferred.GetValue(form)!.Equals(overlays),
                "Wheel navigation eagerly rebuilt queued presentation overlays.");
            end.Invoke(form, [false]);
            stage.SetPenAnchorGuides(PointF.Empty, true, true, true, false);
            Scroll(120);
            AssertTimeline(!stage.PenAnchorGuidesVisible, "Wheel navigation retained stale pen snap guides.");
            var fillScreen = Point.Round(stage.WorldToScreen(scene.X[4050], scene.Y[4050]));
            RequireMethod(typeof(MainForm), "UpdateInteractionCursor").Invoke(form, [fillScreen]);
            AssertSuspended("fill before idle");
            end.Invoke(form, [false]);
            RequireMethod(typeof(MainForm), "UpdateInteractionCursor").Invoke(form, [fillScreen]);
            AssertTimeline(stage.FillPreviewVisible && stage.FillToolCursorVisible, "Fill did not resume after wheel idle.");
            Scroll(120);
            RequireMethod(typeof(MainForm), "StageMouseDown").Invoke(form,
                [stage, new MouseEventArgs(MouseButtons.Middle, 1, anchor.X, anchor.Y, 0)]);
            AssertTimeline(active.GetValue(form) is false && !stage.SmoothZoomActive
                && RequireField(typeof(MainForm), "_viewPanning").GetValue(form) is true,
                "Pointer down did not take over wheel navigation.");
            RequireMethod(typeof(MainForm), "EndGlobalViewDrag").Invoke(form, null);
            Scroll(120);
            RequireMethod(typeof(MainForm), "FinishPointerInteractionForContextChange").Invoke(form, null);
            AssertTimeline(active.GetValue(form) is false, "Context switch retained wheel navigation.");
            RequireMethod(typeof(MainForm), "ZoomActiveView").Invoke(form, [1.12f]);
            AssertSuspended("toolbar zoom");
            AssertTimeline(scene.GeometryRevision == revision && scene.ObjectCount == 8000, "Wheel navigation edited scene content.");
            RequireMethod(typeof(Form), "OnDeactivate").Invoke(form, [EventArgs.Empty]);
            AssertTimeline(active.GetValue(form) is false, "Window deactivation retained wheel navigation.");
            var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
            tabs.SelectedView = WorkspaceView.SceneEditor;
            Application.DoEvents();
            var dimension = (Button)RequireField(typeof(MainForm), "_sceneDimensionButton").GetValue(form)!;
            foreach (var viewDimension in new[] { SceneDimension.TwoD, SceneDimension.ThreeD })
            {
                if (stage.ReferenceDimension != viewDimension) dimension.PerformClick();
                Application.DoEvents();
                var referenceBefore = stage.CaptureReferenceCameraFrameForPersistence();
                Scroll(120);
                Scroll(-120);
                AssertSuspended($"reference {viewDimension}");
                var deadline = Stopwatch.StartNew();
                while (stage.SmoothZoomActive && deadline.ElapsedMilliseconds < 3000)
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }
                AssertTimeline(!stage.SmoothZoomActive, "Reference wheel reversal did not settle.");
                var referenceAfter = stage.CaptureReferenceCameraFrameForPersistence();
                AssertTimeline(CameraParametersNear(referenceBefore, referenceAfter)
                    && ReferenceTargetDistance(referenceBefore, referenceAfter) < 0.01f,
                    "Reference wheel reversal changed camera parameters or target.");
                end.Invoke(form, [false]);
            }
            timings.Sort();
            Console.WriteLine($"dense_tool_wheel=ok,objects=8000,tools=26,input_avg_ms={timings.Average():F3},input_p95_ms={timings[(int)(timings.Count * 0.95)]:F3},input_max_ms={timings[^1]:F3},idle_restore=ok,reverse=ok,partial_delta=ok");
        }
        finally { end.Invoke(form, [false]); }
    }

    /// <summary>
    /// 滚轮缩放必须是「离散输入 + 平滑逼近」：单格滚轮先推进一小部分，再由独立帧循环收敛到精确目标，
    /// 绘制画布保持光标锚点，场景保持观察目标，程序化缩放仍即时生效。
    /// </summary>
    private static void RunSmoothWheelZoomRegression()
    {
        using var form = new MainForm
        {
            Size = new Size(1280, 800), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-30_000, -30_000)
        };
        ConfigureExperimental3DForRegression(form);
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        scene.CreateEmpty();
        scene.CompleteDeferredBuild();
        form.Show();
        Application.DoEvents();
        stage.BindScene(scene);
        stage.SetVisibleWorldWidth(4000);
        var anchor = new Point(stage.Width / 2 + 60, stage.Height / 2 - 40);
        var wheel = RequireMethod(typeof(Control), "OnMouseWheel");
        var tool = RequireField(typeof(MainForm), "_tool");
        var originalTool = tool.GetValue(form);
        tool.SetValue(form, ToolMode.Brush);
        var brushWidth = RequireField(typeof(MainForm), "_brushStrokeWidthPoints");
        var originalWidth = brushWidth.GetValue(form);
        brushWidth.SetValue(form, 64f);
        var diameter = VectorUnits.StrokePointsToUnits(64);
        var checkTip = true;
        var tipFrames = 0;
        var missedTipFrames = 0;
        var before = stage.Zoom;
        var anchorWorld = stage.ScreenToWorld(anchor);
        var presentedFrames = 0;
        var cameraSamples = new HashSet<(float Scale, float Distance)>();
        EventHandler countFrame = (_, _) =>
        {
            presentedFrames++;
            if (checkTip)
            {
                tipFrames++;
                var radius = Math.Max(2, stage.WorldLengthToScreen(diameter) * 0.5f);
                if (!NavigationTipMatches(stage, ToolMode.Brush, anchor)
                    || Math.Abs(stage.BrushTipCursorRadiusPixels - radius) > 0.01f) missedTipFrames++;
            }
            if (stage.UsesReferenceProjection)
                cameraSamples.Add((stage.ReferenceZoomScale, stage.ReferenceDistance));
        };
        void Scroll(int delta) =>
            wheel.Invoke(stage, [new MouseEventArgs(MouseButtons.None, 0, anchor.X, anchor.Y, delta)]);
        void Settle()
        {
            var deadline = Stopwatch.GetTimestamp() + (long)(3 * Stopwatch.Frequency);
            while (stage.SmoothZoomActive && Stopwatch.GetTimestamp() < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
        }

        stage.FrameRendered += countFrame;
        try
        {
            Scroll(120);
            var stepTarget = Math.Clamp(
                before * StageControl.WheelZoomStepBase, StageControl.MinimumZoom, StageControl.MaximumZoom);
            AssertTimeline(stage.SmoothZoomActive, "Wheel zoom did not start a smooth zoom session.");
            AssertTimeline(stage.Zoom > before && stage.Zoom < stepTarget - 0.0001f,
                "Wheel zoom applied the whole wheel step at once instead of interpolating it.");
            AssertTimeline(PointsWithin(anchorWorld, stage.ScreenToWorld(anchor), 0.05f),
                "Smooth wheel zoom moved the world point under the cursor.");
            Settle();
            AssertTimeline(!stage.SmoothZoomActive, "Smooth wheel zoom never settled.");
            AssertTimeline(Math.Abs(stage.Zoom - stepTarget) < 0.001f,
                "Smooth wheel zoom did not converge on the exact wheel step target.");
            AssertTimeline(presentedFrames >= 4,
                "Smooth wheel zoom presented too few interpolated frames to look continuous.");
            AssertTimeline(PointsWithin(anchorWorld, stage.ScreenToWorld(anchor), 0.05f),
                "Settled wheel zoom moved the world point under the cursor.");

            // 反向滚轮必须精确回到起始缩放：平滑层不能引入累积漂移。
            Scroll(-120);
            Settle();
            AssertTimeline(Math.Abs(stage.Zoom - before) < 0.001f,
                "Reverse smooth wheel zoom drifted away from the starting zoom.");
            checkTip = false;
            AssertTimeline(missedTipFrames == 0,
                $"Brush tip was missing, displaced or incorrectly scaled in {missedTipFrames}/{tipFrames} smooth zoom frames.");
            tool.SetValue(form, originalTool);
            brushWidth.SetValue(form, originalWidth);

            // 部分刻度累积：两次 60 与一次 120 必须落在同一个目标上。
            Scroll(60);
            Scroll(60);
            Settle();
            var composed = stage.Zoom;
            stage.SetVisibleWorldWidth(4000);
            Scroll(120);
            Settle();
            AssertTimeline(Math.Abs(stage.Zoom - composed) < 0.001f,
                "Partial wheel deltas did not compose into the same smooth zoom target.");

            // 程序化缩放（工具栏、快捷键、状态恢复）保持即时语义并结束平滑会话。
            Scroll(120);
            stage.ZoomAt(anchor, 1.5f, interactivePreview: true);
            AssertTimeline(!stage.SmoothZoomActive, "Programmatic zoom left a smooth wheel session running.");

            var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
            tabs.SelectedView = WorkspaceView.SceneEditor;
            Application.DoEvents();
            AssertTimeline(stage.UsesSpatialFrontProjection
                && RequireMethod(typeof(MainForm), "IsShotDirectorContext").Invoke(form, null) is false,
                "Expected the ordinary scene editor before adding a shot.");
            CheckReferenceStep("Scene editor front");
            stage.SetReferenceViewDirection(ReferenceViewDirection.Right, ReferenceCameraMotion.Immediate);
            CheckReferenceStep("Scene editor side");
            stage.SetReferenceViewDirection(ReferenceViewDirection.Front, ReferenceCameraMotion.Immediate);

            var definition = (SceneDefinition)RequireMethod(typeof(MainForm), "ActiveScene").Invoke(form, null)!;
            var projection = definition.Camera.Projection;
            definition.Camera.Projection = CameraProjection.Orthographic;
            stage.ConfigureReferenceView(definition, SceneDimension.ThreeD);
            CheckReferenceStep("Orthographic");
            definition.Camera.Projection = CameraProjection.Perspective;
            stage.ConfigureReferenceView(definition, SceneDimension.ThreeD);
            CheckReferenceStep("Perspective", dolly: true);
            Scroll(120);
            var interruptedDistance = stage.ReferenceDistance;
            CheckReferenceStep("Perspective Ctrl+wheel", zoomOnly: true);
            AssertTimeline(stage.ReferenceDistance == interruptedDistance,
                "Switching to projection zoom continued an earlier dolly.");
            Scroll(-120);
            stage.ZoomReferenceCamera(1.1f);
            AssertTimeline(!stage.SmoothZoomActive, "Immediate camera zoom left a dolly running.");

            definition.Camera.Projection = projection;
            stage.ConfigureReferenceView(definition, SceneDimension.TwoD);
            RequireMethod(typeof(MainForm), "AddSceneShot").Invoke(form, null);
            Application.DoEvents();
            AssertTimeline(RequireMethod(typeof(MainForm), "IsShotDirectorContext").Invoke(form, null) is true,
                "Adding a shot did not activate the director.");
            CheckReferenceStep("Director front");
            Console.WriteLine(FormattableString.Invariant(
                $"smooth_wheel_zoom=frames={presentedFrames},step={StageControl.WheelZoomStepBase:0.###},brush_tip_frames={tipFrames}"));
        }
        finally { stage.FrameRendered -= countFrame; }

        void CheckReferenceStep(string view, bool dolly = false, bool zoomOnly = false)
        {
            void Input(int delta)
            {
                if (zoomOnly) stage.ScrollReferenceCamera(delta, zoomOnly: true);
                else Scroll(delta);
            }
            var start = stage.CaptureReferenceCameraFrameForPersistence();
            var targetScale = dolly ? start.ZoomScale
                : Math.Clamp(start.ZoomScale * (1f / StageControl.ReferenceWheelDollyBase), 0.25f, 8f);
            var targetDistance = dolly
                ? Math.Clamp(start.Distance * StageControl.ReferenceWheelDollyBase, 2000f, 80000f)
                : start.Distance;
            cameraSamples.Clear();
            Input(120);
            AssertTimeline(stage.SmoothZoomActive && (dolly
                    ? stage.ReferenceDistance < start.Distance && stage.ReferenceDistance > targetDistance
                    : stage.ReferenceZoomScale > start.ZoomScale && stage.ReferenceZoomScale < targetScale),
                $"{view} wheel skipped the intermediate values.");
            Settle();
            var finish = stage.CaptureReferenceCameraFrameForPersistence();
            AssertTimeline(!stage.SmoothZoomActive && finish.ZoomScale == targetScale && finish.Distance == targetDistance
                && ReferenceTargetDistance(start, finish) < 0.01f
                && cameraSamples.Count >= 4,
                $"{view} wheel did not settle smoothly at the exact target with the same view center.");
            Input(-120);
            Settle();
            var reversed = stage.CaptureReferenceCameraFrameForPersistence();
            AssertTimeline(!stage.SmoothZoomActive && CameraParametersNear(start, reversed)
                && ReferenceTargetDistance(start, reversed) < 0.01f, $"{view} reverse wheel drifted.");
        }
    }

    private static void RunDenseSelectionPanRenderRegressionCore()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        var owners = new List<int>();
        var hits = new List<DrawingElementHit>();
        for (var index = 0; index < 373; index++)
        {
            var center = new PointF(index % 24 * 420 - 4800, index / 24 * 300 - 2250);
            var contour = Enumerable.Range(0, 16).Select(vertex => new PointF(
                center.X + 180 * MathF.Cos(vertex * MathF.Tau / 16),
                center.Y + 180 * MathF.Sin(vertex * MathF.Tau / 16))).ToArray();
            var owner = scene.AppendPathObjectContours(0, [contour], 2, Color.SlateGray, Color.Black, 16);
            owners.Add(owner);
            hits.Add(new DrawingElementHit(new DrawingElementKey(owner, DrawingElementKind.Fill, 0), 0, 0, 1));
            hits.Add(new DrawingElementHit(new DrawingElementKey(owner, DrawingElementKind.BoundaryStroke, 0), 0, 0, 1));
        }
        scene.CompleteDeferredBuild();
        using var host = new Form { ClientSize = new Size(1920, 1080), ShowInTaskbar = false };
        using var stage = new StageControl(scene) { Dock = DockStyle.Fill };
        host.Controls.Add(stage);
        host.Show();
        stage.SetVisibleWorldWidth(14000);
        Application.DoEvents();
        Measure("unselected");
        stage.SetSelectionState(owners, owners[^1], hits, hits[^1]);
        stage.Refresh();
        var coldGeometryBuilds = ((Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!).SelectionGeometryBuilds;
        for (var idleFrame = 0; idleFrame < 8; idleFrame++)
        {
            RequireMethod(typeof(StageControl), "TickSelectionHighlight").Invoke(stage, null);
            stage.Refresh();
        }
        RequireField(typeof(StageControl), "_selectionHighlightPhase").SetValue(stage, 0f);
        stage.InvalidateOverlay();
        stage.Refresh();
        var firstPanStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        stage.Capture = true;
        stage.Pan(2, 0);
        stage.Refresh();
        Console.WriteLine($"dense_selection_first_pan_ms={System.Diagnostics.Stopwatch.GetElapsedTime(firstPanStarted).TotalMilliseconds:F3}");
        AssertTimeline(((Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!).SelectionGeometryBuilds == coldGeometryBuilds,
            "Idle highlights or the first pan rebuilt unchanged geometry.");
        Measure("selected");
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var builds = renderer.SelectionCommandBuilds;
        var pulse = stage.SelectionHighlightPulse;
        RequireMethod(typeof(StageControl), "TickSelectionHighlight").Invoke(stage, null);
        AssertTimeline(stage.SelectionHighlightPulse == pulse, "Captured pan changed selection pulse.");
        stage.Pan(30, -20);
        stage.Refresh();
        if (renderer.ExplicitGpuDeviceActive)
        {
            AssertTimeline(renderer.SelectionCommandBuilds == builds && renderer.SelectionCommandReuses >= 24,
                "Dense selection pan rebuilt commands instead of replaying them.");
            var cachedPixels = ReadSelectionPixels("DrawSelection");
            var rebuiltPixels = ReadSelectionPixels("DrawSelectionCore");
            var maximumError = 0;
            long totalError = 0;
            var changedChannels = 0;
            for (var index = 0; index < cachedPixels.Length; index++)
            for (var shift = 0; shift < 32; shift += 8)
            {
                var error = Math.Abs((cachedPixels[index] >>> shift & 255) - (rebuiltPixels[index] >>> shift & 255));
                maximumError = Math.Max(maximumError, error);
                totalError += error;
                if (error > 0) changedChannels++;
            }
            Console.WriteLine($"dense_selection_pan_pixel_error={maximumError},gpu={renderer.GpuAdapterName},size={stage.Width}x{stage.Height}");
            Console.WriteLine($"dense_selection_pan_pixel_mean={(double)totalError / (cachedPixels.Length * 4):F6},changed_channels={changedChannels}");
            RequireMethod(typeof(Direct2DStageRenderer), "ClearSelectionCommands").Invoke(renderer, null);
            var freshPixels = ReadSelectionPixels("DrawSelection");
            var freshError = 0;
            var replayError = 0;
            for (var index = 0; index < freshPixels.Length; index++)
            for (var shift = 0; shift < 32; shift += 8)
            {
                freshError = Math.Max(freshError, Math.Abs((freshPixels[index] >>> shift & 255) - (rebuiltPixels[index] >>> shift & 255)));
                replayError = Math.Max(replayError, Math.Abs((freshPixels[index] >>> shift & 255) - (cachedPixels[index] >>> shift & 255)));
            }
            Console.WriteLine($"dense_selection_pan_fresh_pixel_error={freshError}");
            Console.WriteLine($"dense_selection_pan_replay_pixel_error={replayError}");
            AssertTimeline(replayError <= 8, "Translated selection commands differ from freshly recorded selection pixels.");
            AssertTimeline(maximumError <= 8 && freshError <= 8
                && (double)totalError / (cachedPixels.Length * 4) <= 0.001,
                "Selection commands changed selection coverage beyond Direct2D antialiasing precision.");
            stage.InvalidateOverlay();
            stage.Refresh();
            AssertTimeline(renderer.SelectionCommandBuilds > builds, "Overlay updates retained stale commands.");
            builds = renderer.SelectionCommandBuilds;
            stage.Capture = false;
            scene.TransformObjects([owners[0]], point => new PointF(point.X + 20, point.Y));
            stage.Pan(2, 0);
            stage.Refresh();
            AssertTimeline(renderer.SelectionCommandBuilds > builds, "Geometry changes retained stale commands.");
            builds = renderer.SelectionCommandBuilds;
            stage.SetSelectionState(owners.Take(100), owners[99], hits.Take(200));
            stage.Refresh();
            AssertTimeline(renderer.SelectionCommandBuilds > builds, "Selection changes retained stale commands.");
            builds = renderer.SelectionCommandBuilds;
            stage.ZoomAt(new Point(stage.Width / 2, stage.Height / 2), 1.05f);
            stage.Refresh();
            AssertTimeline(renderer.SelectionCommandBuilds > builds,
                "Non-interactive zoom did not rebuild exact selection commands.");
            builds = renderer.SelectionCommandBuilds;
            renderer.ReleaseTarget();
            stage.Refresh();
            AssertTimeline(renderer.SelectionCommandBuilds > builds && stage.LastFrameUsedDirect2D,
                "Device reset failed to recreate selection commands.");
            builds = renderer.SelectionCommandBuilds;
            stage.Scene.LayerOpacity[0] = 0.5f;
            stage.Pan(2, 0);
            stage.Refresh();
            AssertTimeline(renderer.SelectionCommandBuilds > builds, "Layer changes retained stale commands.");
            var previousFrame = stage.Frame;
            builds = renderer.SelectionCommandBuilds;
            stage.Frame++;
            stage.Pan(2, 0);
            stage.Refresh();
            AssertTimeline(renderer.SelectionCommandBuilds > builds, "Frame changes retained stale commands.");
            stage.Frame = previousFrame;
            builds = renderer.SelectionCommandBuilds;
            host.ClientSize = new Size(1600, 900);
            stage.Refresh();
            AssertTimeline(renderer.SelectionCommandBuilds > builds, "Resize retained stale commands.");
        }
        stage.Capture = false;
        scene.LayerOpacity[0] = 1;
        stage.SetSelectionState(owners, owners[^1], hits, hits[^1]);
        host.ClientSize = new Size(1920, 1080);
        stage.SetVisibleWorldWidth(14000);
        stage.Refresh();
        MeasureZoom();
        host.Close();

        int[] ReadSelectionPixels(string drawMethod)
        {
            var gpu = (StageGpuDevice)RequireField(typeof(Direct2DStageRenderer), "_gpuDevice").GetValue(renderer)!;
            var outputProperties = new Vortice.Direct2D1.BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96, 96, Vortice.Direct2D1.BitmapOptions.Target);
            using var output = gpu.Context.CreateBitmap(new Vortice.Mathematics.SizeI(stage.Width, stage.Height), IntPtr.Zero, 0, outputProperties);
            using var previousTarget = gpu.Context.Target;
            var transform = gpu.Context.Transform;
            gpu.Context.Target = output;
            gpu.Context.Transform = System.Numerics.Matrix3x2.Identity;
            gpu.Context.BeginDraw();
            try
            {
                gpu.Context.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 0));
                RequireMethod(typeof(Direct2DStageRenderer), drawMethod).Invoke(renderer, [stage]);
            }
            finally
            {
                gpu.Context.EndDraw().CheckError();
                gpu.Context.Target = previousTarget;
                gpu.Context.Transform = transform;
            }
            var properties = new Vortice.Direct2D1.BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96, 96, Vortice.Direct2D1.BitmapOptions.CpuRead | Vortice.Direct2D1.BitmapOptions.CannotDraw);
            using var readable = gpu.Context.CreateBitmap(new Vortice.Mathematics.SizeI(stage.Width, stage.Height), IntPtr.Zero, 0, properties);
            readable.CopyFromBitmap(output).CheckError();
            var mapped = readable.Map(Vortice.Direct2D1.MapOptions.Read);
            try
            {
                var result = new int[stage.Width * stage.Height];
                for (var row = 0; row < stage.Height; row++)
                    System.Runtime.InteropServices.Marshal.Copy(mapped.Bits + (int)mapped.Pitch * row,
                        result, row * stage.Width, stage.Width);
                return result;
            }
            finally { readable.Unmap(); }
        }

        void MeasureZoom()
        {
            var anchor = new Point(stage.Width / 2 + 40, stage.Height / 2 - 20);
            var geometryBuilds = renderer.SelectionGeometryBuilds;
            var geometryKeyBefore = RequireField(typeof(Direct2DStageRenderer), "_selectionGeometryKey").GetValue(renderer);
            var commandBuilds = renderer.SelectionCommandBuilds;
            var zoomPulse = stage.SelectionHighlightPulse;
            var commandTime = 0d;
            var presentTime = 0d;
            var timings = new List<double>();
            for (var frame = 0; frame < 132; frame++)
            {
                var before = stage.ScreenToWorld(anchor);
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                stage.ZoomAt(anchor, frame % 2 == 0 ? 1.12f : 1f / 1.12f, interactivePreview: true);
                PaintStage(stage);
                RequireMethod(typeof(StageControl), "TickSelectionHighlight").Invoke(stage, null);
                AssertTimeline(stage.SelectionHighlightPulse == zoomPulse, "Interactive zoom changed selection pulse.");
                if (frame >= 12)
                {
                    timings.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    commandTime += renderer.LastCommandMilliseconds;
                    presentTime += renderer.LastPresentMilliseconds;
                }
                var after = stage.ScreenToWorld(anchor);
                AssertTimeline(Math.Abs(before.X - after.X) < 0.05f && Math.Abs(before.Y - after.Y) < 0.05f,
                    "Dense zoom moved the world point under the pointer.");
            }
            timings.Sort();
            var p95 = timings[(int)Math.Ceiling(timings.Count * 0.95) - 1];
            Console.WriteLine($"dense_zoom_selected:avg_ms={timings.Average():F3},p95_ms={p95:F3},max_ms={timings[^1]:F3},drawn={stage.LastStats.DrawnObjects},frames={timings.Count}");
            Console.WriteLine($"dense_zoom_measurement_commands_avg_ms={commandTime / timings.Count:F3},present_avg_ms={presentTime / timings.Count:F3},geometry_builds={renderer.SelectionGeometryBuilds - geometryBuilds},command_builds={renderer.SelectionCommandBuilds - commandBuilds}");
            Console.WriteLine($"dense_selection_zoom_budget_met={(timings.Average() <= 16.667 && p95 <= 16.667).ToString().ToLowerInvariant()}");
            AssertTimeline(timings.Average() <= 16.667 && p95 <= 16.667,
                "Dense selected-object zoom exceeded the 60 FPS frame-time budget.");
            AssertTimeline(renderer.SelectionCommandBuilds == commandBuilds,
                "Dense zoom rebuilt unchanged selection commands during wheel frames.");
            AssertTimeline(stage.LastStats.DrawnObjects == owners.Count,
                "Dense all-selected zoom omitted authored objects from the current full-geometry path.");
            // Exercise the real idle-completion path instead of explicitly invalidating
            // unchanged world-space geometry with Stage.Invalidate().
            RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
            stage.Refresh();
            Console.WriteLine($"dense_zoom_geometry_builds={renderer.SelectionGeometryBuilds - geometryBuilds},reuses={renderer.SelectionGeometryReuses}");
            Console.WriteLine($"dense_zoom_commands_ms={commandTime / timings.Count:F3},present_ms={presentTime / timings.Count:F3},details={renderer.LastLodDetailObjectDraws},tiles={stage.LastStats.TileDraws}");
            AssertTimeline(renderer.SelectionGeometryBuilds == geometryBuilds,
                $"Zoom rebuilt unchanged selection geometry: before={geometryKeyBefore}, after={RequireField(typeof(Direct2DStageRenderer), "_selectionGeometryKey").GetValue(renderer)}.");
            AssertTimeline(!stage.SelectionZoomPreviewActive, "Zoom completion retained the selection navigation preview.");
            AssertTimeline(stage.LastStats.DrawnObjects == 373, "Dense all-selected zoom did not render all objects.");
            foreach (var factor in new[] { 1.12f, 0.89f, 1.6f, 0.6f })
            {
                stage.ZoomAt(anchor, factor, interactivePreview: true);
                stage.Refresh();
                var fastPixels = ReadSelectionPixels("DrawSelectionCore");
                RequireField(typeof(StageControl), "_selectionZoomPreviewActive").SetValue(stage, false);
                var referencePixels = ReadSelectionPixels("DrawSelectionCore");
                var error = 0;
                long total = 0;
                for (var index = 0; index < fastPixels.Length; index++)
                for (var shift = 0; shift < 32; shift += 8)
                {
                    var delta = Math.Abs((fastPixels[index] >>> shift & 255) - (referencePixels[index] >>> shift & 255));
                    error = Math.Max(error, delta);
                    total += delta;
                }
                Console.WriteLine($"dense_zoom_pixel_error={error},mean={(double)total / (fastPixels.Length * 4):F6},zoom={stage.Zoom:F3}");
                AssertTimeline(error <= 8 && (double)total / (fastPixels.Length * 4) <= 0.001,
                    "Zoom command replay changed selection stroke width or coverage.");
            }
            // Use an individual outline so this exercises the per-element world geometry cache.
            var editHit = hits[hits.Count / 2];
            var editOwner = editHit.Key.ObjectIndex;
            stage.SetSelectionState([editOwner], editOwner, [editHit], editHit);
            PaintStage(stage);
            var editBuilds = renderer.SelectionGeometryBuilds;
            scene.X[editOwner] += 40;
            stage.Invalidate();
            PaintStage(stage);
            AssertTimeline(renderer.SelectionGeometryBuilds > editBuilds, "Raw object edits retained stale world geometry.");
            stage.SetSelectionState(owners.Take(100), owners[99], hits.Take(200));
            stage.Refresh();
            stage.ZoomAt(anchor, 1.12f, interactivePreview: true);
            AssertTimeline(stage.ZoomLodPreviewActive, "Partial selection disabled the existing zoom LOD policy.");
            RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
            AssertTimeline(!stage.SelectionZoomPreviewActive && !stage.ZoomLodPreviewActive,
                "Zoom navigation did not clean up after completion.");
        }

        void Measure(string label)
        {
            for (var warmup = 0; warmup < 12; warmup++) { stage.Pan(1, 0); stage.Refresh(); }
            var timings = new List<double>();
            for (var frame = 0; frame < 120; frame++)
            {
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                stage.Pan(frame % 2 == 0 ? 2 : -2, 0);
                stage.Refresh();
                timings.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            timings.Sort();
            var p95 = timings[(int)Math.Ceiling(timings.Count * 0.95) - 1];
            Console.WriteLine($"dense_pan_{label}:avg_ms={timings.Average():F3},p95_ms={p95:F3},max_ms={timings[^1]:F3},d2d={stage.LastFrameUsedDirect2D},drawn={stage.LastStats.DrawnObjects},frames={timings.Count}");
            AssertTimeline(stage.LastStats.DrawnObjects == 373, "Dense pan fixture did not render every object.");
            if (label == "selected")
                Console.WriteLine($"dense_selection_pan_budget_met={(timings.Average() <= 16.667 && p95 <= 16.667).ToString().ToLowerInvariant()}");
        }
    }

    private static void RunSelectedBoundaryPanCacheRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        var selected = new List<DrawingElementHit>();
        for (var index = 0; index < 96; index++)
        {
            var owner = scene.AppendObject(0, new PointF(index % 16 * 300, index / 16 * 300),
                new SizeF(240, 160), 0, 2, Color.CornflowerBlue, Color.Black, 8, ShapeKind.Ellipse);
            selected.Add(new DrawingElementHit(new DrawingElementKey(owner, DrawingElementKind.BoundaryStroke, 0), 0, 0, 1));
        }
        scene.CompleteDeferredBuild();
        using var stage = new StageControl(scene) { Size = new Size(960, 640) };
        var lines = new List<DrawingElementKey>();
        for (var index = 0; index < 96; index++)
        {
            var owner = scene.AppendObject(0, new PointF(index % 16 * 300, 2400 + index / 16 * 300),
                new SizeF(240, 160), 0, 2, Color.Black, Color.Black, 8, ShapeKind.Line);
            lines.Add(new DrawingElementKey(owner, DrawingElementKind.Stroke, 0));
        }
        scene.CompleteDeferredBuild();
        foreach (var key in lines)
            AssertTimeline(scene.TryGetLinePartEndpointStyles(key, 0, out _, out _), "Line endpoint fixture was not editable.");
        var warmedStrokeBuilds = scene.StrokeSplitCacheBuilds;
        foreach (var hit in selected)
        {
            AssertTimeline(scene.TryGetBoundaryBezierSegment(hit, 0, out _), "Ellipse boundary fixture was not editable.");
            scene.GetBoundaryParts(hit.Key.ObjectIndex, 0);
            AssertTimeline(scene.TryGetLinePartEndpointStyles(hit.Key, 0, out _, out _), "Boundary endpoint styles were unavailable.");
        }
        var warmedBuilds = scene.BoundaryStrokePartCacheBuilds;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (var frame = 0; frame < 24; frame++)
        {
            stage.Pan(3, -2);
            foreach (var key in lines)
                scene.TryGetLinePartEndpointStyles(key, 0, out _, out _);
            foreach (var hit in selected)
            {
                scene.TryGetBoundaryBezierSegment(hit, 0, out _);
                scene.GetBoundaryParts(hit.Key.ObjectIndex, 0);
                scene.TryGetLinePartEndpointStyles(hit.Key, 0, out _, out _);
            }
        }
        timer.Stop();
        AssertTimeline(scene.BoundaryStrokePartCacheBuilds == warmedBuilds,
            "Canvas pan rebuilt unchanged selected boundary topology.");
        AssertTimeline(scene.StrokeSplitCacheBuilds == warmedStrokeBuilds,
            "Canvas pan rebuilt unchanged selected line topology.");
        scene.TransformObjects([selected[0].Key.ObjectIndex], point => new PointF(point.X + 20, point.Y));
        scene.TryGetBoundaryBezierSegment(selected[0], 0, out _);
        AssertTimeline(scene.BoundaryStrokePartCacheBuilds > warmedBuilds, "Geometry edits did not invalidate selected boundary topology.");
        scene.TryGetLinePartEndpointStyles(lines[0], 0, out _, out _);
        AssertTimeline(scene.StrokeSplitCacheBuilds > warmedStrokeBuilds, "Geometry edits did not invalidate selected line topology.");
        Console.WriteLine($"selected_boundary_pan_cache=ok,objects=192,frames=24,rebuilds=0,query_ms={timer.Elapsed.TotalMilliseconds:F3}");
    }

    private static void RunConsecutiveBoundaryArcPointerRegression()
    {
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var settings = (DrawSettings)RequireField(typeof(MainForm), "_drawSettings").GetValue(form)!;
        settings.SnapEnabled = false;
        stage.Size = new Size(960, 640);
        stage.CreateControl();
        stage.SetVisibleWorldWidth(1200);
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
        scene.CreateEmpty();
        var rectangle = scene.AddObject(0, PointF.Empty, new SizeF(400, 300), 0, 0,
            Color.Teal, Color.Black, 4, ShapeKind.Rectangle);
        scene.CompleteDeferredBuild();
        AssertTimeline(scene.TryConvertFillToBezierPath(rectangle, rebuildGeometryIndex: false),
            "Boundary arc fixture has no editable contour.");
        scene.TryGetPathBezierWorldContours(rectangle, out var originalContours);
        var anchors = originalContours[0].Select(node => node.Anchor).ToArray();
        var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");
        var doubleClick = RequireMethod(typeof(MainForm), "StageMouseDoubleClick");
        var arcField = RequireField(typeof(MainForm), "_fillEdgeNoUiArc");
        var preSelectField = RequireField(typeof(MainForm), "_fillEdgePreSelect");
        foreach (var partIndex in new[] { 0, 2, 1 })
        {
            var start = anchors[partIndex];
            var end = anchors[(partIndex + 1) % anchors.Length];
            var press = Point.Round(stage.WorldToScreen((start.X + end.X) / 2, (start.Y + end.Y) / 2));
            var drag = new Point(press.X + 18, press.Y + 18);
            var clicks = partIndex == 1 ? 2 : 1;
            mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, clicks, press.X, press.Y, 0)]);
            AssertTimeline(preSelectField.GetValue(form) is not null,
                $"Unselected rectangle edge {partIndex} did not arm curvature editing after the previous bend.");
            if (clicks == 2)
            {
                doubleClick.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 2, press.X, press.Y, 0)]);
                AssertTimeline(stage.SelectedElements.Count == 1,
                    "A rapid boundary press selected connected strokes while curvature editing was armed.");
            }
            mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, drag.X, drag.Y, 0)]);
            AssertTimeline(scene.TryGetPathBezierWorldContours(rectangle, out var firstDragContours)
                && firstDragContours[0][partIndex].OutgoingControl != originalContours[0][partIndex].OutgoingControl,
                "The first boundary drag sample did not update the curve.");
            mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, press.X, press.Y, 0)]);
            AssertTimeline(scene.TryGetPathBezierWorldContours(rectangle, out var returnedContours)
                && returnedContours[0][partIndex].OutgoingControl == originalContours[0][partIndex].OutgoingControl
                && returnedContours[0][(partIndex + 1) % anchors.Length].IncomingControl
                    == originalContours[0][(partIndex + 1) % anchors.Length].IncomingControl,
                "Returning a boundary bend to the press position did not restore its original controls.");
            mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, drag.X + 8, drag.Y + 8, 0)]);
            AssertTimeline(arcField.GetValue(form) is not null, "Boundary bend became a selection move.");
            if (clicks == 2)
                doubleClick.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 2, drag.X + 8, drag.Y + 8, 0)]);
            mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, drag.X + 16, drag.Y + 16, 0)]);
            AssertTimeline(scene.ObjectCount == 1,
                $"Consecutive boundary bend {partIndex} detached the rectangle: objects={scene.ObjectCount}.");
            AssertTimeline(scene.TryGetPathBezierWorldContours(rectangle, out var contours)
                && contours[0].Select(node => node.Anchor).SequenceEqual(anchors),
                "Consecutive boundary bends moved rectangle anchors.");
            AssertTimeline(contours[0][partIndex].OutgoingControl != originalContours[0][partIndex].OutgoingControl,
                $"Rectangle edge {partIndex} did not retain its curvature edit.");
            AssertTimeline(contours[0][partIndex].OutgoingControl != firstDragContours[0][partIndex].OutgoingControl,
                "Boundary bending ignored the final release displacement.");
            AssertTimeline(arcField.GetValue(form) is null && preSelectField.GetValue(form) is null,
                "Boundary bend retained pointer state after release.");
        }
        scene.TryGetPathBezierWorldContours(rectangle, out var beforeDetach);
        var detachedPart = 1;
        var detachedNode = beforeDetach[0][detachedPart];
        var nextDetachedNode = beforeDetach[0][(detachedPart + 1) % anchors.Length];
        var detachWorld = new PointF(
            (detachedNode.Anchor.X + 3 * detachedNode.OutgoingControl.X
                + 3 * nextDetachedNode.IncomingControl.X + nextDetachedNode.Anchor.X) / 8,
            (detachedNode.Anchor.Y + 3 * detachedNode.OutgoingControl.Y
                + 3 * nextDetachedNode.IncomingControl.Y + nextDetachedNode.Anchor.Y) / 8);
        var detachPress = Point.Round(stage.WorldToScreen(detachWorld.X, detachWorld.Y));
        stage.ClearHoveredLineElement();
        mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 2, detachPress.X, detachPress.Y, 0)]);
        var pendingDetach = RequireField(typeof(MainForm), "_fillEdgeDetachPending");
        var movingDetach = RequireField(typeof(MainForm), "_fillEdgeDetachMoving");
        AssertTimeline(pendingDetach.GetValue(form) is not null,
            "Moving an edge after three bends did not arm independent detachment.");
        doubleClick.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 2, detachPress.X, detachPress.Y, 0)]);
        AssertTimeline(stage.SelectedElements.Count == 1,
            "A rapid detach press expanded selection to connected boundaries.");
        var detachRelease = new Point(detachPress.X + 35, detachPress.Y - 25);
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, detachRelease.X, detachRelease.Y, 0)]);
        mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, detachRelease.X, detachRelease.Y, 0)]);
        AssertTimeline(scene.ObjectCount == 2 && pendingDetach.GetValue(form) is null
            && movingDetach.GetValue(form) is null && !stage.Capture,
            "Detaching after three bends retained its pointer session.");
        scene.TryGetPathBezierWorldContours(rectangle, out var afterDetach);
        AssertTimeline(beforeDetach[0].SequenceEqual(afterDetach[0]),
            "Detaching after three bends moved the original fill boundary.");
        var detachedLine = scene.ObjectCount - 1;
        scene.TryGetLineEndpoint(detachedLine, true, out var releasedStart);
        scene.TryGetLineEndpoint(detachedLine, false, out var releasedEnd);
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.None, 0, detachRelease.X + 70, detachRelease.Y + 50, 0)]);
        RequireMethod(typeof(MainForm), "FlushLineDragPreview").Invoke(form, null);
        AssertTimeline(scene.TryGetLineEndpoint(detachedLine, true, out var hoveredStart)
            && scene.TryGetLineEndpoint(detachedLine, false, out var hoveredEnd)
            && releasedStart == hoveredStart && releasedEnd == hoveredEnd,
            "A detached edge kept following the mouse after release.");

        RequireMethod(typeof(MainForm), "ClearSelection").Invoke(form, [false]);
        var captureNode = afterDetach[0][0];
        var nextCaptureNode = afterDetach[0][1];
        var captureWorld = new PointF(
            (captureNode.Anchor.X + 3 * captureNode.OutgoingControl.X
                + 3 * nextCaptureNode.IncomingControl.X + nextCaptureNode.Anchor.X) / 8,
            (captureNode.Anchor.Y + 3 * captureNode.OutgoingControl.Y
                + 3 * nextCaptureNode.IncomingControl.Y + nextCaptureNode.Anchor.Y) / 8);
        var capturePress = Point.Round(stage.WorldToScreen(captureWorld.X, captureWorld.Y));
        mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, capturePress.X, capturePress.Y, 0)]);
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, capturePress.X - 20, capturePress.Y - 15, 0)]);
        AssertTimeline(arcField.GetValue(form) is not null, "Capture-loss fixture did not begin a boundary bend.");
        stage.Capture = false;
        RequireMethod(typeof(MainForm), "FinishLostPointerCapture").Invoke(form, null);
        scene.TryGetPathBezierWorldContours(rectangle, out var afterCaptureLoss);
        AssertTimeline(arcField.GetValue(form) is null && preSelectField.GetValue(form) is null
            && afterDetach[0].SequenceEqual(afterCaptureLoss[0]),
            "Capture loss left a boundary bend following the pointer or failed to restore the fill.");
        Console.WriteLine("consecutive_boundary_arc_pointer=ok,rapid_double_click=ok,anchors_unchanged=ok,detach_release=ok,capture_loss=ok");
    }

    private static void RunInteractivePreviewSchedulingRegression()
    {
        using (var cursorStage = new StageControl(new VectorScene()))
        {
            var presentationRevision = cursorStage.BasePresentationRevision;
            var selectionRevision = cursorStage.SelectionRenderRevision;
            cursorStage.SetFillToolCursor(new Point(20, 30), Color.Coral);
            var systemCursor = cursorStage.Cursor;
            var cursorSize = Math.Clamp((int)MathF.Round(32f * cursorStage.DeviceDpi / 96f), 32, 128);
            AssertTimeline(systemCursor != Cursors.Cross
                && systemCursor.HotSpot == new Point(cursorSize / 2, cursorSize / 2),
                "Fill did not install a system cursor with its original pointer hotspot.");
            foreach (var background in new[] { Color.White, Color.Magenta })
            {
                using var cursorImage = CaptureBenchmarkCursor(systemCursor, cursorSize, background);
                AssertTimeline(cursorImage.GetPixel(0, 0).ToArgb() == background.ToArgb()
                    && cursorImage.GetPixel(cursorSize - 1, cursorSize - 1).ToArgb() == background.ToArgb(),
                    "The fill system cursor replaced its transparent background with an opaque rectangle.");
                var bucketPixel = cursorImage.GetPixel(cursorSize * 14 / 32, cursorSize * 7 / 32);
                AssertTimeline(bucketPixel.ToArgb() != background.ToArgb()
                    && bucketPixel.R > bucketPixel.G && bucketPixel.R > bucketPixel.B
                    && bucketPixel.B > Color.Coral.B,
                    $"The fill system cursor lost its colored bucket or alpha-blended interior: background={background}, pixel={bucketPixel}, size={cursorSize}, dpi={cursorStage.DeviceDpi}, nativeSize={systemCursor.Size}.");
            }
            cursorStage.SetFillToolCursor(new Point(80, 90), Color.Coral);
            AssertTimeline(ReferenceEquals(cursorStage.Cursor, systemCursor)
                && cursorStage.FillToolCursorScreen == new Point(80, 90),
                "Moving the fill cursor recreated the system cursor or lost its latest position.");
            cursorStage.SetFillToolCursor(new Point(80, 90), Color.Blue);
            AssertTimeline(!ReferenceEquals(cursorStage.Cursor, systemCursor)
                && cursorStage.FillToolCursorColor.ToArgb() == Color.Blue.ToArgb(),
                "Changing the fill color did not refresh the cached system cursor.");
            cursorStage.ClearFillToolCursor();
            AssertTimeline(!cursorStage.FillToolCursorVisible && cursorStage.Cursor == Cursors.Cross
                && cursorStage.BasePresentationRevision == presentationRevision
                && cursorStage.SelectionRenderRevision == selectionRevision,
                "Fill cursor motion, color changes or cleanup invalidated the Stage or retained the custom cursor.");
        }
        AssertTimeline(
            !StageControl.ShouldSynchronouslyPresentInteractiveFrame(false, false, true, 5.499)
            && StageControl.ShouldSynchronouslyPresentInteractiveFrame(false, false, true, 5.5)
            && StageControl.ShouldSynchronouslyPresentInteractiveFrame(true, false, true, 0)
            && StageControl.ShouldSynchronouslyPresentInteractiveFrame(false, false, false, 0)
            && !StageControl.ShouldSynchronouslyPresentInteractiveFrame(true, true, true, 100),
            "Interactive presentation lost its 5.5 ms gate, immediate first/final frame, or deferred-release protection.");

        using var form = new MainForm { ShowInTaskbar = false };
        _ = form.Handle;
        var queue = RequireMethod(typeof(MainForm), "QueueFillEdgeBezierPointer");
        var apply = RequireMethod(typeof(MainForm), "ApplyPostedFrameCoalescedWork");
        var reset = RequireMethod(typeof(MainForm), "ResetLineDragPreview");
        var pending = RequireField(typeof(MainForm), "_pendingFillEdgeBezierWorld");
        var generation = RequireField(typeof(MainForm), "_frameWorkGeneration");
        var posted = RequireField(typeof(MainForm), "_postedFrameWorkGeneration");
        var timer = (System.Windows.Forms.Timer)RequireField(typeof(MainForm), "_lineDragPreviewTimer").GetValue(form)!;
        timer.Start();
        var initialGeneration = (int)generation.GetValue(form)!;
        for (var index = 0; index < 64; index++)
            queue.Invoke(form, [new PointF(index, -index)]);
        AssertTimeline(
            pending.GetValue(form) is PointF latest && latest == new PointF(63, -63)
            && (int)posted.GetValue(form)! == initialGeneration,
            "A Bezier pointer burst did not retain its latest input and post work while the fallback timer was running.");
        apply.Invoke(form, [initialGeneration]);
        AssertTimeline(pending.GetValue(form) is null && (int)posted.GetValue(form)! == -1,
            "Posted Bezier work did not consume its pending input without a timer tick.");

        queue.Invoke(form, [new PointF(80, 90)]);
        reset.Invoke(form, null);
        AssertTimeline(pending.GetValue(form) is null && !timer.Enabled,
            "Reset retained a pending Bezier update or fallback timer.");
        timer.Start();
        var currentGeneration = (int)generation.GetValue(form)!;
        queue.Invoke(form, [new PointF(120, 140)]);
        apply.Invoke(form, [initialGeneration]);
        AssertTimeline(
            pending.GetValue(form) is PointF current && current == new PointF(120, 140)
            && (int)posted.GetValue(form)! == currentGeneration,
            "A cancelled gesture's callback consumed or unregistered a newer gesture's work.");
        apply.Invoke(form, [currentGeneration]);
        AssertTimeline(pending.GetValue(form) is null,
            "The current gesture's callback could not consume pending input after cancellation.");
        reset.Invoke(form, null);
        var queueHover = RequireMethod(typeof(MainForm), "QueueHoverFeedback");
        var pendingHover = RequireField(typeof(MainForm), "_pendingHoverScreen");
        var tool = RequireField(typeof(MainForm), "_tool");
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        foreach (var mode in new[] { ToolMode.Fill, ToolMode.Text, ToolMode.Eyedropper })
        {
            tool.SetValue(form, mode);
            timer.Start();
            var hoverGeneration = (int)generation.GetValue(form)!;
            for (var index = 0; index < 64; index++)
                queueHover.Invoke(form, [new Point(100 + index, 200 + index)]);
            AssertTimeline(
                pendingHover.GetValue(form) is Point latestHover && latestHover == new Point(163, 263)
                && (int)posted.GetValue(form)! == hoverGeneration,
                $"{mode} hover did not retain its latest input and post work while the fallback timer was running.");
            apply.Invoke(form, [hoverGeneration]);
            AssertTimeline(pendingHover.GetValue(form) is null && (int)posted.GetValue(form)! == -1,
                $"{mode} hover did not consume its latest input without a timer tick.");
            if (mode == ToolMode.Fill)
                AssertTimeline(stage.FillToolCursorScreen == new Point(163, 263) && stage.FillToolCursorVisible,
                    "Posted fill hover did not move the rendered cursor to the latest position.");
            queueHover.Invoke(form, [new Point(180, 280)]);
            reset.Invoke(form, null);
            AssertTimeline(pendingHover.GetValue(form) is null && !timer.Enabled,
                $"{mode} reset retained hover feedback or the fallback timer.");
            timer.Start();
            var nextHoverGeneration = (int)generation.GetValue(form)!;
            queueHover.Invoke(form, [new Point(190, 290)]);
            apply.Invoke(form, [hoverGeneration]);
            AssertTimeline(
                pendingHover.GetValue(form) is Point currentHover && currentHover == new Point(190, 290)
                && (int)posted.GetValue(form)! == nextHoverGeneration,
                $"{mode} stale hover callback consumed or unregistered newer input.");
            apply.Invoke(form, [nextHoverGeneration]);
            AssertTimeline(pendingHover.GetValue(form) is null,
                $"{mode} hover could not consume newer input after cancellation.");
            reset.Invoke(form, null);
        }
        Console.WriteLine("interactive_preview_scheduling=ok,gate_ms=5.5,latest_input=ok,timer_independent=ok,cancelled_callback=ok,tool_hover=ok");
    }

    private static void RunLineToolPreviewCoalescingRegression()
    {
        RunInteractivePreviewSchedulingRegression();
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        ((DrawSettings)RequireField(typeof(MainForm), "_drawSettings").GetValue(form)!).SnapEnabled = false;
        stage.Size = new Size(960, 640);
        stage.CreateControl();
        stage.SetVisibleWorldWidth(1200);
        var activate = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var down = RequireMethod(typeof(MainForm), "StageMouseDown");
        var move = RequireMethod(typeof(MainForm), "StageMouseMove");
        var up = RequireMethod(typeof(MainForm), "StageMouseUp");
        var tick = RequireMethod(typeof(MainForm), "TickLineDragPreview");
        var pending = RequireField(typeof(MainForm), "_pendingLineToolScreen");
        var timer = (System.Windows.Forms.Timer)RequireField(typeof(MainForm), "_lineDragPreviewTimer").GetValue(form)!;
        Point Screen(PointF world) => Point.Round(stage.WorldToScreen(world.X, world.Y));
        void Pointer(System.Reflection.MethodInfo method, Point point) => method.Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
        Point Burst(Point first)
        {
            var latest = first;
            for (var i = 1; i <= 64; i++)
            {
                latest = new Point(first.X + i, first.Y - i);
                Pointer(move, latest);
            }
            return latest;
        }
        (PointF Start, PointF C1, PointF C2, PointF End)[] Geometry() =>
            Enumerable.Range(0, scene.ObjectCount).Select(index =>
            {
                scene.TryGetLineCubic(index, out var start, out var c1, out var c2, out var end);
                return (start, c1, c2, end);
            }).ToArray();

        activate.Invoke(form, [ToolMode.Line]);
        scene.CreateEmpty();
        stage.SetVisibleWorldWidth(stage.ClientSize.Width);
        stage.RestoreViewState(stage.CaptureViewState() with
        {
            CameraX = stage.Width * 0.5f - MathF.Floor(stage.Width * 0.5f),
            CameraY = stage.Height * 0.5f - MathF.Floor(stage.Height * 0.5f)
        });
        var press = Screen(new PointF(-240, 0));
        var first = Screen(new PointF(0, 120));
        Pointer(down, press);
        timer.Start(); // A pending hover tick must not delay the first drawing preview.
        Pointer(move, first);
        var firstEnd = stage.DrawingPreviewEnd;
        AssertTimeline(stage.DrawingPreviewVisible && PointsWithin(firstEnd, stage.ScreenToWorld(first), 1f),
            "The first Line preview was delayed by an already running hover timer.");
        var latest = Burst(first);
        AssertTimeline(stage.DrawingPreviewEnd == firstEnd && scene.ObjectCount == 0,
            "A burst of Line input repeatedly rebuilt its preview or committed scene objects before the next frame.");
        tick.Invoke(form, null);
        AssertTimeline(PointsWithin(stage.DrawingPreviewEnd, stage.ScreenToWorld(latest), 1f)
            && pending.GetValue(form) is null,
            "A Line preview frame did not consume the latest pending pointer position.");
        Pointer(move, new Point(latest.X + 5, latest.Y + 5));
        var release = new Point(latest.X + 30, latest.Y + 20);
        Pointer(up, release);
        AssertTimeline(scene.ObjectCount == 1
            && scene.TryGetLineEndpoint(0, false, out var endpoint)
            && PointsWithin(endpoint, stage.ScreenToWorld(release), 1f)
            && !stage.DrawingPreviewVisible && pending.GetValue(form) is null && !stage.Capture,
            $"A coalesced Line gesture committed an older queued position or retained its preview after release: count={scene.ObjectCount}, endpoint={(scene.TryGetLineEndpoint(0, false, out var actualEnd) ? actualEnd : PointF.Empty)}, expected={stage.ScreenToWorld(release)}, preview={stage.DrawingPreviewVisible}, pending={pending.GetValue(form)}, capture={stage.Capture}.");

        foreach (var corner in new[] { false, true })
        {
            activate.Invoke(form, [ToolMode.Select]);
            RequireMethod(typeof(MainForm), "ClearSelection").Invoke(form, [false]);
            scene.CreateEmpty();
            var line = scene.AddLineSegment(scene.ActiveLayer, new PointF(-240, 0), new PointF(240, 0),
                12, Color.Transparent, Color.Black, 6);
            scene.QuadraticLineEditing[line] = true;
            scene.CompleteDeferredBuild();
            var original = Geometry();
            press = Screen(PointF.Empty);
            RequireField(typeof(MainForm), "_startScreen").SetValue(form, press);
            RequireField(typeof(MainForm), "_startWorld").SetValue(form, stage.ScreenToWorld(press));
            RequireField(typeof(MainForm), "_lastMouse").SetValue(form, press);
            var started = corner
                ? RequireMethod(typeof(MainForm), "BeginLineCornerDrag").Invoke(form, [line, 0.5f])
                : RequireMethod(typeof(MainForm), "BeginArcDrag").Invoke(form, [stage.ScreenToWorld(press), line]);
            AssertTimeline(started is true, "The coalesced Line editing fixture did not start.");
            var beforeFirst = Geometry();
            first = new Point(press.X + 20, press.Y + 25);
            timer.Start();
            Pointer(move, first);
            var firstGeometry = Geometry();
            AssertTimeline(!firstGeometry.SequenceEqual(beforeFirst), "The first Line editing preview was delayed.");
            latest = Burst(first);
            AssertTimeline(Geometry().SequenceEqual(firstGeometry),
                "A burst of arc/corner input changed geometry repeatedly before the next preview frame.");
            tick.Invoke(form, null);
            AssertTimeline(!Geometry().SequenceEqual(firstGeometry) && pending.GetValue(form) is null,
                "An arc/corner preview did not apply its latest queued pointer position.");
            var current = Geometry();
            var grabbedPoint = corner ? current[0].End : new PointF(
                (current[0].Start.X + 3 * current[0].C1.X + 3 * current[0].C2.X + current[0].End.X) / 8,
                (current[0].Start.Y + 3 * current[0].C1.Y + 3 * current[0].C2.Y + current[0].End.Y) / 8);
            AssertTimeline(PointsWithin(grabbedPoint, stage.ScreenToWorld(latest), 1f),
                "The coalesced arc/corner did not place the grabbed curve point at the latest pointer position.");
            Pointer(move, new Point(latest.X + 5, latest.Y + 5));
            RequireMethod(typeof(MainForm), "FinishLostPointerCapture").Invoke(form, null);
            tick.Invoke(form, null);
            AssertTimeline(Geometry().SequenceEqual(original) && pending.GetValue(form) is null && !stage.Capture,
                "Capture loss retained a queued arc/corner update or changed the restored geometry on a later tick.");
        }
        Console.WriteLine("line_tool_preview_coalescing=ok,first_move_immediate=ok,latest_pointer=ok,release_position=ok,capture_loss=ok");
    }

    private static void RunLineEditingPointerRegression()
    {
        RunConsecutiveBoundaryArcPointerRegression();
        RunLinePointerReleaseRegression();
        RunConnectedAnchorCurveDragRegression();
        RunLineToolPreviewCoalescingRegression();
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var settings = (DrawSettings)RequireField(typeof(MainForm), "_drawSettings").GetValue(form)!;
        settings.SnapEnabled = false;
        stage.Size = new Size(960, 640);
        stage.CreateControl();
        stage.SetVisibleWorldWidth(1200);
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
        RequireMethod(typeof(MainForm), "AddDrawnObject").Invoke(form,
            [new PointF(-200, -450), new PointF(200, -450), ToolMode.Line]);
        AssertTimeline(scene.IsQuadraticLine(scene.ObjectCount - 1), "The Line tool did not create a quadratic-editable segment.");
        RequireField(typeof(MainForm), "_penStartWorld").SetValue(form, new PointF(-200, -300));
        RequireField(typeof(MainForm), "_penEndWorld").SetValue(form, new PointF(200, -300));
        RequireField(typeof(MainForm), "_penControlWorld").SetValue(form, new PointF(0, -400));
        AssertTimeline(RequireMethod(typeof(MainForm), "CommitPenSegment").Invoke(form, null) is true
            && scene.IsQuadraticLine(scene.ObjectCount - 1), "Simple Pen did not retain quadratic editing.");
        RequireField(typeof(MainForm), "_traditionalPenCurrentAnchor").SetValue(form, new PointF(-200, 500));
        RequireField(typeof(MainForm), "_traditionalPenPendingAnchor").SetValue(form, new PointF(200, 500));
        RequireField(typeof(MainForm), "_traditionalPenOutgoingHandle").SetValue(form, new PointF(-150, 400));
        RequireField(typeof(MainForm), "_traditionalPenIncomingHandle").SetValue(form, new PointF(150, 600));
        AssertTimeline(RequireMethod(typeof(MainForm), "CommitTraditionalPenSegment").Invoke(form, null) is true
            && !scene.IsQuadraticLine(scene.ObjectCount - 1), "Pen was demoted to quadratic editing.");
        var line = scene.AddCurveSegment(scene.ActiveLayer, new PointF(-200, 0),
            new PointF(0, -150), new PointF(200, 0), 12, Color.Transparent, Color.Black, 6);
        scene.QuadraticLineEditing[line] = true;
        scene.CompleteDeferredBuild();
        var press = Point.Round(stage.WorldToScreen(0, -75));
        var pressWorld = stage.ScreenToWorld(press);
        AssertTimeline(RequireMethod(typeof(MainForm), "BeginArcDrag").Invoke(form, [pressWorld, line]) is true,
            "Quadratic arc drag did not start.");
        var session = RequireField(typeof(MainForm), "_arcDragSession").GetValue(form)!;
        session.GetType().GetProperty("DragExceeded")!.SetValue(session, true);
        var updateArc = RequireMethod(typeof(MainForm), "UpdateArcDrag");
        var originalSecond = new PointF(scene.CurveControl2X[line], scene.CurveControl2Y[line]);
        scene.TryGetLineQuadraticControl(line, out var initial);
        updateArc.Invoke(form, [press]);
        scene.TryGetLineQuadraticControl(line, out var stationary);
        AssertTimeline(PointsWithin(initial, stationary, 0.001f),
            "The first real quadratic arc-drag sample changed the original geometry.");
        AssertTimeline(originalSecond == new PointF(scene.CurveControl2X[line], scene.CurveControl2Y[line]),
            "The first quadratic arc-drag sample rounded its degree-elevated second control.");
        updateArc.Invoke(form, [new Point(press.X + 6, press.Y + 4)]);
        scene.TryGetLineQuadraticControl(line, out var moved);
        AssertTimeline(!PointsWithin(initial, moved, 0.001f), "Quadratic arc drag did not bend the curve.");
        updateArc.Invoke(form, [press]);
        scene.TryGetLineQuadraticControl(line, out var returned);
        AssertTimeline(PointsWithin(initial, returned, 0.001f), "Real quadratic arc drag accumulated drift.");
        AssertTimeline(originalSecond == new PointF(scene.CurveControl2X[line], scene.CurveControl2Y[line]),
            "Returning a quadratic arc drag did not restore the exact original second control.");
        RequireMethod(typeof(MainForm), "CancelArcDrag").Invoke(form, [true]);

        var setSelection = RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]);
        var capture = RequireMethod(typeof(MainForm), "CaptureEditStart");
        var apply = RequireMethod(typeof(MainForm), "ApplyHandleDrag");
        var pointerStartField = RequireField(typeof(MainForm), "_startWorld");
        var handleField = RequireField(typeof(MainForm), "_activeHandle");
        setSelection.Invoke(form, [line, false]);
        var controlScreen = Point.Round(stage.WorldToScreen(initial.X, initial.Y));
        AssertTimeline(stage.HitTestHandle(controlScreen, line) == EditHandleKind.BezierControl,
            "Quadratic fan control was not hittable.");
        handleField.SetValue(form, EditHandleKind.BezierControl);
        var offsetPress = new PointF(initial.X + 3, initial.Y - 2);
        pointerStartField.SetValue(form, offsetPress);
        capture.Invoke(form, [line]);
        apply.Invoke(form, [offsetPress, false]);
        scene.TryGetLineQuadraticControl(line, out stationary);
        AssertTimeline(PointsWithin(initial, stationary, 0.1f),
            "Pressing off-center on the quadratic control snapped it onto the cursor.");

        var cubic = scene.AddCubicCurveSegment(scene.ActiveLayer, new PointF(-200, 200),
            new PointF(-160, 70), new PointF(160, 330), new PointF(200, 200),
            12, Color.Transparent, Color.Black, 6);
        scene.CompleteDeferredBuild();
        setSelection.Invoke(form, [cubic, false]);
        var firstControl = new PointF(scene.CurveControlX[cubic], scene.CurveControlY[cubic]);
        var secondControl = new PointF(scene.CurveControl2X[cubic], scene.CurveControl2Y[cubic]);
        AssertTimeline(stage.HitTestHandle(Point.Round(stage.WorldToScreen(secondControl.X, secondControl.Y)), cubic)
            == EditHandleKind.BezierControl2, "Cubic line lost its independent second control.");
        handleField.SetValue(form, EditHandleKind.BezierControl2);
        pointerStartField.SetValue(form, secondControl);
        capture.Invoke(form, [cubic]);
        apply.Invoke(form, [new PointF(secondControl.X + 20, secondControl.Y + 15), false]);
        AssertTimeline(PointsWithin(firstControl, new PointF(scene.CurveControlX[cubic], scene.CurveControlY[cubic]), 0.001f)
            && !scene.IsQuadraticLine(cubic), "Editing a cubic second control rewrote its first control or degree.");

        stage.SimpleSelectionHighlightEnabled = false;
        using var bitmap = new Bitmap(stage.Width, stage.Height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.FromArgb(176, 166, 166));
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var drawGuides = RequireMethod(typeof(StageControl), "DrawBezierGuides", [typeof(Graphics), typeof(int)]);
            drawGuides.Invoke(stage, [graphics, line]);
            drawGuides.Invoke(stage, [graphics, cubic]);
        }
        var blueControl = bitmap.GetPixel(controlScreen.X, controlScreen.Y);
        AssertTimeline(blueControl.B > blueControl.R + 50 && blueControl.G > blueControl.R + 30,
            "The quadratic fan control did not use the default blue square style.");
        var yellowPixels = 0;
        for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.R > 230 && pixel.G > 200 && pixel.B < 100) yellowPixels++;
            }
        AssertTimeline(yellowPixels > 100, "Quadratic line selection did not render a visible yellow core.");
        var output = Path.Combine(Environment.CurrentDirectory, "artifacts", "validation", "line-editing-overlays.png");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        bitmap.Save(output, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine("line_editing_pointer_regression=ok");
    }

    private static void RunConnectedAnchorCurveDragRegression()
    {
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        ((DrawSettings)RequireField(typeof(MainForm), "_drawSettings").GetValue(form)!).SnapEnabled = false;
        stage.Size = new Size(960, 640);
        stage.CreateControl();
        stage.SetVisibleWorldWidth(stage.ClientSize.Width);
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
        scene.CreateEmpty();
        var outerStart = new PointF(-240, 0);
        var quadraticControl = new PointF(-120, 120);
        var outerEnd = new PointF(240, 240);
        var quadratic = scene.AddCurveSegment(scene.ActiveLayer, outerStart,
            quadraticControl, PointF.Empty, 12, Color.Transparent, Color.Black, 6);
        scene.QuadraticLineEditing[quadratic] = true;
        var cubic = scene.AddCubicCurveSegment(scene.ActiveLayer, PointF.Empty,
            new PointF(120, 0), new PointF(240, 120), outerEnd,
            12, Color.Transparent, Color.Black, 6);
        var straightEnd = new PointF(-240, 240);
        var straight = scene.AddLineSegment(scene.ActiveLayer, PointF.Empty, straightEnd,
            12, Color.Transparent, Color.Black, 6);
        scene.CompleteDeferredBuild();
        // Packed line creation quantizes chord length; preserve the actual baseline endpoints.
        scene.TryGetLineEndpoint(quadratic, true, out outerStart);
        scene.TryGetLineEndpoint(cubic, false, out outerEnd);
        scene.TryGetLineEndpoint(straight, false, out straightEnd);
        scene.TryGetLineCubic(cubic, out _, out var originalC1, out var originalC2, out _);
        scene.SetLineEndpoint(cubic, true, PointF.Empty, outerEnd, originalC1, originalC2, keepStraight: false);
        scene.SetLineEndpoint(straight, true, PointF.Empty, straightEnd, PointF.Empty, PointF.Empty, keepStraight: true);
        scene.RebuildGeometryIndex();
        var endpointFixture = scene.CreateSnapshot();
        RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)])
            .Invoke(form, [quadratic, false]);
        var down = RequireMethod(typeof(MainForm), "StageMouseDown");
        var move = RequireMethod(typeof(MainForm), "StageMouseMove");
        var up = RequireMethod(typeof(MainForm), "StageMouseUp");
        var flush = RequireMethod(typeof(MainForm), "FlushLineDragPreview");
        var undoStack = RequireField(typeof(MainForm), "_undoStack").GetValue(form)!;
        var undoCount = RequireProperty(undoStack.GetType(), "Count",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        var undoBefore = (int)undoCount.GetValue(undoStack)!;

        void Pointer(System.Reflection.MethodInfo method, PointF world)
        {
            var origin = stage.WorldToScreen(0, 0);
            var projected = stage.WorldToScreen(world.X, world.Y);
            var offset = Point.Round(new PointF(projected.X - origin.X, projected.Y - origin.Y));
            var screen = Point.Round(origin) + new Size(offset);
            var previousBaseFrame = stage.CreateReference3DBaseFrameRenderState().Editable;
            method.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0)]);
            if (method == move)
            {
                flush.Invoke(form, null);
                var currentBaseFrame = stage.CreateReference3DBaseFrameRenderState().Editable;
                AssertTimeline(currentBaseFrame.GeometryRevision > previousBaseFrame.GeometryRevision
                    && currentBaseFrame != previousBaseFrame,
                    "An endpoint drag reused the old stroke cache state while its editing overlay moved.");
            }
        }
        void AssertGeometry(PointF anchor)
        {
            var hasQuadratic = scene.TryGetLineEndpoint(quadratic, false, out var qAnchor);
            var hasCubic = scene.TryGetLineEndpoint(cubic, true, out var cAnchor);
            var hasStraight = scene.TryGetLineEndpoint(straight, true, out var sAnchor);
            AssertTimeline(hasQuadratic && hasCubic && hasStraight
                && PointsWithin(qAnchor, anchor, 0.1f) && PointsWithin(cAnchor, anchor, 0.1f)
                && PointsWithin(sAnchor, anchor, 0.1f),
                $"Ordinary anchor dragging did not move all connected endpoints together: expected={anchor}, quadratic={qAnchor}, cubic={cAnchor}, straight={sAnchor}, stage={stage.ClientSize}, pixelWorld={stage.ScreenLengthToWorld(1)}.");
            AssertTimeline(scene.TryGetLineEndpoint(quadratic, true, out var qOuter)
                && scene.TryGetLineEndpoint(cubic, false, out var cOuter)
                && scene.TryGetLineEndpoint(straight, false, out var sOuter)
                && PointsWithin(qOuter, outerStart, 0.1f) && PointsWithin(cOuter, outerEnd, 0.1f)
                && PointsWithin(sOuter, straightEnd, 0.1f), "Shared anchor dragging moved an outer endpoint.");
            AssertTimeline(scene.TryGetLineQuadraticControl(quadratic, out var qControl)
                && PointsWithin(qControl, quadraticControl, 1.5f)
                && scene.IsQuadraticLine(quadratic) && !scene.IsQuadraticLine(cubic),
                "Shared corner dragging moved the quadratic control or changed its degree.");
            AssertTimeline(scene.TryGetLineCubic(cubic, out _, out var c1, out var c2, out _)
                && PointsWithin(c1, originalC1, 0.01f) && PointsWithin(c2, originalC2, 0.01f)
                && scene.IsLineStraight(straight),
                "Shared corner dragging moved cubic controls or bent an originally straight segment.");
        }

        Pointer(down, PointF.Empty);
        Pointer(move, new PointF(-240, -120));
        AssertGeometry(new PointF(-240, -120));
        AssertTimeline(scene.TryGetLineCubic(cubic, out var leftAnchor, out var leftControl, out _, out _)
            && leftControl.X > leftAnchor.X,
            "Dragging the shared corner left did not turn its outgoing tangent right.");
        Pointer(move, new PointF(240, -120));
        AssertGeometry(new PointF(240, -120));
        AssertTimeline(scene.TryGetLineCubic(cubic, out var rightAnchor, out var rightControl, out _, out _)
            && rightControl.X < rightAnchor.X,
            "Dragging the shared corner right did not reverse its outgoing tangent.");
        Pointer(move, new PointF(-240, -120));
        AssertGeometry(new PointF(-240, -120));
        Pointer(move, new PointF(0, 240));
        AssertGeometry(new PointF(0, 240));
        AssertTimeline(scene.IsLineStraight(quadratic), "Shared anchor fixture did not pass through a flat curve.");
        Pointer(move, new PointF(0, 360));
        AssertGeometry(new PointF(0, 360));
        AssertTimeline(!scene.IsLineStraight(quadratic), "A temporarily flat curve could not bend in the opposite direction.");
        Pointer(move, PointF.Empty);
        AssertGeometry(PointF.Empty);
        AssertTimeline(!scene.IsLineStraight(quadratic), "Returning a shared anchor failed to restore its original bend.");
        Pointer(up, new PointF(0, 330));
        AssertGeometry(new PointF(0, 330));
        AssertTimeline((int)undoCount.GetValue(undoStack)! == undoBefore + 1 && !stage.Capture,
            "A shared anchor gesture did not commit exactly one undo entry and release mouse capture.");
        foreach (var (objectIndex, startEndpoint) in new[]
        {
            (quadratic, true), (cubic, false), (straight, false)
        })
        {
            scene.RestoreSnapshot(endpointFixture);
            RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)])
                .Invoke(form, [objectIndex, false]);
            scene.TryGetLineEndpoint(objectIndex, startEndpoint, out var endpoint);
            scene.TryGetLineEndpoint(objectIndex, !startEndpoint, out var opposite);
            scene.TryGetLineCubic(objectIndex, out _, out var capturedC1, out var capturedC2, out _);
            var neighbor = objectIndex == cubic ? quadratic : cubic;
            scene.TryGetLineCubic(neighbor, out var neighborStart, out var neighborC1,
                out var neighborC2, out var neighborEnd);
            var movedEndpoint = VectorUnits.Quantize(new PointF(endpoint.X - 60, endpoint.Y + 120));
            Pointer(down, endpoint);
            Pointer(move, movedEndpoint);
            AssertTimeline(scene.TryGetLineEndpoint(objectIndex, startEndpoint, out var actual)
                && PointsWithin(actual, movedEndpoint, 0.1f)
                && scene.TryGetLineEndpoint(objectIndex, !startEndpoint, out var fixedOpposite)
                && PointsWithin(fixedOpposite, opposite, 0.1f),
                "Dragging an outer endpoint failed to keep the opposite endpoint fixed.");
            if (objectIndex == quadratic)
            {
                AssertTimeline(scene.TryGetLineQuadraticControl(quadratic, out var control)
                    && PointsWithin(control, new PointF(quadraticControl.X - 30, quadraticControl.Y + 60), 1.5f)
                    && scene.IsQuadraticLine(quadratic),
                    "Dragging a free quadratic endpoint failed to carry its curve body with the endpoint.");
            }
            else if (objectIndex == cubic)
            {
                AssertTimeline(scene.TryGetLineCubic(cubic, out _, out var c1, out var c2, out _)
                    && PointsWithin(c1, new PointF(capturedC1.X - 20, capturedC1.Y + 40), 1f)
                    && PointsWithin(c2, new PointF(capturedC2.X - 40, capturedC2.Y + 80), 1f)
                    && !scene.IsQuadraticLine(cubic),
                    "Dragging a free cubic endpoint failed to distribute motion over the curve body.");
            }
            else AssertTimeline(scene.IsLineStraight(straight), "Dragging a free straight endpoint bent the line.");
            AssertTimeline(scene.TryGetLineCubic(neighbor, out var nStart, out var nC1, out var nC2, out var nEnd)
                && PointsWithin(nStart, neighborStart, 0.1f) && PointsWithin(nEnd, neighborEnd, 0.1f)
                && PointsWithin(nC1, neighborC1, 0.01f) && PointsWithin(nC2, neighborC2, 0.01f),
                "Dragging an outer endpoint changed the neighboring segment.");
            Pointer(move, endpoint);
            AssertTimeline(scene.TryGetLineCubic(objectIndex, out _, out var restoredC1, out var restoredC2, out _)
                && PointsWithin(restoredC1, capturedC1, 1f) && PointsWithin(restoredC2, capturedC2, 1f),
                "Returning an outer endpoint to its press position did not restore the curve.");
            Pointer(up, movedEndpoint);
            var committedObjects = (IEnumerable<int>)RequireField(typeof(MainForm), "_selectedObjects").GetValue(form)!;
            AssertTimeline(committedObjects.Any(candidate =>
                scene.TryGetLineEndpoint(candidate, true, out var first) && PointsWithin(first, movedEndpoint, 0.1f)
                || scene.TryGetLineEndpoint(candidate, false, out var last) && PointsWithin(last, movedEndpoint, 0.1f))
                && !stage.Capture,
                "Outer endpoint dragging ignored the release position or retained mouse capture.");
        }
        Console.WriteLine("connected_anchor_curve_drag=ok,corner_swing=ok,reverse_bend=ok,outer_endpoints_fixed=ok,return_to_origin=ok,outer_endpoint_reshaping=ok");
    }

    private static void RunLinePointerReleaseRegression()
    {
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        ((DrawSettings)RequireField(typeof(MainForm), "_drawSettings").GetValue(form)!).SnapEnabled = false;
        stage.Size = new Size(960, 640);
        stage.CreateControl();
        stage.SetVisibleWorldWidth(1200);
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
        scene.CreateEmpty();
        var line = scene.AddLineSegment(scene.ActiveLayer, new PointF(-180, 0), new PointF(180, 0),
            12, Color.Transparent, Color.Black, 6);
        scene.QuadraticLineEditing[line] = true;
        scene.CompleteDeferredBuild();
        var original = scene.CreateSnapshot();
        var setSelection = RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]);
        var down = RequireMethod(typeof(MainForm), "StageMouseDown");
        var move = RequireMethod(typeof(MainForm), "StageMouseMove");
        var up = RequireMethod(typeof(MainForm), "StageMouseUp");
        var finish = RequireMethod(typeof(MainForm), "FinishPointerInteraction");
        var startScreen = RequireField(typeof(MainForm), "_startScreen");
        var startWorld = RequireField(typeof(MainForm), "_startWorld");
        var undoStack = RequireField(typeof(MainForm), "_undoStack").GetValue(form)!;
        var undoCount = RequireProperty(undoStack.GetType(), "Count",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);

        Point Screen(PointF world) => Point.Round(stage.WorldToScreen(world.X, world.Y));
        void Pointer(System.Reflection.MethodInfo method, Point screen)
            => method.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0)]);
        void RestoreLine()
        {
            finish.Invoke(form, null);
            scene.RestoreSnapshot(original);
            setSelection.Invoke(form, [line, false]);
        }

        setSelection.Invoke(form, [line, false]);
        var press = Screen(new PointF(-100, 0));
        var intermediate = new Point(press.X + 20, press.Y + 15);
        var release = new Point(press.X + 47, press.Y + 31);
        var undoBefore = (int)undoCount.GetValue(undoStack)!;
        Pointer(down, press);
        Pointer(move, intermediate);
        Pointer(up, release);
        var pressWorld = stage.ScreenToWorld(press);
        var releaseWorld = stage.ScreenToWorld(release);
        AssertTimeline(scene.TryGetLineEndpoint(line, true, out var movedStart)
            && PointsWithin(movedStart, VectorUnits.Quantize(new PointF(
                -180 + releaseWorld.X - pressWorld.X, releaseWorld.Y - pressWorld.Y)), 0.01f)
            && scene.IsLineStraight(line), "Line movement did not commit the release position without a final move event.");
        AssertTimeline((int)undoCount.GetValue(undoStack)! == undoBefore + 1,
            "A single line drag created more than one undo entry.");

        RestoreLine();
        Pointer(down, press);
        Pointer(move, intermediate);
        Pointer(move, press);
        RequireMethod(typeof(MainForm), "FlushLineDragPreview").Invoke(form, null);
        AssertTimeline(scene.TryGetLineEndpoint(line, true, out var returnedStart)
            && PointsWithin(returnedStart, new PointF(-180, 0), 0.01f),
            "Returning the pointer to its press position retained the previous translation.");
        Pointer(up, press);

        RestoreLine();
        Pointer(down, press);
        Pointer(move, intermediate);
        Pointer(up, press);
        AssertTimeline(scene.TryGetLineEndpoint(line, true, out returnedStart)
            && PointsWithin(returnedStart, new PointF(-180, 0), 0.01f),
            "Releasing at the press position did not restore the original line.");

        RestoreLine();
        scene.SetLineQuadraticControl(line, new PointF(0, -80));
        AssertTimeline(scene.TryGetLineQuadraticControl(line, out var initialControl),
            "The release-only fixture did not create a quadratic control.");
        var control = Screen(initialControl);
        release = new Point(control.X + 13, control.Y - 23);
        undoBefore = (int)undoCount.GetValue(undoStack)!;
        Pointer(down, control);
        AssertTimeline(RequireField(typeof(MainForm), "_activeHandle").GetValue(form) is EditHandleKind.BezierControl,
            "Pressing the visible quadratic control did not start control editing.");
        Pointer(up, release);
        var expectedReleaseControl = VectorUnits.Quantize(MainForm.MoveHandleWithPointer(
            initialControl, stage.ScreenToWorld(control), stage.ScreenToWorld(release)));
        AssertTimeline(scene.TryGetLineQuadraticControl(line, out var finalControl)
            && PointsWithin(finalControl, expectedReleaseControl, 0.01f),
            $"The curve control ignored a release position without a move event. Expected {expectedReleaseControl}, got {finalControl}.");
        AssertTimeline((int)undoCount.GetValue(undoStack)! == undoBefore + 1,
            "Release-only control editing did not create exactly one undo entry.");

        RestoreLine();
        RequireMethod(typeof(MainForm), "ClearSelection").Invoke(form, [false]);
        press = Screen(PointF.Empty);
        release = new Point(press.X + 12, press.Y - 27);
        pressWorld = stage.ScreenToWorld(press);
        startScreen.SetValue(form, press);
        startWorld.SetValue(form, pressWorld);
        AssertTimeline(RequireMethod(typeof(MainForm), "BeginArcDrag").Invoke(form, [pressWorld, line]) is true,
            "Release-only arc regression did not start.");
        var expectedControl = MainForm.ResolveArcDragControl(PointF.Empty,
            pressWorld, stage.ScreenToWorld(release), quadratic: true);
        undoBefore = (int)undoCount.GetValue(undoStack)!;
        Pointer(up, release);
        AssertTimeline(scene.TryGetLineQuadraticControl(line, out finalControl)
            && PointsWithin(finalControl, expectedControl, 0.01f),
            "Arc bending ignored the release-only displacement.");
        AssertTimeline((int)undoCount.GetValue(undoStack)! == undoBefore + 1,
            "Release-only arc bending did not create exactly one undo entry.");

        RestoreLine();
        startScreen.SetValue(form, press);
        startWorld.SetValue(form, pressWorld);
        AssertTimeline(RequireMethod(typeof(MainForm), "BeginLineCornerDrag").Invoke(form, [line, 0.5f]) is true,
            "Release-only corner regression did not start.");
        var cornerSession = RequireField(typeof(MainForm), "_cornerDragSession").GetValue(form)!;
        var firstLine = (int)RequireProperty(cornerSession.GetType(), "FirstObjectIndex",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).GetValue(cornerSession)!;
        var secondLine = (int)RequireProperty(cornerSession.GetType(), "SecondObjectIndex",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).GetValue(cornerSession)!;
        var baseAnchor = (PointF)RequireProperty(cornerSession.GetType(), "BaseAnchor",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).GetValue(cornerSession)!;
        Pointer(up, release);
        releaseWorld = stage.ScreenToWorld(release);
        var expectedAnchor = VectorUnits.Quantize(new PointF(
            baseAnchor.X + releaseWorld.X - pressWorld.X, baseAnchor.Y + releaseWorld.Y - pressWorld.Y));
        AssertTimeline(scene.TryGetLineEndpoint(firstLine, false, out var firstAnchor)
            && scene.TryGetLineEndpoint(secondLine, true, out var secondAnchor)
            && PointsWithin(firstAnchor, expectedAnchor, 0.01f)
            && PointsWithin(secondAnchor, expectedAnchor, 0.01f)
            && scene.IsLineStraight(firstLine) && scene.IsLineStraight(secondLine),
            "The corner gesture did not place both shared endpoints at the release position.");
        AssertTimeline(RequireField(typeof(MainForm), "_arcDragSession").GetValue(form) is null
            && RequireField(typeof(MainForm), "_cornerDragSession").GetValue(form) is null
            && !stage.Capture, "Line editing retained a session or mouse capture after release.");
        // Edit snapping should engage only close to another object, independently of zoom.
        var settings = (DrawSettings)RequireField(typeof(MainForm), "_drawSettings").GetValue(form)!;
        settings.SnapEnabled = true;
        settings.SnapToObjects = true;
        settings.SnapToGrid = false;
        var resolveSnap = RequireMethod(typeof(MainForm), "ResolveLineEndpointSnap");
        foreach (var visibleWidth in new[] { 1200f, 6000f })
        {
            RestoreLine();
            stage.SetVisibleWorldWidth(visibleWidth);
            var target = new PointF(400, 300);
            scene.AddLineSegment(scene.ActiveLayer, target, new PointF(600, 300),
                12, Color.Transparent, Color.Black, 6);
            scene.CompleteDeferredBuild();
            var distant = new PointF(target.X, target.Y + stage.ScreenLengthToWorld(20));
            var editSnap = ((PointF Point, bool SnappedToObject))resolveSnap.Invoke(form,
                [distant, scene.ActiveLayer, true])!;
            var drawingSnap = ((PointF Point, bool SnappedToObject))resolveSnap.Invoke(form,
                [distant, scene.ActiveLayer, false])!;
            AssertTimeline(!editSnap.SnappedToObject
                && PointsWithin(editSnap.Point, VectorUnits.Quantize(distant), 0.01f)
                && drawingSnap.SnappedToObject && PointsWithin(drawingSnap.Point, target, 0.1f),
                $"Endpoint editing inherited the drawing tool's wide magnetic radius: width={visibleWidth}, query={distant}, edit={editSnap}, drawing={drawingSnap}, target={target}, layer={scene.ActiveLayer}, frame={stage.Frame}, cacheLayer={RequireField(typeof(MainForm), "_lineEndpointSnapCacheLayer").GetValue(form)}.");
            var close = new PointF(target.X, target.Y + stage.ScreenLengthToWorld(4));
            editSnap = ((PointF Point, bool SnappedToObject))resolveSnap.Invoke(form,
                [close, scene.ActiveLayer, true])!;
            AssertTimeline(editSnap.SnappedToObject && PointsWithin(editSnap.Point, target, 0.1f),
                "Endpoint editing lost close-range object snapping.");
            var midpoint = new PointF(500, 300);
            editSnap = ((PointF Point, bool SnappedToObject))resolveSnap.Invoke(form,
                [new PointF(midpoint.X, midpoint.Y + stage.ScreenLengthToWorld(4)), scene.ActiveLayer, true])!;
            AssertTimeline(editSnap.SnappedToObject && PointsWithin(editSnap.Point, midpoint, 0.1f),
                "Line snapping did not follow the actual stroke centerline.");
            RequireMethod(typeof(MainForm), "BuildLineEndpointSnapCache").Invoke(form, [scene.ActiveLayer]);
            editSnap = ((PointF Point, bool SnappedToObject))resolveSnap.Invoke(form,
                [distant, scene.ActiveLayer, true])!;
            AssertTimeline(!editSnap.SnappedToObject, "Cached endpoint snapping restored the wide edit radius.");
        }

        RestoreLine();
        stage.SetVisibleWorldWidth(1200);
        var offsetPress = new PointF(0, 5);
        startWorld.SetValue(form, offsetPress);
        startScreen.SetValue(form, Screen(offsetPress));
        AssertTimeline(RequireMethod(typeof(MainForm), "BeginLineCornerDrag").Invoke(form, [line, 0.5f]) is true,
            "Corner self-snap fixture did not start.");
        cornerSession = RequireField(typeof(MainForm), "_cornerDragSession").GetValue(form)!;
        cornerSession.GetType().GetProperty("DragExceeded")!.SetValue(cornerSession, true);
        firstLine = (int)RequireProperty(cornerSession.GetType(), "FirstObjectIndex",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).GetValue(cornerSession)!;
        secondLine = (int)RequireProperty(cornerSession.GetType(), "SecondObjectIndex",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).GetValue(cornerSession)!;
        var updateCorner = RequireMethod(typeof(MainForm), "UpdateSplitLineCornerDrag");
        updateCorner.Invoke(form, [cornerSession, new PointF(0, 11)]);
        AssertTimeline(scene.TryGetLineEndpoint(firstLine, false, out firstAnchor)
            && scene.TryGetLineEndpoint(secondLine, true, out secondAnchor)
            && PointsWithin(firstAnchor, new PointF(0, 6), 0.1f)
            && PointsWithin(secondAnchor, new PointF(0, 6), 0.1f),
            "Corner dragging snapped to its own segments or discarded the pointer grab offset.");
        updateCorner.Invoke(form, [cornerSession, offsetPress]);
        AssertTimeline(scene.TryGetLineEndpoint(firstLine, false, out firstAnchor)
            && PointsWithin(firstAnchor, PointF.Empty, 0.1f),
            "Returning an offset corner grab to its press position failed to restore the anchor.");
        RequireMethod(typeof(MainForm), "CancelCornerDrag").Invoke(form, [true]);
        finish.Invoke(form, null);
        Console.WriteLine("line_pointer_release_regression=ok,edit_snap_radius=ok,corner_self_snap_excluded=ok,corner_grab_offset=ok");
    }

    private static void RunSelectionMoveCursorRegression()
    {
        using var form = new MainForm { Size = new Size(1280, 800), ShowInTaskbar = false };
        form.CreateControl();
        form.PerformLayout();
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        stage.Size = new Size(960, 640);
        stage.CreateControl();
        var activateTool = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var setSelection = RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]);
        var clearSelection = RequireMethod(typeof(MainForm), "ClearSelection");
        var updateCursor = RequireMethod(typeof(MainForm), "UpdateInteractionCursor");
        var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");
        var line = scene.AddLineSegment(scene.ActiveLayer, PointF.Empty, new PointF(240, 0),
            VectorUnits.StrokePointsToUnits(2), Color.Transparent, Color.Black, 8);
        scene.CompleteDeferredBuild();
        activateTool.Invoke(form, [ToolMode.Select]);
        setSelection.Invoke(form, [line, false]);
        var body = Point.Round(stage.WorldToScreen(120, 0));
        updateCursor.Invoke(form, [body]);
        AssertTimeline(stage.Cursor == stage.SelectionArrowCursorFor(true, StageControl.SelectionArrowCursorFeedback.Move),
            "Selected line body did not show the white-dart move cursor.");
        var endpoint = Point.Round(stage.WorldToScreen(0, 0));
        updateCursor.Invoke(form, [endpoint]);
        AssertTimeline(stage.Cursor == stage.SelectionArrowCursorFor(true, StageControl.SelectionArrowCursorFeedback.Node),
            "Line endpoint lost its dart-and-node cursor.");

        mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, body.X, body.Y, 0)]);
        var moved = new Point(body.X + 40, body.Y + 30);
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, moved.X, moved.Y, 0)]);
        AssertTimeline(stage.Cursor == stage.SelectionArrowCursorFor(true, StageControl.SelectionArrowCursorFeedback.Move),
            "Line movement lost its cursor outside the original line.");
        mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, moved.X, moved.Y, 0)]);
        AssertTimeline(scene.IsLineStraight(line), "Moving a selected line bent its geometry.");
        var blank = Point.Round(stage.WorldToScreen(500, 300));
        updateCursor.Invoke(form, [blank]);
        AssertTimeline(stage.Cursor == stage.SelectionArrowCursorFor(true, StageControl.SelectionArrowCursorFeedback.None),
            "Move feedback remained on the white dart over empty Stage space.");

        clearSelection.Invoke(form, [false]);
        var hasStart = scene.TryGetLineEndpoint(line, true, out var start);
        var hasEnd = scene.TryGetLineEndpoint(line, false, out var finalEnd);
        AssertTimeline(hasStart && hasEnd, "Moved line endpoints were unavailable.");
        body = Point.Round(stage.WorldToScreen((start.X + finalEnd.X) * 0.5f,
            (start.Y + finalEnd.Y) * 0.5f));
        mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, body.X, body.Y, 0)]);
        moved = new Point(body.X, body.Y + 30);
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, moved.X, moved.Y, 0)]);
        AssertTimeline(stage.Cursor == stage.SelectionArrowCursorFor(true, StageControl.SelectionArrowCursorFeedback.Bend),
            "Unselected line bending did not show the white-dart arc cursor.");
        mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, moved.X, moved.Y, 0)]);
        Console.WriteLine("selection_move_cursor_regression=ok");
    }

    private static void RunImmediateMarqueeOverlayRegression()
    {
        AssertTimeline(
            !StageControl.ShouldUseMarqueeLodPreview(4, 120, 40, 20, 0)
            && StageControl.ShouldUseMarqueeLodPreview(9, 1, 0, 0, 0)
            && StageControl.ShouldUseMarqueeLodPreview(2, 1_000, 600, 400, 0),
            "Marquee fallback LOD did not distinguish light, slow, and dense Stage frames.");

        var scene = new VectorScene();
        scene.Generate(40, 2_400, 240_000);
        using var form = new Form
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000),
            ClientSize = new Size(640, 420)
        };
        using var stage = new StageControl(scene) { Dock = DockStyle.Fill };
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.SetVisibleWorldWidth(1_600);
        stage.Update();
        Application.DoEvents();
        stage.Refresh();
        Application.DoEvents();
        if (!stage.LastFrameUsedDirect2D || stage.LastStats.TileLod)
        {
            throw new InvalidOperationException("Marquee preview setup did not begin on the detailed Direct2D object path: "
                + $"direct2D={stage.LastFrameUsedDirect2D}, tileLod={stage.LastStats.TileLod}.");
        }

        var renderedFrames = 0;
        EventHandler rendered = (_, _) => renderedFrames++;
        stage.FrameRendered += rendered;
        stage.Capture = true;
        var overlayUpdatesBefore = stage.MarqueeOverlayUpdateCount;
        var initialWatch = Stopwatch.StartNew();
        stage.SetMarquee(new Point(40, 50), new Point(420, 300));
        initialWatch.Stop();
        var expectedTopLeft = stage.PointToScreen(new Point(40, 50));
        var expectedBounds = new Rectangle(expectedTopLeft, new Size(380, 250));
        if (!stage.MarqueeOverlayActive
            || stage.MarqueeLodPreviewActive
            || stage.MarqueeOverlayScreenBounds != expectedBounds
            || stage.MarqueeOverlayUpdateCount != overlayUpdatesBefore + 1
            || renderedFrames != 0)
        {
            throw new InvalidOperationException("The marquee did not enter the synchronous independent overlay path.");
        }

        const int samples = 24;
        var updateWatch = Stopwatch.StartNew();
        for (var sample = 0; sample < samples; sample++)
        {
            stage.SetMarquee(
                new Point(40, 50),
                new Point(420 + (sample + 1) * 3, 300 + (sample + 1) % 5));
        }
        updateWatch.Stop();
        var averageUpdateMilliseconds = updateWatch.Elapsed.TotalMilliseconds / samples;
        const double updateBudgetMilliseconds = 3;
        if (renderedFrames != 0
            || stage.MarqueeOverlayUpdateCount != overlayUpdatesBefore + samples + 1
            || averageUpdateMilliseconds > updateBudgetMilliseconds)
        {
            throw new InvalidOperationException(
                $"Marquee overlay updates were not immediate: frames={renderedFrames}, " +
                $"averageMs={averageUpdateMilliseconds:0.000}, updates={stage.MarqueeOverlayUpdateCount - overlayUpdatesBefore}.");
        }

        stage.SetSelection([0], 0);
        if (renderedFrames != 0)
        {
            throw new InvalidOperationException("A selection change forced a Stage frame while the immediate marquee overlay was active.");
        }
        stage.ClearMarquee();
        stage.Update();
        Application.DoEvents();
        stage.FrameRendered -= rendered;
        stage.Capture = false;
        if (stage.MarqueeOverlayActive
            || stage.MarqueeOverlayScreenBounds != Rectangle.Empty
            || stage.MarqueeLodPreviewActive
            || stage.LastStats.TileLod
            || renderedFrames != 1)
        {
            throw new InvalidOperationException(
                $"Completing a marquee did not remove its overlay and flush exactly one final Stage frame: frames={renderedFrames}.");
        }

        using var fallbackStage = new StageControl(scene) { Size = new Size(640, 420) };
        using (var gdiBitmap = new Bitmap(fallbackStage.ClientSize.Width, fallbackStage.ClientSize.Height))
        using (var gdiGraphics = Graphics.FromImage(gdiBitmap))
        {
            var drawGdi = RequireMethod(
                typeof(StageControl),
                "DrawGdi",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            drawGdi.Invoke(fallbackStage, [gdiGraphics]);
            var baseline = fallbackStage.LastStats;
            var inside = gdiBitmap.GetPixel(200, 150);
            var outside = gdiBitmap.GetPixel(20, 20);
            fallbackStage.SetMarquee(new Point(40, 50), new Point(420, 300));
            drawGdi.Invoke(fallbackStage, [gdiGraphics]);
            if (fallbackStage.MarqueeOverlayActive
                || !fallbackStage.MarqueeLodPreviewActive
                || fallbackStage.LastStats.TileLod
                || baseline.DrawnObjects <= 0
                || fallbackStage.LastStats.DrawnObjects != baseline.DrawnObjects
                || gdiBitmap.GetPixel(200, 150) == inside
                || gdiBitmap.GetPixel(20, 20) != outside)
            {
                throw new InvalidOperationException("The GDI fallback did not draw the marquee over the complete artwork.");
            }
        }
        fallbackStage.ClearMarquee();
        form.Close();
        Console.WriteLine("marquee_immediate_overlay=ok");
        Console.WriteLine("marquee_overlay_stage_renders=0");
        Console.WriteLine($"marquee_overlay_initial_ms={initialWatch.Elapsed.TotalMilliseconds:0.000}");
        Console.WriteLine($"marquee_overlay_update_avg_ms={averageUpdateMilliseconds:0.000}");
        Console.WriteLine($"marquee_overlay_update_budget_ms={updateBudgetMilliseconds:0.000}");
        Console.WriteLine("marquee_overlay_update_budget_met=true");
        Console.WriteLine("marquee_overlay_gdi_fallback=ok");
    }

    // Free Transform rotation must present the box as a rigid body turn of the frame captured at
    // pointer-down. Recomputing the frame from the freshly rotated geometry each move made the box
    // (and the handle under the pointer) slide, which is the handling problem this guards against.
    private static void RunFrozenRotationTransformFrameRegression()
    {
        RunFreeTransformScalingPreferenceRegression();
        var sceneField = RequireField(typeof(MainForm), "_scene");
        var stageField = RequireField(typeof(MainForm), "_stage");
        var toolField = RequireField(typeof(MainForm), "_tool");
        var frozenField = RequireField(typeof(MainForm), "_transformFrameFrozenForRotation");
        var accumulatedAngleField = RequireField(typeof(MainForm), "_drawingTransformAccumulatedAngle");
        var setSelection = RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]);
        var activateTool = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var updateOverlay = RequireMethod(typeof(MainForm), "UpdateTransformOverlay");
        var updateCursor = RequireMethod(typeof(MainForm), "UpdateInteractionCursor", [typeof(Point)]);
        var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");

        using var form = new MainForm { Size = new Size(1280, 800) };
        form.CreateControl();
        form.PerformLayout();
        var scene = sceneField.GetValue(form) as VectorScene
            ?? throw new InvalidOperationException("Frozen rotation regression did not find the scene.");
        var stage = stageField.GetValue(form) as StageControl
            ?? throw new InvalidOperationException("Frozen rotation regression did not find the Stage.");
        stage.Size = new Size(960, 640);
        stage.CreateControl();

        var objectIndex = scene.AppendObject(
            scene.ActiveLayer,
            PointF.Empty,
            new SizeF(240, 160),
            0,
            2,
            Color.CornflowerBlue,
            Color.Black,
            8,
            ShapeKind.Rectangle);
        scene.CompleteDeferredBuild();
        setSelection.Invoke(form, [objectIndex, false]);
        activateTool.Invoke(form, [ToolMode.Transform]);
        updateOverlay.Invoke(form, null);
        if (toolField.GetValue(form) is not ToolMode.Transform
            || !stage.TransformBoundsVisible
            || !stage.TransformFrame.IsValid)
        {
            throw new InvalidOperationException("Frozen rotation regression did not expose the transform box.");
        }

        // Keep the pivot and edge targets separated regardless of the initial document zoom.
        var origin = stage.ScreenToWorld(new Point(120, 120));
        var end = stage.ScreenToWorld(new Point(360, 280));
        stage.SetTransformOverlay(true, RectangleF.FromLTRB(origin.X, origin.Y, end.X, end.Y));
        var cursorFrame = stage.GetTransformOverlayScreenGeometry();
        void CheckCursor(PointF point, CursorFeedback feedback, float degrees = 0f)
        {
            updateCursor.Invoke(form, [Point.Round(point)]);
            AssertTimeline(stage.Cursor == stage.SelectionArrowCursorFor(false, feedback, degrees),
                $"Expected {feedback} at {point} with angle {degrees}.");
        }
        foreach (var resize in cursorFrame.ResizeHandles)
        {
            CheckCursor(resize.Point, resize.Kind switch
            {
                TransformHandleKind.TopLeft or TransformHandleKind.BottomRight => CursorFeedback.ScaleDiagonalDown,
                TransformHandleKind.TopRight or TransformHandleKind.BottomLeft => CursorFeedback.ScaleDiagonalUp,
                TransformHandleKind.Top or TransformHandleKind.Bottom => CursorFeedback.ScaleVertical,
                _ => CursorFeedback.ScaleHorizontal
            });
        }
        foreach (var skew in cursorFrame.SkewHandles)
        {
            var vertical = skew.Kind is TransformHandleKind.SkewLeft or TransformHandleKind.SkewRight;
            CheckCursor(skew.Point, CursorFeedback.TransformSkew, vertical ? 90f : 0f);
        }
        AssertTimeline(cursorFrame.SkewHandles.Length == 8,
            "Each edge needs a skew strip on both sides of its midpoint.");
        foreach (var x in new[] { 180, 300 })
        {
            CheckCursor(new PointF(x, 115), CursorFeedback.TransformSkew);
            CheckCursor(new PointF(x, 120), CursorFeedback.TransformSkew);
            CheckCursor(new PointF(x, 121), CursorFeedback.Move);
        }
        CheckCursor(new PointF(108, 132), CursorFeedback.TransformRotate, -45f);
        CheckCursor(new PointF(132, 108), CursorFeedback.TransformRotate, -45f);
        CheckCursor(new PointF(132, 132), CursorFeedback.Move);
        CheckCursor(new PointF(240, 102), CursorFeedback.TransformRotate, 135f);
        CheckCursor(new PointF(240, 136), CursorFeedback.Move);
        CheckCursor(new PointF(240, 200), CursorFeedback.TransformPivot);
        CheckCursor(new PointF(160, 160), CursorFeedback.Move);
        updateOverlay.Invoke(form, null);

        var startFrame = stage.TransformFrame;
        var geometry = stage.GetTransformOverlayScreenGeometry();
        if (geometry.RotationHandles.Length == 0)
        {
            throw new InvalidOperationException("The transform box exposed no rotation handle.");
        }

        var rotateHandle = geometry.RotationHandles[0];
        var handleScreen = Point.Round(rotateHandle.Point);
        if (stage.HitTestTransformHandle(handleScreen) != rotateHandle.Kind)
        {
            throw new InvalidOperationException(
                $"The visible rotation handle was not hit-testable: {stage.HitTestTransformHandle(handleScreen)}.");
        }

        foreach (var corner in geometry.RotationHandles)
        {
            var degrees = corner.Kind switch
            {
                TransformHandleKind.RotateTopLeft => -45f,
                TransformHandleKind.RotateTopRight => 45f,
                TransformHandleKind.RotateBottomRight => 135f,
                TransformHandleKind.RotateBottomLeft => -135f,
                _ => throw new InvalidOperationException("Unexpected rotation handle.")
            };
            updateCursor.Invoke(form, [Point.Round(corner.Point)]);
            AssertTimeline(stage.Cursor == stage.SelectionArrowCursorFor(false, CursorFeedback.TransformRotate, degrees),
                $"The rotation cursor did not face {corner.Kind}.");
        }
        updateCursor.Invoke(form, [handleScreen]);

        mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, handleScreen.X, handleScreen.Y, 0)]);
        if (frozenField.GetValue(form) is not true)
        {
            throw new InvalidOperationException("A rotation drag did not capture the frozen transform frame.");
        }

        var pivotScreen = stage.TransformOverlayPointToScreen(startFrame.Center);
        var handleVector = new PointF(
            handleScreen.X - pivotScreen.X,
            handleScreen.Y - pivotScreen.Y);
        var startRadius = MathF.Sqrt(handleVector.X * handleVector.X + handleVector.Y * handleVector.Y);
        if (startRadius <= 1f)
        {
            throw new InvalidOperationException("The rotation handle was not offset from the box centre.");
        }

        // Sweep the pointer along the drag circle. The box must follow the pointer as a rigid body:
        // the grabbed handle stays under the cursor and the frame keeps its captured edge lengths.
        const float sweepRadians = 0.5f;
        var targetAngle = MathF.Atan2(handleVector.Y, handleVector.X) + sweepRadians;
        var target = new Point(
            (int)MathF.Round(pivotScreen.X + MathF.Cos(targetAngle) * startRadius),
            (int)MathF.Round(pivotScreen.Y + MathF.Sin(targetAngle) * startRadius));
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, target.X, target.Y, 0)]);

        if (frozenField.GetValue(form) is not true)
        {
            throw new InvalidOperationException("The frozen transform frame was released mid-drag.");
        }
        var accumulated = accumulatedAngleField.GetValue(form) is float angle ? angle : 0f;
        if (Math.Abs(accumulated) <= 0.01f)
        {
            throw new InvalidOperationException("The rotation drag did not accumulate an angle.");
        }

        var movedFrame = stage.TransformFrame;
        AssertTimeline(stage.Cursor == stage.SelectionArrowCursorFor(false, CursorFeedback.TransformRotate,
            stage.TransformCursorDegrees(rotateHandle.Kind)), "The rotation cursor did not follow the captured frame.");
        if (!movedFrame.IsValid)
        {
            throw new InvalidOperationException("The transform box became invalid during rotation.");
        }

        // Edge lengths are invariant under a rigid rotation; a recomputed axis-aligned box would
        // change them as soon as the shape is no longer axis aligned.
        var startWidth = MathF.Sqrt(
            startFrame.AxisX.X * startFrame.AxisX.X + startFrame.AxisX.Y * startFrame.AxisX.Y);
        var startHeight = MathF.Sqrt(
            startFrame.AxisY.X * startFrame.AxisY.X + startFrame.AxisY.Y * startFrame.AxisY.Y);
        var movedWidth = MathF.Sqrt(
            movedFrame.AxisX.X * movedFrame.AxisX.X + movedFrame.AxisX.Y * movedFrame.AxisX.Y);
        var movedHeight = MathF.Sqrt(
            movedFrame.AxisY.X * movedFrame.AxisY.X + movedFrame.AxisY.Y * movedFrame.AxisY.Y);
        if (Math.Abs(movedWidth - startWidth) > 0.5f || Math.Abs(movedHeight - startHeight) > 0.5f)
        {
            throw new InvalidOperationException(
                "The transform box was recomputed instead of rotating rigidly with the shape: "
                + $"start=({startWidth:0.###},{startHeight:0.###}), moved=({movedWidth:0.###},{movedHeight:0.###}).");
        }

        // The captured axes must have turned by the accumulated drag angle.
        var startAxisAngle = MathF.Atan2(startFrame.AxisX.Y, startFrame.AxisX.X);
        var movedAxisAngle = MathF.Atan2(movedFrame.AxisX.Y, movedFrame.AxisX.X);
        var axisDelta = MathF.Abs(NormalizeAngleForRegression(movedAxisAngle - startAxisAngle));
        var expectedAxisDelta = MathF.Abs(NormalizeAngleForRegression(accumulated));
        if (Math.Abs(axisDelta - expectedAxisDelta) > 0.01f)
        {
            throw new InvalidOperationException(
                "The transform box did not turn by the dragged angle: "
                + $"axisDelta={axisDelta:0.####}, accumulated={expectedAxisDelta:0.####}.");
        }

        // The grabbed handle must still sit under the pointer, which is the handling property the
        // frozen frame exists to preserve.
        var movedGeometry = stage.GetTransformOverlayScreenGeometry();
        var movedHandle = movedGeometry.RotationHandles
            .FirstOrDefault(handle => handle.Kind == rotateHandle.Kind);
        var handleDrift = MathF.Sqrt(
            (movedHandle.Point.X - target.X) * (movedHandle.Point.X - target.X)
            + (movedHandle.Point.Y - target.Y) * (movedHandle.Point.Y - target.Y));
        if (handleDrift > 2f)
        {
            throw new InvalidOperationException(
                $"The rotated handle did not stay under the pointer: drift={handleDrift:0.###}px.");
        }

        mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, target.X, target.Y, 0)]);
        if (frozenField.GetValue(form) is not false)
        {
            throw new InvalidOperationException("Committing the rotation drag did not release the frozen transform frame.");
        }

        AssertTimeline(stage.TransformFrame == movedFrame, "Releasing the pointer changed the transform frame.");
        updateOverlay.Invoke(form, null);
        AssertTimeline(stage.TransformFrame == movedFrame, "Refreshing the overlay discarded the retained transform frame.");
        var empty = Point.Round(stage.TransformOverlayPointToScreen(
            new PointF(startFrame.Bounds.Left - 400, startFrame.Bounds.Top - 400)));
        Click(empty);
        AssertTimeline(!stage.TransformBoundsVisible, "Clicking empty Stage space did not dismiss the transform frame.");
        Click(Point.Round(stage.TransformOverlayPointToScreen(movedFrame.Center)));
        updateOverlay.Invoke(form, null);
        var reselectedFrame = stage.TransformFrame;
        AssertTimeline(reselectedFrame.IsValid && reselectedFrame.AxisX.Y == 0 && reselectedFrame.AxisY.X == 0
            && reselectedFrame == TransformOverlayFrame.FromBounds(scene.GetObjectWorldBounds(objectIndex)),
            "Reselecting the rotated rectangle did not rebuild its frame from the current geometry.");

        Console.WriteLine("rotation_frozen_frame=ok");
        Console.WriteLine($"rotation_handle_drift_px={handleDrift:0.###}");
        Console.WriteLine($"rotation_accumulated_radians={accumulated:0.####}");

        void Click(Point point)
        {
            var args = new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0);
            mouseDown.Invoke(form, [stage, args]);
            mouseUp.Invoke(form, [stage, args]);
        }

        static float NormalizeAngleForRegression(float value)
        {
            while (value > MathF.PI) value -= MathF.Tau;
            while (value < -MathF.PI) value += MathF.Tau;
            return value;
        }
    }

    private static void RunFreeTransformScalingPreferenceRegression()
    {
        foreach (var useShiftForProportionalScaling in new[] { false, true })
        foreach (var shiftPressed in new[] { false, true })
        {
            var expectedProportional = useShiftForProportionalScaling == shiftPressed;
            if (MainForm.FreeTransformKeepsAspectRatio(useShiftForProportionalScaling, shiftPressed)
                != expectedProportional)
            {
                throw new InvalidOperationException(
                    $"Incorrect scaling mode: preference={useShiftForProportionalScaling}, Shift={shiftPressed}.");
            }
        }

        foreach (var test in new[]
                 {
                     (TransformHandleKind.BottomRight, 1.5f, 1.25f, 1.5f, 1.5f),
                     (TransformHandleKind.Right, 1.5f, 1f, 1.5f, 1.5f),
                     (TransformHandleKind.BottomRight, -1.5f, -1.25f, -1.5f, -1.5f),
                     (TransformHandleKind.Right, -1.5f, 1f, -1.5f, -1.5f)
                 })
        {
            var free = MainForm.ConstrainTransformScaleFactors(test.Item1, test.Item2, test.Item3, false);
            var proportional = MainForm.ConstrainTransformScaleFactors(test.Item1, test.Item2, test.Item3, true);
            if (Math.Abs(free.ScaleX - test.Item2) > 0.0001f
                || Math.Abs(free.ScaleY - test.Item3) > 0.0001f
                || Math.Abs(proportional.ScaleX - test.Item4) > 0.0001f
                || Math.Abs(proportional.ScaleY - test.Item5) > 0.0001f)
            {
                throw new InvalidOperationException(
                    $"Free Transform scale constraint failed for {test.Item1}: free={free}, proportional={proportional}.");
            }
        }

        Console.WriteLine("free_transform_scaling_preference=ok");
    }
}
