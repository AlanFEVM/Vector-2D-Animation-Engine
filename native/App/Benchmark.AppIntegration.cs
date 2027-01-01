using System.Diagnostics;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void RunProjectTabSessionRegression()
    {
        using var form = new MainForm();
        var formType = typeof(MainForm);
        var projectField = RequireField(formType, "_project");
        var dirtyField = RequireField(formType, "_projectDirty");
        var historyField = RequireField(formType, "_undoStack");
        var select = RequireMethod(formType, "SelectProjectTab");
        var close = RequireMethod(formType, "CloseProjectTab");
        var capture = RequireMethod(formType, "CaptureEditorRestartState");
        var first = (VectorProject)projectField.GetValue(form)!;
        var drawing = first.DrawingObjects[0];
        RequireMethod(formType, "PushUndoSnapshot").Invoke(form,
            [drawing.Scene.CreateSnapshot(), drawing, null, null, null, null, null, null, null]);

        RequireMethod(formType, "CreateNewProjectFromCommand").Invoke(form, null);
        var second = (VectorProject)projectField.GetValue(form)!;
        var history = (System.Collections.ICollection)historyField.GetValue(form)!;
        AssertTimeline(!ReferenceEquals(first, second) && history.Count == 0,
            "A newly added project tab inherited the active project's undo history.");
        var restart = (EditorRestartState)capture.Invoke(form, null)!;
        AssertTimeline(restart.ActiveProjectIndex == 1 && restart.InactiveProjects.Length == 1
            && restart.InactiveProjects[0].ProjectDirty && ReferenceEquals(restart.InactiveProjects[0].Project, first),
            "Editor restart state omitted the inactive project tab or its unsaved status.");

        select.Invoke(form, [0]);
        AssertTimeline(ReferenceEquals(projectField.GetValue(form), first) && dirtyField.GetValue(form) is true
            && history.Count == 1, "Switching tabs lost the original project, its unsaved status, or its undo history.");
        close.Invoke(form, [1]);
        restart = (EditorRestartState)capture.Invoke(form, null)!;
        AssertTimeline(restart.InactiveProjects.Length == 0 && ReferenceEquals(restart.Project, first)
            && restart.ProjectDirty, "Closing an inactive clean tab changed the active project.");
        Console.WriteLine("project_tab_sessions=ok");
    }

    private static void RunAnimateClipboardSetupRegression()
    {
        var root = Directory.CreateTempSubdirectory("V2D-Animate-");
        try
        {
            AssertTimeline(!AnimateClipboardSetup.InstallCommands(root.FullName) && !root.EnumerateFileSystemInfos().Any(),
                "Startup created an Animate profile on a machine without Animate.");
            var config = root.CreateSubdirectory(@"Adobe\Animate 2024\zh_CN\Configuration");
            var prefs = root.CreateSubdirectory("Preferences");
            var settings = Path.Combine(prefs.FullName, "Settings.xml");
            var preset = Path.Combine(prefs.FullName, "Shortcuts", "V2D.xml");
            const string original = "<prop.map version='4'><prop.list><prop.pair><key>currentShortcutSet</key>\r\n" +
                                    "<ustring></ustring></prop.pair></prop.list></prop.map>";
            File.WriteAllText(settings, original);
            AssertTimeline(AnimateClipboardSetup.InstallCommands(root.FullName) &&
                           config.GetFiles("*.jsfl", SearchOption.AllDirectories).Length == 3,
                "The embedded Animate command bundle was incomplete.");
            AnimateClipboardSetup.ConfigureShortcuts(prefs.FullName, () => true);
            AssertTimeline(!File.Exists(preset) && File.ReadAllText(settings) == original,
                "An open Animate session had its preferences changed.");
            AnimateClipboardSetup.ConfigureShortcuts(prefs.FullName, () => false);
            var map = System.Xml.Linq.XElement.Load(preset);
            bool HasShortcut(string command, string key) => map.Elements("keycmd").Any(item =>
                (string?)item.Element("cmd") == command && (string?)item.Element("key") == key &&
                item.Element("mod")?.Element("cmdkey") != null && item.Element("mod")?.Element("shift") != null);
            AssertTimeline(HasShortcut("Commands.V2D - Copy Frames", "13") &&
                           HasShortcut("Commands.V2D - Copy Layers", "14") &&
                           File.ReadAllText(settings + ".v2d.bak") == original &&
                           File.ReadAllText(settings).Contains("<ustring>V2D</ustring>", StringComparison.Ordinal),
                "Animate did not receive the two V2D shortcuts or the initial preferences backup.");
            File.WriteAllText(settings, original);
            File.WriteAllText(preset, "custom");
            AnimateClipboardSetup.ConfigureShortcuts(prefs.FullName, () => false);
            var script = Path.Combine(config.FullName, "V2DTimeline.jsfl");
            File.WriteAllText(script, "// custom");
            AssertTimeline(!AnimateClipboardSetup.InstallCommands(root.FullName) && File.ReadAllText(script) == "// custom" &&
                           File.ReadAllText(preset) == "custom" && File.ReadAllText(settings) == original,
                "Restart overwrote a custom Animate script, preset or selection.");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void RunUiRefreshStabilityRegression()
    {
        RunAnimateClipboardSetupRegression();
        RunPanelHistoryWorkflowRegression();
        RunConfiguredWorkbenchShortcutRegression();
        RunUiCornerRenderingRegression();
        RunImmediateColorEditingRegression();
        RunUiCompositionRegression();
        RunWorkspaceSwitchLayoutRegression();
        RunInspectorCompositionWorkspaceRegression();
        RunInspectorWorkflowRegression();
        RunUiDiscoverabilityRegression();
        RunVaultPresentationRegression();
        using (var form = new MainForm())
        {
            var workspaceTabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
            workspaceTabs.SelectedView = WorkspaceView.BasicDrawing;
            var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
            var tabs = (FlowLayoutPanel)RequireField(typeof(MainForm), "_drawingObjectTabs").GetValue(form)!;
            var refresh = RequireMethod(typeof(MainForm), "BuildDrawingObjectTabs");
            var switchScope = RequireMethod(typeof(MainForm), "SwitchDrawingScope", [typeof(bool), typeof(bool)]);
            var activeIndex = RequireField(typeof(MainForm), "_activeDrawingObjectIndex");
            activeIndex.SetValue(form, 0);
            refresh.Invoke(form, null);
            var tab = (DrawingScopeButton)tabs.Controls[0];
            var add = tabs.Controls[1];
            var tabHandle = tab.Handle;
            var addHandle = add.Handle;
            var additions = 0;
            var removals = 0;
            tabs.ControlAdded += (_, _) => additions++;
            tabs.ControlRemoved += (_, _) => removals++;
            for (var iteration = 0; iteration < 100; iteration++) refresh.Invoke(form, null);
            AssertTimeline(additions == 0 && removals == 0 && tabs.Controls.Count == 2
                && ReferenceEquals(tabs.Controls[0], tab) && ReferenceEquals(tabs.Controls[1], add)
                && tab.Handle == tabHandle && add.Handle == addHandle && !tab.IsDisposed,
                "Repeated symbol presentation refresh recreated controls or native handles.");

            var second = project.AddDrawingObject("Long renamed symbol");
            activeIndex.SetValue(form, project.DrawingObjects.Count - 1);
            refresh.Invoke(form, null);
            AssertTimeline(ReferenceEquals(tabs.Controls[0], tab) && Equals(tab.Tag, second.Id)
                && tab.Text == second.Name && tab.AccessibleName == UiLocalization.T("Symbol Canvas")
                && tab.AccessibleDescription == second.Name
                && tab.Width == tab.PreferredScopeWidth && tab.CurrentScope == !second.IsOpenCanvas,
                "Reused symbol tab did not follow the active object or its presentation.");
            AssertTimeline(project.TryRemoveDrawingObject(project.DrawingObjects[0].Id, out _),
                "UI refresh fixture could not remove the preceding symbol.");
            activeIndex.SetValue(form, 0);
            refresh.Invoke(form, null);
            switchScope.Invoke(form, [false, false]);
            var openCanvas = project.DrawingObjects[(int)activeIndex.GetValue(form)!];
            AssertTimeline(openCanvas.IsOpenCanvas && Equals(tab.Tag, openCanvas.Id) && !tab.CurrentScope
                && tab.AccessibleName == UiLocalization.T("Free Canvas")
                && ReferenceEquals(tabs.Controls[0], tab) && ReferenceEquals(tabs.Controls[1], add)
                && tab.Handle == tabHandle && add.Handle == addHandle
                && additions == 0 && removals == 0,
                "Reused symbol scope button did not switch to the open canvas without recreating controls.");
            switchScope.Invoke(form, [true, false]);
            AssertTimeline((int)activeIndex.GetValue(form)! == 0 && Equals(tab.Tag, second.Id) && tab.CurrentScope
                && tab.Text == second.Name
                && ReferenceEquals(tabs.Controls[0], tab) && ReferenceEquals(tabs.Controls[1], add)
                && tab.Handle == tabHandle && add.Handle == addHandle
                && additions == 0 && removals == 0,
                "Reused symbol scope button did not return to the remembered symbol without recreating controls.");
        }

        using (var panel = new SceneLightingPanel())
        {
            var states = Enumerable.Range(0, 20).Select(index => default(SceneLightEditorState) with
            {
                Id = "light-" + index,
                Name = "Light " + index,
                Kind = SceneLightKind.Point,
                Enabled = true,
                Color = Color.White,
                Intensity = 1,
                Range = 100,
                AreaWidth = 1,
                AreaHeight = 1,
                ParametersEditable = true
            }).ToArray();
            panel.SetLights(states, states[10].Id);
            var list = (ListBox)RequireField(typeof(SceneLightingPanel), "_lights").GetValue(panel)!;
            _ = list.Handle;
            list.TopIndex = 8;
            var top = list.TopIndex;
            var rows = list.Items.Cast<object>().ToArray();
            var selectionChanges = 0;
            var lightChanges = 0;
            panel.SelectionChanged += (_, _) => selectionChanges++;
            panel.LightChanged += (_, _) => lightChanges++;
            for (var iteration = 0; iteration < 100; iteration++)
            {
                states[10] = states[10] with { Intensity = 1 + iteration };
                panel.SetLights(states, states[10].Id);
            }
            AssertTimeline(list.Items.Count == rows.Length && list.SelectedIndex == 10
                && list.TopIndex == top && selectionChanges == 0 && lightChanges == 0
                && rows.Where((row, index) => !ReferenceEquals(row, list.Items[index])).Count() == 0,
                "Light parameter refresh rebuilt rows, moved scrolling or emitted edit/selection events.");
            states[10] = states[10] with { Name = "Renamed light", Enabled = false };
            panel.SetLights(states, states[10].Id);
            AssertTimeline(list.GetItemText(list.Items[10])?.Contains("Renamed light", StringComparison.Ordinal) == true
                && ReferenceEquals(rows[10], list.Items[10]),
                "Incremental light refresh retained stale display text.");
            panel.SetLights(states.Skip(1).Reverse().ToArray(), states[10].Id);
            AssertTimeline(list.Items.Count == 19 && list.SelectedIndex == 9
                && panel.SelectedLightId == states[10].Id && selectionChanges == 0 && lightChanges == 0,
                "Light removal/reordering lost stable-ID selection or generated editor commands.");
            panel.SetLights([], null);
            AssertTimeline(list.Items.Count == 0 && list.SelectedIndex == -1,
                "Incremental light refresh retained removed rows.");
        }
        Console.WriteLine("ui_refresh_stability=ok,symbol_refreshes=100,light_refreshes=100");
    }

    private static void RunVaultPresentationRegression()
    {
        using (var host = new Form
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30000, -30000), ClientSize = new Size(306, 600)
        })
        using (var panel = new LibraryVaultPanel { Dock = DockStyle.Fill })
        {
            host.Controls.Add(panel);
            var project = VectorProject.CreateEmpty();
            var symbol = project.AddDrawingObject("Vault reopen fixture");
            for (var index = 0; index < 128; index++) project.AddDrawingObject("Asset " + index);
            panel.BindProject(project);
            panel.SetActiveDrawingObject(symbol.Id);
            host.Show();
            var tree = (TreeView)RequireField(typeof(LibraryVaultPanel), "_projectObjects").GetValue(panel)!;
            var rows = tree.Nodes.Cast<TreeNode>().ToArray();
            var selected = tree.SelectedNode;
            for (var iteration = 0; iteration < 8; iteration++)
            {
                host.Hide();
                host.Show();
                AssertTimeline(tree.Nodes.Count == rows.Length && ReferenceEquals(tree.SelectedNode, selected)
                    && rows.Where((row, index) => !ReferenceEquals(row, tree.Nodes[index])).Count() == 0,
                    "Reopening unchanged Vault rebuilt asset rows or lost selection.");
            }
            host.Hide();
            AssertTimeline(project.TryRenameDrawingObject(symbol.Id, "Renamed while hidden"),
                "Vault fixture could not rename its hidden asset.");
            host.Show();
            AssertTimeline(tree.SelectedNode?.Text == "Renamed while hidden",
                "Reopening Vault retained stale asset metadata from the hidden project.");

            var directory = CreateTemporaryDirectory("vault-reopen");
            try
            {
                var source = Path.Combine(directory, "asset.svg");
                File.WriteAllText(source, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"8\" height=\"8\"/>");
                AssertTimeline(project.TryAddExternalSvgAsset("Linked asset", source, "",
                    BitmapImageRasterizer.ComputeSha256(source), out _), "Vault SVG fixture failed.");
                var available = true;
                panel.SetExternalSvgAssetAvailabilityProvider(_ => available);
                var categoryType = typeof(LibraryVaultPanel).GetNestedType("AssetCategory", PrivateInstanceFlags)!;
                RequireMethod(typeof(LibraryVaultPanel), "SelectAssetCategory")
                    .Invoke(panel, [Enum.Parse(categoryType, "ExternalSvg"), true]);
                var svgRow = tree.Nodes[0];
                host.Hide();
                host.Show();
                AssertTimeline(ReferenceEquals(tree.Nodes[0], svgRow),
                    "Unchanged SVG availability needlessly rebuilt the Vault list.");
                host.Hide();
                available = false;
                host.Show();
                AssertTimeline(tree.Nodes[0].Tag is ITreeNodeLeadingIconSource { LeadingIcon: SvgIconKind.Warning },
                    "Reusing Vault rows concealed a file that became unavailable while hidden.");
                host.Hide();
                available = true;
                host.Show();
                AssertTimeline(tree.Nodes[0].Tag is ITreeNodeLeadingIconSource { LeadingIcon: SvgIconKind.AssetSvg },
                    "Reopening Vault did not clear a recovered file's missing warning.");
            }
            finally
            {
                DeleteTemporaryDirectory(directory);
            }
        }

        using (var form = new MainForm())
        {
            var drawer = (Panel)RequireField(typeof(MainForm), "_vaultDrawer").GetValue(form)!;
            var width = (int)RequireField(typeof(MainForm), "_vaultDrawerExpandedWidth").GetValue(form)!;
            var visibleWidth = RequireField(typeof(MainForm), "_vaultDrawerVisibleWidth");
            var applyClip = RequireMethod(typeof(MainForm), "ApplyVaultDrawerClip");
            visibleWidth.SetValue(form, width / 2);
            applyClip.Invoke(form, null);
            var clip = drawer.Region;
            var regionChanges = 0;
            drawer.RegionChanged += (_, _) => regionChanges++;
            for (var iteration = 0; iteration < 32; iteration++) applyClip.Invoke(form, null);
            AssertTimeline(clip is not null && ReferenceEquals(clip, drawer.Region) && regionChanges == 0,
                "Unchanged Vault animation positions replaced the native clipping region.");
            drawer.Height += 17;
            applyClip.Invoke(form, null);
            AssertTimeline(regionChanges == 1 && !ReferenceEquals(clip, drawer.Region),
                "Vault clipping did not invalidate when the drawer height changed.");

            var open = RequireField(typeof(MainForm), "_vaultDrawerOpen");
            var from = RequireField(typeof(MainForm), "_vaultDrawerAnimationFromWidth");
            var to = RequireField(typeof(MainForm), "_vaultDrawerAnimationToWidth");
            var started = RequireField(typeof(MainForm), "_vaultDrawerAnimationStartedTimestamp");
            var duration = RequireField(typeof(MainForm), "_vaultDrawerAnimationDurationMilliseconds");
            var tick = RequireMethod(typeof(MainForm), "TickVaultDrawer");
            foreach (var opening in new[] { true, false })
            {
                open.SetValue(form, opening);
                visibleWidth.SetValue(form, opening ? 0 : width);
                from.SetValue(form, opening ? 0 : width);
                to.SetValue(form, opening ? width : 0);
                duration.SetValue(form, 160d);
                started.SetValue(form, Stopwatch.GetTimestamp() - Stopwatch.Frequency);
                tick.Invoke(form, null);
                var timer = (System.Windows.Forms.Timer)RequireField(typeof(MainForm), "_vaultDrawerTimer").GetValue(form)!;
                AssertTimeline((int)visibleWidth.GetValue(form)! == (opening ? width : 0)
                    && drawer.Region is null && !timer.Enabled,
                    "A delayed Vault tick extended a finished animation or retained its clipping region.");
            }
        }
        Console.WriteLine("vault_presentation=ok,reopen_rows=reused,hidden_changes=checked,clip_updates=coalesced,delayed_tick=completed");
    }

    private static void RunImmediateColorEditingRegression()
    {
        RunSharedColorPickerRegression();
        using var host = new Form
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30000, -30000), ClientSize = new Size(500, 500)
        };
        host.Show();
        Application.DoEvents();
        using var dock = new DashDock();
        host.Controls.Add(dock);
        var requests = 0;
        dock.WorkspaceColorRequested += (_, _) => requests++;
        var mouseDown = typeof(DashDock).GetMethod("OnMouseDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var mouseUp = typeof(DashDock).GetMethod("OnMouseUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        foreach (var compact in new[] { false, true })
        {
            dock.Compact = compact;
            void ClickAt(Point point)
            {
                mouseDown.Invoke(dock, [new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
                mouseUp.Invoke(dock, [new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
            }
            var previous = requests;
            ClickAt(new Point(dock.Width - 2, dock.Height / 2));
            AssertTimeline(requests == previous, "Workspace color text or surrounding area opened the picker.");
            ClickAt(new Point(dock.SwatchBounds.Left + 3, dock.SwatchBounds.Top + 3));
            AssertTimeline(requests == previous + 1, "Workspace swatch did not open its picker.");
        }
        dock.Enabled = false;
        mouseDown.Invoke(dock, [new MouseEventArgs(MouseButtons.Left, 1, 20, 20, 0)]);
        mouseUp.Invoke(dock, [new MouseEventArgs(MouseButtons.Left, 1, 20, 20, 0)]);
        AssertTimeline(requests == 2, "Disabled workspace color control emitted a request.");
        dock.Enabled = true;

        foreach (var reason in new[] { ToolStripDropDownCloseReason.AppClicked, ToolStripDropDownCloseReason.Keyboard,
            ToolStripDropDownCloseReason.CloseCalled })
        {
            using var flyout = new WorkspaceColorFlyout();
            var previews = 0;
            var completed = 0;
            flyout.ColorPreviewChanged += (_, _) => previews++;
            flyout.ColorEditingCompleted += (_, _) => completed++;
            flyout.ShowFor(dock, Color.CornflowerBlue);
            var panel = (WorkspaceColorPickerPanel)RequireField(typeof(WorkspaceColorFlyout), "_picker").GetValue(flyout)!;
            var red = (ModernNumericUpDown)RequireField(typeof(WorkspaceColorPickerPanel), "_red").GetValue(panel)!;
            red.Value = 19;
            var current = flyout.Color;
            flyout.Close(reason);
            AssertTimeline(flyout.Color == current && previews == 1 && completed == 1,
                "Closing the workspace picker discarded or duplicated a live color update.");
            AssertTimeline(!Descendants(panel).OfType<Button>().Any(button => button.Text is "Apply" or "Cancel"),
                "Workspace picker still requires confirmation.");
        }

        using var tint = new DrawingObjectInstancePanel();
        var tintStarts = 0;
        var tintCompletes = 0;
        var tintCancels = 0;
        var tintChanges = 0;
        tint.AppearanceInteractionStarted += (_, _) => tintStarts++;
        tint.AppearanceInteractionCompleted += (_, _) => tintCompletes++;
        tint.AppearanceInteractionCanceled += (_, _) => tintCancels++;
        tint.AppearanceChanged += (_, _) => tintChanges++;
        EditPicker(() => RequireMethod(typeof(DrawingObjectInstancePanel), "ChooseTint").Invoke(tint, null), picker =>
            AssertTimeline(tintChanges == 2 && (Color)RequireField(typeof(DrawingObjectInstancePanel), "_tintColor").GetValue(tint)! == picker.Color,
                "Symbol tint did not apply before picker close."));
        AssertTimeline(tintStarts == 1 && tintCompletes == 1 && tintCancels == 0,
            "Closing symbol tint canceled its live edit or split its transaction.");

        using var lighting = new SceneLightingPanel();
        lighting.SetLights([new SceneLightEditorState("light", "Light", SceneLightKind.Point, true,
            Color.White, 1, 100, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 1, 1, false, 1, 0)], "light");
        var lightChanges = 0;
        var lightCompletes = 0;
        var lightCancels = 0;
        lighting.LightChanged += (_, e) => { if (e.Fields == SceneLightChangedFields.Color) lightChanges++; };
        lighting.InteractionCompleted += (_, _) => lightCompletes++;
        lighting.InteractionCanceled += (_, _) => lightCancels++;
        EditPicker(() => RequireMethod(typeof(SceneLightingPanel), "ChooseColor").Invoke(lighting, null), _ =>
            AssertTimeline(lightChanges == 2, "Light color did not update while the picker was open."), escape: true);
        AssertTimeline(lightCompletes == 0 && lightCancels == 1 && lightChanges == 3,
            "Escape failed to cancel the light color transaction and restore its preview.");

        using var filters = new SymbolFiltersPanel();
        filters.SetFilters(new SymbolFilters { Glow = SymbolGlowFilter.Default });
        var patches = 0;
        var filterCompletes = 0;
        var filterCancels = 0;
        filters.FiltersChanged += (_, _) => patches++;
        filters.InteractionCompleted += (_, _) => filterCompletes++;
        filters.InteractionCanceled += (_, _) => filterCancels++;
        EditPicker(() => RequireMethod(typeof(SymbolFiltersPanel), "ChooseColor").Invoke(filters,
            [Enum.Parse(typeof(SymbolFiltersPanel).GetNestedType("FilterKind", System.Reflection.BindingFlags.NonPublic)!, "Glow")]),
            _ => AssertTimeline(patches == 2, "Glow color did not update before close."));
        EditPicker(() => RequireMethod(typeof(SymbolFiltersPanel), "ChooseEdgeColor").Invoke(filters, [false]),
            _ => AssertTimeline(patches == 4, "Edge color did not update before close."), escape: true);
        AssertTimeline(filterCompletes == 1 && filterCancels == 1 && patches == 5,
            "Filter color confirmation/cancellation lost its transaction or rollback preview.");

        using var form = new MainForm { ShowInTaskbar = false, Location = new Point(-30000, -30000) };
        var scene = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var layerColor = scene.GetLayerColor(scene.ActiveLayer);
        EditPicker(() => RequireMethod(typeof(MainForm), "ChooseTimelineLayerColor").Invoke(form, null), picker =>
            AssertTimeline(scene.GetLayerColor(scene.ActiveLayer) == picker.Color, "Layer color was only applied after close."), escape: true);
        AssertTimeline(scene.GetLayerColor(scene.ActiveLayer) == layerColor
            && RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is false,
            "Canceling layer color retained its preview or created an undo entry.");
        EditPicker(() => RequireMethod(typeof(MainForm), "ChooseTimelineLayerColor").Invoke(form, null), picker =>
            AssertTimeline(scene.GetLayerColor(scene.ActiveLayer) == picker.Color, "Layer color preview did not apply."));
        AssertTimeline(scene.GetLayerColor(scene.ActiveLayer) != layerColor
            && RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true
            && scene.GetLayerColor(scene.ActiveLayer) == layerColor, "Live layer color did not preserve one undo step.");
        var groupId = scene.Timeline.CreateTabGroup("Live color");
        var oldGroup = scene.Timeline.TabGroups.Single(group => group.Id == groupId);
        EditPicker(() => RequireMethod(typeof(TimelineStrip), "EditTabGroupColor").Invoke(timeline, [groupId]), _ => { }, escape: true);
        AssertTimeline(scene.Timeline.TabGroups.Single(group => group.Id == groupId) == oldGroup
            && RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is false,
            "Canceling tab group color replaced its inherited color or created an undo entry.");
        EditPicker(() => RequireMethod(typeof(TimelineStrip), "EditTabGroupColor").Invoke(timeline, [groupId]), picker =>
            AssertTimeline((Color?)RequireMethod(typeof(TimelineStrip), "GetTabGroupColor").Invoke(timeline, [groupId]) == picker.Color,
                "Tab group color did not apply before close."));
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true
            && scene.Timeline.TabGroups.Single(group => group.Id == groupId) == oldGroup,
            "Live tab-group color did not preserve its original state in one undo step.");

        var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "live-colors");
        Directory.CreateDirectory(output);
        using var bitmap = new Bitmap(dock.Width, dock.Height);
        dock.DrawToBitmap(bitmap, dock.ClientRectangle);
        AssertTimeline(bitmap.GetPixel(dock.Width - 5, dock.Height / 2).ToArgb() == host.BackColor.ToArgb(),
            "Workspace color entry retained its outer surface or border.");
        bitmap.Save(Path.Combine(output, "workspace-swatch.png"));
        Console.WriteLine("immediate_color_editing=ok,swatch_only=ok,confirm_cancel=ok,layer_and_group_undo=ok");

        void EditPicker(Action open, Action<ProfessionalColorPickerDialog> check, bool escape = false)
        {
            Exception? failure = null;
            var visited = false;
            using var timer = new System.Windows.Forms.Timer { Interval = 30 };
            timer.Tick += (_, _) =>
            {
                var picker = Application.OpenForms.OfType<ProfessionalColorPickerDialog>().FirstOrDefault();
                if (picker is null) return;
                timer.Stop();
                visited = true;
                try
                {
                    AssertTimeline(picker.AcceptButton is Button && picker.CancelButton is Button,
                        "A color dialog lacks confirmation or cancellation.");
                    var hex = (ModernTextInput)RequireField(typeof(ProfessionalColorPickerDialog), "_hex").GetValue(picker)!;
                    hex.Text = "#123456";
                    hex.Text = "#345678";
                    check(picker);
                    if (escape)
                    {
                        object[] args = [Message.Create(picker.Handle, 0x0100, IntPtr.Zero, IntPtr.Zero), Keys.Escape];
                        AssertTimeline((bool)RequireMethod(typeof(ProfessionalColorPickerDialog), "ProcessCmdKey",
                            [typeof(Message).MakeByRefType(), typeof(Keys)]).Invoke(picker, args)!, "Escape did not close color editing.");
                    }
                    else ((Button)picker.AcceptButton!).PerformClick();
                }
                catch (Exception ex) { failure = ex; picker.Close(); }
            };
            timer.Start();
            open();
            AssertTimeline(visited, "The color command did not open a picker.");
            if (failure is not null) throw new InvalidOperationException("Immediate color regression failed.", failure);
        }

        static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control child in root.Controls)
            {
                yield return child;
                foreach (var descendant in Descendants(child)) yield return descendant;
            }
        }
    }

    private static void RunInspectorWorkflowRegression()
    {
        var directory = CreateTemporaryDirectory("inspector-workflow");
        try
        {
            var imagePath = Path.Combine(directory, "preview.png");
            WriteFixturePng(imagePath, 64, 48);
            using var form = new MainForm { ShowInTaskbar = false, Location = new Point(-30000, -30000) };
            form.Show();
            Application.DoEvents();
            ((System.Windows.Forms.Timer)RequireField(typeof(MainForm), "_timer").GetValue(form)!).Stop();
            var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
            var drawing = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
            var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
            var page = (ThemedScrollPanel)RequireField(typeof(MainForm), "_basicInspectorPage").GetValue(form)!;
            var geometry = (ObjectGeometryPanel)RequireField(typeof(MainForm), "_objectGeometryPanel").GetValue(form)!;
            var editors = (ModernNumericUpDown[])RequireField(typeof(ObjectGeometryPanel), "_values").GetValue(geometry)!;
            var image = (ImageInspectorPanel)RequireField(typeof(MainForm), "_imageInspector").GetValue(form)!;
            var summary = (SelectionSummaryPanel)RequireField(typeof(MainForm), "_objectInspector").GetValue(form)!;
            var textProperties = (TextSettingsPanel)RequireField(typeof(MainForm), "_textSettingsPanel").GetValue(form)!;
            var textDefaults = (TextSettingsPanel)RequireField(typeof(MainForm), "_textToolSettingsPanel").GetValue(form)!;
            var category = RequireField(typeof(MainForm), "_inspectorCategory");
            var update = RequireMethod(typeof(MainForm), "UpdateInspector", [typeof(bool)]);
            var select = RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]);
            var shortcut = RequireMethod(typeof(MainForm), "HandleInspectorCategoryShortcut", [typeof(Keys)]);
            var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");
            var propertyNavigation = (Panel)RequireField(typeof(MainForm), "_inspectorPropertyNavigation").GetValue(form)!;
            var objectButton = propertyNavigation.Controls.OfType<SvgIconButton>()
                .Single(button => button.Icon == SvgIconKind.InspectorObject);
            var activate = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
            void Refresh() => update.Invoke(form, [true]);
            void Reveal(int number) => shortcut.Invoke(form, [Keys.Control | Keys.Alt | (Keys)((int)Keys.D1 + number - 1)]);
            void AssertCategory(string expected) => AssertTimeline(category.GetValue(form)?.ToString() == expected,
                $"Inspector category mismatch: expected={expected}, actual={category.GetValue(form)}.");
            void Near(float actual, float expected, string message) => AssertTimeline(Math.Abs(actual - expected) < 1.1f,
                $"{message}: expected={expected}, actual={actual}.");
            void Edit(ObjectTransformField field, float value) => editors[(int)field].Value =
                (decimal)(field == ObjectTransformField.Rotation ? value : VectorUnits.ToPixels(value));
            void Select(int index)
            {
                select.Invoke(form, [index, false]);
                Refresh();
            }
            Refresh();
            AssertTimeline(!objectButton.Enabled, "Object navigation must be disabled without an inspection target.");
            var diagnostics = (FlaDiagnosticsPanel)RequireField(typeof(MainForm), "_flaDiagnostics").GetValue(form)!;
            var diagnosticsButton = propertyNavigation.Controls.OfType<SvgIconButton>()
                .Single(button => button.Icon == SvgIconKind.FlaDiagnostics);
            diagnosticsButton.PerformClick();
            Refresh();
            AssertCategory("FlaDiagnostics");
            AssertTimeline(diagnostics.Visible && !page.Visible && !diagnostics.Running,
                "Opening the registered diagnostics page should only display it.");
            Reveal(7);
            AssertTimeline(!diagnostics.Visible, "Document navigation left diagnostics visible.");
            Reveal(1);
            AssertCategory("Document");
            activate.Invoke(form, [ToolMode.Rectangle]);
            AssertCategory("Tools");
            AssertTimeline(!objectButton.Enabled, "Choosing a tool enabled Object without an inspection target.");
            int UndoCount()
            {
                var stack = RequireField(typeof(MainForm), "_undoStack").GetValue(form)!;
                return (int)stack.GetType().GetProperty("Count")!.GetValue(stack)!;
            }
            void AssertOrder()
            {
                Application.DoEvents();
                AssertTimeline(geometry.Visible, "Selected object lost Position and Size.");
                foreach (var name in new[] { "_objectInspector", "_imageInspector", "_textSettingsPanel",
                    "_drawingObjectInstancePanel", "_spatialMaterialPanel", "_tweenCurveEditorPanel" })
                {
                    var panel = (Control)RequireField(typeof(MainForm), name).GetValue(form)!;
                    AssertTimeline(!panel.Visible || !ReferenceEquals(panel.Parent, geometry.Parent)
                        || panel.Bottom <= geometry.Top,
                        $"Object-specific panel {name} overlaps or follows Position and Size.");
                }
            }
            void CheckSelection(int index)
            {
                Select(-1);
                Reveal(7);
                AssertCategory("Document");
                Select(index);
                AssertCategory("None");
                AssertTimeline(objectButton.Enabled, "A selected object did not enable Object navigation.");
                AssertOrder();
                foreach (var manual in new[] { (6, "Tools"), (7, "Document"), (2, "Color") })
                {
                    Reveal(manual.Item1);
                    Refresh();
                    Refresh();
                    RequireMethod(typeof(MainForm), "SyncSelectionToStage", [typeof(bool), typeof(bool)])
                        .Invoke(form, [false, true]);
                    Refresh();
                    AssertCategory(manual.Item2);
                }
                Reveal(1);
            }
            foreach (var shape in new[] { ShapeKind.Rectangle, ShapeKind.Ellipse, ShapeKind.Triangle,
                ShapeKind.Polygon, ShapeKind.Star, ShapeKind.Line })
            {
                var index = drawing.AddObject(0, new PointF(300, 100), new SizeF(100, 60), 0, 2,
                    Color.Blue, 64, shape, 5);
                CheckSelection(index);
                Edit(ObjectTransformField.X, 420);
                Edit(ObjectTransformField.Width, 200);
                Edit(ObjectTransformField.Rotation, 25);
                Near(drawing.X[index], 420, $"{shape} center");
                Near(drawing.Width[index], 200, $"{shape} width");
                Near(drawing.Angle[index] * 180 / MathF.PI, 25, $"{shape} rotation");
                AssertTimeline(shape != ShapeKind.Line || !editors[3].Enabled,
                    "Line selection height must not masquerade as editable thickness.");
            }
            var path = drawing.AddPathObject(0, [new(0, 0), new(100, 0), new(100, 60), new(0, 60)],
                0, Color.Blue, Color.Transparent, 64);
            CheckSelection(path);
            Edit(ObjectTransformField.Width, 200);
            Near(drawing.Width[path], 200, "Path bounds width");
            Edit(ObjectTransformField.Rotation, 30);
            AssertTimeline(editors[4].Value == 0, "Baked path rotation must use an increment.");
            var rotatedWidth = drawing.Width[path];
            Edit(ObjectTransformField.Rotation, 30);
            AssertTimeline(Math.Abs(drawing.Width[path] - rotatedWidth) > 5, "Repeated path rotation was ignored.");
            var pencil = drawing.AddFreehandStroke(0, [new(0, 0), new(100, 0), new(100, 60)],
                4, Color.Blue, false, 64);
            CheckSelection(pencil);
            Edit(ObjectTransformField.Width, 300);
            Near(drawing.Width[pencil], 300, "Pencil bounds including stroke");
            var svg = drawing.AddImportedSvgObject(0, new PointF(400, 100), new SizeF(100, 50),
                "<svg xmlns='http://www.w3.org/2000/svg' width='100' height='50'><rect width='100' height='50'/></svg>", "Fixture SVG");
            CheckSelection(svg);
            Edit(ObjectTransformField.X, 500);
            Edit(ObjectTransformField.Width, 250);
            Near(drawing.X[svg], 500, "SVG center");
            Near(drawing.Width[svg], 250, "SVG local size");
            var text = drawing.AddTextObject(0, new PointF(200, 100), new TextObjectData("Editable text",
                TextGeometry.FallbackFontFamilyName, 24, TextFontStyle.Regular, TextHorizontalAlignment.Left,
                new SizeF(200, 80)), Color.White);
            CheckSelection(text);
            Edit(ObjectTransformField.Rotation, 40);
            Edit(ObjectTransformField.Width, 300);
            AssertTimeline(drawing.ShapeKind[text] == ShapeKind.Text, "Local resizing converted native text to a path.");
            Near(drawing.Width[text], 300, "Text local width");
            RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Text]);
            AssertCategory("Tools");
            AssertTimeline(!objectButton.Enabled, "Tool activation retained a stale editable Object entry.");
            Reveal(1);
            AssertCategory("Tools");
            RequireMethod(typeof(MainForm), "RequestObjectInspectorForSelection").Invoke(form, null);
            Refresh();
            AssertCategory("None");
            AssertTimeline(objectButton.Enabled, "An explicit object action did not restore Object navigation.");
            var defaultsSize = textDefaults.FontSizePoints;
            textProperties.SetSettings(textProperties.FontFamilyName, 36, TextFontStyle.Bold, TextHorizontalAlignment.Center);
            RequireMethod(typeof(MainForm), "ApplyTextSettingsChange").Invoke(form, [TextHorizontalAlignment.Center]);
            AssertTimeline(drawing.TryGetTextObjectData(text, out var editedText) && editedText.FontSizePoints == 36
                && textDefaults.FontSizePoints == defaultsSize, "Text object settings overwrote tool defaults.");
            Reveal(6);
            var beforeDefaults = UndoCount();
            textDefaults.SetSettings(textDefaults.FontFamilyName, 18, TextFontStyle.Italic, TextHorizontalAlignment.Right);
            ((ModernNumericUpDown)RequireField(typeof(TextSettingsPanel), "_fontSize").GetValue(textDefaults)!).Value = 20;
            Refresh();
            AssertTimeline(UndoCount() == beforeDefaults && drawing.TryGetTextObjectData(text, out editedText)
                && editedText.FontSizePoints == 36, "Text tool defaults mutated selected text or undo history.");
            AssertCategory("Tools");
            AssertTimeline(project.TryAddImageAssetFromSource("Inspector image", imagePath,
                BitmapImageRasterizer.ComputeSha256(imagePath), 64, 48, 96, BitmapImageImportSettings.Default, out var asset)
                && asset is not null, "Could not register inspector image.");
            var imageId = asset!.Id;
            var bitmap = drawing.AddBitmapObject(0, new PointF(100, 100),
                new BitmapObjectData { ImageAssetId = imageId, PlacedSize = new SizeF(640, 480) });
            var secondBitmap = drawing.AddBitmapObject(0, new PointF(1000, 100),
                new BitmapObjectData { ImageAssetId = imageId, PlacedSize = new SizeF(320, 240) });
            CheckSelection(bitmap);
            Edit(ObjectTransformField.Rotation, 30);
            Edit(ObjectTransformField.Width, 300);
            Near(drawing.Width[bitmap], 300, "Rotated bitmap local width");
            Near(drawing.Height[bitmap], 480, "Unlocked bitmap height");
            var numeric = editors[0];
            var beforeGesture = UndoCount();
            var previousX = drawing.X[bitmap];
            RequireMethod(typeof(ModernNumericUpDown), "BeginStepperInteraction").Invoke(numeric, null);
            Edit(ObjectTransformField.X, 350);
            Edit(ObjectTransformField.X, 370);
            Near(drawing.X[bitmap], 370, "Numeric gesture did not preview the latest value");
            AssertTimeline(UndoCount() == beforeGesture, "A numeric preview added undo entries before completion.");
            RequireMethod(typeof(ModernNumericUpDown), "EndStepperInteraction", [typeof(bool)]).Invoke(numeric, [false]);
            Near(drawing.X[bitmap], 370, "Numeric gesture completion");
            AssertTimeline(UndoCount() == beforeGesture + 1, "Numeric gesture must create one undo entry.");
            RequireMethod(typeof(ModernNumericUpDown), "BeginStepperInteraction").Invoke(numeric, null);
            Edit(ObjectTransformField.X, 450);
            RequireMethod(typeof(ModernNumericUpDown), "EndStepperInteraction", [typeof(bool)]).Invoke(numeric, [true]);
            Near(drawing.X[bitmap], 370, "Canceled numeric gesture");
            AssertTimeline(UndoCount() == beforeGesture + 1, "Cancel added an undo entry.");
            AssertTimeline(undo.Invoke(form, null) is true, "Numeric transform undo was unavailable.");
            Near(drawing.X[bitmap], previousX, "Numeric transform undo");
            Select(bitmap);
            // A single bitmap uses the image inspector and Stage. Only a visible
            // summary panel owns an additional preview raster.
            var imageStage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
            var preview = (Control)RequireField(typeof(SelectionSummaryPanel), "_preview").GetValue(summary)!;
            BitmapImageRaster? PreviewRaster() => summary.Visible
                ? (BitmapImageRaster?)RequireField(preview.GetType(), "_raster").GetValue(preview)
                : imageStage.BitmapImageResolver?.Invoke(imageId);
            var raster = PreviewRaster();
            Refresh();
            AssertTimeline(image.Visible && raster is not null && ReferenceEquals(raster, PreviewRaster()),
                "Bitmap preview did not reuse the cached raster.");
            var display = (ComboBox)RequireField(typeof(ImageInspectorPanel), "_displayMode").GetValue(image)!;
            display.SelectedIndex = 1;
            AssertTimeline(project.ImageAssets.Single(item => item.Id == imageId).ImportSettings.FilterMode == ImageFilterMode.Point
                && imageStage.BitmapImageSampling(imageId) == BitmapSampling.Point
                && (!summary.Visible || RequireField(preview.GetType(), "_sampling").GetValue(preview) is BitmapSampling.Point),
                "Image display mode did not update the shared asset and preview.");
            Near(drawing.Width[bitmap], 300, "Display mode resized custom placement");
            Near(drawing.Width[secondBitmap], 320, "Display mode resized another placement");
            AssertTimeline(undo.Invoke(form, null) is true
                && project.ImageAssets.Single(item => item.Id == imageId).ImportSettings.FilterMode == ImageFilterMode.Bilinear,
                "Image display mode did not retain shared-asset undo.");
            CheckSelection(bitmap);
            Select(-1);
            AssertCategory("Tools");
            AssertTimeline(!objectButton.Enabled, "Deselecting left Object navigation enabled.");
            Reveal(7);
            AssertCategory("Document");
            select.Invoke(form, [bitmap, true]);
            Reveal(6);
            Refresh();
            AssertCategory("Tools");
            RequireMethod(typeof(MainForm), "SelectAllObjectsInCurrentFrame").Invoke(form, null);
            AssertCategory("None");
            AssertOrder();
            AssertTimeline(!preview.Visible, "Multi-selection retained a single bitmap preview.");
            var keepRatio = (CheckBox)RequireField(typeof(ObjectGeometryPanel), "_keepRatio").GetValue(geometry)!;
            AssertTimeline(keepRatio.Checked && !keepRatio.Enabled, "Group size must remain proportional.");
            Select(bitmap);
            drawing.SetLayerLocked(0, true);
            Refresh();
            AssertTimeline(!editors[0].Enabled, "Locked object still exposes editable transforms.");
            drawing.SetLayerLocked(0, false);
            Reveal(7);
            RequireMethod(typeof(MainForm), "ToggleInspectorPanel").Invoke(form, null);
            Select(text);
            AssertTimeline(RequireField(typeof(MainForm), "_inspectorPanelOpen").GetValue(form) is false,
                "Selection reopened a closed inspector.");
            RequireMethod(typeof(MainForm), "ToggleInspectorPanel").Invoke(form, null);
            Select(bitmap);
            timeline.AutoKeyframeEnabled = false;
            drawing.Timeline.SetTrackDuration(drawing.Timeline.Tracks[0].Id, 6);
            RequireMethod(typeof(MainForm), "ApplyBoundTimelineDuration", [typeof(int), typeof(bool)]).Invoke(form, [0, true]);
            var setFrame = RequireMethod(typeof(MainForm), "SetFrame", [typeof(int), typeof(bool), typeof(bool), typeof(bool)]);
            Reveal(7);
            setFrame.Invoke(form, [5, true, true, false]);
            AssertTimeline(timeline.CurrentFrame == 5, "Held exposure fixture did not reach the requested frame.");
            AssertCategory("Document");
            Select(bitmap);
            var heldX = drawing.X[bitmap];
            Edit(ObjectTransformField.X, heldX + 25);
            AssertTimeline(undo.Invoke(form, null) is true, "Held exposure transform undo unavailable.");
            Near(drawing.X[bitmap], heldX, "Held exposure undo");
            timeline.AutoKeyframeEnabled = true;
            Select(bitmap);
            Edit(ObjectTransformField.X, heldX + 35);
            var activeObject = (int)RequireField(typeof(MainForm), "_selectedObject").GetValue(form)!;
            Near(drawing.X[activeObject], heldX + 35, "Auto Key transform");
            AssertTimeline(undo.Invoke(form, null) is true, "Auto Key transform undo unavailable.");
            setFrame.Invoke(form, [0, true, true, false]);
            Near(drawing.X[bitmap], heldX, "Auto Key undo changed the original exposure");
            timeline.AutoKeyframeEnabled = false;
            RunInspectorInstanceSelectionRegression(form, project, geometry);
            Console.WriteLine("inspector_workflow=ok,selection_routes=all,manual_navigation=stable,transform_order=last,numeric_undo=ok,image_sampling=ok,text_defaults=isolated,autokey=ok");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static void RunInspectorInstanceSelectionRegression(MainForm form, VectorProject project, ObjectGeometryPanel geometry)
    {
        var container = (DrawingObjectDefinition)RequireMethod(typeof(MainForm), "ActiveDrawingObject").Invoke(form, null)!;
        var child = project.AddDrawingObject("Inspector child");
        child.Scene.AddObject(0, new PointF(50, 30), new SizeF(100, 60), 0, 0, Color.Blue, 64, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddDrawingObjectInstance(container.Id, child.Id, new PointF(250, 150), out var nested)
            && nested is not null, "Could not create inspector nested instance.");
        var select = RequireMethod(typeof(MainForm), "SetSceneInstanceSelection", [typeof(DrawingObjectInstanceDefinition), typeof(bool)]);
        var shortcut = RequireMethod(typeof(MainForm), "HandleInspectorCategoryShortcut", [typeof(Keys)]);
        var update = RequireMethod(typeof(MainForm), "UpdateInspector", [typeof(bool)]);
        var category = RequireField(typeof(MainForm), "_inspectorCategory");
        var requestInspector = RequireMethod(typeof(MainForm), "RequestObjectInspectorForSelection");
        var editors = (ModernNumericUpDown[])RequireField(typeof(ObjectGeometryPanel), "_values").GetValue(geometry)!;
        void RevealDocument() => shortcut.Invoke(form, [Keys.Control | Keys.Alt | Keys.D7]);
        void AssertSelected()
        {
            requestInspector.Invoke(form, null);
            update.Invoke(form, [true]);
            Application.DoEvents();
            var settings = (Control)RequireField(typeof(MainForm), "_drawingObjectInstancePanel").GetValue(form)!;
            AssertTimeline(category.GetValue(form)?.ToString() == "None" && geometry.Visible && editors[0].Enabled
                && settings.Visible && settings.Bottom <= geometry.Top,
                $"Instance selection lost Object navigation, editable geometry or specialized-first ordering "
                + $"(category={category.GetValue(form)}, geometry={geometry.Visible}, editable={editors[0].Enabled}, "
                + $"settings={settings.Visible}, settings bottom={settings.Bottom}, geometry top={geometry.Top}).");
        }
        RequireMethod(typeof(MainForm), "RebuildDrawingObjectUnderlay").Invoke(form, null);
        RevealDocument();
        select.Invoke(form, [nested, false]);
        AssertSelected();
        var center = editors[0].Value;
        editors[0].Value = center + 30;
        AssertTimeline(Math.Abs(editors[0].Value - center - 30) < 1.1m, "Nested instance center did not update.");
        var width = editors[2].Value;
        editors[2].Value = width * 2;
        AssertTimeline(Math.Abs(editors[2].Value - width * 2) < 1.1m, "Nested instance local width did not update.");
        editors[4].Value = 30;
        AssertTimeline(Math.Abs(nested!.EvaluateState(0).RotationZ - 30) < 0.01f,
            "Nested instance rotation did not update.");
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true
            && Math.Abs(container.Instances.Single(instance => instance.Id == nested.Id).EvaluateState(0).RotationZ) < 0.01f,
            "Nested instance transform undo failed.");
        nested = container.Instances.Single(instance => instance.Id == nested.Id);
        select.Invoke(form, [nested, false]);
        update.Invoke(form, [true]);
        RevealDocument();
        select.Invoke(form, [nested, false]);
        update.Invoke(form, [true]);
        AssertTimeline(category.GetValue(form)?.ToString() == "Document", "Stable-ID instance refresh stole manual navigation.");
        AssertTimeline(project.TryAddSceneInstance(project.Scenes[0].Id, child.Id, new PointF(400, 200), 0, out var instance)
            && instance is not null, "Could not create scene inspector instance.");
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        tabs.SelectedView = WorkspaceView.SceneEditor;
        RevealDocument();
        select.Invoke(form, [instance, false]);
        AssertSelected();
        editors[4].Value = 25;
        AssertTimeline(Math.Abs(instance!.EvaluateState(0).RotationZ - 25) < 0.01f,
            "Scene instance rotation did not update.");
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true,
            "Scene instance transform undo unavailable.");
        var restoredInstance = project.Scenes[0].Instances.Single(item => item.Id == instance!.Id);
        select.Invoke(form, [restoredInstance, false]);
        RequireField(typeof(MainForm), "_inspectorToolContextActive").SetValue(form, true);
        shortcut.Invoke(form, [Keys.Control | Keys.Alt | Keys.D2]);
        Application.DoEvents();
        var instancePanel = (DrawingObjectInstancePanel)RequireField(typeof(MainForm), "_drawingObjectInstancePanel").GetValue(form)!;
        var appearancePage = (ThemedScrollPanel)RequireField(typeof(MainForm), "_colorInspectorPage").GetValue(form)!;
        var colorEffect = (ComboBox)RequireField(typeof(DrawingObjectInstancePanel), "_colorEffect").GetValue(instancePanel)!;
        AssertTimeline(ReferenceEquals(instancePanel.Parent, appearancePage.Content) && colorEffect.Visible && colorEffect.Enabled,
            "Scene Appearance did not expose the selected instance after tool context activation.");
        colorEffect.SelectedIndex = 2;
        AssertTimeline(restoredInstance.EvaluateState(0).Filters.ColorTransform is
            { EffectMode: SymbolColorEffectMode.Tint, TintStrength: 0.5f },
            "Scene Appearance did not commit the color effect to the selected instance.");
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true
            && !project.Scenes[0].Instances.Single(item => item.Id == restoredInstance.Id).EvaluateState(0).Filters.ColorTransform.Enabled,
            "Scene Appearance color effect did not undo as one edit.");
        tabs.SelectedView = WorkspaceView.BasicDrawing;
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
        var drawing = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
        var clickObject = drawing.AddObject(0, new PointF(1800, 1200), new SizeF(600, 400), 0, 0,
            Color.Blue, 64, ShapeKind.Rectangle);
        RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]).Invoke(form, [clickObject, false]);
        update.Invoke(form, [true]);
        RevealDocument();
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var screen = Point.Round(stage.WorldToScreen(1800, 1200));
        var mouse = new MouseEventArgs(MouseButtons.Left, 1, screen.X, screen.Y, 0);
        RequireMethod(typeof(MainForm), "StageMouseDown").Invoke(form, [stage, mouse]);
        RequireMethod(typeof(MainForm), "StageMouseUp").Invoke(form, [stage, mouse]);
        update.Invoke(form, [true]);
        AssertTimeline(category.GetValue(form)?.ToString() == "None", "Clicking an already selected object did not reveal Object.");
        RevealDocument();
        var space = RequireField(typeof(MainForm), "_spacePanHeld");
        space.SetValue(form, true);
        try
        {
            RequireMethod(typeof(MainForm), "StageMouseDown").Invoke(form, [stage, mouse]);
            RequireMethod(typeof(MainForm), "StageMouseUp").Invoke(form, [stage, mouse]);
        }
        finally { space.SetValue(form, false); }
        update.Invoke(form, [true]);
        AssertTimeline(category.GetValue(form)?.ToString() == "Document", "Space panning stole inspector navigation.");
    }

    private static void RunWorkspaceSwitchLayoutRegression()
    {
        using var form = new MainForm { ShowInTaskbar = false };
        form.Load += (_, _) => form.Location = new Point(-30000, -30000);
        form.Show();
        Application.DoEvents();
        T Field<T>(string name) => (T)RequireField(typeof(MainForm), name).GetValue(form)!;
        var tabs = Field<WorkspaceTabs>("_workspaceTabs");
        var stage = Field<StageControl>("_stage");
        var timeline = Field<TimelineStrip>("_timeline");
        var inspector = Field<Control>("_inspectorHost");
        var tools = Field<Control>("_toolPalette");
        var project = Field<VectorProject>("_project");
        var layouts = 0;
        timeline.Layout += (_, _) => layouts++;
        foreach (var width in new[] { 1480, 1000 })
        {
            form.Width = width;
            Application.DoEvents();
            tabs.SelectedView = WorkspaceView.SceneEditor;
            AssertTimeline(ReferenceEquals(timeline.Context, project.Scenes[0]) && stage.Enabled,
                "Scene selection did not bind the timeline synchronously.");
            stage.Pan(17, 9);
            var view = stage.CaptureViewState();
            var frame = timeline.CurrentFrame;
            var sceneSize = stage.Size;
            var inspectorWidth = inspector.Width;
            var play = (Control)RequireField(typeof(TimelineStrip), "_playbackButton").GetValue(timeline)!;
            var playVisible = play.Visible;
            layouts = 0;
            tabs.SelectedView = WorkspaceView.PostProduction;
            var post = (Control)RequireField(typeof(TimelineStrip), "_postPanel").GetValue(timeline)!;
            AssertTimeline(post.Visible && !stage.Enabled && !tools.Visible && !inspector.Visible
                && inspector.Width == inspectorWidth && !play.Visible && timeline.ClientRectangle.Contains(post.Bounds),
                "Post did not present a single fitted timeline or resized the hidden inspector.");
            var enterLayouts = layouts;
            var postResizes = 0;
            void CountResize(object? sender, EventArgs e) => postResizes++;
            post.SizeChanged += CountResize;
            layouts = 0;
            tabs.SelectedView = WorkspaceView.SceneEditor;
            post.SizeChanged -= CountResize;
            var restored = stage.CaptureViewState();
            AssertTimeline(postResizes == 0 && !post.Visible && stage.Enabled && tools.Visible && inspector.Visible
                && play.Visible == playVisible && stage.Size == sceneSize && timeline.CurrentFrame == frame
                && restored.Zoom == view.Zoom && restored.CameraX == view.CameraX && restored.CameraY == view.CameraY,
                "Leaving Post relaid out the outgoing surface or lost the scene view, header or playhead.");
            Console.WriteLine($"workspace_switch width={form.Width} timeline_layouts_enter={enterLayouts} "
                + $"timeline_layouts_leave={layouts} departing_post_resizes={postResizes}");
            tabs.SelectedView = WorkspaceView.BasicDrawing;
            tabs.SelectedView = WorkspaceView.PostProduction;
            tabs.SelectedView = WorkspaceView.BasicDrawing;
            AssertTimeline(ReferenceEquals(timeline.Context, project.DrawingObjects[0]) && !post.Visible
                && stage.Enabled && !stage.DeferResizePaint && tools.Visible && !Field<bool>("_switchingWorkspace"),
                "Fast Drawing/Post round trip retained a pending layout or the wrong context.");
        }
        Console.WriteLine("workspace_switch_layout=ok");

        // A single-frame sprite sheet has no frame seeks. Returning to the
        // scene should reuse the derived vectors unless a source was edited.
        var scene = project.Scenes[0];
        scene.Dimension = SceneDimension.TwoD;
        scene.DrawingScene.AddObject(0, new PointF(-900, -600), new SizeF(80, 60),
            0, 0, Color.Coral, Color.Transparent, 4, ShapeKind.Rectangle);
        var symbol = project.DrawingObjects[0];
        symbol.Scene.AddObject(0, PointF.Empty, new SizeF(300, 240),
            0, 0, Color.Teal, Color.Transparent, 4, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddSceneInstance(scene.Id, symbol.Id, PointF.Empty, 0, out _),
            "Could not create the workspace underlay.");
        foreach (var track in scene.Timeline.Tracks.ToArray()) scene.Timeline.SetTrackDuration(track.Id, 1);
        tabs.SelectedView = WorkspaceView.SceneEditor;
        var first = stage.UnderlayScene;
        AssertTimeline(scene.FrameCount == 1 && first?.ObjectCount == 1, "Missing single-frame workspace fixture.");
        var composition = Field<SceneCompositionResult>("_sceneCompositionResult");
        var x = first!.X[0];
        tabs.SelectedView = WorkspaceView.BasicDrawing;
        tabs.SelectedView = WorkspaceView.SceneEditor;
        AssertTimeline(Field<bool>("_lastSceneCompositionReused") && ReferenceEquals(stage.Scene, scene.DrawingScene)
            && ReferenceEquals(first, stage.UnderlayScene)
            && ReferenceEquals(composition, Field<SceneCompositionResult>("_sceneCompositionResult")),
            "An unchanged workspace rebuilt the single-frame underlay or lost the editable scene.");
        tabs.SelectedView = WorkspaceView.BasicDrawing;
        scene.Instances.Single().X += 200;
        tabs.SelectedView = WorkspaceView.SceneEditor;
        AssertTimeline(!Field<bool>("_lastSceneCompositionReused") && stage.UnderlayScene!.X[0] != x,
            "Returning to the scene used the old instance position.");
        tabs.SelectedView = WorkspaceView.BasicDrawing;
        symbol.Scene.AddObject(0, new PointF(520, 260), new SizeF(120, 80),
            0, 0, Color.Blue, Color.Transparent, 4, ShapeKind.Rectangle);
        tabs.SelectedView = WorkspaceView.SceneEditor;
        AssertTimeline(!Field<bool>("_lastSceneCompositionReused") && stage.UnderlayScene?.ObjectCount == 2,
            "Returning to the scene missed a source symbol edit.");
        Console.WriteLine("workspace_switch_underlay=ok,single_frame=ok,instance_and_symbol_invalidation=ok");
    }

    private static void RunInspectorCompositionWorkspaceRegression()
    {
        using var form = new MainForm { ShowInTaskbar = false, Location = new Point(-30000, -30000) };
        ConfigureExperimental3DForRegression(form);
        form.Show();
        Application.DoEvents();
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var basic = (ThemedScrollPanel)RequireField(typeof(MainForm), "_basicInspectorPage").GetValue(form)!;
        var scene = (ThemedScrollPanel)RequireField(typeof(MainForm), "_sceneEditPage").GetValue(form)!;
        var appearance = (ThemedScrollPanel)RequireField(typeof(MainForm), "_colorInspectorPage").GetValue(form)!;
        var tools = (ThemedScrollPanel)RequireField(typeof(MainForm), "_toolInspectorPage").GetValue(form)!;
        var sceneEditor = (SceneEditorPanel)RequireField(typeof(MainForm), "_sceneEditorPanel").GetValue(form)!;
        var playback = (PlaybackSettingsPanel)RequireField(typeof(MainForm), "_playbackSettings").GetValue(form)!;
        var material = (MaterialEditorPanel)RequireField(typeof(MainForm), "_materialEditor").GetValue(form)!;
        var image = (ImageInspectorPanel)RequireField(typeof(MainForm), "_imageInspector").GetValue(form)!;
        var shape = (ShapeSettingsPanel)RequireField(typeof(MainForm), "_shapeSettingsPanel").GetValue(form)!;
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var activate = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");
        for (var iteration = 0; iteration < 3; iteration++)
        {
            tabs.SelectedView = WorkspaceView.SceneEditor;
            Application.DoEvents();
            scene.PerformLayout();
            AssertTimeline(ReferenceEquals(sceneEditor.Parent, scene.Content)
                && ReferenceEquals(playback.Parent, scene.Content)
                && sceneEditor.Bottom <= playback.Top,
                "Scene and playback did not remain independently composed in visual order.");
            RequireMethod(typeof(MainForm), "AddTimelineMaskLayer").Invoke(form, null);
            Application.DoEvents();
            AssertTimeline(project.Scenes[0].Layers.Any(layer => layer.Kind == SceneLayerKind.Mask)
                && ReferenceEquals(material.Parent, appearance.Content) && ReferenceEquals(image.Parent, basic.Content)
                && ReferenceEquals(shape.Parent, tools.Content),
                "Mask editing did not preserve the appearance, properties and tool category hosts.");
            RequireMethod(typeof(MainForm), "HandleInspectorCategoryShortcut").Invoke(form, [Keys.Control | Keys.Alt | Keys.D6]);
            foreach (var tool in new[] { ToolMode.Polygon, ToolMode.Star, ToolMode.Pencil,
                ToolMode.MixingBrush, ToolMode.Text, ToolMode.Eraser })
            {
                activate.Invoke(form, [tool]);
                Application.DoEvents();
                if (tool is ToolMode.Polygon or ToolMode.Star)
                {
                    var settings = (DrawSettings)RequireField(typeof(MainForm), "_drawSettings").GetValue(form)!;
                    var numeric = (ModernNumericUpDown)RequireField(typeof(ShapeSettingsPanel), "_vertexCount").GetValue(shape)!;
                    numeric.Value = tool == ToolMode.Polygon ? 7 : 8;
                    AssertTimeline(shape.Visible && (tool == ToolMode.Polygon ? settings.PolygonSides == 7 : settings.StarPoints == 8),
                        "Standalone shape intent did not update the existing host settings in mask editing.");
                }
            }
            AssertTimeline(undo.Invoke(form, null) is true, "Mask creation could not be undone after UI composition changes.");
            tabs.SelectedView = WorkspaceView.ShotDirector;
            Application.DoEvents();
            tabs.SelectedView = WorkspaceView.BasicDrawing;
            activate.Invoke(form, [ToolMode.Polygon]);
            RequireMethod(typeof(MainForm), "HandleInspectorCategoryShortcut").Invoke(form, [Keys.Control | Keys.Alt | Keys.D6]);
            Application.DoEvents();
            AssertTimeline(ReferenceEquals(material.Parent, appearance.Content) && ReferenceEquals(shape.Parent, tools.Content)
                && ReferenceEquals(image.Parent, basic.Content) && shape.Visible,
                "Drawing components did not return after switching workspaces.");
        }
        Console.WriteLine("inspector_workspace_composition=ok,mask_roundtrips=3,shape_host_intent=ok");
    }

    private static void RunShortcutProfileExpansionRegression()
    {
        var builtIn = ShortcutProfiles.GetBuiltInProfile(ToolShortcutPreset.TraditionalFlash);
        var legacy = ShortcutProfiles.CreateCustomProfile("Legacy shortcut regression", builtIn) with
        {
            Bindings = builtIn.Bindings.Where(binding =>
                ShortcutProfiles.TryGetCommand(binding.CommandId, out var command)
                && command.Kind != ShortcutCommandKind.Workbench).ToArray()
        };
        var migrated = ShortcutProfiles.Normalize(legacy.Id, [legacy]).CustomProfiles.Single();
        AssertTimeline(ShortcutProfiles.Commands.Count <= ShortcutProfiles.MaximumBindingsPerProfile,
            "Shortcut command catalog exceeded the persistence limit.");
        foreach (var command in ShortcutProfiles.Commands.Where(command => command.Kind == ShortcutCommandKind.Workbench))
        {
            AssertTimeline(command.DefaultKey == Keys.None
                    ? !migrated.Bindings.Single(binding => binding.CommandId == command.Id).Gestures.Any()
                    : ToolShortcutMap.ResolveCommandId(migrated, command.DefaultKey) == command.Id,
                $"Legacy profile did not inherit {command.Id}.");
            ShortcutProfiles.TryCreateGesture(Keys.Control | Keys.Alt | Keys.F12, out var gesture);
            AssertTimeline(ShortcutProfiles.TrySetBinding(migrated, command.Id, [gesture], false,
                out var remapped, out _, out _), $"Could not remap {command.Id}.");
            AssertTimeline(ToolShortcutMap.ResolveCommandId(remapped, Keys.Control | Keys.Alt | Keys.F12) == command.Id
                && (command.DefaultKey == Keys.None || ShortcutProfiles.ResolveWorkbenchKey(remapped, command.DefaultKey) == Keys.None),
                $"Old or new gesture resolved incorrectly for {command.Id}.");
            AssertTimeline(ShortcutProfiles.TrySetBinding(remapped, command.Id, [], false,
                out var cleared, out _, out _), $"Could not clear {command.Id}.");
            var settings = ApplicationSettingsStore.Normalize(System.Text.Json.JsonSerializer.Deserialize<ApplicationSettings>(
                System.Text.Json.JsonSerializer.Serialize(new ApplicationSettings
                {
                    ActiveShortcutProfileId = cleared.Id,
                    CustomShortcutProfiles = [cleared]
                }))!);
            var restored = ShortcutProfiles.ResolveProfile(settings.ActiveShortcutProfileId, settings.CustomShortcutProfiles);
            AssertTimeline(!restored.Bindings.Single(binding => binding.CommandId == command.Id).Gestures.Any(),
                $"Cleared {command.Id} was restored after settings round trip.");
        }
        ShortcutProfiles.TryCreateGesture(Keys.Control | Keys.S, out var saveGesture);
        AssertTimeline(!ShortcutProfiles.TrySetBinding(migrated, ShortcutCommandIds.ToolStar, [saveGesture], false,
            out _, out var conflictId, out _) && conflictId == ShortcutCommandIds.SaveProject,
            "Default workbench binding did not participate in conflict detection.");
        AssertTimeline(ShortcutProfiles.TrySetBinding(migrated, ShortcutCommandIds.ToolStar, [saveGesture], true,
            out var replaced, out _, out _) && ShortcutProfiles.ResolveWorkbenchKey(replaced, Keys.Control | Keys.S) == Keys.None
            && ToolShortcutMap.ResolveCommandId(replaced, Keys.Control | Keys.S) == ShortcutCommandIds.ToolStar,
            "Replacing a workbench shortcut did not remove its original action.");
        AssertTimeline(ShortcutProfiles.IsReservedGesture(Keys.Space)
            && ShortcutProfiles.IsReservedGesture(Keys.Escape)
            && ShortcutProfiles.IsReservedGesture(Keys.Control | Keys.D1)
            && !ShortcutProfiles.IsGestureAllowed(ShortcutCommandIds.ToolStar, Keys.Enter),
            "Interaction and workspace keys lost their reservation.");
        Console.WriteLine($"shortcut_profile_expansion=ok,commands={ShortcutProfiles.Commands.Count},migration=ok,clear_roundtrip=ok,conflicts=ok");
    }

    private static void RunConfiguredWorkbenchShortcutRegression()
    {
        using var form = new MainForm();
        var profile = ShortcutProfiles.CreateCustomProfile("Workbench routing regression",
            ShortcutProfiles.GetBuiltInProfile(ToolShortcutPreset.TraditionalFlash));
        ShortcutProfiles.TryCreateGesture(Keys.Control | Keys.Alt | Keys.F12, out var gesture);
        AssertTimeline(ShortcutProfiles.TrySetBinding(profile, ShortcutCommandIds.InsertFrame, [gesture], false,
            out profile, out _, out _), "Could not configure custom Insert Frame shortcut.");
        var settingsField = RequireField(typeof(MainForm), "_applicationSettings");
        var originalSettings = (ApplicationSettings)settingsField.GetValue(form)!;
        try
        {
            settingsField.SetValue(form, originalSettings with
            {
                ActiveShortcutProfileId = profile.Id, CustomShortcutProfiles = [profile]
            });
            var shortcut = RequireMethod(typeof(MainForm), "ProcessCmdKey", [typeof(Message).MakeByRefType(), typeof(Keys)]);
            var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
            var frameCount = timeline.Context.FrameCount;
            shortcut.Invoke(form, [new Message(), Keys.F5]);
            AssertTimeline(timeline.Context.FrameCount == frameCount, "Original Insert Frame shortcut remained active.");
            AssertTimeline(shortcut.Invoke(form, [new Message(), Keys.Control | Keys.Alt | Keys.F12]) is true
                && timeline.Context.FrameCount > frameCount, "Custom Insert Frame shortcut did not reach the timeline command.");
            var editedFrameCount = timeline.Context.FrameCount;
            RequireField(typeof(MainForm), "_freehandDrawing").SetValue(form, true);
            shortcut.Invoke(form, [new Message(), Keys.Control | Keys.Alt | Keys.F12]);
            RequireField(typeof(MainForm), "_freehandDrawing").SetValue(form, false);
            AssertTimeline(timeline.Context.FrameCount == editedFrameCount, "Custom shortcut bypassed active-pointer protection.");
            RequireMethod(typeof(MainForm), "RefreshShortcutMenuDisplay").Invoke(form, null);
            var insertMenu = (ToolStripMenuItem)RequireField(typeof(TimelineStrip), "_insertFramesMenuItem").GetValue(timeline)!;
            AssertTimeline(insertMenu.ShortcutKeys == Keys.None && insertMenu.ShortcutKeyDisplayString?.Contains("F12") == true,
                "Timeline menu kept a fixed shortcut or stale display.");
        }
        finally
        {
            // Disposing MainForm can persist timeline preferences along with the active profile.
            settingsField.SetValue(form, originalSettings);
        }
        Console.WriteLine("configured_workbench_shortcut_routing=ok,pointer_guard=ok,menu_display=ok");
    }

    private static void RunUiCornerRenderingRegression()
    {
        var previousStyle = Theme.CornerStyle;
        try
        {
            using var host = new Panel { Size = new Size(200, 100) };
            using var divider = new Panel { Dock = DockStyle.Top, Height = 1 };
            using var button = new Button { Bounds = new Rectangle(8, 8, 90, 28), Text = "Corners" };
            host.Controls.Add(divider);
            host.Controls.Add(button);
            using var customRegion = new Region(new Rectangle(0, 0, 140, 80));
            host.Region = customRegion;
            Theme.StyleButton(button);
            Theme.RegisterCornerStyles(host);
            var bounds = button.Bounds;
            var handle = button.Handle;
            foreach (var style in new[] { WindowCornerStyle.SubtleRounded, WindowCornerStyle.Square, WindowCornerStyle.SubtleRounded })
            {
                Theme.ConfigureCornerStyle(style);
                AssertTimeline(ReferenceEquals(host.Region, customRegion) && divider.Region is null
                    && button.Region is null && button.Bounds == bounds && button.Handle == handle,
                    "Corner preference clipped content/dividers, replaced an animation region or changed button layout/handle.");
            }
            using var dynamicButton = new Button();
            host.Controls.Add(dynamicButton);
            AssertTimeline(dynamicButton.Region is null, "Dynamic corner registration changed the hit region.");
            foreach (var dpi in new[] { 96f, 144f, 192f })
            {
                using var bitmap = new Bitmap(80, 48);
                bitmap.SetResolution(dpi, dpi);
                using var graphics = Graphics.FromImage(bitmap);
                graphics.Clear(Color.Black);
                graphics.SetClip(new Rectangle(4, 4, 60, 36));
                using var fill = new SolidBrush(Color.White);
                using var border = new Pen(Color.White, dpi / 96f);
                Theme.PaintUiSurface(graphics, fill, border, new Rectangle(4, 4, 60, 36));
                AssertTimeline(bitmap.GetPixel(0, 0).ToArgb() == Color.Black.ToArgb()
                    && bitmap.GetPixel(30, 20).ToArgb() == Color.White.ToArgb(),
                    "Corner surface escaped the repaint clip or lost its opaque interior.");
                if (!SystemInformation.HighContrast)
                {
                    var blended = false;
                    for (var y = 4; y < 4 + (int)(8 * dpi / 96f); y++)
                    for (var x = 4; x < 4 + (int)(8 * dpi / 96f); x++)
                    {
                        var pixel = bitmap.GetPixel(x, y);
                        blended |= pixel.R > 0 && pixel.R < 255;
                    }
                    AssertTimeline(blended, "Rounded surface had a binary stair-step edge instead of antialiasing.");
                }
            }
        }
        finally { Theme.ConfigureCornerStyle(previousStyle); }
        Console.WriteLine("ui_corner_rendering_regression=ok");
    }

    private static void WaitForPanelWheelScroll(ThemedScrollPanel panel)
    {
        if (!UiMotion.AnimationsEnabled || !panel.Visible) return;
        var wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < 250)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    private static void RunInspectorRegistryRegression()
    {
        using var host = new Panel();
        using var navigation = new Panel();
        using var unavailable = new Panel();
        using var document = new Panel();
        using var tools = new Panel();
        var enabled = false;
        WorkspaceView? required = WorkspaceView.BasicDrawing;
        var doc = new InspectorRegistry.Page(InspectorCategory.Document, "Document",
            SvgIconKind.InspectorProperties, document, Keys.D7);
        var tool = new InspectorRegistry.Page(InspectorCategory.Tools, "Tool",
            SvgIconKind.InspectorTools, tools, Keys.D6, () => enabled, () => required);
        InspectorRegistry Register(InspectorRegistry.Page other) => new(unavailable,
            new InspectorRegistry.Group(doc.Id, "Properties", SvgIconKind.InspectorSettings, navigation, other, doc));

        foreach (var invalid in new[] { tool with { Id = doc.Id }, tool with { View = document },
            tool with { Shortcut = Keys.D7 } })
        {
            var rejected = false;
            try { Register(invalid); }
            catch (ArgumentException) { rejected = true; }
            AssertTimeline(rejected && document.Parent is null && tools.Parent is null,
                "Duplicate page IDs, controls and shortcuts must fail before mounting.");
        }

        var registry = Register(tool);
        AssertTimeline(registry.GroupOf(tool.Id) == doc.Id && registry.Groups.Single().Pages[0] == tool
            && registry.TryGetShortcut(Keys.D7, out var shortcut) && shortcut == doc.Id
            && !registry.CanOpen(tool.Id) && !registry.CanOpen(InspectorCategory.Extension),
            "Reordering pages changed the default page, shortcut or eligibility.");
        registry.Mount(host);
        enabled = true;
        AssertTimeline(registry.CanOpen(tool.Id) && registry.Present(tool.Id, out var workspace) == unavailable
            && workspace == required && !tools.Visible && !document.Visible && unavailable.Visible,
            "An unavailable workspace exposed the wrong inspector page.");
        required = null;
        AssertTimeline(registry.Present(tool.Id, out _) == tools && tools.Visible && !unavailable.Visible,
            "Workspace eligibility was cached across navigation.");
        registry.Mount(host);
        AssertTimeline(host.Controls.Count == 3 && tools.Visible && registry.Present(doc.Id, out _) == document
            && document.Visible && !tools.Visible, "Remount changed the active page or duplicated views.");

        using var columnPage = new ThemedScrollPanel();
        using var shape = new ShapeSettingsPanel();
        using var tail = new Panel();
        var edits = 0;
        var section = InspectorComponents.Shape(shape, _ => edits++);
        var column = new InspectorColumn(columnPage, section, new(tail));
        host.Controls.Add(shape);
        column.RestoreOrder();
        AssertTimeline(shape.Parent == host, "Restoring section order stole a temporarily reparented control.");
        UiComposition.MountVertical(columnPage.Content, [section]);
        column.RestoreOrder();
        shape.SetState(new(ShapeKind.Star, 7));
        var count = (ModernNumericUpDown)RequireField(typeof(ShapeSettingsPanel), "_vertexCount").GetValue(shape)!;
        count.Value = 8;
        AssertTimeline(edits == 1 && shape.TabIndex < tail.TabIndex,
            "Reparenting lost visual order or registered multiple edit handlers.");
    }

    private static void RunUiCompositionRegression()
    {
        RunInspectorRegistryRegression();
        var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "ui-composition");
        Directory.CreateDirectory(output);
        using var host = new Form
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30000, -30000), ClientSize = new Size(620, 260)
        };
        using var first = new ThemedScrollPanel { Bounds = new Rectangle(0, 0, 300, 250) };
        using var second = new ThemedScrollPanel { Bounds = new Rectangle(310, 0, 300, 250) };
        host.Controls.Add(first);
        host.Controls.Add(second);
        using var movable = new Panel { Height = 400, Margin = Padding.Empty };
        using var leaf = new Label { Dock = DockStyle.Top, Height = 30, Text = "Reusable leaf" };
        movable.Controls.Add(leaf);
        UiComposition.MountVertical(first.Content, [new(movable, 400)]);
        host.Show();
        Application.DoEvents();
        var wheel = typeof(Control).GetMethod("OnMouseWheel", System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.NonPublic)!;
        for (var iteration = 0; iteration < 12; iteration++)
        {
            first.RestoreScrollPosition(0);
            second.RestoreScrollPosition(0);
            var target = iteration % 2 == 0 ? second : first;
            var old = iteration % 2 == 0 ? first : second;
            UiComposition.MountVertical(target.Content, [new(movable, 400)]);
            using var resident = new Panel { Height = 400, Margin = Padding.Empty };
            UiComposition.MountVertical(old.Content, [new(resident, 400)]);
            target.RestoreScrollPosition(0);
            old.RestoreScrollPosition(0);
            var lines = SystemInformation.MouseWheelScrollLines;
            var amount = lines == -1 ? 222 : (int)Math.Round(lines * 10 * (target.DeviceDpi / 96d));
            wheel.Invoke(leaf, [new MouseEventArgs(MouseButtons.None, 0, 2, 2, -120)]);
            WaitForPanelWheelScroll(target);
            AssertTimeline(target.ScrollPosition == Math.Min(150, amount) && old.ScrollPosition == 0,
                "Reparenting a component duplicated scroll subscriptions or retained the previous host.");
            // Children inserted after mounting must detach when moved independently too.
            using var dynamicLeaf = new Label { Text = "Dynamic leaf" };
            movable.Controls.Add(dynamicLeaf);
            target.RestoreScrollPosition(0);
            old.RestoreScrollPosition(0);
            resident.Controls.Add(dynamicLeaf);
            wheel.Invoke(dynamicLeaf, [new MouseEventArgs(MouseButtons.None, 0, 2, 2, -120)]);
            WaitForPanelWheelScroll(old);
            AssertTimeline(target.ScrollPosition == 0 && old.ScrollPosition == Math.Min(150, amount),
                "A dynamically inserted child retained its old scroll host.");
            old.Content.Controls.Remove(resident);
        }
        first.Content.Controls.Remove(movable);
        second.Content.Controls.Remove(movable);

        using var layout = new Panel { Bounds = new Rectangle(0, 0, 280, 240) };
        using var a = new Panel { Height = 30 };
        using var b = new Panel { Height = 50 };
        using var fill = new Panel();
        host.Controls.Add(layout);
        UiComposition.MountVertical(layout, [new(a, 30), new(b, 50)], fill);
        layout.PerformLayout();
        AssertTimeline(a.Top == 0 && b.Top == 30 && fill.Top == 80 && fill.Bottom == 240,
            "Vertical composition did not honor visual order and fill allocation.");
        var handle = a.Handle;
        var mutations = 0;
        layout.ControlAdded += (_, _) => mutations++;
        layout.ControlRemoved += (_, _) => mutations++;
        for (var iteration = 0; iteration < 50; iteration++)
            AssertTimeline(!UiComposition.MountVertical(layout, [new(a, 30), new(b, 50)], fill),
                "An unchanged composition reparented its components.");
        AssertTimeline(mutations == 0 && a.Handle == handle, "Composition recreated a live control.");
        UiComposition.MountVertical(layout, [new(b, 50), new(a, 30)], fill);
        layout.PerformLayout();
        AssertTimeline(b.Top == 0 && a.Top == 50 && b.TabIndex < a.TabIndex && a.TabIndex < fill.TabIndex,
            "Components could not be reordered with matching keyboard focus order.");
        b.Visible = false;
        layout.PerformLayout();
        AssertTimeline(a.Top == 0 && fill.Top == 30, "A hidden component left a layout gap.");
        var rejected = false;
        try { UiComposition.MountVertical(layout, [new(a), new(a)]); }
        catch (ArgumentException) { rejected = true; }
        AssertTimeline(rejected && a.Parent == layout, "Duplicate layout entries were not rejected before mutation.");

        using var shape = new ShapeSettingsPanel();
        var changes = 0;
        ShapeSettingsState? requested = null;
        shape.SettingsChanged += (_, e) => { changes++; requested = e.State; };
        shape.SetState(new(ShapeKind.Star, 12));
        AssertTimeline(changes == 0 && shape.State == new ShapeSettingsState(ShapeKind.Star, 12),
            "Host-driven shape state emitted a user edit.");
        var vertices = (ModernNumericUpDown)RequireField(typeof(ShapeSettingsPanel), "_vertexCount").GetValue(shape)!;
        vertices.Value = 13;
        AssertTimeline(changes == 1 && requested == new ShapeSettingsState(ShapeKind.Star, 13),
            "Standalone shape editing did not emit typed intent.");
        using var image = new ImageInspectorPanel();
        host.Controls.Add(image);
        string? requestedAsset = null;
        image.SettingsRequested += (_, e) => requestedAsset = e.AssetId;
        image.SetState(new("asset-a", "Image A"));
        var edit = (Button)RequireField(typeof(ImageInspectorPanel), "_edit").GetValue(image)!;
        var disclosure = (ShotDirectorPanel.CameraSectionToggle)RequireField(typeof(ImageInspectorPanel),
            "_settingsDisclosure").GetValue(image)!;
        AssertTimeline(!edit.Visible && requestedAsset is null, "Collapsed image settings exposed an edit action.");
        disclosure.PerformClick();
        var expansion = System.Diagnostics.Stopwatch.StartNew();
        while (disclosure.Expanded && !edit.Visible && expansion.ElapsedMilliseconds < 1000)
        {
            Application.DoEvents();
            Thread.Sleep(1);
        }
        AssertTimeline(disclosure.Expanded && edit.Visible && edit.Enabled, "Image settings could not be opened for an editable asset.");
        edit.PerformClick();
        AssertTimeline(requestedAsset == "asset-a", "Image settings intent lost the asset ID.");
        image.SetState(null);
        requestedAsset = null;
        edit.PerformClick();
        AssertTimeline(requestedAsset is null && !edit.Enabled, "Empty image state emitted an edit.");
        using var context = new ToolContextPanel();
        var optionChanges = 0;
        context.OptionChanged += (_, _) => optionChanges++;
        var drawSettings = new DrawSettings();
        foreach (var tool in Enum.GetValues<ToolMode>())
            context.SetContext(tool, tool.ToString(), SvgIconKind.Info, available: true, drawSettings);
        AssertTimeline(optionChanges == 0, "Tool context binding emitted a user edit.");
        context.SetContext(ToolMode.Rectangle, "Rectangle", SvgIconKind.Rectangle, available: true, drawSettings);
        AssertTimeline(optionChanges == 0 && !drawSettings.KeepAspectRatio,
            "Tool context refresh mutated drawing defaults.");
        using var geometry = new ObjectGeometryPanel();
        geometry.SetGeometry(new RectangleF(-10, 20, 100, 200));
        var routing = HotReloadModuleResolver.Resolve([typeof(UiComposition), typeof(UiSection),
            typeof(InspectorRegistry.Page), typeof(InspectorCategory), typeof(InspectorColumn), typeof(InspectorComponents),
            typeof(SelectionSummaryPanel), typeof(ImageInspectorPanel), typeof(ShapeSettingsState),
            typeof(ToolContextPanel), typeof(ToolOptionKind), typeof(ObjectGeometryPanel), typeof(ObjectTransformField)]);
        AssertTimeline(routing.Modules == HotReloadModule.Inspector && routing.RequiresProcessRestart,
            "Composable inspector types lost their hot-reload route.");

        var language = UiLocalization.CurrentLanguage;
        var theme = Theme.ColorTheme;
        var paletteParameters = new[] { Theme.ThemeHueDegrees, Theme.ThemeSaturationPercent,
            Theme.ThemeBrightnessPercent, Theme.AccentHueDegrees, Theme.AccentSaturationPercent, Theme.AccentBrightnessPercent };
        try
        {
            foreach (var nextTheme in new[] { ApplicationColorTheme.Dark, ApplicationColorTheme.White })
            foreach (var nextLanguage in new[] { UiLanguage.English, UiLanguage.SimplifiedChinese })
            foreach (var width in new[] { 296, 260 })
            {
                Theme.Configure(nextTheme, 220, 180);
                UiLocalization.SetLanguage(nextLanguage);
                using var page = new ThemedScrollPanel { Size = new Size(width, 530) };
                using var summary = new SelectionSummaryPanel();
                summary.SetSummary("A very long reusable symbol name 0123456789",
                    "Foreground", "Geometry atoms", "128", 64);
                using var shapePanel = new ShapeSettingsPanel();
                shapePanel.SetState(new(ShapeKind.Star, 12));
                using var imagePanel = new ImageInspectorPanel();
                imagePanel.SetState(new("preview", "Example image.png")
                {
                    SourcePath = @"C:\images\Example image.png", SourceResolution = "1920 × 1080 px",
                    FilterMode = ImageFilterMode.Point, PixelsPerUnit = "100", MaximumResolution = "8192 px",
                    DecodedResolution = "1920 × 1080 px", KeepTransparency = UiLocalization.T("Yes")
                });
                UiComposition.MountVertical(page.Content,
                    [new(summary, summary.PreferredHeight), new(shapePanel, shapePanel.PreferredHeight),
                     new(imagePanel, imagePanel.PreferredHeight)]);
                using var captureHost = new Form
                {
                    ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-30000, -30000), ClientSize = page.Size
                };
                captureHost.Controls.Add(page);
                captureHost.Show();
                Application.DoEvents();
                page.PerformLayout();
                foreach (var disabled in new[] { false, true })
                {
                    page.Enabled = !disabled;
                    using var bitmap = new Bitmap(width, 530);
                    page.DrawToBitmap(bitmap, page.ClientRectangle);
                    bitmap.Save(Path.Combine(output, $"composition-{nextTheme}-{nextLanguage}-{width}-{disabled}.png"));
                }
            }
        }
        finally
        {
            UiLocalization.SetLanguage(language);
            Theme.ConfigureColorAdjustments(theme, paletteParameters[0], paletteParameters[1], paletteParameters[2],
                paletteParameters[3], paletteParameters[4], paletteParameters[5]);
        }
        Console.WriteLine("ui_composition=ok,reparents=12,stable_mounts=50,standalone_intent=ok,captures=16");
    }

    private static void RunUiDiscoverabilityRegression()
    {
        var language = UiLocalization.CurrentLanguage;
        var output = Path.Combine(Environment.CurrentDirectory, "artifacts", "ui-learning");
        Directory.CreateDirectory(output);
        try
        {
            var settings = new DrawSettings { SnapToGrid = true };
            var settingsChanges = 0;
            settings.Changed += (_, _) => settingsChanges++;
            using var snapping = new DrawSnappingStrip(settings);
            using var workspaces = new WorkspaceTabs();
            UiLocalization.Watch(snapping);
            UiLocalization.Watch(workspaces);
            var grid = (Control)RequireField(typeof(DrawSnappingStrip), "_snapGrid").GetValue(snapping)!;
            var snapHelp = (ToolTip)RequireField(typeof(DrawSnappingStrip), "_toolTip").GetValue(snapping)!;
            var buttons = (Dictionary<WorkspaceView, Button>)RequireField(typeof(WorkspaceTabs), "_buttons").GetValue(workspaces)!;
            var tips = (ToolTip)RequireField(typeof(WorkspaceTabs), "_toolTip").GetValue(workspaces)!;
            var originalButtons = buttons.Values.ToArray();
            foreach (var currentLanguage in new[] { UiLanguage.English, UiLanguage.SimplifiedChinese })
            {
                UiLocalization.SetLanguage(currentLanguage);
                settings.SnapEnabled = false;
                settings.NotifyChanged();
                AssertTimeline((snapHelp.GetToolTip(grid) ?? string.Empty).Contains(UiLocalization.T("Turn on Snap first to use this option."), StringComparison.Ordinal)
                    && grid.AccessibleDescription == snapHelp.GetToolTip(grid),
                    "Snap guidance omitted its prerequisite or accessible equivalent.");
                Capture(snapping, 320, 36, "snap-" + currentLanguage);
                settings.SnapEnabled = true;
                settings.NotifyChanged();
                AssertTimeline(!(snapHelp.GetToolTip(grid) ?? string.Empty).Contains(UiLocalization.T("Turn on Snap first to use this option."), StringComparison.Ordinal)
                    && settings.SnapToGrid,
                    "Snap guidance did not update or changed an individual setting.");
                foreach (var width in new[] { 360, 800 })
                {
                    Capture(workspaces, width, 38, "workspaces-" + currentLanguage + "-" + width);
                    foreach (var (view, button) in buttons)
                    {
                        var tip = tips.GetToolTip(button) ?? string.Empty;
                        var correctShortcut = view switch
                        {
                            WorkspaceView.BasicDrawing => tip.EndsWith("Ctrl+1", StringComparison.Ordinal),
                            WorkspaceView.SceneEditor => tip.EndsWith("Ctrl+2", StringComparison.Ordinal),
                            WorkspaceView.PostProduction => !tip.Contains("Ctrl+", StringComparison.Ordinal)
                                && tip.Contains(UiLocalization.T("Review camera tracks and edit scene audio."), StringComparison.Ordinal),
                            _ => false
                        };
                        AssertTimeline(correctShortcut && tip == button.AccessibleDescription,
                            $"Incorrect workspace help or accessibility for {view} ({currentLanguage}, {width}): {tip}");
                    }
                }
                AssertTimeline((tips.GetToolTip(buttons[WorkspaceView.BasicDrawing]) ?? string.Empty).Contains(
                    UiLocalization.T("Start here: draw and edit a reusable symbol."), StringComparison.Ordinal),
                    "Workspace beginner guidance was not localized.");
            }
            AssertTimeline(settingsChanges == 4 && buttons.Values.SequenceEqual(originalButtons),
                "Help refresh changed settings or rebuilt workspace controls.");
            // Post is the third visible tab. Ctrl+3 opens the scene's Shots page.
            var shotRequests = 0;
            var enteredPost = false;
            workspaces.ShotPageRequested += (_, _) => shotRequests++;
            workspaces.PostModeChanged += active => enteredPost |= active;
            AssertTimeline(workspaces.TrySelectWorkspaceShortcut(Keys.Control | Keys.D3)
                && workspaces.SelectedView == WorkspaceView.SceneEditor && shotRequests == 1 && !enteredPost,
                "Ctrl+3 must request Shots in Scene & Animation.");
        }
        finally { UiLocalization.SetLanguage(language); }
        Console.WriteLine("ui_discoverability=ok,languages=2,workspace_widths=360/800");

        void Capture(Control control, int width, int height, string name)
        {
            using var host = new Form
            {
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-30000, -30000),
                ClientSize = new Size(width, height)
            };
            host.Controls.Add(control);
            try
            {
                control.Size = new Size(width, height);
                host.Show();
                Application.DoEvents();
                control.PerformLayout();
                using var bitmap = new Bitmap(width, height);
                control.DrawToBitmap(bitmap, control.ClientRectangle);
                bitmap.Save(Path.Combine(output, name + ".png"));
            }
            finally { host.Controls.Remove(control); }
        }
    }

    private static void RunCodexBridgeRegression()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("MCP regression: " + message);
        }
        static System.Text.Json.JsonElement Json(string text)
        {
            using var document = System.Text.Json.JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        static System.Text.Json.JsonElement Data(object value)
            => System.Text.Json.JsonSerializer.SerializeToElement(value, CodexBridgeProtocol.JsonOptions);

        var legacy = System.Text.Json.JsonSerializer.Deserialize<ApplicationSettings>("{}")!;
        Check(!legacy.CodexIntegrationEnabled && !legacy.CodexIntegrationAllowChanges, "legacy settings must keep integration opt-in.");
        Check(legacy.FreeTransformShiftProportionalEnabled, "legacy settings without the preference must default Free Transform Shift proportional scaling on.");
        var preferencePatched = MainForm.PatchCodexSettings(legacy, Json("""{"freeTransformShiftProportionalEnabled":false}"""));
        Check(!preferencePatched.FreeTransformShiftProportionalEnabled
            && !preferencePatched.CodexIntegrationEnabled && !preferencePatched.CodexIntegrationAllowChanges,
            "the Free Transform Shift aspect-ratio preference must be writable through settings_update without granting connection permissions.");
        var patched = MainForm.PatchCodexSettings(legacy with { CodexIntegrationAuthToken = "test-secret" },
            Json("""{"language":"SimplifiedChinese","timelineFrameWidth":20,"colorTheme":"White"}"""));
        Check(patched.Language == UiLanguage.SimplifiedChinese && patched.TimelineFrameWidth == 20
            && patched.ColorTheme == ApplicationColorTheme.White && patched.CodexIntegrationAuthToken == "test-secret",
            "partial settings updates must preserve unrelated settings.");
        foreach (var invalid in new[]
        {
            """{"timelineFrameWidth":33}""", """{"language":0}""", """{"colorTheme":"Unknown"}""",
            """{"codexIntegrationAllowChanges":true}""", """{"language":"English","language":"SimplifiedChinese"}"""
        })
        {
            var rejected = false;
            try { MainForm.PatchCodexSettings(legacy, Json(invalid)); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "invalid or privileged settings patch was accepted.");
        }

        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var settings = legacy with { CodexIntegrationEnabled = true, CodexIntegrationPort = port, CodexIntegrationAuthToken = "regression-token" };
        var executed = 0;
        using var server = new CodexBridgeServer((name, args, cancellation) =>
        {
            Interlocked.Increment(ref executed);
            return Task.FromResult<object>(new { name, ok = true });
        });
        server.Apply(settings);
        Check(server.IsRunning, "loopback listener failed to start: " + server.Status);
        using var client = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
        System.Net.Http.HttpResponseMessage Send(string body, bool authorized = true, string? origin = null, bool chunked = false)
        {
            using var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, CodexBridgeServer.EndpointFor(port));
            request.Content = new System.Net.Http.StringContent(body, System.Text.Encoding.UTF8, "application/json");
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
            if (authorized) request.Headers.TryAddWithoutValidation("Authorization", "Bearer regression-token");
            if (origin is not null) request.Headers.TryAddWithoutValidation("Origin", origin);
            if (chunked) request.Headers.TransferEncodingChunked = true;
            return client.SendAsync(request).GetAwaiter().GetResult();
        }
        System.Text.Json.JsonElement Response(System.Net.Http.HttpResponseMessage response)
        {
            using (response)
            {
                Check(response.IsSuccessStatusCode, "unexpected HTTP status: " + response.StatusCode);
                return Json(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            }
        }
        var initialized = Response(Send("""{"jsonrpc":"2.0","id":"hello","method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"regression","version":"1"}}}"""));
        Check(initialized.GetProperty("id").GetString() == "hello"
            && initialized.GetProperty("result").GetProperty("protocolVersion").GetString() == "2025-11-25", "initialize negotiation or string id failed.");
        var tools = Response(Send("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""));
        Check(tools.GetProperty("result").GetProperty("tools").GetArrayLength() == CodexBridgeProtocol.Tools.Length, "tool discovery is incomplete.");
        using (var denied = Send("""{"jsonrpc":"2.0","id":3,"method":"ping"}""", authorized: false))
            Check(denied.StatusCode == System.Net.HttpStatusCode.Unauthorized, "missing bearer token was accepted.");
        using (var origin = Send("""{"jsonrpc":"2.0","id":3,"method":"ping"}""", origin: "https://example.com"))
            Check(origin.StatusCode == System.Net.HttpStatusCode.Forbidden, "browser origin was accepted.");
        using (var notification = Send("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""))
            Check(notification.StatusCode == System.Net.HttpStatusCode.Accepted && notification.Content.ReadAsStringAsync().Result.Length == 0, "notification did not return empty 202.");
        using (var notification = Send("""{"jsonrpc":"2.0","method":"tools/call","params":{"name":"project_new"}}"""))
            Check(notification.StatusCode == System.Net.HttpStatusCode.Accepted && executed == 0, "notification executed an editor command.");
        var malformed = Response(Send("{broken"));
        Check(malformed.GetProperty("error").GetProperty("code").GetInt32() == -32700, "malformed JSON did not produce a parse error.");
        var missing = Response(Send("""{"jsonrpc":"2.0","id":4,"method":"unknown"}"""));
        Check(missing.GetProperty("error").GetProperty("code").GetInt32() == -32601, "unknown method did not produce a protocol error.");
        var invalidArguments = Response(Send("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"timeline_set_frame","arguments":{"frame":"bad"}}}"""));
        Check(invalidArguments.GetProperty("result").GetProperty("isError").GetBoolean() && executed == 0, "invalid arguments reached the editor.");
        var result = Response(Send("""{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"editor_get_state","arguments":{}}}"""));
        Check(!result.GetProperty("result").GetProperty("isError").GetBoolean() && executed == 1
            && result.GetProperty("result").GetProperty("structuredContent").GetProperty("ok").GetBoolean(), "tool result is not structured.");
        var resource = Response(Send("""{"jsonrpc":"2.0","id":7,"method":"resources/read","params":{"uri":"vector2d://editor/state"}}"""));
        Check(resource.GetProperty("result").GetProperty("contents").GetArrayLength() == 1 && executed == 2, "resource read failed.");
        using (var oversized = Send(new string(' ', CodexBridgeServer.MaximumRequestBytes + 1), chunked: true))
            Check(oversized.StatusCode == System.Net.HttpStatusCode.RequestEntityTooLarge, "chunked request size limit was bypassed.");
        using (var conflict = new CodexBridgeServer((_, _, _) => Task.FromResult<object>(new { })))
        {
            conflict.Apply(settings);
            Check(!conflict.IsRunning && conflict.Status != "Listening", "port conflict falsely reported a running listener.");
        }
        server.Stop();
        Check(!server.IsRunning, "stop left the listener running.");
        server.Apply(settings);
        Check(server.IsRunning, "listener could not restart on its released port.");
        server.Stop();

        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var settingsField = typeof(MainForm).GetField("_applicationSettings", flags)!;
        var dirtyField = typeof(MainForm).GetField("_projectDirty", flags)!;
        using var form = new MainForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000) };
        var originalSettings = (ApplicationSettings)settingsField.GetValue(form)!;
        var originalLanguage = UiLocalization.CurrentLanguage;
        var projectDirectory = Path.Combine(Path.GetTempPath(), "Vector2D-MCP-" + Guid.NewGuid().ToString("N"));
        try
        {
            form.Show();
            Application.DoEvents();
            settingsField.SetValue(form, originalSettings with { CodexIntegrationEnabled = true, CodexIntegrationAllowChanges = false });
            Check(!Data(form.ExecuteCodexTool("editor_get_state", CodexBridgeProtocol.EmptyArguments)).GetProperty("writeAccess").GetBoolean(), "read-only state reported write access.");
            var rejected = false;
            try { form.ExecuteCodexTool("tool_set_active", Json("""{"tool":"Rectangle"}""")); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "read-only editor accepted a mutation.");
            settingsField.SetValue(form, originalSettings with { CodexIntegrationEnabled = true, CodexIntegrationAllowChanges = true });
            form.ExecuteCodexTool("tool_set_active", Json("""{"tool":"Rectangle"}"""));
            Check(Data(form.ExecuteCodexTool("editor_get_state", CodexBridgeProtocol.EmptyArguments)).GetProperty("activeTool").GetString() == "Rectangle", "tool activation did not reach the real editor.");
            form.ExecuteCodexTool("timeline_set_frame", Json("""{"frame":0}"""));
            Check(Data(form.ExecuteCodexTool("editor_get_state", CodexBridgeProtocol.EmptyArguments)).GetProperty("frame").GetInt32() == 0, "frame command did not reach the real editor.");
            rejected = false;
            try { form.ExecuteCodexTool("timeline_set_frame", Json("""{"frame":2147483647}""")); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "a frame outside the playback range was accepted.");
            dirtyField.SetValue(form, true);
            rejected = false;
            try { form.ExecuteCodexTool("project_new", CodexBridgeProtocol.EmptyArguments); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && (bool)dirtyField.GetValue(form)!, "new project discarded unsaved changes.");
            var manifest = Path.Combine(projectDirectory, "McpTest.v2dProject");
            form.ExecuteCodexTool("project_save", Data(new { path = manifest }));
            Check(File.Exists(manifest) && !(bool)dirtyField.GetValue(form)!, "project save did not persist and clear dirty state.");
            form.ExecuteCodexTool("project_new", CodexBridgeProtocol.EmptyArguments);
            form.ExecuteCodexTool("project_open", Data(new { path = manifest }));
            Check(Data(form.ExecuteCodexTool("project_get_info", CodexBridgeProtocol.EmptyArguments)).GetProperty("path").GetString() == manifest, "saved project could not be opened.");
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            try { form.ExecuteCodexToolAsync("tool_set_active", Json("""{"tool":"Ellipse"}"""), cancellation.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
            Check(Data(form.ExecuteCodexTool("editor_get_state", CodexBridgeProtocol.EmptyArguments)).GetProperty("activeTool").GetString() != "Ellipse", "cancelled request mutated the editor.");
            form.Enabled = false;
            rejected = false;
            try { form.ExecuteCodexTool("tool_set_active", Json("""{"tool":"Ellipse"}""")); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "a dialog-disabled editor accepted a mutation.");
        }
        finally
        {
            settingsField.SetValue(form, originalSettings);
            dirtyField.SetValue(form, false);
            UiLocalization.SetLanguage(originalLanguage);
            form.Dispose();
            if (Directory.Exists(projectDirectory)) Directory.Delete(projectDirectory, recursive: true);
        }
        RunCodexAuthoringRegression();
        Console.WriteLine("codex_bridge_regression=ok");
    }

    private static void RunReleaseNotesRegression()
    {
        var entries = ReleaseNotesCatalog.Entries;
        var allEntries = ReleaseNotesCatalog.AllEntries;
        if (allEntries.Count == 0
            || allEntries is not IList<ReleaseNoteEntry> readOnlyAllEntries
            || !readOnlyAllEntries.IsReadOnly
            || entries is not IList<ReleaseNoteEntry> readOnlyVisibleEntries
            || !readOnlyVisibleEntries.IsReadOnly
            || allEntries.Select(entry => entry.Version).Distinct().Count() != allEntries.Count
            || !allEntries.Select(entry => entry.Version).SequenceEqual(
                allEntries.Select(entry => entry.Version).OrderByDescending(version => version))
            || entries.Any(entry => !entry.ShowInApplication)
            || !entries.SequenceEqual(allEntries.Where(entry =>
                entry.ShowInApplication && entry.Version <= ReleaseNotesCatalog.CurrentVersion)))
        {
            throw new InvalidOperationException(
                "The release-notes catalog was empty, mutable, duplicated, unsorted, or did not filter application visibility.");
        }

        var informationalVersion = typeof(Benchmark).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), inherit: false)
            .Cast<System.Reflection.AssemblyInformationalVersionAttribute>()
            .SingleOrDefault()
            ?.InformationalVersion
            ?.Split('+', 2)[0];
        if (!Version.TryParse(informationalVersion, out var assemblyVersion)
            || ReleaseNotesCatalog.CurrentVersion != assemblyVersion
            || ReleaseNotesCatalog.Current.Version != assemblyVersion)
        {
            throw new InvalidOperationException(
                $"The current release note version {ReleaseNotesCatalog.CurrentVersion} did not match assembly version {informationalVersion ?? "missing"}.");
        }

        foreach (var entry in allEntries)
        {
            if (entry.English.Sections.Count != entry.SimplifiedChinese.Sections.Count
                || entry.English.Sections is not IList<ReleaseNoteSection> englishSections
                || entry.SimplifiedChinese.Sections is not IList<ReleaseNoteSection> chineseSections
                || !englishSections.IsReadOnly
                || !chineseSections.IsReadOnly
                || entry.English.Sections
                    .Zip(entry.SimplifiedChinese.Sections)
                    .Any(pair => pair.First.Items.Count != pair.Second.Items.Count
                        || pair.First.Items.Count == 0
                        || pair.First.Items is not IList<string> englishItems
                        || pair.Second.Items is not IList<string> chineseItems
                        || !englishItems.IsReadOnly
                        || !chineseItems.IsReadOnly))
            {
                throw new InvalidOperationException(
                    $"Release note {entry.Version} did not preserve immutable, structurally aligned English and Chinese content.");
            }
        }

        static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control child in root.Controls)
            {
                yield return child;
                foreach (var descendant in Descendants(child)) yield return descendant;
            }
        }

        var originalLanguage = UiLocalization.CurrentLanguage;
        try
        {
            foreach (var language in new[] { UiLanguage.English, UiLanguage.SimplifiedChinese })
            {
                UiLocalization.SetLanguage(language);
                using var panel = new ReleaseNotesPanel();
                panel.CreateControl();
                panel.PerformLayout();

                var controls = Descendants(panel).ToArray();
                var hasExpectedContent = entries.Count == 0
                    ? controls.OfType<Label>().Any(label =>
                        label.Text == UiLocalization.T("No release notes are enabled for this build.", language))
                    : controls.OfType<Label>().Any(label =>
                        label.Text == string.Format(
                            System.Globalization.CultureInfo.CurrentCulture,
                            UiLocalization.T("Version {0}", language),
                            entries[0].Version));
                if (panel.AccessibleRole != AccessibleRole.Document
                    || panel.AccessibleName != UiLocalization.T("Release Notes", language)
                    || !controls.OfType<ThemedScrollPanel>().Any(scroll =>
                        scroll.TabStop && scroll.AccessibleRole == AccessibleRole.Document)
                    || !hasExpectedContent
                    || !controls.OfType<Label>().Any(label => !string.IsNullOrWhiteSpace(label.Text)))
                {
                    throw new InvalidOperationException(
                        $"The {language} release-notes panel did not expose its current version, content, keyboard scrolling, and document accessibility.");
                }

                using var emptyPanel = new ReleaseNotesPanel([], language);
                emptyPanel.CreateControl();
                emptyPanel.PerformLayout();
                if (!Descendants(emptyPanel).OfType<Label>().Any(label =>
                        label.Text == UiLocalization.T("No release notes are enabled for this build.", language)))
                {
                    throw new InvalidOperationException(
                        $"The {language} release-notes panel did not expose the zero-visible-entry state.");
                }

                var acknowledgement = ReleaseNotesCatalog.Acknowledgements.ContentFor(language);
                using var acknowledgementPanel = new ReleaseNotesPanel(
                    ReleaseNotesCatalog.Acknowledgements,
                    language);
                acknowledgementPanel.CreateControl();
                acknowledgementPanel.PerformLayout();
                if (acknowledgementPanel.AccessibleName != UiLocalization.T("Acknowledgements", language)
                    || !Descendants(acknowledgementPanel).OfType<Label>().Any(label => label.Text == acknowledgement.Title)
                    || !Descendants(acknowledgementPanel).OfType<Label>().Any(label => label.Text == acknowledgement.Summary)
                    || !Descendants(acknowledgementPanel).OfType<Label>().Any(label =>
                        label.Text == "\u2022  " + acknowledgement.Sections[0].Items[0]))
                {
                    throw new InvalidOperationException(
                        $"The {language} acknowledgement panel did not expose its localized title, summary and contributor.");
                }
            }
        }
        finally
        {
            UiLocalization.SetLanguage(originalLanguage);
        }

        Console.WriteLine("release_notes_regression=ok");
    }

    private static void RunHotReloadModuleRoutingRegression()
    {
        var pickerSupport = HotReloadModuleResolver.Resolve([typeof(ColorPickerSupport)]);
        var drawingHelpers = HotReloadModuleResolver.Resolve([typeof(UiDrawingHelpers)]);
        var instanceMaterialization = HotReloadModuleResolver.Resolve([typeof(InstanceTimelineMaterialization)]);
        AssertTimeline(pickerSupport.Modules == HotReloadModule.Shell && pickerSupport.RequiresProcessRestart
            && drawingHelpers.Modules == HotReloadModule.Inspector && drawingHelpers.RequiresProcessRestart
            && instanceMaterialization.Modules == HotReloadModule.Engine && instanceMaterialization.RequiresProcessRestart,
            "Extracted helpers lost their owning module or restart policy.");
        var rendering = HotReloadModuleResolver.Resolve([typeof(Direct2DStageRenderer)]);
        var worldGridRendering = HotReloadModuleResolver.Resolve([typeof(WorldGridLayout)]);
        var polarGridRendering = HotReloadModuleResolver.Resolve([typeof(PolarGridLayout)]);
        var referenceRendering = HotReloadModuleResolver.Resolve([
            typeof(ReferenceViewDirection),
            typeof(SpatialTransformMode),
            typeof(SpatialTransformSpace),
            typeof(SpatialGizmoBasis),
            typeof(SceneCompositionMaskClip),
            typeof(Reference3DProjectedContour)]);
        var timeline = HotReloadModuleResolver.Resolve([typeof(TimelineStrip)]);
        var inspector = HotReloadModuleResolver.Resolve([typeof(MaterialEditorPanel)]);
        var spatialInspector = HotReloadModuleResolver.Resolve([
            typeof(SpatialTransformPanel),
            typeof(SpatialTransformValues),
            typeof(SpatialTransformValueGroup),
            typeof(SpatialPivotKind),
            typeof(SpatialPivotKindChangedEventArgs)]);
        var instanceInspector = HotReloadModuleResolver.Resolve([typeof(DrawingObjectInstancePanel)]);
        var themedScroll = HotReloadModuleResolver.Resolve([typeof(ThemedScrollPanel)]);
        var traditionalPicker = HotReloadModuleResolver.Resolve([
            typeof(TraditionalColorPlane),
            typeof(VerticalColorComponentSlider)]);
        var harmonyWheel = HotReloadModuleResolver.Resolve([typeof(HarmonyColorWheel)]);
        var gradientPreset = HotReloadModuleResolver.Resolve([typeof(GradientPresetGrid)]);
        var paletteIcon = HotReloadModuleResolver.Resolve([typeof(SvgIconButton), typeof(SvgIcons)]);
        var paletteStore = HotReloadModuleResolver.Resolve([typeof(MaterialPaletteStore)]);
        var settingsDialog = HotReloadModuleResolver.Resolve([
            typeof(SettingsDialog),
            typeof(ShortcutProfileEditorPanel),
            typeof(ModernDialogForm),
            typeof(ModernMessageDialog),
            typeof(Theme),
            typeof(ApplicationColorTheme),
            typeof(ShortcutProfiles),
            typeof(ShortcutProfileRecord),
            typeof(ToolShortcutMap),
            typeof(UiLocalization)]);
        var releaseNotes = HotReloadModuleResolver.Resolve([
            typeof(ReleaseNotesCatalog),
            typeof(ReleaseNotesDialog),
            typeof(ReleaseNotesPanel),
            typeof(AcknowledgementsDialog)]);
        var referenceWorkspace = HotReloadModuleResolver.Resolve([
            typeof(ReferenceViewPad),
            typeof(ReferenceViewRequestedEventArgs)]);
        var shotDirectorWorkspace = HotReloadModuleResolver.Resolve([
            typeof(ShotDirectorPanel),
            typeof(ShotDirectorState)]);
        var sceneShotEngine = HotReloadModuleResolver.Resolve([
            typeof(SceneShotDefinition),
            typeof(SceneShotRange),
            typeof(SceneShotSnapshot)]);
        var engine = HotReloadModuleResolver.Resolve([
            typeof(VectorScene),
            typeof(DrawingObjectPlaybackMode),
            typeof(InstanceFrameState)]);
        var sceneMaskEngine = HotReloadModuleResolver.Resolve([typeof(SceneLayerKind)]);
        var projectAssetFolder = HotReloadModuleResolver.Resolve([typeof(ProjectAssetFolder)]);
        var projectAssetTags = HotReloadModuleResolver.Resolve([typeof(ProjectAssetTag), typeof(ProjectAssetTagData)]);
        var unknown = HotReloadModuleResolver.Resolve([typeof(Benchmark)]);
        var merged = rendering.Merge(engine).Merge(rendering);
        HotReloadBatch? dispatchedBatch = null;
        var unavailableTargetChecks = 0;
        using var dispatchForm = new Form
        {
            ShowInTaskbar = false,
            Location = new Point(-30_000, -30_000),
            ClientSize = new Size(80, 60)
        };
        dispatchForm.Show();
        Application.DoEvents();
        using (var coordinator = new HotReloadCoordinator(
                   () => dispatchForm,
                   batch => dispatchedBatch = batch,
                   coalesceMilliseconds: 10))
        {
            coordinator.Enqueue(rendering);
            coordinator.Enqueue(engine);
            var timeout = Stopwatch.StartNew();
            while (dispatchedBatch is null && timeout.Elapsed < TimeSpan.FromSeconds(2))
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
        }
        dispatchForm.Close();
        using (var unavailableCoordinator = new HotReloadCoordinator(
                   () =>
                   {
                       Interlocked.Increment(ref unavailableTargetChecks);
                       return null;
                   },
                   _ => throw new InvalidOperationException("An unavailable hot-reload target unexpectedly dispatched."),
                   coalesceMilliseconds: 2))
        {
            unavailableCoordinator.Enqueue(rendering);
            var unavailableTimeout = Stopwatch.StartNew();
            while (Volatile.Read(ref unavailableTargetChecks) < 16
                && unavailableTimeout.Elapsed < TimeSpan.FromSeconds(2))
            {
                Thread.Sleep(10);
            }
            var settledChecks = Volatile.Read(ref unavailableTargetChecks);
            Thread.Sleep(80);
            if (settledChecks != 16
                || Volatile.Read(ref unavailableTargetChecks) != settledChecks)
            {
                throw new InvalidOperationException(
                    $"An unavailable hot-reload target did not stop its bounded retry loop: checks={unavailableTargetChecks}.");
            }
        }
        var coordinatorMergedBatch = dispatchedBatch is { Generation: 2 } batch
            && batch.Plan.Modules == (HotReloadModule.Rendering | HotReloadModule.Engine);
        if (rendering.Modules != HotReloadModule.Rendering
            || worldGridRendering.Modules != HotReloadModule.Rendering
            || polarGridRendering.Modules != HotReloadModule.Rendering
            || referenceRendering.Modules != HotReloadModule.Rendering
            || timeline.Modules != HotReloadModule.Timeline
            || inspector.Modules != HotReloadModule.Inspector
            || spatialInspector.Modules != HotReloadModule.Inspector
            || instanceInspector.Modules != HotReloadModule.Inspector
            || themedScroll.Modules != HotReloadModule.Inspector
            || traditionalPicker.Modules != HotReloadModule.Inspector
            || harmonyWheel.Modules != HotReloadModule.Inspector
            || gradientPreset.Modules != HotReloadModule.Inspector
            || paletteIcon.Modules != HotReloadModule.Inspector
            || paletteStore.Modules != HotReloadModule.Inspector
            || settingsDialog.Modules != HotReloadModule.Shell
            || releaseNotes.Modules != HotReloadModule.Shell
            || referenceWorkspace.Modules != HotReloadModule.Workspace
            || shotDirectorWorkspace.Modules != HotReloadModule.Workspace
            || sceneShotEngine.Modules != HotReloadModule.Engine
            || !shotDirectorWorkspace.RequiresProcessRestart
            || !sceneShotEngine.RequiresProcessRestart
            || shotDirectorWorkspace.RequiresWorkbenchRebuild
            || engine.Modules != HotReloadModule.Engine
            || sceneMaskEngine.Modules != HotReloadModule.Engine
            || projectAssetFolder.Modules != HotReloadModule.Engine
            || projectAssetTags.Modules != HotReloadModule.Engine
            || unknown.Modules != HotReloadModule.All
            || merged.Modules != (HotReloadModule.Rendering | HotReloadModule.Engine)
            || merged.UpdatedTypes.Split(',', StringSplitOptions.RemoveEmptyEntries).Length != 4
            || !coordinatorMergedBatch
            || !rendering.RequiresProcessRestart
            || !timeline.RequiresProcessRestart
            || !inspector.RequiresProcessRestart
            || !spatialInspector.RequiresProcessRestart
            || !instanceInspector.RequiresProcessRestart
            || !referenceWorkspace.RequiresProcessRestart
            || !engine.RequiresProcessRestart
            || !sceneMaskEngine.RequiresProcessRestart
            || !projectAssetFolder.RequiresProcessRestart
            || !projectAssetTags.RequiresProcessRestart
            || !unknown.RequiresProcessRestart
            || worldGridRendering.RequiresProcessRestart
            || polarGridRendering.RequiresProcessRestart
            || referenceRendering.RequiresProcessRestart
            || rendering.RequiresWorkbenchRebuild
            || worldGridRendering.RequiresWorkbenchRebuild
            || polarGridRendering.RequiresWorkbenchRebuild
            || timeline.RequiresWorkbenchRebuild
            || inspector.RequiresWorkbenchRebuild
            || spatialInspector.RequiresWorkbenchRebuild
            || instanceInspector.RequiresWorkbenchRebuild
            || themedScroll.RequiresWorkbenchRebuild
            || traditionalPicker.RequiresWorkbenchRebuild
            || harmonyWheel.RequiresWorkbenchRebuild
            || gradientPreset.RequiresWorkbenchRebuild
            || paletteIcon.RequiresWorkbenchRebuild
            || paletteStore.RequiresWorkbenchRebuild
            || settingsDialog.RequiresWorkbenchRebuild
            || releaseNotes.RequiresWorkbenchRebuild
            || referenceWorkspace.RequiresWorkbenchRebuild
            || engine.RequiresWorkbenchRebuild
            || sceneMaskEngine.RequiresWorkbenchRebuild
            || projectAssetFolder.RequiresWorkbenchRebuild
            || projectAssetTags.RequiresWorkbenchRebuild)
        {
            throw new InvalidOperationException(
                    $"Module hot reload routing was not scoped: rendering={rendering.Modules}/{rendering.RequiresWorkbenchRebuild}, worldGrid={worldGridRendering.Modules}/{worldGridRendering.RequiresWorkbenchRebuild}, polarGrid={polarGridRendering.Modules}/{polarGridRendering.RequiresWorkbenchRebuild}, referenceRendering={referenceRendering.Modules}/{referenceRendering.RequiresWorkbenchRebuild}, timeline={timeline.Modules}/{timeline.RequiresWorkbenchRebuild}, inspector={inspector.Modules}/{inspector.RequiresWorkbenchRebuild}, spatialInspector={spatialInspector.Modules}/{spatialInspector.RequiresWorkbenchRebuild}, instanceInspector={instanceInspector.Modules}/{instanceInspector.RequiresWorkbenchRebuild}, themedScroll={themedScroll.Modules}/{themedScroll.RequiresWorkbenchRebuild}, traditionalPicker={traditionalPicker.Modules}/{traditionalPicker.RequiresWorkbenchRebuild}, harmonyWheel={harmonyWheel.Modules}/{harmonyWheel.RequiresWorkbenchRebuild}, gradientPreset={gradientPreset.Modules}/{gradientPreset.RequiresWorkbenchRebuild}, paletteIcon={paletteIcon.Modules}/{paletteIcon.RequiresWorkbenchRebuild}, paletteStore={paletteStore.Modules}/{paletteStore.RequiresWorkbenchRebuild}, settingsDialog={settingsDialog.Modules}/{settingsDialog.RequiresWorkbenchRebuild}, releaseNotes={releaseNotes.Modules}/{releaseNotes.RequiresWorkbenchRebuild}, referenceWorkspace={referenceWorkspace.Modules}/{referenceWorkspace.RequiresWorkbenchRebuild}, shotDirector={shotDirectorWorkspace.Modules}/{shotDirectorWorkspace.RequiresWorkbenchRebuild}/{shotDirectorWorkspace.RequiresProcessRestart}, sceneShotEngine={sceneShotEngine.Modules}/{sceneShotEngine.RequiresProcessRestart}, engine={engine.Modules}/{engine.RequiresWorkbenchRebuild}, sceneMaskEngine={sceneMaskEngine.Modules}/{sceneMaskEngine.RequiresWorkbenchRebuild}, projectAssetFolder={projectAssetFolder.Modules}/{projectAssetFolder.RequiresWorkbenchRebuild}, projectAssetTags={projectAssetTags.Modules}/{projectAssetTags.RequiresWorkbenchRebuild}, unknown={unknown.Modules}, merged={merged.Modules}/{merged.UpdatedTypes}, coordinator={dispatchedBatch}.");
        }

        Console.WriteLine("module_reload_routing_regression=ok");
    }

    /// <summary>
    /// Crash capture must survive the situations that make a crash hard to diagnose: nested
    /// exceptions, aggregate exceptions, non-Exception payloads, and repeated captures.
    /// </summary>
    private static void RunCrashDiagnosticsRegression()
    {
        var inner = new InvalidOperationException("inner cause");
        var middle = new ArgumentException("middle cause", inner);
        var outer = new ApplicationException("outer cause", middle);
        var description = AppLog.DescribeException(outer);
        AssertTimeline(
            description.Contains("outer cause", StringComparison.Ordinal)
            && description.Contains("middle cause", StringComparison.Ordinal)
            && description.Contains("inner cause", StringComparison.Ordinal)
            && description.Contains(nameof(InvalidOperationException), StringComparison.Ordinal),
            $"The exception description dropped part of the cause chain: {description}");

        var aggregate = new AggregateException(
            "aggregate cause",
            new InvalidOperationException("first"),
            new TaskCanceledException("second"));
        var aggregateDescription = AppLog.DescribeException(aggregate);
        AssertTimeline(
            aggregateDescription.Contains("first", StringComparison.Ordinal)
            && aggregateDescription.Contains("second", StringComparison.Ordinal),
            $"The exception description dropped aggregate members: {aggregateDescription}");

        // A crash must produce a report on disk that can be read after the process is gone.
        var reportPath = CrashReporter.Capture("Regression crash capture", outer, isTerminating: false);
        AssertTimeline(
            !string.IsNullOrEmpty(reportPath) && File.Exists(reportPath),
            "The crash reporter did not write a report file.");
        var report = File.ReadAllText(reportPath);
        AssertTimeline(
            report.Contains("Regression crash capture", StringComparison.Ordinal)
            && report.Contains("inner cause", StringComparison.Ordinal)
            && report.Contains("-- Recent user actions", StringComparison.Ordinal)
            && report.Contains("-- Modules --", StringComparison.Ordinal)
            && report.Contains(Environment.ProcessId.ToString(), StringComparison.Ordinal),
            "The crash report is missing forensic context.");

        // Repeated captures must stay safe and must not corrupt or lose the first report.
        var secondPath = CrashReporter.Capture("Secondary crash capture", new InvalidOperationException("secondary"), isTerminating: true);
        AssertTimeline(
            string.Equals(secondPath, reportPath, StringComparison.OrdinalIgnoreCase)
            && File.Exists(reportPath),
            "A repeated crash capture replaced or lost the authoritative report.");

        // Breadcrumbs are what make a report actionable, so the ring must stay bounded and ordered.
        SessionBreadcrumbs.Clear();
        AssertTimeline(SessionBreadcrumbs.Count == 0, "Session breadcrumbs did not clear.");
        for (var index = 0; index < 200; index++) SessionBreadcrumbs.Record("Regression", $"action {index}");
        AssertTimeline(
            SessionBreadcrumbs.Count is > 0 and <= 120,
            $"Session breadcrumbs were not bounded: {SessionBreadcrumbs.Count}.");
        var formatted = SessionBreadcrumbs.Format();
        AssertTimeline(
            formatted.Contains("action 199", StringComparison.Ordinal)
            && !formatted.Contains("action 0\n", StringComparison.Ordinal),
            "Session breadcrumbs did not retain the most recent actions.");
        SessionBreadcrumbs.Clear();

        Console.WriteLine($"crash_diagnostics_regression=ok report_bytes={new FileInfo(reportPath).Length}");
    }

}
