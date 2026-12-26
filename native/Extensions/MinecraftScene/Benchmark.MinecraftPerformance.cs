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

        void Open(VectorProject document, SceneDefinition target, string manifest = "")
        {
            RequireMethod(formType, "LoadProjectDocument").Invoke(form, [document, manifest]);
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

        var switchProject = Environment.GetEnvironmentVariable("VECTOR_BENCH_MINECRAFT_SWITCH_PROJECT");
        if (!string.IsNullOrWhiteSpace(switchProject))
        {
            RunMinecraftPerformanceCase(failures, () =>
            {
                var (document, manifest) = ProjectPackageStore.OpenPackage(switchProject);
                var target = document.Scenes.Single(s => s.BlockGrid != null && s.Shots.Count > 0);
                var camera = target.Shots[0];
                var panel = (ShotDirectorPanel)RequireField(formType, "_shotDirectorPanel").GetValue(form)!;
                var modes = (ComboBox)RequireField(typeof(ShotDirectorPanel), "_previewModeEditor").GetValue(panel)!;
                foreach (var visible in new[] { true, false })
                {
                    foreach (var layer in target.Instances.Select(i => i.SceneLayerId).Distinct())
                        target.SetLayerVisible(layer, visible);
                    Open(document, target, manifest);
                    var label = visible ? "switch_visible" : "switch_hidden";
                    var captures = stage.ShotPreviewCaptureCount;
                    var selectionStart = Stopwatch.GetTimestamp();
                    var tabChanged = selectionStart;
                    var layerSelected = selectionStart;
                    Measure(label + "_select", _ =>
                    {
                        selectionStart = Stopwatch.GetTimestamp();
                        timeline.SetActiveTabGroup(AnimationTimeline.ShotTabGroupId);
                        tabChanged = Stopwatch.GetTimestamp();
                        Require(timeline.SelectSingleLayerTarget(camera.Id), "Could not select the saved camera.");
                        layerSelected = Stopwatch.GetTimestamp();
                    }, count: 1);
                    Console.WriteLine($"minecraft_camera_selection case={label} tab_ms={Stopwatch.GetElapsedTime(selectionStart, tabChanged).TotalMilliseconds:F2} layer_ms={Stopwatch.GetElapsedTime(tabChanged, layerSelected).TotalMilliseconds:F2} captures={stage.ShotPreviewCaptureCount - captures} monitor={stage.LastShotPreviewCaptureBackend} monitor_ms={stage.LastShotPreviewCaptureMilliseconds:F2}");
                    Application.DoEvents();
                    var enter = new List<double>();
                    for (var step = 0; step < 17; step++)
                    {
                        var mode = step % 2 == 0 ? ShotWorkspacePreviewMode.CameraView : ShotWorkspacePreviewMode.ObserveCamera;
                        var builds = renderer.BlockTileCacheBuilds;
                        var uploads = renderer.BlockTileBitmapUploads;
                        var draws = renderer.BlockTileCacheDraws;
                        var start = Stopwatch.GetTimestamp();
                        modes.SelectedIndex = (int)mode;
                        var changed = Stopwatch.GetTimestamp();
                        PaintStage(stage);
                        var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        if (mode == ShotWorkspacePreviewMode.CameraView) enter.Add(elapsed);
                        Console.WriteLine($"minecraft_switch case={label} step={step} mode={stage.ShotPreviewMode} ui_ms={Stopwatch.GetElapsedTime(start, changed).TotalMilliseconds:F2} total_ms={elapsed:F2} commands={renderer.LastCommandMilliseconds:F2} present={renderer.LastPresentMilliseconds:F2} gpu={stage.GpuAccelerationActive} d2d={stage.LastFrameUsedDirect2D} drawn={stage.LastStats.DrawnObjects} builds={renderer.BlockTileCacheBuilds-builds} uploads={renderer.BlockTileBitmapUploads-uploads} draws={renderer.BlockTileCacheDraws-draws}");
                        Require(stage.ShotPreviewMode == mode && stage.LastFrameUsedDirect2D && stage.LastStats.DrawnObjects > 1000,
                            "Camera switch lost its mode, direct rendering or visible terrain.");
                        Application.DoEvents();
                    }
                    ReportMinecraftBudget(label + "_enter", enter, MinecraftInteractiveBudget, 100);
                    Measure(label + "_camera_scrub", frame => timeline.CurrentFrame = frame + 1,
                        count: Math.Min(camera.DurationFrames, target.FrameCount) - 1);
                    modes.SelectedIndex = (int)ShotWorkspacePreviewMode.ObserveCamera;
                    timeline.CurrentFrame = 0;
                    timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
                    PaintStage(stage);
                    Application.DoEvents();
                    Measure(label + "_reselect", _ =>
                    {
                        timeline.SetActiveTabGroup(AnimationTimeline.ShotTabGroupId);
                        Require(timeline.SelectSingleLayerTarget(camera.Id), "Could not reselect the saved camera.");
                    }, count: 1);
                    if (visible && stage.Scene.HasObjectDistortions)
                    {
                        VerifySavedBackdrop(target);
                        modes.SelectedIndex = (int)ShotWorkspacePreviewMode.CameraView;
                        VerifySavedBackdrop(target);
                        modes.SelectedIndex = (int)ShotWorkspacePreviewMode.ObserveCamera;
                    }
                }
            });
        }

        void VerifySavedBackdrop(SceneDefinition target)
        {
            var instance = target.Instances.Single();
            var state = instance.EvaluateState(0);
            var index = stage.Scene.DistortedObjectIndices.Single();
            Require(stage.Scene.TryGetBitmapObjectData(index, out var data), "Missing baked bitmap.");
            Require(stage.TryDecodeBitmapImage(data, out var source), "Missing baked image.");
            Require(stage.TryGetBitmapAffineWorldCorners(stage.Scene, index, out var corners), "Missing affine corners.");
            void Project()
            {
                for (var i = 0; i < corners.Length; i++)
                    Require(stage.TryProjectScenePoint(index, corners[i], out corners[i], out _), "Could not project the baked image.");
            }
            if (stage.ShotWorkspacePreviewActive)
                stage.RenderShotWorkspaceScene((transform, layers, _) =>
                {
                    using var parallax = stage.BeginShotParallax(layers);
                    Project();
                    transform.TransformPoints(corners);
                    return default;
                });
            else Project();
            using var mapping = new System.Drawing.Drawing2D.Matrix(new RectangleF(0, 0, source.PixelWidth, source.PixelHeight), corners[..3]);
            var samples = new List<PointF>();
            var opaque = new List<PointF>();
            for (var y = 8; y < source.PixelHeight; y += 16)
            for (var x = 8; x < source.PixelWidth; x += 16)
            {
                var alpha = source.Pixels[y * source.Stride + x * 4 + 3];
                if (alpha is not (0 or 255)) continue;
                var uniform = true;
                for (var row = y - 8; row < y + 8 && uniform; row++)
                    for (var column = x - 8; column < x + 8; column++)
                        if (source.Pixels[row * source.Stride + column * 4 + 3] != alpha) { uniform = false; break; }
                if (uniform) (alpha == 0 ? samples : opaque).Add(new PointF(x, y));
            }
            var points = samples.ToArray();
            mapping.TransformPoints(points);
            var visible = CaptureStageGpuPixels(stage);
            instance.SetStateAtFrame(0, state with { Visible = false });
            rebuild.Invoke(form, [false, false]);
            var hidden = CaptureStageGpuPixels(stage);
            instance.SetStateAtFrame(0, state);
            rebuild.Invoke(form, [false, false]);
            var checkedPoints = 0;
            foreach (var point in points.Select(Point.Round).Where(stage.ClientRectangle.Contains))
            {
                var offset = (point.Y * stage.Width + point.X) * 4;
                Require(visible.AsSpan(offset, 4).SequenceEqual(hidden.AsSpan(offset, 4)), $"Baked transparency changed the background at {point}.");
                checkedPoints++;
            }
            Console.WriteLine($"minecraft_saved_alpha mode={stage.ShotPreviewMode} transparent={checkedPoints} size={source.PixelWidth}x{source.PixelHeight}");
            Require(checkedPoints > 0 && !visible.AsSpan().SequenceEqual(hidden), "The baked background did not exercise both alpha and visible content.");
            if (stage.ShotWorkspacePreviewActive && stage.CanvasEnvironment is
                { Dimension: EnvironmentDimension.Overworld, Weather: EnvironmentWeather.Rain }
                && SceneEnvironmentPainter.SurfaceEffect is { UsesTextures: true } effect)
            {
                // Keep the overcast sky, frame and camera identical. Only remove the precipitation.
                byte[] dry;
                try
                {
                    SceneEnvironmentPainter.SurfaceEffect = null;
                    dry = CaptureStageGpuPixels(stage);
                }
                finally { SceneEnvironmentPainter.SurfaceEffect = effect; }
                var solidPoints = opaque.ToArray();
                if (solidPoints.Length > 0) mapping.TransformPoints(solidPoints);
                var backdrop = 0;
                var rain = 0;
                foreach (var point in solidPoints.Select(Point.Round).Where(stage.ClientRectangle.Contains))
                {
                    var offset = (point.Y * stage.Width + point.X) * 4;
                    var pixel = visible.AsSpan(offset, 4);
                    if (pixel.SequenceEqual(hidden.AsSpan(offset, 4))) continue;
                    backdrop++;
                    if (!pixel.SequenceEqual(dry.AsSpan(offset, 4))) rain++;
                }
                Console.WriteLine($"minecraft_saved_rain opaque_visible={backdrop} rain_changed={rain}");
            }
            CompareCameraPixels();
        }

        var backdropProject = Environment.GetEnvironmentVariable("VECTOR_BENCH_MINECRAFT_BACKDROP_PROJECT");
        if (!string.IsNullOrWhiteSpace(backdropProject))
        {
            RunMinecraftPerformanceCase(failures, () =>
            {
                var (document, manifest) = ProjectPackageStore.OpenPackage(backdropProject);
                var target = document.Scenes.Single(s => s.BlockGrid != null && s.Shots.Count > 0 && s.Instances.Count > 0);
                var camera = target.Shots[0];
                var layers = target.Instances.Select(i => i.SceneLayerId).Distinct().ToArray();
                foreach (var label in new[] { "backdrop_visible", "backdrop_hidden", "backdrop_baked" })
                {
                    if (label == "backdrop_baked") BakeBackdropFixture(document, target, manifest);
                    foreach (var layer in layers) target.SetLayerVisible(layer, label != "backdrop_hidden");
                    Open(document, target, manifest);
                    timeline.SetActiveTabGroup(AnimationTimeline.ShotTabGroupId);
                    Require(timeline.SelectSingleLayerTarget(camera.Id), "Could not select the saved camera.");
                    stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
                    Application.DoEvents();
                    stage.Fit();
                    PaintStage(stage);
                    Console.WriteLine($"minecraft_backdrop case={label} layers={layers.Length} camera={camera.Name} objects={stage.Scene.ObjectCount} drawn={stage.LastStats.DrawnObjects} gpu={stage.GpuAccelerationActive}");
                    RunMinecraftPerformanceCase(failures, () => VerifyMinecraftCameraNavigation(stage, label));
                    Measure(label + "_scrub", frame => timeline.CurrentFrame = frame + 1,
                        count: Math.Min(camera.DurationFrames, target.FrameCount) - 1);
                }
            });
        }

        // Exercise the real paste dialog in two scratch scenes, then put the PNGs inside
        // the in-memory symbol so both instances keep their original poses and filters.
        void BakeBackdropFixture(VectorProject document, SceneDefinition target, string manifest)
        {
            var id = target.Instances.Select(item => item.DrawingObjectId).Distinct().Single();
            var symbol = document.DrawingObjects.Single(item => item.Id == id).Scene;
            var indices = symbol.GetActiveObjectIndices(0).ToArray().OrderBy(i => symbol.ObjectOrder[i]).ToArray();
            Require(symbol.LayerCount == 1 && indices.Length == symbol.ObjectCount && indices.All(i =>
                symbol.TryGetBitmapObjectData(i, out var tile) && tile.UsesAlignedTileEdges),
                "Backdrop comparison needs one static terrain symbol.");
            var source = document.AddScene();
            var destination = document.AddScene();
            using (source.DrawingScene.BeginBulkObjectAppend(indices.Length, [0]))
                foreach (var i in indices) source.DrawingScene.AppendClipboardObject(symbol, i, 0, PointF.Empty);
            Open(document, source, manifest);
            select.Invoke(form, [Enumerable.Range(0, indices.Length).ToArray(), false, false, false]);
            Require(RequireMethod(formType, "CopySelectedObjects").Invoke(form, null) is true, "Could not copy the backdrop.");
            RequireMethod(formType, "SelectScenePreservingHistory", [typeof(int)])
                .Invoke(form, [document.Scenes.ToList().IndexOf(destination)]);
            Require(PasteTerrain(PointF.Empty, DialogResult.Yes), "Could not bake the backdrop.");
            var result = destination.DrawingScene;
            Require(result.ObjectCount > 0 && result.ObjectCount < indices.Length, "The backdrop was not combined.");
            symbol.RemoveObjects(indices);
            for (var i = 0; i < result.ObjectCount; i++)
            {
                Require(result.TryGetBitmapObjectData(i, out var data) && !data.UsesAlignedTileEdges, "Missing backdrop PNG.");
                var asset = document.FindImageAsset(data.ImageAssetId)!;
                Console.WriteLine($"minecraft_backdrop_png faces={indices.Length} pixels={asset.PixelWidth}x{asset.PixelHeight}");
                symbol.AppendClipboardObject(result, i, 0, PointF.Empty);
            }
        }

        var cameraProject = Environment.GetEnvironmentVariable("VECTOR_BENCH_MINECRAFT_CAMERA_PROJECT");
        if (!string.IsNullOrWhiteSpace(cameraProject))
        {
            RunMinecraftPerformanceCase(failures, () =>
            {
                var (document, manifest) = ProjectPackageStore.OpenPackage(cameraProject);
                var target = document.Scenes.Single(candidate => candidate.BlockGrid is not null && candidate.Instances.Count > 0);
                Open(document, target, manifest);
                var start = Stopwatch.GetTimestamp();
                RequireMethod(formType, "AddSceneShot").Invoke(form, null);
                stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
                var selected = Stopwatch.GetTimestamp();
                PaintStage(stage);
                Console.WriteLine(FormattableString.Invariant($"minecraft_camera_open select_ms={Stopwatch.GetElapsedTime(start, selected).TotalMilliseconds:0.###} paint_ms={Stopwatch.GetElapsedTime(selected).TotalMilliseconds:0.###} objects={stage.Scene.ObjectCount} drawn={stage.LastStats.DrawnObjects} gpu={stage.GpuAccelerationActive} reference={stage.RendersReferenceProjection}"));
                Application.DoEvents();
                VerifyMinecraftCameraNavigation(stage, "package_symbol");
                stage.Fit();
                PaintStage(stage);
                VerifyMinecraftCameraNavigation(stage, "package_fit");
                CompareCameraPixels();
                stage.ZoomReferenceCamera(1.13f);
                stage.PanReferenceCamera(18.25f, -6.75f);
                CompareCameraPixels();
                stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
                try { CompareCameraPixels(); }
                finally { stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera); }
                VerifyPostPlayback(document, target, "package", manifest);
            });
        }

        byte[] CompareCameraPixels()
        {
            stage.ClearLayerContentHighlight();
            void Clear()
            {
                RequireMethod(typeof(Direct2DStageRenderer), "ClearBaseFrameCache").Invoke(renderer, null);
                RequireMethod(typeof(Direct2DStageRenderer), "ClearReference3DWorkspaceFrameCache").Invoke(renderer, null);
                RequireMethod(typeof(Direct2DStageRenderer), "ClearShotWorkspaceFrames").Invoke(renderer, null);
            }
            var before = renderer.AxialBitmapPasses;
            Clear();
            var optimized = CaptureStageGpuPixels(stage);
            var after = renderer.AxialBitmapPasses;
            Require(after > before, "The camera did not draw the converted symbol directly.");
            byte[] original;
            renderer.DisableAxialBitmapPassForRegression = true;
            try
            {
                Clear();
                original = CaptureStageGpuPixels(stage);
            }
            finally
            {
                renderer.DisableAxialBitmapPassForRegression = false;
                Clear();
            }
            Console.WriteLine($"minecraft_compare mode={stage.ShotPreviewMode} objects={stage.Scene.ObjectCount} diff={original.Zip(optimized).Count(pair => pair.First != pair.Second)}");
            if (!original.AsSpan().SequenceEqual(optimized))
            {
                var differences = Enumerable.Range(0, original.Length / 4).Where(i =>
                    BitConverter.ToInt32(original, i * 4) != BitConverter.ToInt32(optimized, i * 4)).ToArray();
                foreach (var i in differences.Take(8))
                    Console.WriteLine($"minecraft_diff pixels={differences.Length} x={i % stage.Width} y={i / stage.Width} full={BitConverter.ToInt32(original, i * 4):X8} direct={BitConverter.ToInt32(optimized, i * 4):X8}");
            }
            Require(renderer.AxialBitmapPasses == after && original.AsSpan().SequenceEqual(optimized),
                "The converted symbol changed pixels compared with full 3D projection.");
            return optimized;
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
            var cameraChanges = new List<string>();
            for (var index = 0; index < count; index++)
            {
                var previousBuilds = renderer.BlockTileCacheBuilds;
                var previousUploads = renderer.BlockTileBitmapUploads;
                var started = Stopwatch.GetTimestamp();
                var collections = GC.CollectionCount(0);
                action(index);
                var actionCompletedAt = Stopwatch.GetTimestamp();
                if (forceStagePaint) PaintStage(stage);
                else stage.Update();
                var paintedAt = Stopwatch.GetTimestamp();
                timeline.Update();
                samples[index] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (name == "switch_visible_camera_scrub" && renderer.BlockTileCacheBuilds != previousBuilds)
                    cameraChanges.Add(FormattableString.Invariant(
                        $"minecraft_camera_frame frame={stage.Frame} total={samples[index]:F2} action={Stopwatch.GetElapsedTime(started, actionCompletedAt).TotalMilliseconds:F2} prepare={stage.LastShotPreviewPrepareMilliseconds:F2} commands={renderer.LastCommandMilliseconds:F2} builds={renderer.BlockTileCacheBuilds - previousBuilds} uploads={renderer.BlockTileBitmapUploads - previousUploads} held={stage.HeldBlockScrubFrame} gc={GC.CollectionCount(0) - collections}"));
                if (index == 0 && name.StartsWith("switch_", StringComparison.Ordinal))
                    Console.WriteLine($"minecraft_switch_first case={name} paint_ms={Stopwatch.GetElapsedTime(actionCompletedAt, paintedAt).TotalMilliseconds:F2} timeline_ms={Stopwatch.GetElapsedTime(paintedAt).TotalMilliseconds:F2} commands_ms={renderer.LastCommandMilliseconds:F2} present_ms={renderer.LastPresentMilliseconds:F2}");
                if (index == 0 && (name.StartsWith("reorder_", StringComparison.Ordinal) || name == "move_instance"
                    || name.StartsWith("set_color_mode_", StringComparison.Ordinal)))
                    Console.WriteLine(FormattableString.Invariant(
                        $"minecraft_edit_first case={name} action_ms={Stopwatch.GetElapsedTime(started, actionCompletedAt).TotalMilliseconds:0.###} paint_ms={Stopwatch.GetElapsedTime(actionCompletedAt).TotalMilliseconds:0.###} stage_render_ms={stage.LastFrameRenderMilliseconds:0.###} commands_ms={stage.LastDirect2DCommandMilliseconds:0.###} present_ms={stage.LastDirect2DPresentMilliseconds:0.###} end_draw_ms={renderer.DiagnosticEndDrawMilliseconds:0.###} cache_ms={stage.LastDirect2DCacheMaintenanceMilliseconds:0.###} gc={GC.CollectionCount(0) - collections}"));
                if (stage.LastFrameUsedDirect2D) direct2D++;
                minimumDrawn = Math.Min(minimumDrawn, stage.LastStats.DrawnObjects);
            }
            foreach (var change in cameraChanges) Console.WriteLine(change);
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
        bool PasteTerrain(PointF offset, DialogResult? choice) =>
            PasteTerrainForRegression(() => paste.Invoke(form, [offset, true]) is true, choice);
        Measure("cross_document_paste", _ => Require(PasteTerrain(PointF.Empty, DialogResult.No),
            "The destination document rejected the copied blocks."), count: 1, p95: 250, maximum: 250);
        Require(drawing.ObjectCount == objectCount + copiedCount,
            $"The paste added {drawing.ObjectCount - objectCount} of {copiedCount} copied block faces.");
        Require(RequireMethod(formType, "CopySelectedObjects").Invoke(form, null) is true,
            "The pasted terrain could not be copied in the destination document.");
        var duplicateCount = clipboard.Count;
        var assetCount = project.ImageAssets.Count;
        var beforeDuplicate = drawing.ObjectCount;
        Measure("duplicate_terrain", _ => Require(PasteTerrain(new PointF(300, 450), null),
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

        void VerifyPostPlayback(VectorProject document, SceneDefinition source, string fixture, string manifest = "")
        {
            const int span = 12;
            var camera = source.Shots.Last();
            var settings = camera.Settings with { OrthographicSize = 108 * source.BlockGrid!.CellSize };
            foreach (var track in source.Timeline.Tracks.ToArray())
                if (track.Duration < span * 2) source.Timeline.SetTrackDuration(track.Id, span * 2);
            for (var frame = 0; frame < span * 2; frame++)
            {
                if (!source.FindShotTrack(camera.Id)!.EvaluateExposure(frame).IsKeyframe)
                    Require(source.InsertShotTimelineKeyframe(camera.Id, frame), "Could not key the Post camera.");
                source.UpdateShotAtFrame(camera.Id, frame, settings with { X = frame * 125 });
            }
            document.TrySetPlaybackSettings(30, false, 0, span * 2 - 1);
            Open(document, source, manifest);
            var original = source.EditList;
            source.SetEditList(new PostEdit([new(Guid.NewGuid(), 0, span, span), new(Guid.NewGuid(), span, 0, span)],
                [new(Guid.NewGuid(), 0, 0, span * 2)]));
            tabs.SelectedView = WorkspaceView.PostProduction;
            Application.DoEvents();
            var paints = stage.RenderedFrameCount;
            var captures = stage.ShotPreviewCaptureCount;
            var samples = new List<double>();
            var frames = new HashSet<int>();
            var minDrawn = int.MaxValue;
            var mapped = true;
            var toggle = RequireMethod(formType, "TogglePlayback");
            var last = Stopwatch.GetTimestamp();
            void Presented(int output, int cameraFrame)
            {
                var now = Stopwatch.GetTimestamp();
                mapped &= stage.Frame == source.SourceFrame(output) && cameraFrame == source.SourceFrame(output, true);
                minDrawn = Math.Min(minDrawn, renderer.LastPlanarShotStats.DrawnObjects);
                if (!frames.Add(output)) return;
                samples.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
            }
            form.PostGpuFramePresented += Presented;
            var elapsed = Stopwatch.StartNew();
            try
            {
                toggle.Invoke(form, null);
                var startup = elapsed.ElapsedMilliseconds;
                Require(timeline.IsPlaying, "Post playback did not start.");
                var mode = form.PlaybackCompositionPreloadStatus;
                while (timeline.CurrentFrame < span * 2 - 1 && elapsed.Elapsed < TimeSpan.FromSeconds(5))
                {
                    Application.DoEvents();
                    var output = timeline.CurrentFrame;
                    Require(stage.Frame == source.SourceFrame(output) && stage.PostPreviewVisible,
                        $"Post displayed source frame {stage.Frame} at output {output}.");
                    Thread.Sleep(1);
                }
                Console.WriteLine($"minecraft_post case={fixture} mode={mode} viewport={stage.Width}x{stage.Height} backend={stage.LastShotPreviewCaptureBackend} min_drawn={minDrawn} updates={frames.Count}/{span * 2 - 1} captures={stage.ShotPreviewCaptureCount - captures} background_paints={stage.RenderedFrameCount - paints} startup_ms={startup} wall_ms={elapsed.ElapsedMilliseconds}");
                Require(mapped && frames.Contains(span * 2 - 1) && frames.Count >= span * 1.5 && stage.RenderedFrameCount == paints
                    && stage.LastShotPreviewCaptureBackend == "planar-gpu" && minDrawn > 1_000,
                    "Post lost frames, painted the covered Stage or missed direct camera presentation.");
                ReportMinecraftBudget(fixture + "_post_playback_gap", samples, 2 * MinecraftInteractiveBudget, 130);
                RequireMethod(formType, "StopPlayback").Invoke(form, null);
                source.SetEditList(new PostEdit([new(Guid.NewGuid(), 1, 0, 3)], [new(Guid.NewGuid(), 2, 0, 2)]));
                timeline.RefreshPostEdit();
                timeline.CurrentFrame = 0;
                Require(stage.PostPreviewVisible && ((PictureBox)RequireField(formType, "_postImage").GetValue(form)!)
                    is { Visible: true, Image: null }, "A picture gap retained the previous shot.");
                timeline.CurrentFrame = 1;
                Require(!stage.PostPreviewVisible, "A camera gap did not restore the scene canvas.");
                timeline.CurrentFrame = 2;
                Require(stage.PostPreviewVisible && stage.LastShotPreviewCaptureBackend == "planar-gpu",
                    "The camera did not resume after the gap.");
            }
            finally
            {
                form.PostGpuFramePresented -= Presented;
                RequireMethod(formType, "StopPlayback").Invoke(form, null);
                source.SetEditList(original);
                tabs.SelectedView = WorkspaceView.SceneEditor;
            }
            Require(!stage.PostPreviewVisible, "Leaving Post did not restore the editable Stage.");
        }

        var convertedProject = new VectorProject();
        var (converted, _) = MinecraftSectionImport.CreateScene(convertedProject, largePlan);
        var host = converted.AddLayer(convertedProject, "Converted blocks");
        var terrain = converted.DrawingScene;
        var hostIndex = Array.IndexOf(terrain.LayerIds, host.Id);
        const int count = 128 * 80;
        var cell = converted.BlockGrid!.CellSize;
        var firstCopied = terrain.ObjectCount;
        using (terrain.BeginBulkObjectAppend(count, [hostIndex]))
        {
            for (var i = 0; i < count; i++)
            {
                Require(terrain.TryGetBitmapObjectData(i, out var tile), "Missing source tile for symbol conversion.");
                var art = tile.AsIndependentArtwork(tile.ImageAssetId, alignTileEdges: true);
                terrain.AddBitmapObject(hostIndex, new((i % 128 - 64) * cell, (i / 128 - 40) * cell), art);
            }
        }
        Require(convertedProject.TryConvertDrawingObjectsToSymbol(converted.Id, Enumerable.Range(firstCopied, count).ToArray(),
            0, out var definition, out var convertedItem), "Unable to convert pasted blocks into a symbol.");
        var placed = convertedItem!;
        var symbolState = placed.EvaluateState(0) with
        {
            X = -45 * cell, ScaleX = .6953882f, ScaleY = .6953882f,
            Filters = new SymbolFilters { ColorTransform = SymbolFlashColorTransform.FromTint(Color.White.ToArgb(), .11f) }
        };
        var isolated = symbolState with { X = -150 * cell };
        placed.SetStateAtFrame(0, isolated);
        if (converted.Layers[^1].Id != host.Id)
            Require(convertedProject.TryMoveSceneLayer(converted.Id, host.Id, converted.Layers.Count - 1),
                "Could not move the symbol behind the terrain.");
        Open(convertedProject, converted);
        selectLayerMode.Invoke(form, [true]);
        stage.ClearLayerContentHighlight();
        VerifyConvertedTileSeams(stage, camera: false);
        placed.SetStateAtFrame(0, symbolState);
        rebuild.Invoke(form, [false, false]);
        RequireMethod(formType, "AddSceneShot").Invoke(form, null);
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
        Application.DoEvents();
        stage.Fit();
        PaintStage(stage);
        Require(stage.Scene.ObjectCount == LargeTerrainFaces + count, "The camera lost converted block artwork.");
        VerifyMinecraftCameraNavigation(stage, "converted");
        var initialPixels = CompareCameraPixels();
        PaintStage(stage);
        placed.SetStateAtFrame(0, placed.EvaluateState(0) with
        {
            X = -57 * cell,
            Filters = new SymbolFilters { ColorTransform = SymbolFlashColorTransform.FromTint(Color.Orange.ToArgb(), .55f) }
        });
        rebuild.Invoke(form, [false, false]);
        var editedPixels = CaptureStageGpuPixels(stage);
        Require(!initialPixels.AsSpan().SequenceEqual(editedPixels) && editedPixels.AsSpan().SequenceEqual(CompareCameraPixels()),
            "Moving and tinting the converted symbol did not refresh the camera artwork correctly.");
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
        CompareCameraPixels();
        var manifestPath = ProjectVaultStore.Save(convertedProject, Path.Combine(directory, "Converted", "Converted.v2dProject"));
        var reopened = ProjectVaultStore.Load(manifestPath);
        var editable = reopened.DrawingObjects.Single(item => item.Id == definition!.Id).Scene;
        Require(editable.ObjectCount == count && editable.TryGetBitmapObjectData(0, out var independent)
            && independent.BlockGridKey is null && independent.UsesAlignedTileEdges, "Converted bitmap lost editability after reopening.");
        var snapshot = editable.CreateSnapshot();
        editable.RemoveObjects([0]);
        Require(editable.ObjectCount == count - 1, "Could not edit a single converted bitmap.");
        editable.RestoreSnapshot(snapshot);
        Require(editable.ObjectCount == count, "Could not undo a converted bitmap edit.");

        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
        placed.SetStateAtFrame(0, isolated);
        rebuild.Invoke(form, [false, false]);
        VerifyConvertedTileSeams(stage, camera: true);
        var withDepth = CompareCameraPixels();
        placed.SetStateAtFrame(0, isolated with { ScaleZ = 0 });
        rebuild.Invoke(form, [false, false]);
        Require(withDepth.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "A coincident block backing changed the silhouette in the orthographic camera.");
        placed.SetStateAtFrame(0, symbolState);
        VerifyPostPlayback(convertedProject, converted, "converted");

        Open(sourceProject, sourceScene);
        selectLayerMode.Invoke(form, [true]);
        var corners = sourceDrawing.GetActiveObjectIndices(0).ToArray().Where(i =>
            sourceDrawing.X[i] < 0 && sourceDrawing.Y[i] < 0 || sourceDrawing.X[i] > 0 && sourceDrawing.Y[i] > 0).ToArray();
        select.Invoke(form, [corners, false, false, false]);
        Require(RequireMethod(formType, "CopySelectedObjects").Invoke(form, null) is true, "Could not copy terrain for baking.");
        var destination = new VectorProject();
        var (background, _) = MinecraftSectionImport.CreateScene(destination, plan);
        var backdrop = background.AddLayer(destination, "Backdrop");
        Open(destination, background);
        selectLayerMode.Invoke(form, [true]);
        Require(timeline.SelectSingleLayerTarget(backdrop.Id), "Could not select the backdrop layer.");
        var canvas = background.DrawingScene;
        var beforeBake = canvas.ObjectCount;
        var originalAssets = destination.ImageAssets.Count;
        Require(!PasteTerrain(PointF.Empty, DialogResult.Cancel) && canvas.ObjectCount == beforeBake
            && destination.ImageAssets.Count == originalAssets, "Cancel changed the destination.");
        Require(PasteTerrain(new PointF(125, -250), DialogResult.Yes)
            && canvas.ObjectCount == beforeBake + 1 && destination.ImageAssets.Count == originalAssets + 1,
            "Baking did not create one transparent PNG.");
        Require(canvas.TryGetBitmapObjectData(beforeBake, out var baked) && !baked.UsesAlignedTileEdges
            && canvas.LayerIds[canvas.ObjectLayer[beforeBake]] == backdrop.Id
            && canvas.X[beforeBake] == 125 && canvas.Y[beforeBake] == -250, "Baked artwork placement changed.");
        var image = destination.FindImageAsset(baked.ImageAssetId)!;
        using (var png = new Bitmap(image.SourcePath))
            Require(png.Width == 48 * 16 && png.Height == 32 * 16 && png.GetPixel(8, 8).A == 255
                && png.GetPixel(png.Width - 8, 8).A == 0 && png.GetPixel(png.Width - 8, png.Height - 8).A == 255,
                "Baked pixels lost resolution, coverage or transparency.");
        Require(RequireMethod(formType, "UndoLastEdit").Invoke(form, null) is true && canvas.ObjectCount == beforeBake
            && RequireMethod(formType, "RedoLastEdit").Invoke(form, null) is true && canvas.ObjectCount == beforeBake + 1,
            "Terrain bake undo/redo lost its placement.");
        Require(PasteTerrain(PointF.Empty, DialogResult.Yes) && canvas.ObjectCount == beforeBake + 2
            && destination.ImageAssets.Count == originalAssets + 1, "Repeated bake did not reuse its PNG.");
        var saved = ProjectVaultStore.Save(destination, Path.Combine(directory, "Baked", "Baked.v2dProject"));
        var loaded = ProjectVaultStore.Load(saved);
        Require(loaded.Scenes.Single(s => s.Id == background.Id).DrawingScene.TryGetBitmapObjectData(beforeBake, out var reopenedPng)
            && loaded.FindImageAsset(reopenedPng.ImageAssetId)?.Sha256 == image.Sha256, "Baked PNG was lost on reopen.");
        var (sibling, _) = MinecraftSectionImport.CreateScene(sourceProject, plan);
        var siblingLayer = sibling.AddLayer(sourceProject, "Pasted terrain");
        Open(sourceProject, sibling);
        selectLayerMode.Invoke(form, [true]);
        Require(timeline.SelectSingleLayerTarget(siblingLayer.Id), "Could not select the other scene's layer.");
        var siblingCount = sibling.DrawingScene.ObjectCount;
        Require(PasteTerrain(PointF.Empty, DialogResult.Yes) && sibling.DrawingScene.ObjectCount == siblingCount + 1
            && sibling.DrawingScene.TryGetBitmapObjectData(siblingCount, out var siblingPng)
            && sourceProject.FindImageAsset(siblingPng.ImageAssetId)?.Sha256 == image.Sha256,
            "Pasting between scenes in the same project changed the baked pixels.");
        Console.WriteLine($"minecraft_terrain_paste=ok faces={corners.Length} pixels={image.PixelWidth}x{image.PixelHeight} cancel=ok editable=ok alpha=ok undo_redo=ok reuse=ok reopen=ok same_project=ok");

        Require(sibling.DrawingScene.FlipObjects([siblingCount], horizontal: true), "Could not flip the baked PNG.");
        Require(sourceProject.TryConvertDrawingObjectsToSymbol(sibling.Id, [siblingCount], 0, out _, out var flipped),
            "Could not convert the flipped PNG to a symbol.");
        // The fixture terrain fills the entire bitmap footprint with opaque stone.
        Require(sourceProject.TryMoveSceneLayer(sibling.Id, siblingLayer.Id, 0), "Could not expose the flipped PNG.");
        var flippedState = flipped!.EvaluateState(0) with
        {
            Filters = new SymbolFilters { ColorTransform = SymbolFlashColorTransform.FromTint(Color.White.ToArgb(), .17f) }
        };
        Require(flippedState.ScaleZ > 0, "Expected a symbol with default depth.");
        flipped.SetStateAtFrame(0, flippedState);
        rebuild.Invoke(form, [false, false]);
        RequireMethod(formType, "AddSceneShot").Invoke(form, null);
        stage.Fit();
        foreach (var mode in new[] { ShotWorkspacePreviewMode.ObserveCamera, ShotWorkspacePreviewMode.CameraView })
        {
            stage.SetShotWorkspacePreviewMode(mode);
            stage.ClearLayerContentHighlight();
            var draws = renderer.BlockTileCacheDraws;
            var pixels = CompareCameraPixels();
            Require(stage.ShotPreviewMode == mode && stage.Scene.DistortedObjectIndices.Any()
                && renderer.BlockTileCacheDraws > draws, "Flipped PNG disabled direct camera terrain drawing.");
            var index = stage.Scene.DistortedObjectIndices.Single();
            var samples = new PointF[4];
            void ProjectCorners()
            {
                for (var i = 0; i < samples.Length; i++)
                {
                    // Sample cell interiors, away from the middle band and grid boundaries.
                    var x = stage.Scene.X[index] + (i % 2 == 0 ? -12.5f : 12.5f) * stage.Scene.Width[index] / 48;
                    var y = stage.Scene.Y[index] + (i < 2 ? -8.5f : 8.5f) * stage.Scene.Height[index] / 32;
                    Require(stage.TryProjectScenePoint(index, new PointF(x, y), out samples[i], out _),
                        "Could not project the baked PNG sample.");
                }
            }
            if (stage.ShotWorkspacePreviewActive)
                stage.RenderShotWorkspaceScene((transform, _, _) =>
                {
                    ProjectCorners();
                    transform.TransformPoints(samples);
                    return default;
                });
            else ProjectCorners();
            using var software = new Bitmap(stage.Width, stage.Height, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(software))
                RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
            flipped.SetStateAtFrame(0, flippedState with { Visible = false });
            rebuild.Invoke(form, [false, false]);
            var terrainOnly = CaptureStageGpuPixels(stage);
            for (var i = 0; i < samples.Length; i++)
            {
                var point = Point.Round(samples[i]);
                Require(stage.ClientRectangle.Contains(point), $"PNG sample outside {mode} at {point}.");
                var offset = (point.Y * stage.Width + point.X) * 4;
                var gpu = Color.FromArgb(pixels[offset + 2], pixels[offset + 1], pixels[offset]);
                var gdi = software.GetPixel(point.X, point.Y);
                var below = Color.FromArgb(terrainOnly[offset + 2], terrainOnly[offset + 1], terrainOnly[offset]);
                Console.WriteLine($"minecraft_bake_pixel mode={mode} quadrant={i} gpu={gpu} gdi={gdi} below={below}");
                // At these four points only the top-right and bottom-left contain stone.
                Require(i is 0 or 3 ? gpu == below : gpu.R > below.R && gpu.G > below.G && gpu.B > below.B,
                    $"The flipped PNG lost transparency or tint in {mode}, quadrant {i}.");
                Require(gpu.ToArgb() == gdi.ToArgb(), $"Software and GPU camera pixels differ in {mode}, quadrant {i}.");
            }
            flipped.SetStateAtFrame(0, flippedState);
            rebuild.Invoke(form, [false, false]);
            Require(!pixels.AsSpan().SequenceEqual(terrainOnly), $"Hiding the flipped PNG had no effect in {mode}.");
            Require(pixels.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)), $"Restoring the flipped PNG changed pixels in {mode}.");
            Console.WriteLine($"minecraft_flipped_bake mode={mode} direct2d=ok terrain=ok visibility=ok");
        }
    }

    private static void VerifyConvertedTileSeams(StageControl stage, bool camera)
    {
        Require(stage.RendersReferenceProjection == camera, "Unexpected converted tile projection.");
        var scene = camera ? stage.Scene : stage.UnderlayScene!;
        var tiles = Enumerable.Range(0, scene.ObjectCount).Where(i =>
            scene.TryGetBitmapObjectData(i, out var data) && data.BlockGridKey is null && data.UsesAlignedTileEdges).ToArray();
        Require(tiles.Length == 128 * 80, "Missing converted tile placements.");
        var ordered = tiles.OrderBy(i => scene.Y[i]).ThenBy(i => scene.X[i]).ToArray();
        for (var slot = 0; slot < ordered.Length; slot++)
        {
            var tile = ordered[slot];
            if (slot % 128 != 0)
            {
                var previous = ordered[slot - 1];
                Require(scene.X[previous] + scene.Width[previous] * .5f == scene.X[tile] - scene.Width[tile] * .5f,
                    "Horizontally adjacent tiles lost their shared edge.");
            }
            if (slot >= 128)
            {
                var above = ordered[slot - 128];
                Require(scene.Y[above] + scene.Height[above] * .5f == scene.Y[tile] - scene.Height[tile] * .5f,
                    "Vertically adjacent tiles lost their shared edge.");
            }
        }
        var left = tiles.Min(i => scene.X[i] - scene.Width[i] * .5f);
        var right = tiles.Max(i => scene.X[i] + scene.Width[i] * .5f);
        var top = tiles.Min(i => scene.Y[i] - scene.Height[i] * .5f);
        var bottom = tiles.Max(i => scene.Y[i] + scene.Height[i] * .5f);
        var cx = (left + right) * .5f;
        var cy = (top + bottom) * .5f;
        var original = stage.CaptureViewState();
        var samples = 0;
        var gaps = 0;
        foreach (var (zoom, offset) in new[] { (.25f, 0f), (.31f, .23f), (.42f, .46f), (.42f, .56f) })
        {
            var scale = .035f * zoom;
            var x = cx + offset / scale;
            stage.RestoreViewState(original with
            {
                ReferenceZoomScale = zoom, ReferenceTargetX = x, ReferenceTargetY = -cy,
                Zoom = VectorUnits.UnitsPerPixel * scale, CameraX = x, CameraY = cy
            });
            var pixels = CaptureStageGpuPixels(stage);
            var projection = stage.CaptureFrontProjection();
            var from = camera ? projection.Project(left, top) : stage.WorldToScreen(left, top);
            var to = camera ? projection.Project(right, bottom) : stage.WorldToScreen(right, bottom);
            var interior = Rectangle.FromLTRB((int)Math.Ceiling(from.X), (int)Math.Ceiling(from.Y),
                (int)Math.Floor(to.X), (int)Math.Floor(to.Y));
            Require(stage.ClientRectangle.Contains(interior) && interior.Width > 250 && interior.Height > 150,
                "Converted tile interior is outside the viewport.");
            if (offset == .46f)
            {
                using var software = new Bitmap(stage.Width, stage.Height, PixelFormat.Format32bppPArgb);
                using (var graphics = Graphics.FromImage(software))
                    RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
                var expected = software.GetPixel(interior.Left + 2, interior.Top + 2);
                Require(expected.B > expected.G && expected.B > expected.R, "Software rendering lost the converted tiles.");
                for (var y = interior.Top; y < interior.Bottom; y++)
                for (var column = interior.Left; column < interior.Right; column++)
                    if (software.GetPixel(column, y) != expected)
                        throw new InvalidOperationException($"Software tile seam at ({column}, {y}), camera={camera}.");
            }
            for (var row = interior.Top; row < interior.Bottom; row++)
            for (var column = interior.Left; column < interior.Right; column++)
            {
                var index = (row * stage.Width + column) * 4;
                // DarkSlateBlue is solid. Both the checkerboard and an exposed back face are lighter.
                if (pixels[index] <= pixels[index + 1] || pixels[index] <= pixels[index + 2]
                    || pixels[index] is < 70 or >= 160) gaps++;
                samples++;
            }
        }
        Console.WriteLine($"minecraft_converted_seams camera={camera} samples={samples} gaps={gaps}");
        Require(gaps == 0, "Converted bitmap tiles leaked background pixels under fractional zoom.");
        if (!camera) stage.RestoreViewState(original);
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
        var captures = stage.ShotPreviewCaptureCount;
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
            Require(samples.Count >= 8 && minimumDrawn >= (fixture is "large" or "converted" or "package_fit" ? stage.Scene.ObjectCount : 1_001)
                && stage.GpuAccelerationActive && (fixture == "base" || stage.RendersReferenceProjection)
                && stage.HasSelectedShotFrame && stage.LastFrameUsedDirect2D && renderer.BlockTileCacheDraws > draws
                && renderer.BlockTileCacheBuilds == builds && renderer.BlockTileBitmapUploads == uploads,
                $"{name} failed to navigate the populated camera workspace with warm terrain.");
            PaintStage(stage);
            if (fixture is "converted" or "package_fit" && captures > 0)
                Require(stage.ShotPreviewCaptureCount == captures, $"{name} regenerated the fixed camera monitor during editor navigation.");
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
        var sourceType = typeof(MainForm).GetNestedType("AnimationSource", System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Animation export source is unavailable.");
        var source = Activator.CreateInstance(sourceType, snapshot, scene.Id, null, canvas, null, assets, false, false, false);
        var export = RequireMethod(typeof(MainForm), "WithAnimationFrames",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).MakeGenericMethod(typeof(string));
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
        // Timestamp frame completion on the export thread, before the UI progress queue.
        Func<Func<int, Bitmap>, DubbingTimeline?, string> write = (render, dubbing) =>
            AnimationExport.Write(settings, destination, false, render, progress.Report, timeout.Token, dubbing);
        var task = AnimationExport.RunOnStaAsync(() => (string)export.Invoke(null,
            [settings, source, timeout.Token, write])!, timeout.Token);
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
