using System.Diagnostics;
using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private const double MinecraftInteractiveBudget = 1000d / 30;

    static partial void RunMinecraftPerformanceRegressionCore(ref bool ran)
    {
        using var directory = new MinecraftPerformanceDirectory();
        var root = directory.Path;
        using (var texture = new Bitmap(16, 16))
        {
            using var graphics = Graphics.FromImage(texture);
            graphics.Clear(Color.DarkSlateBlue);
            texture.Save(Path.Combine(root, "stone.png"), ImageFormat.Png);
        }
        var failures = new List<Exception>();
        RunMinecraftPerformanceCase(failures, () => RunExplicitGpuRegression(() => RunMinecraftPackageCameraRegression(performance: true)));
        RunMinecraftPerformanceCase(failures, () => RunExplicitGpuRegression(() => RunMinecraftPackageCameraRegression(performance: true, tintBitmap: true)));
        RunMinecraftPerformanceCase(failures, () => RunExplicitGpuRegression(() =>
            RunMinecraftPackageCameraRegression(performance: true, importDirectory: root)));
        RunMinecraftPerformanceCase(failures, () => RunMinecraftCameraScrubRegression(root, performance: true));
        RunMinecraftPerformanceCase(failures, () => RunExplicitGpuRegression(() => RunMinecraftEditingPerformance(root, failures)));
        if (failures.Count > 0) throw new AggregateException("Minecraft performance regression failed.", failures);
        ran = true;
    }

    private static void RunMinecraftPerformanceCase(List<Exception> failures, Action check)
    {
        try { check(); }
        catch (Exception exception)
        {
            failures.Add(exception);
            Console.WriteLine($"minecraft_case_failed {exception.GetBaseException().Message}");
        }
    }

    private static void RunMinecraftEditingPerformance(string directory, List<Exception> failures)
    {
        var section = Path.Combine(directory, "editing-section.json");
        var blocks = from x in Enumerable.Range(0, 48)
            from y in Enumerable.Range(0, 32)
            from z in new[] { 0, 16 }
            select new { x, y, z, id = "test:stone" };
        File.WriteAllText(section, System.Text.Json.JsonSerializer.Serialize(new
        {
            bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 47, maxY = 31, maxZ = 31 },
            front = "maxZ", blocks
        }));
        var plan = MinecraftSectionImport.Prepare(section, directory, "", 16, false, default, editable: true);
        var project = new VectorProject();
        var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
        var sourceProject = new VectorProject();
        var (sourceScene, _) = MinecraftSectionImport.CreateScene(sourceProject, plan);
        var drawing = scene.DrawingScene;
        var editLayer = scene.AddLayer(project, "Copied terrain");
        var artworkLayer = scene.AddLayer(project, "Artwork");
        var artworkIndex = scene.Layers.ToList().FindIndex(layer => layer.Id == artworkLayer.Id);
        if (artworkIndex != 0)
            Require(project.TryMoveSceneLayer(scene.Id, artworkLayer.Id, 0), "Could not put foreground artwork above the terrain.");
        var models = new List<(string Group, string First, string Second)>();
        foreach (var name in new[] { "Terrain edits", "Artwork edits" })
        {
            var group = scene.Timeline.CreateTabGroup(name);
            string first = "", second = "";
            for (var index = 0; index < 18; index++)
            {
                var layer = scene.AddLayer(project, $"{name} {index + 1}");
                Require(scene.Timeline.SetTrackTabGroup(scene.Timeline.FindTrackByTargetId(layer.Id)!.Id, group),
                    "Could not populate the timeline group fixture.");
                if (index == 0) first = layer.Id;
                if (index == 1) second = layer.Id;
            }
            models.Add((group, first, second));
        }
        var shot = scene.AddShot("Performance camera", 24);
        scene.UpdateShotAtFrame(shot.Id, 0, SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic,
            OrthographicSize = VectorUnits.FromPixels(390)
        });
        foreach (var track in scene.Timeline.Tracks.ToArray()) scene.Timeline.SetTrackDuration(track.Id, 24);
        project.TrySetPlaybackSettings(30, false, 0, 23);

        using var form = new MainForm
        {
            ClientSize = new Size(1600, 900), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = Point.Empty
        };
        ConfigureExperimental3DForRegression(form, enabled: false);
        form.Show();
        var formType = typeof(MainForm);
        ((System.Windows.Forms.Timer)RequireField(formType, "_timer").GetValue(form)!).Stop();
        var tabs = (WorkspaceTabs)RequireField(formType, "_workspaceTabs").GetValue(form)!;
        var stage = (StageControl)RequireField(formType, "_stage").GetValue(form)!;
        var timeline = (TimelineStrip)RequireField(formType, "_timeline").GetValue(form)!;
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var inspector = (DrawingObjectInstancePanel)RequireField(formType, "_drawingObjectInstancePanel").GetValue(form)!;
        var rebuild = RequireMethod(formType, "RebuildSceneComposition", [typeof(bool), typeof(bool)]);
        var selectLayerMode = RequireMethod(formType, "ChangeBlockSceneEditingMode");
        var paste = RequireMethod(formType, "PasteCopiedObjectsWithOffset");
        var select = RequireMethod(formType, "SetSelection", [typeof(IEnumerable<int>), typeof(bool), typeof(bool), typeof(bool)]);
        var mouseDown = RequireMethod(formType, "StageMouseDown");
        var mouseMove = RequireMethod(formType, "StageMouseMove");
        var mouseUp = RequireMethod(formType, "StageMouseUp");
        var activate = RequireMethod(formType, "ActivateTool", [typeof(ToolMode)]);

        void Open(VectorProject document, SceneDefinition target)
        {
            RequireMethod(formType, "LoadProjectDocument").Invoke(form, [document, ""]);
            tabs.SelectedView = WorkspaceView.SceneEditor;
            RequireMethod(formType, "SelectScenePreservingHistory", [typeof(int)])
                .Invoke(form, [document.Scenes.ToList().IndexOf(target)]);
            timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
            timeline.CurrentFrame = 0;
            timeline.AutoKeyframeEnabled = false;
            stage.Fit();
            Application.DoEvents();
            PaintStage(stage);
            Require(ReferenceEquals(stage.Scene, target.DrawingScene) && stage.LastStats.DrawnObjects > 1_000,
                "The fixture did not present its Minecraft terrain in the editable viewport.");
        }

        void Measure(string name, Action<int> action, int count = 24,
            double p95 = MinecraftInteractiveBudget, double maximum = 100, bool forceStagePaint = true)
        {
            var samples = new double[count];
            var tileBuilds = renderer.BlockTileCacheBuilds;
            var tileReuses = renderer.BlockTileCompositionReuses;
            var tileUploads = renderer.BlockTileBitmapUploads;
            var beforePaint = stage.RenderedFrameCount;
            var direct2D = 0;
            var minimumDrawn = int.MaxValue;
            for (var index = 0; index < count; index++)
            {
                var started = Stopwatch.GetTimestamp();
                var collections = GC.CollectionCount(0);
                action(index);
                var actionCompletedAt = Stopwatch.GetTimestamp();
                if (forceStagePaint) PaintStage(stage);
                else stage.Update();
                timeline.Update();
                samples[index] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (index == 0 && (name.StartsWith("reorder_", StringComparison.Ordinal) || name == "move_instance"
                    || name.StartsWith("set_color_mode_", StringComparison.Ordinal)))
                    Console.WriteLine(FormattableString.Invariant(
                        $"minecraft_edit_first case={name} action_ms={Stopwatch.GetElapsedTime(started, actionCompletedAt).TotalMilliseconds:0.###} paint_ms={Stopwatch.GetElapsedTime(actionCompletedAt).TotalMilliseconds:0.###} stage_render_ms={stage.LastFrameRenderMilliseconds:0.###} commands_ms={stage.LastDirect2DCommandMilliseconds:0.###} present_ms={stage.LastDirect2DPresentMilliseconds:0.###} end_draw_ms={renderer.DiagnosticEndDrawMilliseconds:0.###} cache_ms={stage.LastDirect2DCacheMaintenanceMilliseconds:0.###} gc={GC.CollectionCount(0) - collections}"));
                if (stage.LastFrameUsedDirect2D) direct2D++;
                minimumDrawn = Math.Min(minimumDrawn, stage.LastStats.DrawnObjects);
            }
            Require(minimumDrawn > 1_000, $"{name} did not measure the populated stage.");
            Console.WriteLine($"minecraft_edit case={name} viewport={stage.Width}x{stage.Height} min_drawn={minimumDrawn} direct2d={direct2D}/{count} gpu={stage.GpuAccelerationActive} stage_paints={stage.RenderedFrameCount - beforePaint} tile_builds={renderer.BlockTileCacheBuilds - tileBuilds} tile_uploads={renderer.BlockTileBitmapUploads - tileUploads} composition_reuses={renderer.BlockTileCompositionReuses - tileReuses}");
            ReportMinecraftBudget(name, samples, p95, maximum);
        }

        Open(project, scene);
        RunMinecraftPerformanceCase(failures, () => VerifyMinecraftStageSeams(scene, stage));
        RunMinecraftPerformanceCase(failures, () => VerifyMinecraftExport(scene, project.CreateRestartSnapshot(),
            project.ImageAssets.ToDictionary(asset => asset.Id, asset => (string?)asset.SourcePath),
            directory, "base", camera: null, checkSeams: true));
        RunMinecraftPerformanceCase(failures, () => VerifyMinecraftArtworkPlayback(form, stage, timeline, "base"));
        RunMinecraftPerformanceCase(failures, () => VerifyMinecraftCameraGizmoDrag(form, scene, shot, stage, timeline, "base"));
        Open(sourceProject, sourceScene);
        selectLayerMode.Invoke(form, [true]);
        Require(RequireMethod(formType, "IsBlockSceneLayerEditing").Invoke(form, null) is true,
            "The source scene never entered layer editing mode.");
        var sourceDrawing = sourceScene.DrawingScene;
        var copied = sourceDrawing.GetActiveObjectIndices(0).ToArray().Where(i => sourceDrawing.X[i] < 0).Take(384).ToArray();
        Require(copied.Length == 384, "The source scene did not contain enough block faces to copy.");
        select.Invoke(form, [copied, false, false, false]);
        Require(RequireMethod(formType, "CopySelectedObjects").Invoke(form, null) is true,
            "Copying block artwork from the source document failed.");
        var clipboard = (System.Collections.ICollection)RequireField(formType, "_clipboardObjects").GetValue(form)!;
        var copiedCount = clipboard.Count;
        Require(copiedCount >= copied.Length, "The clipboard omitted selected block artwork.");

        Open(project, scene);
        selectLayerMode.Invoke(form, [true]);
        Require(timeline.SelectSingleLayerTarget(editLayer.Id), "Could not select the destination art layer.");
        var objectCount = drawing.ObjectCount;
        Measure("cross_document_paste", _ => Require(paste.Invoke(form, [PointF.Empty, true]) is true,
            "The destination document rejected the copied blocks."), count: 1, p95: 250, maximum: 250);
        Require(drawing.ObjectCount == objectCount + copiedCount,
            $"The paste added {drawing.ObjectCount - objectCount} of {copiedCount} copied block faces.");
        Require(RequireMethod(formType, "CopySelectedObjects").Invoke(form, null) is true,
            "The pasted terrain could not be copied in the destination document.");
        var duplicateCount = clipboard.Count;
        var assetCount = project.ImageAssets.Count;
        var beforeDuplicate = drawing.ObjectCount;
        Measure("duplicate_terrain", _ => Require(paste.Invoke(form, [new PointF(300, 450), true]) is true,
            "The pasted terrain could not be duplicated."), count: 1, p95: 250, maximum: 250);
        Require(drawing.ObjectCount == beforeDuplicate + duplicateCount && project.ImageAssets.Count == assetCount,
            "The duplicate changed the number of shared bitmap resources or lost artwork.");
        Require(timeline.SelectSingleLayerTarget(artworkLayer.Id), "Could not select the artwork layer.");
        var import = RequireMethod(formType, "ImportImageAssetFromPath", [typeof(string), typeof(bool)]);
        var place = RequireMethod(formType, "PlaceImageAsset");
        foreach (var complex in new[] { false, true })
        {
            var path = WriteMinecraftPerformanceImage(directory, complex);
            var before = drawing.ObjectCount;
            Measure(complex ? "place_complex_bitmap" : "place_simple_bitmap", _ =>
            {
                var asset = (ImageAssetDefinition?)import.Invoke(form, [path, false]);
                Require(asset is not null && place.Invoke(form, [asset.Id, new PointF(300, -900)]) is true,
                    "Could not import and place the fixture bitmap.");
            }, count: 1, p95: 500, maximum: 500);
            Require(drawing.ObjectCount == before + 1, "Bitmap placement failed to add an object.");
        }

        var symbol = project.AddDrawingObject("Editable bitmap symbol");
        var lastBitmap = drawing.ObjectCount - 1;
        Require(drawing.TryGetBitmapObjectData(lastBitmap, out var bitmapData), "The complex bitmap is missing.");
        symbol.Scene.AddBitmapObject(0, PointF.Empty, bitmapData);
        Require(project.TryAddSceneInstance(scene.Id, symbol.Id, new PointF(-1000, 600), 0, artworkLayer.Id, out var item),
            "Could not place the editable bitmap symbol.");
        var instance = item!;
        rebuild.Invoke(form, [false, false]);
        RunMinecraftPerformanceCase(failures, () => VerifyMinecraftArtworkPlayback(form, stage, timeline, "mixed"));
        RunMinecraftPerformanceCase(failures, () => VerifyMinecraftCameraGizmoDrag(form, scene, shot, stage, timeline, "mixed"));
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        timeline.SelectSingleLayerTarget(artworkLayer.Id);
        timeline.CurrentFrame = 0;
        selectLayerMode.Invoke(form, [true]);
        rebuild.Invoke(form, [false, false]);

        var timelineWheel = RequireMethod(typeof(TimelineStrip), "OnMouseWheel");
        var firstTrack = RequireField(typeof(TimelineStrip), "_firstVisibleTrack");
        foreach (var group in models.Prepend((Group: AnimationTimeline.AllTabGroupId, First: scene.Layers[0].Id, Second: scene.Layers[1].Id)))
        {
            var name = group.Group == AnimationTimeline.AllTabGroupId ? "all" : $"group_{models.FindIndex(entry => entry.Group == group.Group) + 1}";
            timeline.SetActiveTabGroup(group.Group);
            timeline.SelectSingleLayerTarget(group.First);
            var offsets = new HashSet<int>();
            Measure($"scroll_{name}", index =>
            {
                timelineWheel.Invoke(timeline, [new MouseEventArgs(MouseButtons.None, 0, 100, timeline.Height / 2, index % 2 == 0 ? -120 : 120)]);
                offsets.Add((int)firstTrack.GetValue(timeline)!);
            }, forceStagePaint: false);
            Require(offsets.Count > 1, "The group fixture did not actually scroll up and down.");
            if (group.Group == AnimationTimeline.AllTabGroupId) continue;
            RunMinecraftPerformanceCase(failures, () => Measure($"reorder_{name}", index =>
                DragMinecraftTimelineLayer(scene, timeline, group.First, group.Second), count: 8));
        }
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        RunMinecraftPerformanceCase(failures, () =>
            VerifyMinecraftArtworkScrub(scene, stage, timeline, renderer, checkBlankCel: false, performance: true));
        timeline.CurrentFrame = 0;
        RunMinecraftPerformanceCase(failures, () => Measure("reorder_all", index =>
            DragMinecraftTimelineLayer(scene, timeline, artworkLayer.Id, editLayer.Id)));
        timeline.SelectSingleLayerTarget(artworkLayer.Id);

        RequireMethod(formType, "SetSceneInstanceSelection", [typeof(DrawingObjectInstanceDefinition), typeof(bool)])
            .Invoke(form, [instance, false]);
        var transform = RequireMethod(formType, "ApplyInspectorInstanceTransform");
        var position = instance.EvaluateState(0).Position;
        var fields = inspector.Controls.Cast<Control>().Count(field => field.IsHandleCreated);
        Console.WriteLine($"minecraft_inspector_before_move native_fields={fields}/{inspector.Controls.Count} visible={inspector.Visible} width={inspector.Width}");
        Measure("move_instance", index =>
        {
            var before = instance.EvaluateState(0).Position;
            transform.Invoke(form, [position, index % 2 == 0 ? 24f : -24f, 0f, 1f, 1f, 0f]);
            Require(instance.EvaluateState(0).Position != before, "The instance position did not change.");
        });
        var zoom = stage.Zoom;
        Measure("zoom", index => stage.ZoomAt(new Point(stage.Width / 2, stage.Height / 2), index % 2 == 0 ? 1.03f : 1 / 1.03f));
        Require(Math.Abs(stage.Zoom - zoom) < .001f, "Inverse zoom steps did not restore the view.");

        var colorModes = (ComboBox)RequireField(typeof(DrawingObjectInstancePanel), "_colorEffect").GetValue(inspector)!;
        var beginAppearance = RequireMethod(formType, "BeginInstanceAppearanceEdit");
        var completeAppearance = RequireMethod(formType, "CompleteInstanceAppearanceEdit");
        var flush = RequireMethod(formType, "FlushInstanceAppearancePreview");
        foreach (var (index, mode, label) in new[]
        {
            (1, SymbolColorEffectMode.Brightness, "Brightness"), (2, SymbolColorEffectMode.Tint, "Tint Strength"),
            (3, SymbolColorEffectMode.Alpha, "Effect Alpha"), (4, SymbolColorEffectMode.Advanced, "Red Offset")
        })
        {
            RunMinecraftPerformanceCase(failures, () =>
            {
                Measure($"set_color_mode_{mode}", _ => colorModes.SelectedIndex = index, count: 1, p95: 50);
                Require(instance.EvaluateState(0).Filters.ColorTransform.EffectMode == mode,
                    $"The inspector did not activate {mode} on the selected instance.");
                var input = inspector.Controls.OfType<ModernNumericUpDown>().Single(control => control.AccessibleName == UiLocalization.T(label));
                beginAppearance.Invoke(form, null);
                try
                {
                    var underlay = stage.UnderlayScene!;
                    var revision = underlay.GeometryRevision;
                    var contentRebuilds = 0;
                    Measure($"color_{mode}", step =>
                    {
                        var before = instance.EvaluateState(0).Filters.ColorTransform;
                        input.Value = 23 + step;
                        flush.Invoke(form, null);
                        Require(instance.EvaluateState(0).Filters.ColorTransform != before, $"The {mode} edit did not change the color.");
                        if (!ReferenceEquals(stage.UnderlayScene, underlay) || underlay.GeometryRevision != revision) contentRebuilds++;
                        underlay = stage.UnderlayScene!;
                        revision = underlay.GeometryRevision;
                    });
                    Require(contentRebuilds == 0, $"{mode} rebuilt the Minecraft scene geometry {contentRebuilds} times.");
                }
                finally { completeAppearance.Invoke(form, null); }
            });
        }
        var applyBlend = RequireMethod(formType, "ApplySelectedLayerBlendMode");
        foreach (var mode in LayerBlendModePanel.BlendModes.Select(item => item.Mode).Where(mode => mode != LayerBlendMode.Normal))
        {
            Measure($"blend_{mode}", index =>
            {
                var expected = index % 2 == 0 ? mode : LayerBlendMode.Normal;
                applyBlend.Invoke(form, [expected]);
                Require(scene.FindLayer(artworkLayer.Id)?.BlendMode == expected, $"The scene layer did not apply {expected}.");
            }, count: 4, p95: 50);
        }

        activate.Invoke(form, [ToolMode.Brush]);
        var center = Point.Round(stage.WorldToScreen(0, 0));
        var beforeBrush = drawing.ObjectCount;
        MouseEventArgs Pointer(int delta) => new(MouseButtons.Left, 1, center.X + delta, center.Y + delta / 2, 0);
        RunMinecraftPerformanceCase(failures, () =>
        {
            mouseDown.Invoke(form, [stage, Pointer(0)]);
            try { Measure("brush", index => mouseMove.Invoke(form, [stage, Pointer((index + 1) * 4)])); }
            finally { mouseUp.Invoke(form, [stage, Pointer(96)]); }
            Require(drawing.ObjectCount > beforeBrush, "The brush fixture did not commit a stroke.");
        });

        var exportCamera = shot.Settings with { Parallax = new SceneShotParallaxSettings { Enabled = true } };
        // A contrasting marker keeps a camera translation observable over identical block textures.
        // Reordering puts the artwork next to the copied terrain, which can hide it behind the native terrain.
        if (scene.Layers[0].Id != artworkLayer.Id)
            Require(project.TryMoveSceneLayer(scene.Id, artworkLayer.Id, 0), "Could not bring the export artwork to the foreground.");
        var markerLayer = Array.IndexOf(drawing.LayerIds, artworkLayer.Id);
        drawing.AddObject(markerLayer, PointF.Empty, new SizeF(1_500, 700), 0, 0, Color.DarkOrange, 0, ShapeKind.Rectangle);
        scene.UpdateShotAtFrame(shot.Id, 0, exportCamera);
        Require(scene.InsertShotTimelineKeyframe(shot.Id, 7), "Could not add motion to the export camera.");
        scene.UpdateShotAtFrame(shot.Id, 7, exportCamera with { X = exportCamera.X + 2_500 });
        Require(scene.TryEvaluateShotSettings(shot.Id, 7, out var endCamera) && endCamera.X != exportCamera.X,
            "The export fixture did not animate the camera.");
        var exportSnapshot = project.CreateRestartSnapshot();
        var exportAssets = project.ImageAssets.ToDictionary(asset => asset.Id, asset => (string?)asset.SourcePath);
        RunMinecraftPerformanceCase(failures, () => VerifyMinecraftExport(scene, exportSnapshot, exportAssets,
            directory, "mixed_parallax", shot.Id, checkSeams: false));
        var encoder = AnimationExport.FindEncoder();
        if (encoder is not null)
            RunMinecraftPerformanceCase(failures, () => VerifyMinecraftExport(scene, exportSnapshot, exportAssets,
                directory, "mixed_parallax_mp4", shot.Id, checkSeams: false, encoder: encoder));
        else Console.WriteLine("minecraft_export case=mixed_parallax_mp4 skipped=ffmpeg_unavailable");

        var largeSection = Path.Combine(directory, "large-camera.json");
        File.WriteAllText(largeSection, System.Text.Json.JsonSerializer.Serialize(new
        {
            bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 159, maxY = 95, maxZ = 31 },
            front = "maxZ",
            blocks = from x in Enumerable.Range(0, 160) from y in Enumerable.Range(0, 96)
                     from z in new[] { 0, 16 } select new { x, y, z, id = "test:stone" }
        }));
        var largeProject = new VectorProject();
        var largePlan = MinecraftSectionImport.Prepare(largeSection, directory, "", 16, false, default, editable: true);
        var (large, _) = MinecraftSectionImport.CreateScene(largeProject, largePlan);
        var largeShot = large.AddShot("Large terrain camera", 24);
        large.UpdateShotAtFrame(largeShot.Id, 0, exportCamera);
        var front = large.AddLayer(largeProject, "Foreground");
        large.DrawingScene.AddObject(Array.IndexOf(large.DrawingScene.LayerIds, front.Id), PointF.Empty,
            new SizeF(800, 400), 0, 0, Color.Orange, 0, ShapeKind.Rectangle);
        Open(largeProject, large);
        timeline.SetActiveTabGroup(AnimationTimeline.ShotTabGroupId);
        Require(timeline.SelectSingleLayerTarget(largeShot.Id), "Could not select the large terrain camera.");
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
        Application.DoEvents();
        stage.Fit();
        PaintStage(stage);
        Require(stage.HasSelectedShotFrame && stage.Scene.ObjectCount >= LargeTerrainFaces + 1, "The large camera fixture lost terrain.");
        VerifyMinecraftCameraNavigation(stage, "large");
        VerifyLargeBitmapComposition(largeProject, large, largeShot, directory);
    }

    private static void DragMinecraftTimelineLayer(SceneDefinition scene, TimelineStrip timeline,
        string sourceId, string targetId)
    {
        var started = Stopwatch.GetTimestamp();
        timeline.SelectSingleLayerTarget(sourceId);
        var selectedAt = Stopwatch.GetTimestamp();
        var tracks = timeline.BoundTimeline.Tracks;
        var source = tracks.ToList().FindIndex(track => track.TargetId == sourceId);
        var target = tracks.ToList().FindIndex(track => track.TargetId == targetId);
        var oldIndex = scene.Layers.ToList().FindIndex(layer => layer.Id == sourceId);
        var oldTargetIndex = scene.Layers.ToList().FindIndex(layer => layer.Id == targetId);
        var after = oldIndex < oldTargetIndex;
        var strip = typeof(TimelineStrip);
        var layout = RequireMethod(strip, "CreateLayout", Type.EmptyTypes).Invoke(timeline, null)!;
        var rowTop = (int)layout.GetType().GetProperty("RowTop")!.GetValue(layout)!;
        var rowHeight = (int)RequireField(strip, "_rowHeight").GetValue(timeline)!;
        var firstTrack = (int)RequireField(strip, "_firstVisibleTrack").GetValue(timeline)!;
        var position = RequireMethod(strip, "VisibleTrackPosition");
        int Row(int track) => rowTop + ((int)position.Invoke(timeline, [track])! - firstTrack) * rowHeight;
        var destination = Row(target) + (after ? rowHeight - 1 : 0);
        Require(destination >= rowTop && destination < timeline.Height, "The layer reorder fixture target was off screen.");
        RequireMethod(strip, "BeginLayerDrag").Invoke(timeline, [source, Row(source) + rowHeight / 2, layout]);
        var pointer = new MouseEventArgs(MouseButtons.Left, 1, 150, destination, 0);
        try { RequireMethod(strip, "OnMouseMove").Invoke(timeline, [pointer]); }
        finally
        {
            var movedAt = Stopwatch.GetTimestamp();
            RequireMethod(strip, "OnMouseUp").Invoke(timeline, [pointer]);
            var committedAt = Stopwatch.GetTimestamp();
            if (Stopwatch.GetElapsedTime(started, committedAt).TotalMilliseconds > MinecraftInteractiveBudget)
                Console.WriteLine(FormattableString.Invariant(
                    $"minecraft_layer_drop select_ms={Stopwatch.GetElapsedTime(started, selectedAt).TotalMilliseconds:0.###} prepare_ms={Stopwatch.GetElapsedTime(selectedAt, movedAt).TotalMilliseconds:0.###} mouse_up_ms={Stopwatch.GetElapsedTime(movedAt, committedAt).TotalMilliseconds:0.###}"));
        }
        var sourceIndex = scene.Layers.ToList().FindIndex(layer => layer.Id == sourceId);
        var targetIndex = scene.Layers.ToList().FindIndex(layer => layer.Id == targetId);
        Require(sourceIndex != oldIndex && (sourceIndex > targetIndex) == after,
            "Dragging the layer did not change its order in the scene.");
    }

    private static void VerifyMinecraftStageSeams(SceneDefinition scene, StageControl stage)
    {
        Require(stage.GpuAccelerationActive, "The stage white-line check requires a hardware swap chain.");
        var view = stage.CaptureViewState();
        var grid = scene.BlockGrid!;
        var whitePixels = 0;
        var darkPixels = 0;
        var sampled = 0;
        try
        {
            foreach (var factor in new[] { .91f, 1.07f, 1.19f })
            {
                stage.RestoreViewState(view with { Zoom = view.Zoom * factor });
                var pixels = CaptureStageGpuPixels(stage);
                var halfWidth = grid.Columns * grid.CellSize * .35f;
                var halfHeight = grid.Rows * grid.CellSize * .35f;
                var from = Point.Ceiling(stage.WorldToScreen(-halfWidth, -halfHeight));
                var to = Point.Truncate(stage.WorldToScreen(halfWidth, halfHeight));
                Require(stage.ClientRectangle.Contains(from) && stage.ClientRectangle.Contains(to),
                    "The seam fixture's terrain interior fell outside the viewport.");
                for (var y = from.Y; y < to.Y; y++)
                for (var x = from.X; x < to.X; x++)
                {
                    var index = (y * stage.Width + x) * 4;
                    var blue = pixels[index];
                    var green = pixels[index + 1];
                    var red = pixels[index + 2];
                    if (red >= 240 && green >= 240 && blue >= 240) whitePixels++;
                    if (red < 160 && green < 160 && blue is > 70 and < 220) darkPixels++;
                    sampled++;
                }
            }
        }
        finally { stage.RestoreViewState(view); }
        Console.WriteLine($"minecraft_stage_seams samples={sampled} terrain_pixels={darkPixels} white_pixels={whitePixels} gpu={stage.GpuAccelerationActive}");
        Require(sampled > 100_000 && darkPixels >= sampled * .95 && whitePixels == 0,
            "The Direct2D terrain viewport contains white pixels or has lost its expected dark texture coverage.");
    }

    private static void VerifyMinecraftArtworkPlayback(MainForm form, StageControl stage, TimelineStrip timeline, string fixture)
    {
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        timeline.CurrentFrame = 0;
        var samples = new List<double>();
        var frames = new HashSet<int>();
        var lastPresented = 0L;
        void Presented(object? sender, EventArgs args)
        {
            if (!timeline.IsPlaying || stage.LastStats.DrawnObjects <= 1_000 || !frames.Add(stage.Frame)) return;
            var now = Stopwatch.GetTimestamp();
            if (lastPresented != 0) samples.Add(Stopwatch.GetElapsedTime(lastPresented, now).TotalMilliseconds);
            lastPresented = now;
        }

        stage.FrameRendered += Presented;
        var elapsed = Stopwatch.StartNew();
        try
        {
            RequireMethod(typeof(MainForm), "TogglePlayback").Invoke(form, null);
            Require(timeline.IsPlaying, "Playback did not start.");
            while (timeline.IsPlaying && elapsed.Elapsed < TimeSpan.FromSeconds(5))
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
            Console.WriteLine($"minecraft_playback case={fixture} presented={frames.Count}/24 end_frame={timeline.CurrentFrame} wall_ms={elapsed.ElapsedMilliseconds}");
            Require(!timeline.IsPlaying && timeline.CurrentFrame == 23 && frames.Count >= 18,
                $"{fixture} playback presented {frames.Count} of 24 frames, ending on {timeline.CurrentFrame}.");
        }
        finally
        {
            stage.FrameRendered -= Presented;
            RequireMethod(typeof(MainForm), "StopPlayback").Invoke(form, null);
        }
        ReportMinecraftBudget(fixture + "_artwork_playback_gap", samples, 2 * MinecraftInteractiveBudget, 130);
    }

    private static void VerifyMinecraftCameraNavigation(StageControl stage, string fixture)
    {
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var wheel = RequireMethod(typeof(StageControl), "OnMouseWheel");
        var down = RequireMethod(typeof(StageControl), "OnMouseDown");
        var move = RequireMethod(typeof(StageControl), "OnMouseMove");
        var up = RequireMethod(typeof(StageControl), "OnMouseUp");
        var view = stage.CaptureViewState();
        var center = new Point(stage.Width / 2, stage.Height / 2);
        MouseEventArgs Middle(int step) => new(MouseButtons.Middle, 1, center.X + step * 3, center.Y + step, 0);
        foreach (var operation in new[] { "wheel", "pan" })
        {
            var samples = new List<double>();
            var builds = renderer.BlockTileCacheBuilds;
            var uploads = renderer.BlockTileBitmapUploads;
            var draws = renderer.BlockTileCacheDraws;
            var minimumDrawn = int.MaxValue;
            var previous = view;
            var last = Stopwatch.GetTimestamp();
            void Presented(object? sender, EventArgs args)
            {
                var current = stage.CaptureViewState();
                if (current == previous) return;
                previous = current;
                var now = Stopwatch.GetTimestamp();
                samples.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
                minimumDrawn = Math.Min(minimumDrawn, stage.LastStats.DrawnObjects);
            }
            stage.FrameRendered += Presented;
            try
            {
                if (operation == "wheel")
                {
                    foreach (var delta in new[] { 120, -120 })
                    {
                        wheel.Invoke(stage, [new MouseEventArgs(MouseButtons.None, 0, center.X, center.Y, delta)]);
                        var timer = Stopwatch.StartNew();
                        while (stage.SmoothZoomActive && timer.Elapsed < TimeSpan.FromSeconds(3))
                        {
                            Application.DoEvents();
                            Thread.Sleep(1);
                        }
                        Require(!stage.SmoothZoomActive, "Camera wheel zoom never settled.");
                    }
                }
                else
                {
                    down.Invoke(stage, [Middle(0)]);
                    try
                    {
                        for (var step = 1; step <= 24; step++)
                        {
                            var frames = stage.RenderedFrameCount;
                            move.Invoke(stage, [Middle(step)]);
                            if (frames == stage.RenderedFrameCount) PaintStage(stage);
                        }
                    }
                    finally { up.Invoke(stage, [Middle(24)]); }
                }
            }
            finally
            {
                stage.FrameRendered -= Presented;
                stage.RestoreViewState(view);
            }
            var name = $"{fixture}_camera_{operation}";
            Console.WriteLine($"minecraft_navigation case={name} viewport={stage.Width}x{stage.Height} objects={stage.Scene.ObjectCount} reference={stage.RendersReferenceProjection} min_drawn={minimumDrawn} gpu={stage.GpuAccelerationActive} tile_draws={renderer.BlockTileCacheDraws - draws} tile_builds={renderer.BlockTileCacheBuilds - builds} tile_uploads={renderer.BlockTileBitmapUploads - uploads}");
            ReportMinecraftBudget(name, samples, MinecraftInteractiveBudget, 100);
            Require(samples.Count >= 8 && minimumDrawn >= (fixture == "large" ? stage.Scene.ObjectCount : 1_001)
                && stage.GpuAccelerationActive && (fixture == "base" || stage.RendersReferenceProjection)
                && stage.HasSelectedShotFrame && stage.LastFrameUsedDirect2D && renderer.BlockTileCacheDraws > draws
                && renderer.BlockTileCacheBuilds == builds && renderer.BlockTileBitmapUploads == uploads,
                $"{name} failed to navigate the populated camera workspace with warm terrain.");
            PaintStage(stage);
        }
    }

    private static void VerifyMinecraftCameraGizmoDrag(MainForm form, SceneDefinition scene, SceneShotDefinition shot,
        StageControl stage, TimelineStrip timeline, string fixture)
    {
        timeline.SetActiveTabGroup(AnimationTimeline.ShotTabGroupId);
        Require(timeline.SelectSingleLayerTarget(shot.Id), "Could not select the camera for direct manipulation.");
        timeline.CurrentFrame = 0;
        var panel = (ShotDirectorPanel)RequireField(typeof(MainForm), "_shotDirectorPanel").GetValue(form)!;
        panel.SetPreviewMode(ShotWorkspacePreviewMode.ObserveCamera, enabled: true);
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
        Application.DoEvents();
        PaintStage(stage);
        VerifyMinecraftCameraNavigation(stage, fixture);
        Require(stage.TryGetShotFramingGizmoGeometry(out var geometry), "Camera framing handles were not visible.");
        var edges = geometry.Corners;
        var center = new PointF(edges.Average(p => p.X), edges.Average(p => p.Y));
        var point = Enumerable.Range(0, edges.Length).SelectMany(edge => Enumerable.Range(2, 7).Select(part =>
        {
            var from = edges[edge];
            var to = edges[(edge + 1) % edges.Length];
            // The border hit band lies inside the frame. Rounding an exact edge can
            // put all four test points just outside when the viewport is fractional.
            var x = float.Lerp(from.X, to.X, part / 10f);
            var y = float.Lerp(from.Y, to.Y, part / 10f);
            return Point.Round(new PointF(x + Math.Sign(center.X - x), y + Math.Sign(center.Y - y)));
        })).FirstOrDefault(candidate => stage.ClientRectangle.Contains(candidate)
            && stage.HitTestShotFramingGizmo(candidate).Kind == ShotFramingHandleKind.Body);
        var start = RequireMethod(typeof(MainForm), "TryBeginShotFramingGizmoPointer");
        Require(point != Point.Empty, $"No camera framing border in {stage.ClientRectangle}, corners={string.Join(' ', edges)} selected={stage.HasSelectedShotFrame} visible={stage.ShotFramingGizmoVisible}.");
        Require(start.Invoke(form, [point]) is true, $"Could not capture the camera framing border at {point}.");
        var update = RequireMethod(typeof(MainForm), "UpdateShotFramingPointer");
        var renderMonitor = RequireMethod(typeof(MainForm), "RenderShotPreviewFrame");
        var samples = new List<double>();
        var before = shot.Settings;
        try
        {
            for (var index = 1; index <= 12; index++)
            {
                var elapsed = Stopwatch.GetTimestamp();
                update.Invoke(form, [new Point(point.X + 3 * index, point.Y + index)]);
                PaintStage(stage);
                renderMonitor.Invoke(form, null);
                samples.Add(Stopwatch.GetElapsedTime(elapsed).TotalMilliseconds);
            }
        }
        finally { RequireMethod(typeof(MainForm), "CompleteShotFramingPointer").Invoke(form, null); }
        Require(scene.TryEvaluateShotSettings(shot.Id, 0, out var settings) && settings.Position != before.Position,
            "The camera drag did not move the camera.");
        ReportMinecraftBudget(fixture + "_camera_drag", samples, MinecraftInteractiveBudget, 100);
        scene.UpdateShotAtFrame(shot.Id, 0, before);
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
    }

    private static void VerifyMinecraftExport(SceneDefinition scene, ProjectRestartSnapshot snapshot,
        IReadOnlyDictionary<string, string?> assets, string directory,
        string fixture, string? camera, bool checkSeams, string? encoder = null)
    {
        var canvas = scene.Canvas!;
        var size = encoder is null ? new Size(645, 430) : new Size(640, 426);
        var format = encoder is null ? AnimationExportFormat.PngSequence : AnimationExportFormat.Mp4;
        var settings = new AnimationExportSettings(format, size, 0, 7,
            30, false, AnimationExport.LosslessQuality, encoder, camera, 30);
        var export = RequireMethod(typeof(MainForm), "ExportSnapshot",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var destination = Path.Combine(directory, settings.IsSequence ? fixture + "-sequence" : fixture + ".mp4");
        var samples = new List<double>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var clock = Stopwatch.GetTimestamp();
        var progress = new MinecraftExportProgress(_ =>
        {
            var now = Stopwatch.GetTimestamp();
            samples.Add(Stopwatch.GetElapsedTime(clock, now).TotalMilliseconds);
            clock = now;
        });
        var task = AnimationExport.RunOnStaAsync(() => (string)export.Invoke(null,
            [settings, destination, false, snapshot, scene.Id, null, canvas, null, assets, false, false, progress, timeout.Token])!, timeout.Token);
        Require(task.GetAwaiter().GetResult() == destination && samples.Count == settings.FrameCount,
            "The export returned an unexpected destination or lost progress updates.");
        Console.WriteLine($"minecraft_export case={fixture} format={format} size={size.Width}x{size.Height} frames={samples.Count} seam_scan={checkSeams}");
        ReportMinecraftBudget(fixture + "_export_frame", samples.Skip(1).ToArray(), 100, 250);
        ReportMinecraftBudget(fixture + "_export_first", [samples[0]], 1000, 1000);
        if (!settings.IsSequence)
        {
            using var video = File.OpenRead(destination);
            Span<byte> header = stackalloc byte[8];
            video.ReadExactly(header);
            Require(video.Length > 1_024 && header[4..].SequenceEqual("ftyp"u8), "The exported video was empty or lacked an MP4 header.");
            return;
        }
        var output = Directory.GetFiles(destination, "frame_*.png").Order().ToArray();
        Require(output.Length == settings.FrameCount, "The exported sequence lost frames.");
        if (camera is not null)
            Require(!File.ReadAllBytes(output[0]).SequenceEqual(File.ReadAllBytes(output[^1])),
                "The moving camera export returned the same first and last frame.");
        var whitePixels = 0;
        var uncoveredPixels = 0;
        Point? firstUncovered = null;
        foreach (var path in output)
        {
            using var image = new Bitmap(path);
            Require(image.Size == size && image.GetPixel(size.Width / 2, size.Height / 2).A > 0,
                "PNG export returned a blank frame or the wrong dimensions.");
            if (!checkSeams) continue;
            // The input is solid opaque and dark. Scan the interior at a fractional tile scale,
            // including every tile boundary, so a clear pixel and a white pixel both fail.
            var scale = Math.Min((float)image.Width / canvas.Width, (float)image.Height / canvas.Height);
            var expectedWidth = canvas.Width * scale;
            var expectedHeight = canvas.Height * scale;
            var left = (image.Width - expectedWidth) / 2;
            var top = (image.Height - expectedHeight) / 2;
            for (var y = (int)Math.Ceiling(top) + 2; y < top + expectedHeight - 2; y++)
            for (var x = (int)Math.Ceiling(left) + 2; x < left + expectedWidth - 2; x++)
            {
                var pixel = image.GetPixel(x, y);
                if (pixel is { A: > 0, R: >= 240, G: >= 240, B: >= 240 }) whitePixels++;
                if (pixel.A != 255)
                {
                    uncoveredPixels++;
                    firstUncovered ??= new Point(x, y);
                }
            }
        }
        if (checkSeams)
        {
            Console.WriteLine($"minecraft_export_seams fixture={fixture} white_pixels={whitePixels} uncovered_pixels={uncoveredPixels} first_uncovered={firstUncovered}");
            Require(whitePixels == 0 && uncoveredPixels == 0,
                $"Terrain export has {whitePixels} white and {uncoveredPixels} uncovered interior pixels.");
        }
    }

    private static string WriteMinecraftPerformanceImage(string directory, bool complex)
    {
        var size = complex ? 1024 : 32;
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(complex ? Color.FromArgb(120, 25, 50, 105) : Color.DarkGreen);
        if (complex)
        {
            using var brush = new SolidBrush(Color.FromArgb(160, 210, 105, 30));
            for (var index = 0; index < 128; index++) graphics.FillEllipse(brush, index * 23 % 900, index * 53 % 900, 124, 124);
        }
        var path = Path.Combine(directory, complex ? "complex.png" : "simple.png");
        bitmap.Save(path, ImageFormat.Png);
        return path;
    }

    private static void ReportMinecraftBudget(string name, IReadOnlyList<double> samples, double p95Limit, double maxLimit)
    {
        Require(samples.Count > 0, $"No performance samples for {name}.");
        var sorted = samples.Order().ToArray();
        var p95 = sorted[(int)Math.Ceiling(sorted.Length * .95) - 1];
        var maximum = sorted[^1];
        Console.WriteLine(FormattableString.Invariant(
            $"minecraft_perf case={name} samples={samples.Count} first_ms={samples[0]:0.###} avg_ms={sorted.Average():0.###} p95_ms={p95:0.###}/{p95Limit:0.###} max_ms={maximum:0.###}/{maxLimit:0.###}"));
        Console.WriteLine($"minecraft_{name}_budget_met={(p95 <= p95Limit && maximum <= maxLimit ? "true" : "false")}");
    }

    private sealed class MinecraftPerformanceDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("v2d-minecraft-perf-");
        internal string Path => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);
    }

    private sealed class MinecraftExportProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
