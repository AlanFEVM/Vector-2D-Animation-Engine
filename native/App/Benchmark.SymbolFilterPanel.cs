namespace VectorAnimationEngine;

internal static partial class Benchmark
{

    private static void RunSymbolFilterOrderGradientPanelRegression()
    {
        using var panel = new SymbolFiltersPanel();
        var filters = new SymbolFilters { GradientGlow = SymbolEdgeFilter.Default };
        var initial = filters;
        int started = 0, completed = 0, canceled = 0;
        panel.InteractionStarted += (_, _) => { initial = filters; started++; };
        panel.InteractionCompleted += (_, _) => completed++;
        panel.InteractionCanceled += (_, _) => { filters = initial; canceled++; panel.SetFilters(filters); };
        panel.FiltersChanged += (_, e) => { filters = e.Update(filters); panel.SetFilters(filters); };
        panel.SetFilters(filters);
        var selector = (ComboBox)RequireField(typeof(SymbolFiltersPanel), "_selector").GetValue(panel)!;
        var list = (ListBox)RequireField(typeof(SymbolFiltersPanel), "_effectOrder").GetValue(panel)!;
        var up = (Button)RequireField(typeof(SymbolFiltersPanel), "_moveEffectUp").GetValue(panel)!;
        selector.SelectedIndex = 5;
        AssertTimeline(list.Items.Count == 6, "Disabled filters disappeared from the editable order.");
        up.PerformClick();
        AssertTimeline(filters.Order is not null && filters.Order[4] == SymbolFilterKind.GradientGlow
            && !filters.Blur.Enabled && started == 1 && completed == 1, "Moving a filter changed enablement or failed to form one undo gesture.");
        var add = (Button)RequireField(typeof(SymbolFiltersPanel), "_addStop").GetValue(panel)!;
        add.PerformClick();
        AssertTimeline(filters.GradientGlow.GradientStops?.Count == 3 && completed == 2,
            "Adding a gradient stop failed to persist a third color stop in one gesture.");
        var alpha = (ModernNumericUpDown)RequireField(typeof(SymbolFiltersPanel), "_stopAlpha").GetValue(panel)!;
        alpha.Value = 25;
        AssertTimeline(((uint)filters.GradientGlow.GradientStops![1].ColorArgb >> 24) == 64 && completed == 3,
            "Gradient stop alpha did not update independently.");
        var beforeDrag = filters;
        var begin = RequireMethod(typeof(ModernNumericUpDown), "BeginStepperInteraction");
        var end = RequireMethod(typeof(ModernNumericUpDown), "EndStepperInteraction", [typeof(bool)]);
        begin.Invoke(alpha, null);
        alpha.Value = 50;
        alpha.Value = 75;
        end.Invoke(alpha, [true]);
        AssertTimeline(filters == beforeDrag && canceled == 1 && completed == 3,
            "Canceling a stop edit failed to restore the gradient or produced an extra undo gesture.");
        var remove = (Button)RequireField(typeof(SymbolFiltersPanel), "_removeStop").GetValue(panel)!;
        remove.PerformClick();
        AssertTimeline(filters.GradientGlow.GradientStops!.Count == 2 && completed == 4,
            "Removing the selected interior stop failed or changed the transaction count.");
        Console.WriteLine("symbol_filter_order_gradient_panel_transactions=ok");
    }

    private static void RunSymbolFilterQualityPanelRegression()
    {
        using var panel = new SymbolFiltersPanel();
        var filters = new SymbolFilters
        {
            Blur = SymbolBlurFilter.Default, Glow = SymbolGlowFilter.Default, Shadow = SymbolShadowFilter.Default,
            Bevel = SymbolEdgeFilter.Default, GradientBevel = SymbolEdgeFilter.Default, GradientGlow = SymbolEdgeFilter.Default
        };
        var selector = (ComboBox)RequireField(typeof(SymbolFiltersPanel), "_selector").GetValue(panel)!;
        string[] names = ["Blur", "Glow", "Shadow", "Bevel", "Gradient Bevel", "Gradient Glow"];
        SymbolFilters[] selected = [filters, filters with { Blur = filters.Blur with { BlurX = 21 } }];
        SymbolFilters[] snapshot = [];
        int changes = 0, completed = 0;
        panel.InteractionStarted += (_, _) => snapshot = selected.ToArray();
        panel.FiltersChanged += (_, e) => { selected = selected.Select(e.Update).ToArray(); changes++; };
        panel.InteractionCompleted += (_, _) => completed++;
        panel.InteractionCanceled += (_, _) => selected = snapshot.ToArray();
        for (int kind = 0; kind < 6; kind++)
        {
            selector.SelectedIndex = kind;
            panel.SetFilters(selected[0], true);
            var editor = panel.Controls.OfType<ModernNumericUpDown>().Single(control =>
                control.AccessibleName == UiLocalization.T(names[kind] + " quality"));
            AssertTimeline(editor.Minimum == 1 && editor.Maximum == 15 && editor.DecimalPlaces == 0
                && editor.Increment == 1 && editor.Value == 3 && changes == kind,
                "Quality refresh emitted edits or exposed a non-integer range.");
            var before = selected.ToArray();
            editor.Value = 7;
            for (int i = 0; i < selected.Length; i++)
                AssertTimeline(selected[i] == SetQuality(before[i], kind, 7), "Quality multi-edit changed unrelated settings.");
            AssertTimeline(changes == kind + 1 && completed == kind + 1, "Quality edit did not form one transaction.");
        }
        var initial = selected.ToArray();
        var active = panel.Controls.OfType<ModernNumericUpDown>().Single(control =>
            control.AccessibleName == UiLocalization.T("Gradient Glow quality"));
        RequireMethod(typeof(ModernNumericUpDown), "BeginStepperInteraction").Invoke(active, null);
        RequireMethod(typeof(ModernNumericUpDown), "StepValue", [typeof(int), typeof(decimal?)]).Invoke(active, [1, null]);
        RequireMethod(typeof(ModernNumericUpDown), "EndStepperInteraction", [typeof(bool)]).Invoke(active, [true]);
        AssertTimeline(selected.SequenceEqual(initial), "Cancel did not restore filter quality.");
        Console.WriteLine("symbol_filter_quality_panel_multi_cancel=ok");
        static SymbolFilters SetQuality(SymbolFilters f, int kind, int value) => kind switch
        {
            0 => f with { Blur = f.Blur with { Quality = value } },
            1 => f with { Glow = f.Glow with { Quality = value } },
            2 => f with { Shadow = f.Shadow with { Quality = value } },
            3 => f with { Bevel = f.Bevel with { Quality = value } },
            4 => f with { GradientBevel = f.GradientBevel with { Quality = value } },
            _ => f with { GradientGlow = f.GradientGlow with { Quality = value } }
        };
    }

    private static void RunSymbolFiltersPanelRegression()
    {
        RunSymbolFilterOrderGradientPanelRegression();
        RunSymbolFilterQualityPanelRegression();
        using var panel = new SymbolFiltersPanel();
        var blur = (ModernToggleSwitch)RequireField(typeof(SymbolFiltersPanel), "_blur").GetValue(panel)!;
        var glow = (ModernToggleSwitch)RequireField(typeof(SymbolFiltersPanel), "_glow").GetValue(panel)!;
        var additive = (ModernToggleSwitch)RequireField(typeof(SymbolFiltersPanel), "_glowAdditive").GetValue(panel)!;
        var gamma = panel.Controls.OfType<ModernNumericUpDown>().Single(control =>
            control.AccessibleName == UiLocalization.T("Glow gamma"));
        var shadow = (ModernToggleSwitch)RequireField(typeof(SymbolFiltersPanel), "_shadow").GetValue(panel)!;
        var spread = panel.Controls.OfType<ModernNumericUpDown>().Single(control =>
            control.AccessibleName == UiLocalization.T("Glow spread"));
        var glowStrength = panel.Controls.OfType<ModernNumericUpDown>().Single(control =>
            control.AccessibleName == UiLocalization.T("Glow intensity"));
        var shadowDistance = panel.Controls.OfType<ModernNumericUpDown>().Single(control =>
            control.AccessibleName == UiLocalization.T("Shadow distance"));
        var begin = RequireMethod(typeof(ModernNumericUpDown), "BeginStepperInteraction");
        var step = RequireMethod(typeof(ModernNumericUpDown), "StepValue", [typeof(int), typeof(decimal?)]);
        var end = RequireMethod(typeof(ModernNumericUpDown), "EndStepperInteraction", [typeof(bool)]);
        SymbolFilters[] selected = [default];
        SymbolFilters[] snapshot = [];
        var events = new List<string>();
        Func<SymbolFilters, SymbolFilters>? lastPatch = null;
        panel.InteractionStarted += (_, _) =>
        {
            snapshot = selected.ToArray();
            events.Add("start");
        };
        panel.FiltersChanged += (_, change) =>
        {
            lastPatch = change.Update;
            selected = selected.Select(change.Update).ToArray();
            panel.SetFilters(selected[0], selected.Any(item => item != selected[0]));
            events.Add("change");
        };
        panel.InteractionCompleted += (_, _) => events.Add("complete");
        panel.InteractionCanceled += (_, _) =>
        {
            selected = snapshot.ToArray();
            panel.SetFilters(selected[0], selected.Any(item => item != selected[0]));
            events.Add("cancel");
        };

        var legacy = new SymbolFilters { FlashFilters = new([RegressionFlashGlow]) };
        selected = [legacy];
        panel.SetFilters(legacy);
        AssertTimeline(events.Count == 0 && selected[0] == legacy && glow.Checked && glowStrength.Value == 1.5m
            && spread.Value == 5.5m && spread.Minimum == 0 && spread.Maximum == 128 && spread.DecimalPlaces == 1
            && spread.ShowSuffix && spread.Suffix == "px"
            && !additive.Checked && additive.Enabled && gamma.Value == 1m,
            "Binding a legacy glow rewrote the project or failed to expose its values.");
        glowStrength.Value = 2;
        glow.Checked = false;
        AssertTimeline(selected[0].FlashFilters is null && !selected[0].HasEnabled
            && selected[0].Glow is { Strength: 2, BlurX: 5.5f, BlurY: 3, QuantizedBlur: true, StrengthSpread: false },
            "Editing or disabling a legacy glow left a duplicate or lost parameters.");
        glow.Checked = true;
        AssertTimeline(selected[0].Glow.Enabled && selected[0].Glow.Strength == 2
            && events.Count(item => item == "complete") == 3, "Re-enabling glow changed its values or undo boundaries.");
        var imported = selected[0];
        events.Clear();
        spread.Value = 9.5m;
        AssertTimeline(selected[0] == imported with
            { Glow = imported.Glow with { BlurX = 9.5f, BlurY = 9.5f, StrengthSpread = true } }
            && events.SequenceEqual(["start", "change", "complete"]),
            "Editing imported glow spread did not link both axes or changed Flash properties.");
        selected = [default];
        events.Clear();
        panel.SetFilters(default);
        AssertTimeline(events.Count == 0
            && panel.Controls.OfType<ModernNumericUpDown>().All(control => !control.Enabled)
            && panel.Controls.OfType<ColorTargetButton>().All(control => !control.Enabled),
            "Binding disabled symbol filters emitted edits or left their parameter controls enabled.");
        blur.Checked = true;
        glow.Checked = true;
        shadow.Checked = true;
        AssertTimeline(selected[0] == new SymbolFilters
        {
            Blur = SymbolBlurFilter.Default,
            Glow = SymbolGlowFilter.NewLight,
            Shadow = SymbolShadowFilter.Default
        } && events.SequenceEqual(["start", "change", "complete",
            "start", "change", "complete", "start", "change", "complete"]),
            "The symbol filter toggles did not coexist or initialize their independent defaults.");

        AssertTimeline(additive.Checked && gamma.Value == 1m && spread.Value == 8 && selected[0].Glow.StrengthSpread,
            "A new outer glow did not start with additive light and intensity-linked spread.");
        var originalGlow = selected[0];
        events.Clear();
        gamma.Value = 2.2m;
        additive.Checked = false;
        AssertTimeline(selected[0] == originalGlow with { Glow = originalGlow.Glow with { Gamma = 2.2f, Additive = false } }
            && events.SequenceEqual(["start", "change", "complete", "start", "change", "complete"]),
            "Gamma and additive light did not commit as independent edits.");
        panel.SetFilters(legacy with { FlashFilters = new([RegressionFlashGlow with { Inner = true }]) });
        AssertTimeline(!additive.Enabled && gamma.Enabled, "An imported inner glow allowed outer-light mixing.");
        panel.SetFilters(selected[0]);

        shadowDistance.Value = 43.5m;
        var enabledState = selected[0];
        shadow.Checked = false;
        AssertTimeline(selected[0] == enabledState with { Shadow = enabledState.Shadow with { Enabled = false } }
            && !shadowDistance.Enabled && glowStrength.Enabled,
            "Disabling drop shadow altered its parameters or another enabled effect.");
        shadow.Checked = true;
        AssertTimeline(selected[0] == enabledState && shadowDistance.Value == 43.5m,
            "Re-enabling drop shadow reset previously edited parameters.");

        var first = enabledState with
        {
            Blur = enabledState.Blur with { BlurX = 11 },
            Glow = enabledState.Glow with { BlurY = 17, Strength = 1.4f, ColorArgb = Color.CornflowerBlue.ToArgb() }
        };
        var second = enabledState with
        {
            Blur = enabledState.Blur with { Enabled = false, BlurY = 29 },
            Glow = enabledState.Glow with { BlurX = 31, Strength = 6.2f, Opacity = 0.35f, ColorArgb = Color.OrangeRed.ToArgb() },
            Shadow = enabledState.Shadow with { Distance = 88, Angle = -120 }
        };
        selected = [first, second];
        events.Clear();
        panel.SetFilters(first, mixed: true);
        AssertTimeline(events.Count == 0 && spread.Value == 17, "Refreshing a mixed glow lost its vertical spread or caused an edit.");
        begin.Invoke(spread, null);
        step.Invoke(spread, [1, null]);
        step.Invoke(spread, [1, null]);
        AssertTimeline(selected[0] == first with { Glow = first.Glow with { BlurX = 19, BlurY = 19 } }
            && selected[1] == second with { Glow = second.Glow with { BlurX = 19, BlurY = 19 } },
            "Mixed glow spread failed to update both axes independently of color, intensity and other filters.");
        end.Invoke(spread, [true]);
        AssertTimeline(selected[0] == first && selected[1] == second && spread.Value == 17
            && events.Count(item => item == "start") == 1 && events.Count(item => item == "cancel") == 1
            && !events.Contains("complete"), "Canceling spread did not restore unequal radii for each selected instance.");
        events.Clear();
        glowStrength.Value = 3.2m;
        AssertTimeline(selected[0] == first with { Glow = first.Glow with { Strength = 3.2f } }
            && selected[1] == second with { Glow = second.Glow with { Strength = 3.2f } }
            && events.SequenceEqual(["start", "change", "complete"]),
            "A mixed selection numeric edit replaced unrelated filter parameters or failed to complete one transaction.");
        var capturedPatch = lastPatch
            ?? throw new InvalidOperationException("Symbol filter numeric editing emitted no patch.");
        panel.SetFilters(first);
        AssertTimeline(capturedPatch(second) == second with { Glow = second.Glow with { Strength = 3.2f } },
            "A symbol filter patch captured live control state instead of the edited value.");
        panel.SetFilters(selected[0], mixed: true);

        events.Clear();
        var continuousInitial = selected.ToArray();
        begin.Invoke(glowStrength, null);
        step.Invoke(glowStrength, [1, null]);
        step.Invoke(glowStrength, [1, null]);
        end.Invoke(glowStrength, [false]);
        AssertTimeline(events.SequenceEqual(["start", "change", "change", "complete"])
            && selected[0] == continuousInitial[0] with { Glow = continuousInitial[0].Glow with { Strength = 3.4f } }
            && selected[1] == continuousInitial[1] with { Glow = continuousInitial[1].Glow with { Strength = 3.4f } },
            "A continuous symbol filter edit emitted multiple completed transactions or lost mixed-selection isolation.");

        events.Clear();
        var cancelInitial = selected.ToArray();
        begin.Invoke(glowStrength, null);
        step.Invoke(glowStrength, [1, null]);
        step.Invoke(glowStrength, [1, null]);
        end.Invoke(glowStrength, [true]);
        AssertTimeline(selected.SequenceEqual(cancelInitial) && glowStrength.Value == 3.4m
            && events.Count(item => item == "start") == 1
            && events.Count(item => item == "cancel") == 1 && !events.Contains("complete"),
            "Canceling a symbol filter gesture committed the transaction or failed to restore every selected value.");

        events.Clear();
        begin.Invoke(glowStrength, null);
        step.Invoke(glowStrength, [1, null]);
        panel.Enabled = false;
        AssertTimeline(selected.SequenceEqual(cancelInitial)
            && events.Count(item => item == "cancel") == 1 && !events.Contains("complete"),
            "Disabling the symbol filter panel left a numeric session active or committed its preview.");
        panel.Enabled = true;
        events.Clear();

        var selector = (ComboBox)RequireField(typeof(SymbolFiltersPanel), "_selector").GetValue(panel)!;
        var add = (Button)RequireField(typeof(SymbolFiltersPanel), "_add").GetValue(panel)!;
        var remove = (Button)RequireField(typeof(SymbolFiltersPanel), "_remove").GetValue(panel)!;
        var click = typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        for (int kind = 3; kind < 6; kind++)
        {
            selector.SelectedIndex = kind;
            var before = selected.ToArray();
            click.Invoke(add, [EventArgs.Empty]);
            var added = selected[0];
            AssertTimeline(added.HasEdgeEffects && added.IsValid, "Adding an edge effect failed.");
            click.Invoke(remove, [EventArgs.Empty]);
            AssertTimeline(!selected[0].HasEdgeEffects, "Removing an edge effect left it enabled.");
            click.Invoke(add, [EventArgs.Empty]);
            AssertTimeline(selected[0] == added, "Re-adding an edge effect reset its parameters.");
            selected = before;
            panel.SetFilters(selected[0], true);
        }
        selector.SelectedIndex = 0;
        events.Clear();
        foreach (var kind in Enumerable.Range(0, 6))
        foreach (var width in new[] { 248, 296 })
        {
            selector.SelectedIndex = kind;
            panel.Size = new Size(width, panel.PreferredPanelHeight);
            panel.PerformLayout();
            var children = panel.Controls.Cast<Control>().Where(control => control.Visible).ToArray();
            if (kind == (int)SymbolFilterKind.Glow)
                AssertTimeline(spread.Visible && spread.Bottom < glowStrength.Top
                    && children.OfType<ModernNumericUpDown>().Count() == 5,
                    "The glow panel should expose a single Spread field above Intensity.");
            AssertTimeline(children.All(control => control.Width > 0 && control.Height > 0
                && panel.ClientRectangle.Contains(control.Bounds)),
                $"The symbol filter inspector overflowed its {width}px layout.");
            for (var i = 0; i < children.Length; i++)
            for (var j = i + 1; j < children.Length; j++)
                AssertTimeline(!children[i].Bounds.IntersectsWith(children[j].Bounds),
                    $"The symbol filter inspector overlapped controls at {width}px width.");
            var editors = children.Where(control => control is ModernNumericUpDown or ModernToggleSwitch or ColorTargetButton).ToArray();
            AssertTimeline(editors.Length > 0 && editors.All(control => !string.IsNullOrWhiteSpace(control.AccessibleName)),
                "Symbol filter editors were missing controls or accessible names.");
        }
        AssertTimeline(events.Count == 0, "Resizing the symbol filter inspector emitted model edits.");

        begin.Invoke(glowStrength, null);
        step.Invoke(glowStrength, [1, null]);
        panel.Dispose();
        AssertTimeline(selected.SequenceEqual(cancelInitial)
            && events.Count(item => item == "cancel") == 1 && !events.Contains("complete"),
            "Disposing the symbol filter panel did not cancel an active transaction.");
        Console.WriteLine("symbol_filters_panel=ok");
        RunSymbolFiltersInspectorUndoRegression();
        RunSymbolFiltersInspectorUndoRegression(quality: true);
        RunSymbolColorInspectorCompositionRegression();
        RunSymbolBlendInspectorRegression();
    }

    private static void RunSymbolColorInspectorCompositionRegression()
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000), Size = new Size(1280, 800)
        };
        ConfigureExperimental3DForRegression(form, enabled: false);
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var inspector = (DrawingObjectInstancePanel)RequireField(typeof(MainForm), "_drawingObjectInstancePanel").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var select = RequireMethod(typeof(MainForm), "SetSceneInstanceSelection",
            [typeof(DrawingObjectInstanceDefinition), typeof(bool)]);
        var flush = RequireMethod(typeof(MainForm), "FlushInstanceAppearancePreview");
        var rebuild = RequireMethod(typeof(MainForm), "RebuildSceneComposition", [typeof(bool), typeof(bool)]);
        var stop = RequireMethod(typeof(ModernNumericUpDown), "EndStepperInteraction", [typeof(bool)]);
        var source = project.AddDrawingObject("Color preview regression");
        source.Scene.AddObject(0, PointF.Empty, new SizeF(64, 64), 0, 0, Color.Teal, 0, ShapeKind.Rectangle);
        var scene = project.Scenes[0];
        scene.DrawingScene.AddObject(0, new PointF(80, 0), new SizeF(32, 32), 0, 0, Color.Navy, 0, ShapeKind.Rectangle);
        var layerId = scene.Layers[0].Id;
        AssertTimeline(project.TryAddSceneInstance(scene.Id, source.Id, PointF.Empty, 0, layerId, out var created)
            && created is not null, "Could not create the color preview instance.");
        var id = created!.Id;
        var initial = SymbolFlashColorTransform.FromTint(Color.OrangeRed.ToArgb(), 0.2f);
        created.SetStateAtFrame(0, created.EvaluateState(0) with { Filters = new SymbolFilters { ColorTransform = initial } });
        var track = scene.Timeline.FindTrackByTargetId(layerId)!;
        scene.Timeline.SetTrackDuration(track.Id, 12);
        form.Show();
        tabs.SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        timeline.RefreshTimeline();
        var tint = inspector.Controls.OfType<ModernNumericUpDown>().Single(control =>
            control.AccessibleName == UiLocalization.T("Tint Strength"));
        DrawingObjectInstanceDefinition Instance() => scene.Instances.Single(instance => instance.Id == id);
        VectorScene ComposedScene() => stage.UnderlayScene ?? stage.Scene;
        int Group() => Enumerable.Range(0, ComposedScene().LayerCount).Single(layer =>
            ComposedScene().GetLayerSymbolFilters(layer).ColorTransform.Enabled);
        byte[] CaptureArtwork()
        {
            using var bitmap = stage.PrepareWorkspaceBaseBitmap().Bitmap;
            using var image = new MemoryStream();
            bitmap.Save(image, System.Drawing.Imaging.ImageFormat.Png);
            return image.ToArray();
        }

        foreach (var autoKey in new[] { false, true })
        {
            timeline.AutoKeyframeEnabled = autoKey;
            timeline.SelectSingleFrame(track.Id, 4);
            select.Invoke(form, [Instance(), false]);
            RequireMethod(typeof(MainForm), "UpdateInspector").Invoke(form, [true]);
            RequireMethod(typeof(ModernNumericUpDown), "BeginStepperInteraction").Invoke(tint, null);
            var composition = ComposedScene();
            var geometry = composition.GeometryRevision;
            var before = CaptureArtwork();
            tint.Value = 55;
            flush.Invoke(form, null);
            AssertTimeline(autoKey || ReferenceEquals(ComposedScene(), composition) && composition.GeometryRevision == geometry,
                "Editing an existing tint rebuilt the composition of a held exposure.");

            composition = ComposedScene();
            geometry = composition.GeometryRevision;
            tint.Value = 75;
            flush.Invoke(form, null);
            var expected = SymbolFlashColorTransform.FromTint(Color.OrangeRed.ToArgb(), 0.75f);
            AssertTimeline(ReferenceEquals(ComposedScene(), composition) && composition.GeometryRevision == geometry
                && composition.GetLayerSymbolFilters(Group()).ColorTransform == expected,
                "Continuous tint preview did not update its composed group in place.");
            stop.Invoke(tint, [false]);
            AssertTimeline(Instance().EvaluateState(4).Filters.ColorTransform == expected
                && Instance().EvaluateState(0).Filters.ColorTransform == (autoKey ? initial : expected)
                && scene.Timeline.EvaluateExposure(track.Id, 4).IsKeyframe == autoKey,
                "Committing a tint gesture changed held exposure or Auto Key behavior.");
            var after = CaptureArtwork();
            rebuild.Invoke(form, [false, false]);
            AssertTimeline(!before.SequenceEqual(after) && after.SequenceEqual(CaptureArtwork()),
                "The incrementally tinted artwork did not match a full rebuild.");
            AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true
                && Instance().EvaluateState(4).Filters.ColorTransform == initial
                && ComposedScene().GetLayerSymbolFilters(Group()).ColorTransform == initial,
                "Undo did not restore the tint model and rendered group in one step.");
        }
        Console.WriteLine("symbol_color_inspector_composition=ok");
    }

    private static void RunSymbolBlendInspectorRegression()
    {
        using (var panel = new DrawingObjectInstancePanel())
        {
            var blend = (ComboBox)RequireField(typeof(DrawingObjectInstancePanel), "_blendMode").GetValue(panel)!;
            var state = new DrawingObjectInstanceDefinition().EvaluateState(0) with { BlendMode = LayerBlendMode.Multiply };
            var changes = new List<LayerBlendMode>();
            panel.BlendModeChanged += (_, change) => changes.Add(change.BlendMode);
            void Bind(bool mixed = false) => panel.SetInstance(state, 12, false, PointF.Empty, false, blendModeMixed: mixed);
            Bind();
            AssertTimeline(blend.SelectedIndex == Array.FindIndex(LayerBlendModePanel.BlendModes, item => item.Mode == LayerBlendMode.Multiply)
                && changes.Count == 0, "Binding a symbol blend mode changed the model or selected the wrong mode.");
            Bind(mixed: true);
            AssertTimeline(blend.SelectedItem is string mixedText && mixedText == UiLocalization.T("Mixed") && changes.Count == 0
                && blend.AccessibleDescription == UiLocalization.T("Mixed"),
                "Mixed symbol blend binding selected a concrete mode or emitted an edit.");
            blend.SelectedIndex = Array.FindIndex(LayerBlendModePanel.BlendModes, item => item.Mode == LayerBlendMode.Screen);
            AssertTimeline(changes.SequenceEqual([LayerBlendMode.Screen]),
                "The symbol blend ComboBox did not map its selected item to Screen.");
            panel.Enabled = false;
            Bind();
            AssertTimeline(!blend.Enabled && changes.Count == 1,
                "A disabled symbol inspector left its blend editor enabled or emitted an edit during refresh.");
            panel.Enabled = true;
            Bind(mixed: true);
            AssertTimeline(blend.Enabled && blend.SelectedItem is string mixedLabel && mixedLabel == UiLocalization.T("Mixed") && changes.Count == 1,
                "Re-enabling and refreshing the symbol blend inspector changed the selection model.");
        }

        using var form = new MainForm
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000), Size = new Size(1280, 800)
        };
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var inspector = (DrawingObjectInstancePanel)RequireField(typeof(MainForm), "_drawingObjectInstancePanel").GetValue(form)!;
        var combo = (ComboBox)RequireField(typeof(DrawingObjectInstancePanel), "_blendMode").GetValue(inspector)!;
        var undoStack = RequireField(typeof(MainForm), "_sceneTimelineUndoStack").GetValue(form)!;
        var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");
        var select = RequireMethod(typeof(MainForm), "SetSceneInstanceSelection",
            [typeof(DrawingObjectInstanceDefinition), typeof(bool)]);
        var updateInspector = RequireMethod(typeof(MainForm), "UpdateInspector");
        var originalAutoKey = timeline.AutoKeyframeEnabled;
        try
        {
            var source = project.AddDrawingObject("Blend inspector regression");
            source.Scene.AddObject(0, PointF.Empty, new SizeF(32, 32), 0, 0, Color.Teal, 0, ShapeKind.Rectangle);
            var scene = project.Scenes[0];
            var layerId = scene.Layers[0].Id;
            AssertTimeline(project.TryAddSceneInstance(scene.Id, source.Id, PointF.Empty, 0, layerId, out var created)
                && created is not null, "Blend inspector regression could not create a symbol instance.");
            var instanceId = created!.Id;
            var originalState = created.EvaluateState(0) with
            {
                Alpha = 0.65f, TintArgb = Color.CornflowerBlue.ToArgb(),
                Filters = new SymbolFilters { Glow = SymbolGlowFilter.Default }
            };
            created.SetStateAtFrame(0, originalState);
            var trackId = scene.Timeline.FindTrackByTargetId(layerId)?.Id
                ?? throw new InvalidOperationException("Blend inspector regression lost its timeline track.");
            scene.Timeline.SetTrackDuration(trackId, 12);
            form.Show();
            tabs.SelectedView = WorkspaceView.SceneEditor;
            Application.DoEvents();
            timeline.RefreshTimeline();
            DrawingObjectInstanceDefinition Instance() => scene.Instances.Single(item => item.Id == instanceId);
            int UndoCount() => (int)RequireProperty(undoStack.GetType(), "Count",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).GetValue(undoStack)!;
            void SelectAtHeldFrame()
            {
                timeline.SelectSingleFrame(trackId, 4);
                select.Invoke(form, [Instance(), false]);
                updateInspector.Invoke(form, [true]);
            }
            void Choose(LayerBlendMode mode) => combo.SelectedIndex = Array.FindIndex(
                LayerBlendModePanel.BlendModes, item => item.Mode == mode);
            var refreshEvents = 0;
            inspector.BlendModeChanged += (_, _) => refreshEvents++;
            foreach (var autoKey in new[] { false, true })
            foreach (var mode in new[] { LayerBlendMode.Multiply, LayerBlendMode.Screen })
            {
                timeline.AutoKeyframeEnabled = autoKey;
                var beforeRefresh = refreshEvents;
                SelectAtHeldFrame();
                AssertTimeline(ReferenceEquals(timeline.Context, scene) && combo.Enabled
                    && combo.SelectedIndex == 0 && refreshEvents == beforeRefresh,
                    "Refreshing the selected symbol blend editor emitted an edit or lost its held state.");
                var beforeEdit = UndoCount();
                Choose(mode);
                var expected = originalState with { BlendMode = mode };
                AssertTimeline(Instance().EvaluateState(4) == expected
                    && Instance().EvaluateState(0) == (autoKey ? originalState : expected)
                    && scene.Timeline.EvaluateExposure(trackId, 4).IsKeyframe == autoKey
                    && UndoCount() == beforeEdit + 1 && refreshEvents == beforeRefresh + 1,
                    $"Symbol blend {mode} edited the wrong exposure or did not create one undo entry (Auto Key={autoKey}).");
                AssertTimeline(undo.Invoke(form, null) is true && UndoCount() == beforeEdit
                    && Instance().EvaluateState(0) == originalState && Instance().EvaluateState(4) == originalState
                    && !scene.Timeline.EvaluateExposure(trackId, 4).IsKeyframe,
                    $"One Undo failed to restore symbol blend {mode} and its held exposure (Auto Key={autoKey}).");
            }

            AssertTimeline(project.TryAddSceneInstance(scene.Id, source.Id, new PointF(48, 0), 0, layerId, out var second)
                && second is not null, "Blend inspector regression could not create its second instance.");
            var secondId = second!.Id;
            var secondState = second.EvaluateState(0) with { BlendMode = LayerBlendMode.Screen, Alpha = 0.4f };
            second.SetStateAtFrame(0, secondState);
            DrawingObjectInstanceDefinition Second() => scene.Instances.Single(item => item.Id == secondId);
            timeline.AutoKeyframeEnabled = false;
            timeline.RefreshTimeline();
            SelectAtHeldFrame();
            select.Invoke(form, [Second(), true]);
            var beforeMixedRefresh = refreshEvents;
            updateInspector.Invoke(form, [true]);
            AssertTimeline(combo.SelectedItem is string mixed && mixed == UiLocalization.T("Mixed")
                && refreshEvents == beforeMixedRefresh,
                "A mixed multi-instance blend selection emitted an edit or displayed one concrete mode.");
            var beforeMultiEdit = UndoCount();
            Choose(LayerBlendMode.Multiply);
            AssertTimeline(Instance().EvaluateState(0) == originalState with { BlendMode = LayerBlendMode.Multiply }
                && Second().EvaluateState(0) == secondState with { BlendMode = LayerBlendMode.Multiply }
                && UndoCount() == beforeMultiEdit + 1 && refreshEvents == beforeMixedRefresh + 1
                && !scene.Timeline.EvaluateExposure(trackId, 4).IsKeyframe,
                "A multi-instance blend edit failed to preserve unrelated values or created multiple undo entries.");
            AssertTimeline(undo.Invoke(form, null) is true && UndoCount() == beforeMultiEdit
                && Instance().EvaluateState(0) == originalState && Second().EvaluateState(0) == secondState,
                "One Undo failed to restore both instances after a mixed blend edit.");
            Console.WriteLine("symbol_blend_inspector_held_autokey_mixed_undo=ok");
        }
        finally
        {
            timeline.AutoKeyframeEnabled = originalAutoKey;
        }
    }

    private static void RunSymbolFiltersInspectorUndoRegression(bool quality = false)
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000), Size = new Size(1280, 800)
        };
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var inspector = (DrawingObjectInstancePanel)RequireField(typeof(MainForm), "_drawingObjectInstancePanel").GetValue(form)!;
        var undoStack = RequireField(typeof(MainForm), "_sceneTimelineUndoStack").GetValue(form)!;
        var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");
        var select = RequireMethod(typeof(MainForm), "SetSceneInstanceSelection",
            [typeof(DrawingObjectInstanceDefinition), typeof(bool)]);
        var updateInspector = RequireMethod(typeof(MainForm), "UpdateInspector");
        var begin = RequireMethod(typeof(ModernNumericUpDown), "BeginStepperInteraction");
        var step = RequireMethod(typeof(ModernNumericUpDown), "StepValue", [typeof(int), typeof(decimal?)]);
        var end = RequireMethod(typeof(ModernNumericUpDown), "EndStepperInteraction", [typeof(bool)]);
        var originalAutoKey = timeline.AutoKeyframeEnabled;
        try
        {
            var source = project.AddDrawingObject("Filter inspector regression");
            source.Scene.AddObject(0, PointF.Empty, new SizeF(32, 32), 0, 0, Color.Teal, 0, ShapeKind.Rectangle);
            var scene = project.Scenes[0];
            var layerId = scene.Layers[0].Id;
            AssertTimeline(project.TryAddSceneInstance(scene.Id, source.Id, PointF.Empty, 0, layerId, out var created)
                && created is not null, "Filter inspector undo regression could not create a symbol instance.");
            var instanceId = created!.Id;
            var originalState = created.EvaluateState(0) with
            {
                Filters = new SymbolFilters { Glow = SymbolGlowFilter.Default }
            };
            created.SetStateAtFrame(0, originalState);
            var trackId = scene.Timeline.FindTrackByTargetId(layerId)?.Id
                ?? throw new InvalidOperationException("Filter inspector undo regression lost its timeline track.");
            scene.Timeline.SetTrackDuration(trackId, 12);
            form.Show();
            tabs.SelectedView = WorkspaceView.SceneEditor;
            Application.DoEvents();
            timeline.RefreshTimeline();
            var strength = inspector.FiltersPanel.Controls.OfType<ModernNumericUpDown>().Single(control =>
                control.AccessibleName == UiLocalization.T(quality ? "Glow quality" : "Glow intensity"));
            DrawingObjectInstanceDefinition Instance() => scene.Instances.Single(item => item.Id == instanceId);
            int UndoCount() => (int)RequireProperty(undoStack.GetType(), "Count",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).GetValue(undoStack)!;
            void SelectAtHeldFrame()
            {
                timeline.SelectSingleFrame(trackId, 4);
                select.Invoke(form, [Instance(), false]);
                updateInspector.Invoke(form, [true]);
            }
            void EditTwice(ModernNumericUpDown editor, bool canceled)
            {
                begin.Invoke(editor, null);
                step.Invoke(editor, [1, null]);
                step.Invoke(editor, [1, null]);
                end.Invoke(editor, [canceled]);
            }

            timeline.AutoKeyframeEnabled = false;
            SelectAtHeldFrame();
            AssertTimeline(ReferenceEquals(timeline.Context, scene) && strength.Enabled,
                "Filter inspector undo regression did not bind the selected scene symbol.");
            var initialUndoCount = UndoCount();
            EditTwice(strength, canceled: false);
            var expected = originalState with
            {
                Filters = originalState.Filters with { Glow = quality
                    ? originalState.Filters.Glow with { Quality = 5 }
                    : originalState.Filters.Glow with { Strength = 1.2f, StrengthSpread = true } }
            };
            AssertTimeline(Instance().EvaluateState(0) == expected && Instance().EvaluateState(4) == expected
                && !scene.Timeline.EvaluateExposure(trackId, 4).IsKeyframe && UndoCount() == initialUndoCount + 1,
                "Two continuous filter edits failed to modify the held source Cel with exactly one undo entry.");
            AssertTimeline(undo.Invoke(form, null) is true && UndoCount() == initialUndoCount
                && Instance().EvaluateState(0) == originalState && Instance().EvaluateState(4) == originalState,
                "One Undo failed to restore the filter inspector gesture across the held exposure.");

            SelectAtHeldFrame();
            EditTwice(strength, canceled: true);
            AssertTimeline(UndoCount() == initialUndoCount && Instance().EvaluateState(0) == originalState
                && Instance().EvaluateState(4) == originalState,
                "Canceling the held-exposure filter edit changed the model or added an undo entry.");

            if (!quality)
            {
                SelectAtHeldFrame();
                var spread = inspector.FiltersPanel.Controls.OfType<ModernNumericUpDown>().Single(control =>
                    control.AccessibleName == UiLocalization.T("Glow spread"));
                EditTwice(spread, canceled: false);
                AssertTimeline(Instance().EvaluateState(4).Filters.Glow is { BlurX: 10, BlurY: 10, StrengthSpread: true }
                    && UndoCount() == initialUndoCount + 1, "Spread changes did not share one undo entry.");
                AssertTimeline(undo.Invoke(form, null) is true && UndoCount() == initialUndoCount
                    && Instance().EvaluateState(0) == originalState && Instance().EvaluateState(4) == originalState,
                    "Undo did not restore the original glow and its legacy intensity behavior.");
                Console.WriteLine("symbol_glow_spread_multi_cancel_held_undo=ok");
            }

            timeline.AutoKeyframeEnabled = true;
            SelectAtHeldFrame();
            EditTwice(strength, canceled: false);
            AssertTimeline(Instance().EvaluateState(0) == originalState && Instance().EvaluateState(4) == expected
                && scene.Timeline.EvaluateExposure(trackId, 4).IsKeyframe && UndoCount() == initialUndoCount + 1,
                "Auto Key filter editing did not isolate its new keyframe from the previous held exposure.");
            AssertTimeline(undo.Invoke(form, null) is true && UndoCount() == initialUndoCount
                && Instance().EvaluateState(4) == originalState && !scene.Timeline.EvaluateExposure(trackId, 4).IsKeyframe,
                "Undo did not remove the filter Auto Key and restore the original exposure.");

            SelectAtHeldFrame();
            EditTwice(strength, canceled: true);
            AssertTimeline(UndoCount() == initialUndoCount && Instance().EvaluateState(4) == originalState
                && !scene.Timeline.EvaluateExposure(trackId, 4).IsKeyframe,
                "Canceling an Auto Key filter gesture retained its provisional keyframe or an undo entry.");
            Console.WriteLine("symbol_filters_inspector_undo=ok");
            var restoreSize = (Button)RequireField(typeof(DrawingObjectInstancePanel), "_restoreSize").GetValue(inspector)!;
            foreach (var autoKey in new[] { false, true })
            foreach (var transform in new[]
            {
                originalState with { ScaleX = 2.5f, ScaleY = 0.4f, ScaleZ = 1.7f, RotationX = 15, RotationY = -20, RotationZ = 25, SkewX = 12, SkewY = -8 },
                originalState with { RotationX = 15 },
                originalState with { RotationY = -20 },
                originalState with { RotationZ = 25 },
                originalState with { SkewX = 12 },
                originalState with { SkewY = -8 }
            })
            {
                timeline.AutoKeyframeEnabled = autoKey;
                var resized = transform;
                Instance().SetStateAtFrame(0, resized);
                SelectAtHeldFrame();
                var beforeRestore = UndoCount();
                var scaleChanged = resized.ScaleX != 1 || resized.ScaleY != 1 || resized.ScaleZ != 1;
                AssertTimeline(restoreSize.Enabled == scaleChanged,
                    "Restore original size availability did not depend exclusively on scale.");
                if (!scaleChanged)
                {
                    restoreSize.PerformClick();
                    RequireMethod(typeof(MainForm), "RestoreSelectedDrawingObjectOriginalSize").Invoke(form, null);
                    AssertTimeline(Instance().EvaluateState(4) == resized && Instance().EvaluateState(0) == resized
                        && UndoCount() == beforeRestore && !scene.Timeline.EvaluateExposure(trackId, 4).IsKeyframe,
                        "A rotation/skew-only size reset changed the model, created a keyframe or added undo.");
                    continue;
                }
                restoreSize.PerformClick();
                var restored = resized with
                {
                    ScaleX = 1, ScaleY = 1, ScaleZ = 1
                };
                AssertTimeline(Instance().EvaluateState(4) == restored,
                    $"Restore original size click failed at a held frame (Auto Key={autoKey}).");
                AssertTimeline(Instance().EvaluateState(0) == (autoKey ? resized : restored),
                    "Restore original size changed the wrong exposure.");
                AssertTimeline(UndoCount() == beforeRestore + 1, "Restore original size did not create exactly one undo entry.");
                AssertTimeline(!restoreSize.Enabled, "Restored symbol still advertised a scale reset.");
                RequireMethod(typeof(MainForm), "RestoreSelectedDrawingObjectOriginalSize").Invoke(form, null);
                AssertTimeline(UndoCount() == beforeRestore + 1, "An unchanged size reset created an undo entry.");
                AssertTimeline(undo.Invoke(form, null) is true && Instance().EvaluateState(4) == resized
                    && !scene.Timeline.EvaluateExposure(trackId, 4).IsKeyframe,
                    "Undo failed to restore symbol scale and remove a provisional Auto Key.");
            }
            Console.WriteLine("symbol_original_size_button_held_autokey_undo=ok");

            Instance().SetStateAtFrame(0, originalState);
            scene.Timeline.InsertKeyframe(trackId, 8);
            Instance().SetStateAtFrame(8, originalState with { ScaleX = 3, ScaleY = 2 });
            AssertTimeline(scene.TryCreateTimelineTween(layerId, 0, 8, TimelineTweenKind.Classic, out var tweenError),
                $"Restore size tween setup failed: {tweenError}");
            timeline.AutoKeyframeEnabled = false;
            SelectAtHeldFrame();
            AssertTimeline(MainForm.CanRestoreDrawingObjectOriginalSize(Instance().EvaluateState(4))
                && restoreSize.Enabled, "Restore size was disabled at a materialized tween keyframe.");
            timeline.AutoKeyframeEnabled = true;
            AssertTimeline(restoreSize.Enabled, "Enabling Auto Key did not refresh restore size availability.");
            var tweenMiddle = Instance().EvaluateState(4);
            var beforeTweenRestore = UndoCount();
            restoreSize.PerformClick();
            AssertTimeline(Instance().EvaluateState(4) == tweenMiddle with { ScaleX = 1, ScaleY = 1, ScaleZ = 1 }
                && UndoCount() == beforeTweenRestore + 1, "Restore size failed to reset a tween frame using Auto Key.");
            AssertTimeline(undo.Invoke(form, null) is true && Instance().EvaluateState(4) == tweenMiddle,
                "Undo did not restore the original tween scale.");
            timeline.AutoKeyframeEnabled = false;
            AssertTimeline(restoreSize.Enabled, "Disabling Auto Key disabled restore size at a materialized keyframe.");
            Console.WriteLine("symbol_original_size_tween_availability=ok");
        }
        finally
        {
            timeline.AutoKeyframeEnabled = originalAutoKey;
        }
    }
}
