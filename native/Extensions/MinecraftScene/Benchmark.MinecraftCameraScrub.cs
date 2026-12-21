using System.Diagnostics;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private const int MinecraftScrubBlankFrame = 21;

    private static void RunMinecraftCameraScrubRegression(string directory, bool performance = false)
    {
        var section = Path.Combine(directory, "camera-scrub-section.json");
        var blocks = from x in Enumerable.Range(0, 48)
            from y in Enumerable.Range(0, 32)
            from z in new[] { 0, 16 }
            where z == 0 || (x + y) % 3 != 0
            select new { x, y, z, id = "test:stone" };
        File.WriteAllText(section, System.Text.Json.JsonSerializer.Serialize(new
        {
            bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 47, maxY = 31, maxZ = 31 },
            front = "maxZ", blocks
        }));
        var project = new VectorProject();
        var plan = MinecraftSectionImport.Prepare(section, directory, "", 16, false, default, editable: true);
        var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
        var shot = scene.AddShot("Terrain scrub", 32);
        var camera = SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Perspective,
            FocalLength = 50, Parallax = new SceneShotParallaxSettings { Enabled = true }
        };
        scene.UpdateShotAtFrame(shot.Id, 0, camera);
        for (var frame = 1; frame <= MinecraftScrubBlankFrame; frame++)
        {
            Require(scene.InsertShotTimelineKeyframe(shot.Id, frame), "Could not key the fixture camera.");
            scene.UpdateShotAtFrame(shot.Id, frame, camera with { X = 25 * frame });
        }
        scene.UpdateShotMicroMotion(shot.Id, new SceneShotMicroMotionSettings { Enabled = true }
            .WithHandheldDefaults(camera, scene.Canvas!.Width, scene.Canvas.Height));
        foreach (var track in scene.Timeline.Tracks.ToArray()) scene.Timeline.SetTrackDuration(track.Id, 32);
        Require(scene.DrawingScene.InsertTimelineBlankKeyframe(0, MinecraftScrubBlankFrame),
            "Could not add a blank terrain Cel to the camera scrub fixture.");
        Require(scene.DrawingScene.InsertTimelineBlankKeyframe(0, MinecraftScrubBlankFrame + 1),
            "Could not add a second, independently editable blank key.");

        RunExplicitGpuRegression(() =>
        {
            VerifyMinecraftCameraScrub(project, scene, "", "synthetic", checkBlankCel: true, performance: performance);
            VerifyMinecraftParallaxInteraction(project, scene, shot.Id, directory, performance);
            if (!performance) RunMinecraftPackageCameraRegression(performance: false);
        });
    }

    private static void RunMinecraftPackageCameraRegression(bool performance, bool tintBitmap = false,
        string? importDirectory = null)
    {
        var fixture = Environment.GetEnvironmentVariable("VECTOR_BENCH_MINECRAFT_SCRUB_PROJECT");
        if (string.IsNullOrWhiteSpace(fixture)) return;
        var (project, manifest) = ProjectPackageStore.OpenPackage(fixture);
        var scene = project.Scenes.Single(candidate => candidate.BlockGrid is not null && candidate.Shots.Count > 0);
        if (tintBitmap)
        {
            var drawing = scene.DrawingScene;
            var bitmap = drawing.GetActiveObjectIndices(0).ToArray()
                .Where(index => drawing.TryGetBitmapObjectData(index, out var data) && data.BlockGridKey is null)
                .OrderByDescending(index => drawing.Width[index] * drawing.Height[index])
                .FirstOrDefault(-1);
            if (bitmap < 0)
            {
                Console.WriteLine("minecraft_tinted_bitmap_skipped reason=no_foreground_bitmap");
                return;
            }
            TintMinecraftPlaybackBitmap(project, scene, bitmap);
        }
        var fixtureName = importDirectory is not null ? "package_fresh_bitmap" : tintBitmap ? "package_tinted_bitmap" : "package";
        VerifyMinecraftCameraScrub(project, scene, manifest, fixtureName,
            performance: performance, playbackOnly: tintBitmap, importDirectory: importDirectory);
    }

    private static void TintMinecraftPlaybackBitmap(VectorProject project, SceneDefinition scene, int bitmap)
    {
        Require(project.TryConvertDrawingObjectsToSymbol(scene.Id, [bitmap], 0, out _, out var instance),
            "Could not convert the package's foreground bitmap to a tintable instance.");
        var placed = instance!;
        placed.SetStateAtFrame(0, placed.EvaluateState(0) with
        {
            Filters = new SymbolFilters { ColorTransform = SymbolFlashColorTransform.FromTint(Color.CornflowerBlue.ToArgb(), .5f) }
        });
    }

    private static void VerifyMinecraftParallaxInteraction(VectorProject project, SceneDefinition scene, string shotId,
        string directory, bool performance)
    {
        // Use the imported point-sampled block artwork in two independently tinted,
        // overlapping instances. Their terrain lives inside a Symbol, as in the reported project.
        var terrain = scene.DrawingScene;
        var symbol = project.AddDrawingObject("Tinted terrain");
        var tiles = terrain.GetActiveObjectIndices(0);
        using (symbol.Scene.BeginBulkObjectAppend(tiles.Length, [0]))
            foreach (var index in tiles)
            {
                Require(terrain.TryGetBitmapObjectData(index, out var data), "Missing Minecraft texture in parallax fixture.");
                symbol.Scene.AddBitmapObject(0, new PointF(terrain.X[index], terrain.Y[index]), data);
            }
        var tint = new SymbolFilters { ColorTransform = SymbolFlashColorTransform.FromTint(Color.White.ToArgb(), .2f) };
        var foreground = scene.AddLayer(project, "Foreground tint");
        var overlay = scene.AddLayer(project, "Overlapping tint");
        foreach (var layer in new[] { foreground, overlay })
        {
            var offset = layer == foreground ? -800 : 800;
            Require(project.TryAddSceneInstance(scene.Id, symbol.Id, new PointF(offset, 0), 0, layer.Id, out var instance),
                "Could not place tinted terrain in the camera fixture.");
            var added = instance!;
            added.SetStateAtFrame(0, added.EvaluateState(0) with { Filters = tint, BlendMode = LayerBlendMode.Exclusion });
            scene.SetLayerParallax(layer.Id, layer == foreground ? 1200 : 0, enabled: true);
        }

        var camera = SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic, OrthographicSize = 14000,
            Parallax = new SceneShotParallaxSettings { Enabled = true, KeepSize = false }
        };
        var lastFrame = scene.FrameCount - 1;
        var shotTrack = scene.Timeline.FindTrackByTargetId(shotId)!;
        for (var frame = 0; frame <= lastFrame; frame++)
        {
            if (!shotTrack.EvaluateExposure(frame).IsKeyframe)
                Require(scene.InsertShotTimelineKeyframe(shotId, frame), "Could not key the continuously moving camera.");
            scene.UpdateShotAtFrame(shotId, frame, camera with { X = frame * 125, Y = frame * 40 });
        }
        scene.UpdateShotMicroMotion(shotId, new SceneShotMicroMotionSettings());
        var imageLayer = performance ? scene.AddLayer(project, "Imported bitmap") : null;
        if (imageLayer is not null)
        {
            Require(project.TryMoveSceneLayer(scene.Id, imageLayer.Id, 0), "Could not place the imported bitmap layer above the terrain.");
            scene.SetLayerParallax(imageLayer.Id, 600, enabled: true);
            var imageTrack = scene.Timeline.FindTrackByTargetId(imageLayer.Id)!;
            scene.Timeline.SetTrackDuration(imageTrack.Id, lastFrame + 1);
        }
        const int playbackFps = 30;
        project.TrySetPlaybackSettings(playbackFps, false, 0, lastFrame);

        using var form = new MainForm { ClientSize = new Size(1920, 1080), ShowInTaskbar = false };
        var formType = typeof(MainForm);
        ConfigureExperimental3DForRegression(form, enabled: false);
        form.Show();
        ((System.Windows.Forms.Timer)RequireField(formType, "_timer").GetValue(form)!).Stop();
        RequireMethod(formType, "LoadProjectDocument").Invoke(form, [project, ""]);
        ((WorkspaceTabs)RequireField(formType, "_workspaceTabs").GetValue(form)!).SelectedView = WorkspaceView.SceneEditor;
        RequireMethod(formType, "SelectScenePreservingHistory", [typeof(int)])
            .Invoke(form, [project.Scenes.ToList().IndexOf(scene)]);
        var stage = (StageControl)RequireField(formType, "_stage").GetValue(form)!;
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var timeline = (TimelineStrip)RequireField(formType, "_timeline").GetValue(form)!;
        var panel = (ShotDirectorPanel)RequireField(formType, "_shotDirectorPanel").GetValue(form)!;
        var monitor = (ShotPreviewOverlay)RequireField(formType, "_shotPreviewOverlay").GetValue(form)!;
        VerifyMinecraftArtworkScrub(scene, stage, timeline, renderer, checkBlankCel: true);
        if (imageLayer is not null)
            ImportMinecraftPlaybackBitmap(form, project, scene, stage, timeline, imageLayer, directory);
        timeline.SetActiveTabGroup(AnimationTimeline.ShotTabGroupId);
        Require(timeline.SelectSingleLayerTarget(shotId), "Could not select the moving camera.");
        var revealInspector = RequireMethod(formType, "RevealInspectorCategory");
        revealInspector.Invoke(form, [Enum.Parse(revealInspector.GetParameters()[0].ParameterType, "Camera"), "parallax regression"]);
        var editor = panel.ParallaxEditor;
        var disclosure = (ShotDirectorPanel.CameraSectionToggle)RequireField(typeof(CameraParallaxPanel), "_disclosure").GetValue(editor)!;
        if (!disclosure.Expanded) RequireMethod(typeof(ShotDirectorPanel.CameraSectionToggle), "OnClick").Invoke(disclosure, [EventArgs.Empty]);
        var diagram = (CameraDepthDiagram)RequireField(typeof(CameraParallaxPanel), "_diagram").GetValue(editor)!;
        panel.SetPreviewMode(ShotWorkspacePreviewMode.CameraView, enabled: true);
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
        timeline.CurrentFrame = 0;
        if (!monitor.Expanded) RequireMethod(formType, "ToggleShotPreview").Invoke(form, null);
        Application.DoEvents();
        Require(diagram.Visible && diagram.Enabled && monitor.Visible && monitor.Expanded,
            "The parallax diagram or expanded monitor was unavailable.");

        var renderMonitor = RequireMethod(formType, "RenderShotPreviewFrame");
        var history = (System.Collections.ICollection)RequireField(formType, "_sceneTimelineUndoStack").GetValue(form)!;
        var undoCount = history.Count;
        var down = RequireMethod(typeof(CameraDepthDiagram), "OnMouseDown");
        var move = RequireMethod(typeof(CameraDepthDiagram), "OnMouseMove");
        var up = RequireMethod(typeof(CameraDepthDiagram), "OnMouseUp");
        var depthY = RequireMethod(typeof(CameraDepthDiagram), "DepthY");
        var layerId = foreground.Id;
        float Depth() => scene.FindLayer(layerId)!.ParallaxDepth;
        MouseEventArgs Pointer(int y) => new(MouseButtons.Left, 1, diagram.Width / 2, y, 0);
        int StartDrag()
        {
            diagram.SelectLayer("");
            var y = (int)MathF.Round((float)depthY.Invoke(diagram, [Depth()])!);
            down.Invoke(diagram, [Pointer(y)]);
            Require(diagram.Capture && diagram.SelectedLayerId == layerId, "The drag did not capture the intended layer.");
            return y;
        }

        PaintStage(stage);
        renderMonitor.Invoke(form, null);
        Require(monitor.HasPreview && stage.LastFrameUsedDirect2D && stage.LastStats.DrawnObjects > 4000,
            "The tinted parallax fixture did not present both terrain instances with Direct2D.");
        if (stage.GpuAccelerationActive)
            Require(monitor.GpuPreviewActive, "The expanded planar monitor did not present on the Stage device.");
        if (imageLayer is not null)
        {
            scene.UpdateShotMicroMotion(shotId, new SceneShotMicroMotionSettings { Enabled = true }
                .WithHandheldDefaults(camera, scene.Canvas!.Width, scene.Canvas.Height));
        }
        try
        {
            VerifyMinecraftCameraPlayback(form, stage, timeline, monitor, renderer, scene.FindShot(shotId)!,
                0, lastFrame, playbackFps, "synthetic", performance);
        }
        finally
        {
            if (imageLayer is not null) scene.UpdateShotMicroMotion(shotId, new SceneShotMicroMotionSettings());
            timeline.CurrentFrame = 0;
            PaintStage(stage);
            renderMonitor.Invoke(form, null);
        }
        var start = StartDrag();
        var plans = stage.Reference3DRenderPlanBuildCount;
        var samples = new List<double>();
        var minVisible = int.MaxValue;
        foreach (var delta in new[] { 2, 4, 6, 8, 10, 12, 10, 8, 6, 4 })
        {
            var previousDepth = Depth();
            var previousFrame = monitor.FrameRevision;
            var startedAt = Stopwatch.GetTimestamp();
            move.Invoke(diagram, [Pointer(start + delta)]);
            PaintStage(stage);
            renderMonitor.Invoke(form, null);
            samples.Add(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            minVisible = Math.Min(minVisible, stage.LastStats.DrawnObjects);
            Require(previousDepth != Depth() && stage.LastFrameUsedDirect2D && stage.LastStats.DrawnObjects > 4000
                && monitor.HasPreview && monitor.FrameRevision > previousFrame,
                "A depth drag failed to update the visible terrain and the camera monitor.");
        }
        Require(stage.Reference3DRenderPlanBuildCount == plans, "A flat parallax drag rebuilt spatial render plans.");
        up.Invoke(diagram, [Pointer(start + 4)]);
        var committed = Depth();
        Require(!diagram.Capture && history.Count == undoCount + 1, "A depth drag must commit exactly one undo step.");
        start = StartDrag();
        move.Invoke(diagram, [Pointer(start + 6)]);
        Require(Depth() != committed, "The cancel check did not change depth before canceling.");
        diagram.CancelGesture();
        Require(!diagram.Capture && Depth() == committed && history.Count == undoCount + 1,
            "Canceling a drag failed to restore depth or changed the undo history.");

        if (monitor.GpuPreviewActive)
        {
            var toggleMonitor = RequireMethod(formType, "ToggleShotPreview");
            toggleMonitor.Invoke(form, null);
            renderMonitor.Invoke(form, null);
            Require(monitor.HasPreview && !monitor.GpuPreviewActive, "The collapsed monitor lost its bitmap preview.");
            toggleMonitor.Invoke(form, null);
            renderMonitor.Invoke(form, null);
            Require(monitor.GpuPreviewActive && stage.HasShotPreviewOutput(monitor.GpuWindow),
                "Reopening the expanded monitor did not recreate the GPU output.");
            // Finish any repaint queued by the resize before counting scrub-only paints.
            stage.Update();

            var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(timeline, null)!;
            var ruler = (Rectangle)layout.GetType().GetProperty("RulerBounds")!.GetValue(layout)!;
            var left = (int)layout.GetType().GetProperty("TrackLeft")!.GetValue(layout)!;
            MouseEventArgs AtFrame(int frame) => new(MouseButtons.Left, 1,
                left + frame * timeline.FrameWidth + timeline.FrameWidth / 2, ruler.Bottom - 3, 0);
            var paints = stage.RenderedFrameCount;
            var displayed = monitor.FrameRevision;
            RequireMethod(typeof(TimelineStrip), "OnMouseDown").Invoke(timeline, [AtFrame(2)]);
            try
            {
                stage.Update();
                renderMonitor.Invoke(form, null);
                Require(stage.Frame == 2 && monitor.FrameRevision > displayed && stage.RenderedFrameCount == paints,
                    $"Expanded scrub frame={stage.Frame}, monitor updates={monitor.FrameRevision - displayed}, backdrop paints={stage.RenderedFrameCount - paints}.");
            }
            finally { RequireMethod(typeof(TimelineStrip), "OnMouseUp").Invoke(timeline, [AtFrame(2)]); }
            PaintStage(stage);
            Require(stage.RenderedFrameCount > paints, "Releasing the playhead did not restore Stage painting.");
            timeline.CurrentFrame = 0;
        }

        Console.WriteLine(FormattableString.Invariant(
            $"minecraft_parallax_drag min_visible={minVisible} viewport={stage.Width}x{stage.Height} monitor={monitor.PreviewPixelSize.Width}x{monitor.PreviewPixelSize.Height} gpu={stage.GpuAccelerationActive} avg_ms={samples.Average():0.###} p95_ms={P95(samples):0.###} max_ms={samples.Max():0.###}"));
        if (performance) ReportMinecraftBudget("parallax_drag", samples, 1000d / playbackFps, 100);

        static double P95(IEnumerable<double> values)
        {
            var sorted = values.Order().ToArray();
            return sorted[(int)Math.Ceiling(sorted.Length * .95) - 1];
        }
    }

    private static void VerifyMinecraftCameraPlayback(MainForm form, StageControl stage, TimelineStrip timeline,
        ShotPreviewOverlay monitor, Direct2DStageRenderer renderer, SceneShotDefinition shot,
        int startFrame, int endFrame, decimal timelineFps, string fixture, bool performance)
    {
        var formType = typeof(MainForm);
        var picture = (PictureBox)RequireField(typeof(ShotPreviewOverlay), "_picture").GetValue(monitor)!;
        var monitorFrames = new HashSet<int>();
        var cameraSamples = new Dictionary<long, long>();
        var timelineFrames = new HashSet<int>();
        var observing = stage.ShotPreviewMode == ShotWorkspacePreviewMode.ObserveCamera;
        var stageFrames = new HashSet<int>();
        var outlines = new HashSet<ShotFramingGizmoGeometry>();
        var tileBuilds = renderer.BlockTileCacheBuilds;
        var tileUploads = renderer.BlockTileBitmapUploads;
        var heldPaints = 0;
        void RecordObservedFrame(object? sender, EventArgs args)
        {
            if (!timeline.IsPlaying || !stage.PlaybackActive || !monitor.Visible || !monitor.HasPreview
                || stage.ShotPreviewMode != ShotWorkspacePreviewMode.ObserveCamera
                || !stage.HasSelectedShotFrame || stage.LastStats.DrawnObjects == 0
                || !stage.TryGetShotFramingGizmoGeometry(out var outline)) return;
            stageFrames.Add(stage.Frame);
            outlines.Add(outline);
            heldPaints += stage.LastDirect2DBaseFrameCacheReuses;
        }
        var cameraFps = (double)shot.PlaybackFps;
        var firstExpected = (long)Math.Round(shot.SamplePlaybackTime(startFrame / (double)timelineFps) * cameraFps);
        // Playback stops as soon as it applies the final timeline frame.
        var endExclusive = (long)decimal.Ceiling(endFrame * shot.PlaybackFps / timelineFps);
        var presented = 0;
        var playbackTrace = new List<(int Frame, double Prepare, double Record, double Composite, long Builds, long Uploads, long Time)>();
        void RecordMonitorFrame()
        {
            if (!timeline.IsPlaying) return;
            var (frame, sampleTime) = form.LastCapturedShotSample;
            monitorFrames.Add(frame);
            presented++;
            var now = Stopwatch.GetTimestamp();
            cameraSamples.TryAdd((long)Math.Round(sampleTime * cameraFps), now);
            if (fixture == "package")
                playbackTrace.Add((frame, stage.LastShotPreviewPrepareMilliseconds, renderer.LastShotPreviewSceneRecordMilliseconds,
                    renderer.LastShotPreviewCompositeMilliseconds, renderer.BlockTileCacheBuilds, renderer.BlockTileBitmapUploads, now));
        }
        EventHandler gpuPresented = (_, _) => RecordMonitorFrame();
        object? presentedImage = null;
        PaintEventHandler picturePainted = (_, _) =>
        {
            if (!timeline.IsPlaying || picture.Image is null || ReferenceEquals(presentedImage, picture.Image)) return;
            presentedImage = picture.Image;
            RecordMonitorFrame();
        };
        PaintEventHandler timelinePainted = (_, _) =>
        {
            if (timeline.IsPlaying) timelineFrames.Add(timeline.CurrentFrame);
        };
        var toggle = RequireMethod(formType, "TogglePlayback");
        var stop = RequireMethod(formType, "StopPlayback");
        timeline.CurrentFrame = startFrame;
        var tileDraws = renderer.BlockTileCacheDraws;
        var gpuMonitor = monitor.GpuPreviewActive;
        if (observing) stage.FrameRendered += RecordObservedFrame;
        monitor.GpuFramePresented += gpuPresented;
        picture.Paint += picturePainted;
        timeline.Paint += timelinePainted;
        var wall = Stopwatch.StartNew();
        try
        {
            toggle.Invoke(form, null);
            Require(timeline.IsPlaying, "Camera playback did not start.");
            var timeout = TimeSpan.FromSeconds(Math.Max(6d, 3d * (endFrame - startFrame + 1) / (double)timelineFps));
            while (timeline.IsPlaying && timeline.CurrentFrame < endFrame && wall.Elapsed < timeout)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
        }
        finally
        {
            wall.Stop();
            if (observing) stage.FrameRendered -= RecordObservedFrame;
            monitor.GpuFramePresented -= gpuPresented;
            picture.Paint -= picturePainted;
            timeline.Paint -= timelinePainted;
            stop.Invoke(form, null);
        }
        var timestamps = cameraSamples.Values.Order().ToArray();
        for (var i = 1; i < playbackTrace.Count; i++)
        {
            var previous = playbackTrace[i - 1];
            var current = playbackTrace[i];
            if (current.Builds == previous.Builds && current.Uploads == previous.Uploads
                && current.Time - previous.Time < 2 * Stopwatch.Frequency / cameraFps) continue;
            Console.WriteLine($"minecraft_playback_step frame={current.Frame} gap={Stopwatch.GetElapsedTime(previous.Time, current.Time).TotalMilliseconds:F2} prepare={current.Prepare:F2} record={current.Record:F2} composite={current.Composite:F2} builds={current.Builds - previous.Builds} uploads={current.Uploads - previous.Uploads}");
        }
        var gaps = timestamps.Zip(timestamps.Skip(1),
            (from, to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds).ToArray();
        var expected = Math.Max(0, endExclusive - firstExpected);
        var presentedInRange = cameraSamples.Keys.Count(sample => sample >= firstExpected && sample < endExclusive);
        var slowGaps = gaps.Count(gap => gap > 1000d / cameraFps);
        Console.WriteLine(FormattableString.Invariant(
            $"minecraft_moving_camera_playback fixture={fixture} timeline_fps={timelineFps} camera_fps={cameraFps} display_hz={form.ShotPreviewDisplayRefreshHz:0.##} range={startFrame}-{endFrame} end={timeline.CurrentFrame} timeline_painted={timelineFrames.Count} monitor_timeline_frames={monitorFrames.Count} monitor_gpu={monitor.GpuPreviewActive} monitor_size={monitor.PreviewPixelSize.Width}x{monitor.PreviewPixelSize.Height} micro_motion={shot.MicroMotion.Enabled} camera_samples_expected={expected} camera_samples_presented={cameraSamples.Count} camera_samples_missing={expected - presentedInRange} monitor_presents={presented} slow_gaps={slowGaps}/{gaps.Length} max_gap_ms={gaps.DefaultIfEmpty().Max():0.###} tile_draws={renderer.BlockTileCacheDraws - tileDraws} wall_ms={wall.Elapsed.TotalMilliseconds:0.###}"));
        if (performance && gaps.Length > 0)
            ReportMinecraftBudget(fixture + "_moving_camera_playback_gap", gaps, 2 * 1000d / cameraFps, 130);
        Require(timeline.CurrentFrame >= endFrame, $"Moving-camera playback stopped at {timeline.CurrentFrame} of {endFrame}.");
        var minimumFrames = (int)Math.Ceiling((endFrame - startFrame) * 0.75);
        if (observing)
        {
            Console.WriteLine($"minecraft_observed_camera fixture={fixture} stage_frames={stageFrames.Count} outlines={outlines.Count} viewport={stage.Width}x{stage.Height} direct2d={stage.LastFrameUsedDirect2D} cached_paints={heldPaints} tile_builds={renderer.BlockTileCacheBuilds - tileBuilds} uploads={renderer.BlockTileBitmapUploads - tileUploads}");
            Require(stageFrames.Count >= minimumFrames && outlines.Count > 1,
                "The moving camera monitor left the Stage framing gizmo frozen during playback.");
            Require(renderer.BlockTileCacheBuilds - tileBuilds < stageFrames.Count,
                "Observing the moving camera rebuilt terrain on every Stage frame.");
        }
        Require(timelineFrames.Count >= minimumFrames && monitorFrames.Count >= minimumFrames,
            $"The playhead or moving camera painted fewer than {minimumFrames} distinct playback frames.");
        if (gpuMonitor)
            Require(renderer.BlockTileCacheDraws - tileDraws >= minimumFrames,
                "Moving the camera did not retain native terrain batching.");
    }
    private static int ImportMinecraftPlaybackBitmap(MainForm form, VectorProject project, SceneDefinition scene,
        StageControl stage, TimelineStrip timeline, SceneLayerDefinition imageLayer, string directory, string fixture = "large_bitmap")
    {
        var path = Path.Combine(directory, fixture + ".png");
        using (var bitmap = new Bitmap(3058, 1836, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(Color.Transparent);
            using var brush = new SolidBrush(Color.FromArgb(168, 210, 30, 80));
            graphics.FillEllipse(brush, 48, 48, 2962, 1740);
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }

        var formType = typeof(MainForm);
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        timeline.CurrentFrame = 0;
        RequireMethod(formType, "ChangeBlockSceneEditingMode").Invoke(form, [true]);
        Require(timeline.SelectSingleLayerTarget(imageLayer.Id), "Could not select the bitmap layer.");
        var import = RequireMethod(formType, "ImportImageAssetsBatchAsync");
        Func<IReadOnlyList<ImageBatchFile>, ImageBatchImportSelection?> chooseSettings = files =>
            new ImageBatchImportSelection(BitmapImageImportSettings.Default, files.Select(file => file.Path).ToArray());
        Action<int, int, string> report = (_, _, _) => { };
        Func<bool> cancelled = () => false;
        Console.WriteLine($"minecraft_{fixture} stage=import");
        var importTask = (Task)import.Invoke(form, [new[] { path }, chooseSettings, report, cancelled])!;
        var elapsed = Stopwatch.StartNew();
        while (!importTask.IsCompleted && elapsed.Elapsed < TimeSpan.FromSeconds(10))
        {
            Application.DoEvents();
            Thread.Sleep(1);
        }
        Require(importTask.IsCompleted, "Large bitmap import did not complete within 10 seconds.");
        importTask.GetAwaiter().GetResult();
        var importMilliseconds = elapsed.Elapsed.TotalMilliseconds;
        var asset = project.ImageAssets.Single(item => item.OriginalSourcePath == path);
        Console.WriteLine($"minecraft_{fixture} stage=place_fit");
        var before = scene.DrawingScene.ObjectCount;
        Require(RequireMethod(formType, "CompleteImageBatchPlacement").Invoke(form, [new[] { asset.Id }, 1]) is true,
            "Large bitmap import did not auto-place in the terrain scene.");
        RequireMethod(formType, "FitSelectedBitmapsToCanvas").Invoke(form, null);
        PaintStage(stage);
        Console.WriteLine(FormattableString.Invariant(
            $"minecraft_{fixture} import_ms={importMilliseconds:0.###} place_fit_paint_ms={elapsed.Elapsed.TotalMilliseconds - importMilliseconds:0.###}"));
        var drawing = scene.DrawingScene;
        Require(drawing.ObjectCount == before + 1 && drawing.TryGetBitmapObjectData(before, out var data)
            && data.ImageAssetId == asset.Id && drawing.Width[before] <= stage.CanvasWorldWidth
            && drawing.Height[before] <= stage.CanvasWorldHeight && drawing.IsObjectActive(before, scene.FrameCount - 1),
            "The large bitmap did not survive placement and fitting to the canvas.");
        VerifyMinecraftBitmapDrag(form, stage, drawing, before, fixture);
        Console.WriteLine($"minecraft_{fixture} stage=playback");
        return before;
    }

    private static void VerifyMinecraftBitmapDrag(MainForm form, StageControl stage, VectorScene drawing, int index,
        string fixture)
    {
        var formType = typeof(MainForm);
        RequireMethod(formType, "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.ObjectSelect]);
        var down = RequireMethod(typeof(StageControl), "OnMouseDown");
        var move = RequireMethod(typeof(StageControl), "OnMouseMove");
        var flush = RequireMethod(formType, "FlushLineDragPreview");
        var up = RequireMethod(typeof(StageControl), "OnMouseUp");
        var original = new PointF(drawing.X[index], drawing.Y[index]);
        var start = Point.Round(stage.WorldToScreen(original.X, original.Y));
        Require(stage.ClientRectangle.Contains(start), "The imported bitmap must be visible before dragging.");
        if (fixture == "large_bitmap")
            Require(stage.UnderlayScene?.RequiresIsolatedLayerCompositing == true,
                "The synthetic bitmap fixture lost its tinted terrain underlay.");
        PaintStage(stage);
        Require(stage.LastFrameUsedDirect2D && stage.LastStats.TileDraws > 0,
            "The bitmap drag fixture needs hardware Direct2D and batched terrain before movement.");

        var samples = new List<double>();
        int delta = 0;
        MouseEventArgs Pointer() => new(MouseButtons.Left, 1, start.X + delta, start.Y, 0);
        Console.WriteLine($"minecraft_{fixture} stage=drag");
        down.Invoke(stage, [Pointer()]);
        try
        {
            for (var step = 1; step <= 12; step++)
            {
                delta = step * 8;
                var rendered = stage.RenderedFrameCount;
                var started = Stopwatch.GetTimestamp();
                move.Invoke(stage, [Pointer()]);
                var movedAt = Stopwatch.GetTimestamp();
                flush.Invoke(form, null);
                var flushedAt = Stopwatch.GetTimestamp();
                var paintedDuringInput = stage.RenderedFrameCount - rendered;
                if (paintedDuringInput == 0) PaintStage(stage);
                samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                if (step == 1)
                    Console.WriteLine(FormattableString.Invariant(
                        $"minecraft_{fixture}_first_drag elapsed_ms={samples[0]:0.###} move_ms={Stopwatch.GetElapsedTime(started, movedAt).TotalMilliseconds:0.###} flush_ms={Stopwatch.GetElapsedTime(movedAt, flushedAt).TotalMilliseconds:0.###} input_paints={paintedDuringInput} handler_ms={stage.LastDragFirstMoveHandlerMilliseconds:0.###} undo_ms={stage.LastDragSnapshotMilliseconds:0.###} materialize_ms={stage.LastDragMaterializeMilliseconds:0.###} render_ms={stage.LastFrameRenderMilliseconds:0.###} commands_ms={stage.LastDirect2DCommandMilliseconds:0.###} present_ms={stage.LastDirect2DPresentMilliseconds:0.###}"));
                Require(stage.SelectionMoveOrigins.ContainsKey(index) && drawing.X[index] > original.X
                    && stage.LastFrameUsedDirect2D && stage.LastStats.TileDraws > 0,
                    $"Dragging the foreground PNG lost its origin feedback, GPU compositing, or terrain batching: "
                    + $"step={step}, selected=[{string.Join(',', stage.SelectedObjects)}], expected={index}, "
                    + $"origin={stage.SelectionMoveOrigins.ContainsKey(index)}, dx={drawing.X[index] - original.X}, "
                    + $"direct2d={stage.LastFrameUsedDirect2D}, tiles={stage.LastStats.TileDraws}.");
            }
        }
        finally { up.Invoke(stage, [Pointer()]); }
        Require(!stage.SelectionMoveFeedbackActive && drawing.X[index] > original.X,
            "Releasing the foreground bitmap failed to commit its position and clear drag feedback.");
        ReportMinecraftBudget(fixture + "_drag", samples, MinecraftInteractiveBudget, 100);
    }

    private static void VerifyMinecraftArtworkScrub(SceneDefinition scene, StageControl stage,
        TimelineStrip timeline, Direct2DStageRenderer renderer, bool checkBlankCel, bool performance = false)
    {
        using var inputScope = new ShotScrubInputScope(timeline);
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        Require(timeline.SelectSingleLayerTarget(scene.Layers[0].Id), "Could not select the terrain layer for artwork scrub.");
        timeline.FrameWidth = TimelineStrip.MinimumFrameCellWidth;
        timeline.CurrentFrame = 0;
        Application.DoEvents();
        Require(ReferenceEquals(stage.Scene, scene.DrawingScene) && stage.UnderlayScene is { ObjectCount: > 0 }
            && !stage.HasSelectedShotFrame, "The artwork scrub needs editable terrain and a composed Symbol underlay.");
        var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(timeline, null)!;
        var ruler = (Rectangle)layout.GetType().GetProperty("RulerBounds")!.GetValue(layout)!;
        var left = (int)layout.GetType().GetProperty("TrackLeft")!.GetValue(layout)!;
        var mouseDown = RequireMethod(typeof(TimelineStrip), "OnMouseDown");
        var mouseMove = RequireMethod(typeof(TimelineStrip), "OnMouseMove");
        var mouseUp = RequireMethod(typeof(TimelineStrip), "OnMouseUp");
        MouseEventArgs Pointer(int frame) => new(MouseButtons.Left, 1,
            left + frame * timeline.FrameWidth + timeline.FrameWidth / 2, ruler.Bottom - 3, 0);

        mouseDown.Invoke(timeline, [Pointer(1)]);
        try
        {
            Require(timeline.IsScrubbingPlayhead && stage.Frame == 1, "Could not start dragging the artwork playhead.");
            mouseMove.Invoke(timeline, [Pointer(2)]);
            mouseMove.Invoke(timeline, [Pointer(1)]);
            PaintStage(stage);
            var underlay = stage.UnderlayScene!;
            var geometry = underlay.GeometryRevision;
            var visibleTerrain = stage.Scene.GetActiveObjectIndices(1).Length;
            var renderedObjects = stage.LastStats.DrawnObjects;
            var builds = renderer.BlockTileCacheBuilds;
            var draws = renderer.BlockTileCacheDraws;
            var batchedTerrain = renderer.DrewBlockTilesThisFrame;
            var samples = new List<double>();
            var exposure = MinecraftArtworkExposure(scene, 1);
            var exposureChanges = 0;
            foreach (var frame in Enumerable.Range(2, 18).Concat(Enumerable.Range(1, 18).Reverse()))
            {
                var nextExposure = MinecraftArtworkExposure(scene, frame);
                if (nextExposure != exposure) exposureChanges++;
                var painted = stage.RenderedFrameCount;
                var started = Stopwatch.GetTimestamp();
                mouseMove.Invoke(timeline, [Pointer(frame)]);
                WaitForMinecraftStagePresentation(stage, painted);
                samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                Require(stage.Frame == frame && stage.RenderedFrameCount > painted
                    && (nextExposure != exposure || stage.LastStats.DrawnObjects == renderedObjects),
                    $"The artwork scrub failed to present frame {frame} with the held artwork: "
                    + $"actual={stage.Frame}, timeline={timeline.CurrentFrame}, painted={stage.RenderedFrameCount - painted}, "
                    + $"objects={stage.LastStats.DrawnObjects}/{renderedObjects}, direct2d={stage.LastFrameUsedDirect2D}.");
                if (nextExposure == exposure)
                    Require(ReferenceEquals(stage.UnderlayScene, underlay) && underlay.GeometryRevision == geometry,
                        "Dragging within the same exposure rebuilt the Symbol underlay.");
                exposure = nextExposure;
                underlay = stage.UnderlayScene!;
                geometry = underlay.GeometryRevision;
                renderedObjects = stage.LastStats.DrawnObjects;
            }
            Console.WriteLine(FormattableString.Invariant(
                $"minecraft_artwork_scrub frames={samples.Count} visible={renderedObjects} viewport={stage.Width}x{stage.Height} direct2d={stage.LastFrameUsedDirect2D} tiles={renderer.BlockTileCacheDraws - draws} builds={renderer.BlockTileCacheBuilds - builds} avg_ms={samples.Average():0.###} p95_ms={samples.Order().ElementAt((int)Math.Ceiling(samples.Count * .95) - 1):0.###} max_ms={samples.Max():0.###}"));
            if (performance) ReportMinecraftBudget("mixed_artwork_scrub", samples, MinecraftInteractiveBudget, 100);
            if (batchedTerrain)
                Require(renderer.BlockTileCacheBuilds - builds <= exposureChanges
                    && renderer.BlockTileCacheDraws - draws >= samples.Count,
                    "The artwork scrub did not reuse the terrain chunks.");

            if (checkBlankCel)
            {
                var painted = stage.RenderedFrameCount;
                mouseMove.Invoke(timeline, [Pointer(MinecraftScrubBlankFrame)]);
                WaitForMinecraftStagePresentation(stage, painted);
                Require(stage.Frame == MinecraftScrubBlankFrame
                    && stage.Scene.GetActiveObjectIndices(stage.Frame).Length < visibleTerrain
                    && stage.LastStats.DrawnObjects < renderedObjects,
                    "The artwork scrub retained populated terrain after reaching a blank Cel.");
                painted = stage.RenderedFrameCount;
                mouseMove.Invoke(timeline, [Pointer(1)]);
                WaitForMinecraftStagePresentation(stage, painted);
                Require(stage.Frame == 1 && stage.LastStats.DrawnObjects == renderedObjects,
                    "The artwork scrub failed to restore populated terrain after reversing direction.");
            }
        }
        finally { mouseUp.Invoke(timeline, [Pointer(5)]); }
        Require(!timeline.IsScrubbingPlayhead && stage.HeldBlockScrubFrame is null
            && timeline.CurrentFrame == 5 && stage.Frame == 5,
            "Releasing the playhead failed to settle the artwork scrub.");
    }

    private static void WaitForMinecraftStagePresentation(StageControl stage, long before)
    {
        var started = Stopwatch.GetTimestamp();
        while (stage.RenderedFrameCount == before && Stopwatch.GetElapsedTime(started).TotalMilliseconds < 500)
        {
            Application.DoEvents();
            if (stage.RenderedFrameCount == before) Thread.Sleep(1);
        }
        Require(stage.RenderedFrameCount > before, "The requested Minecraft stage frame did not present.");
    }

    private static int MinecraftArtworkExposure(SceneDefinition scene, int frame) => scene.Layers
        .Select(layer => scene.DrawingScene.Timeline.FindTrackByTargetId(layer.Id))
        .OfType<AnimationTimelineTrack>()
        .Select(track => frame >= track.Duration ? track.Duration : track.EvaluateExposure(frame).SourceKeyframeFrame)
        .DefaultIfEmpty(0).Max();

    private static void VerifyMinecraftCameraScrub(VectorProject project, SceneDefinition scene, string manifest,
        string fixture, bool checkBlankCel = false, bool performance = false, bool playbackOnly = false,
        string? importDirectory = null)
    {
        using var form = new MainForm
        {
            ClientSize = new Size(1920, 1080), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = Point.Empty
        };
        ConfigureExperimental3DForRegression(form, enabled: false);
        form.Show();
        ((System.Windows.Forms.Timer)RequireField(typeof(MainForm), "_timer").GetValue(form)!).Stop();
        RequireMethod(typeof(MainForm), "LoadProjectDocument").Invoke(form, [project, manifest]);
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        tabs.SelectedView = WorkspaceView.SceneEditor;
        RequireMethod(typeof(MainForm), "SelectScenePreservingHistory", [typeof(int)])
            .Invoke(form, [project.Scenes.ToList().IndexOf(scene)]);
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        using var inputScope = new ShotScrubInputScope(timeline);
        var panel = (ShotDirectorPanel)RequireField(typeof(MainForm), "_shotDirectorPanel").GetValue(form)!;
        var overlay = (ShotPreviewOverlay)RequireField(typeof(MainForm), "_shotPreviewOverlay").GetValue(form)!;
        var layoutMethod = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes);
        var mouseDown = RequireMethod(typeof(TimelineStrip), "OnMouseDown");
        var mouseMove = RequireMethod(typeof(TimelineStrip), "OnMouseMove");
        var mouseUp = RequireMethod(typeof(TimelineStrip), "OnMouseUp");
        var renderMonitor = RequireMethod(typeof(MainForm), "RenderShotPreviewFrame");
        var renderPlanEpoch = RequireField(typeof(StageControl), "_reference3DRenderPlanEpoch");
        static int BlockCount(VectorScene drawing, int frame, SceneCompositionResult? composition = null)
        {
            var count = 0;
            foreach (var index in drawing.GetActiveObjectIndices(frame))
            {
                if (composition is not null && (!composition.TryGetOwner(index, out var owner)
                    || !string.IsNullOrEmpty(owner.InstanceId))) continue;
                if (drawing.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey is >= 0) count++;
            }
            return count;
        }
        if (fixture == "package" && performance)
        {
            form.WindowState = FormWindowState.Maximized;
            Application.DoEvents();
            VerifyMinecraftPackageNavigation(form, stage, renderer);
            form.WindowState = FormWindowState.Normal;
            Application.DoEvents();
        }
        Require(scene.FrameCount > MinecraftScrubBlankFrame,
            "The camera scrub fixture must expose at least 22 frames.");
        if (!playbackOnly && scene.Instances.Count > 0)
            VerifyMinecraftArtworkScrub(scene, stage, timeline, renderer, checkBlankCel, performance);
        timeline.FrameWidth = TimelineStrip.MinimumFrameCellWidth;
        var shot = scene.Shots.First(candidate => candidate.Settings.PinsPlanarRotation
            && candidate.DurationFrames > MinecraftScrubBlankFrame);
        string? importedAssetId = null;
        if (importDirectory is not null)
        {
            var imageLayer = scene.AddLayer(project, "New foreground bitmap");
            Require(project.TryMoveSceneLayer(scene.Id, imageLayer.Id, 0), "Could not place the new bitmap above the terrain.");
            scene.SetLayerParallax(imageLayer.Id, 600, enabled: true);
            var track = scene.Timeline.FindTrackByTargetId(imageLayer.Id)!;
            scene.Timeline.SetTrackDuration(track.Id, scene.FrameCount);
            var bitmap = ImportMinecraftPlaybackBitmap(form, project, scene, stage, timeline, imageLayer, importDirectory, fixture);
            VerifyMinecraftPackageNavigation(form, stage, renderer, fixture);
            Require(scene.DrawingScene.TryGetBitmapObjectData(bitmap, out var bitmapData), "The imported bitmap is missing.");
            importedAssetId = bitmapData.ImageAssetId;
            TintMinecraftPlaybackBitmap(project, scene, bitmap);
            scene.UpdateShotPlaybackFps(shot.Id, 60);
            foreach (var frame in shot.StateKeyframes.Select(key => key.Frame).Prepend(0).Distinct().ToArray())
            {
                var settings = shot.EvaluateSettings(frame);
                if (!settings.Parallax.Enabled)
                    scene.UpdateShotAtFrame(shot.Id, frame, settings with
                    {
                        Parallax = settings.Parallax with { Enabled = true }
                    });
            }
            if (!shot.MicroMotion.Enabled)
                scene.UpdateShotMicroMotion(shot.Id, new SceneShotMicroMotionSettings { Enabled = true }
                    .WithHandheldDefaults(shot.Settings, scene.Canvas!.Width, scene.Canvas.Height));
            RequireMethod(typeof(MainForm), "RebuildSceneComposition", [typeof(bool), typeof(bool)])
                .Invoke(form, [false, false]);
        }
        if (performance && (fixture == "package" || playbackOnly || importDirectory is not null))
        {
            timeline.SetActiveTabGroup(AnimationTimeline.ShotTabGroupId);
            Require(timeline.SelectSingleLayerTarget(shot.Id), "Could not select the project camera for playback.");
            panel.SetPreviewMode(ShotWorkspacePreviewMode.CameraView, enabled: true);
            stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
            var toggleMonitor = RequireMethod(typeof(MainForm), "ToggleShotPreview");
            var wasExpanded = overlay.Expanded;
            if (!wasExpanded) toggleMonitor.Invoke(form, null);
            Application.DoEvents();
            Require(overlay.Visible && overlay.Expanded, "The project camera monitor was unavailable.");
            if (playbackOnly || importDirectory is not null)
                Require(stage.Scene.HasSymbolFilters && stage.GpuAccelerationActive && overlay.GpuPreviewActive,
                    "The tinted bitmap playback fixture needs a color group and a Direct2D camera monitor.");
            var range = scene.GetShotRange(shot.Id);
            if (importedAssetId is not null)
            {
                Require(shot.EvaluateSettings(range.StartFrame).Parallax.Enabled && shot.MicroMotion.Enabled,
                    "The fresh bitmap playback fixture needs active parallax and micro motion.");
                Require(stage.Scene.GetActiveObjectIndices(stage.Frame).ToArray().Any(index =>
                        stage.Scene.TryGetBitmapObjectData(index, out var data) && data.ImageAssetId == importedAssetId),
                    "The newly imported bitmap is missing from the composed camera source.");
                Console.WriteLine($"minecraft_{fixture} bitmap_asset={importedAssetId} parallax=True micro_motion=True");
            }
            try
            {
                VerifyMinecraftCameraPlayback(form, stage, timeline, overlay, renderer, shot, range.StartFrame, range.EndFrame,
                    project.PlaybackFps, fixture, performance: true);
            }
            finally
            {
                if (!wasExpanded && overlay.Expanded) toggleMonitor.Invoke(form, null);
            }
            if (playbackOnly) return;
        }
        foreach (var group in new[] { AnimationTimeline.ShotTabGroupId, AnimationTimeline.AllTabGroupId })
        {
            timeline.SetActiveTabGroup(group);
            Require(timeline.SelectSingleLayerTarget(shot.Id), $"Could not select the camera in {group}.");
            foreach (var mode in new[] { ShotWorkspacePreviewMode.ObserveCamera, ShotWorkspacePreviewMode.CameraView })
            {
                panel.SetPreviewMode(mode, enabled: true);
                stage.SetShotWorkspacePreviewMode(mode);
                timeline.CurrentFrame = 0;
                Application.DoEvents();
                Require(stage.ShotPreviewMode == mode, $"Could not enter {mode} in {group}.");
                var layout = layoutMethod.Invoke(timeline, null)!;
                var ruler = (Rectangle)layout.GetType().GetProperty("RulerBounds")!.GetValue(layout)!;
                var left = (int)layout.GetType().GetProperty("TrackLeft")!.GetValue(layout)!;
                MouseEventArgs Pointer(int frame) => new(MouseButtons.Left, 1,
                    left + frame * timeline.FrameWidth + timeline.FrameWidth / 2, ruler.Bottom - 3, 0);

                mouseDown.Invoke(timeline, [Pointer(2)]);
                Require(timeline.IsScrubbingPlayhead && stage.Frame == 2, $"Could not start the drag in {group} / {mode}.");
                try
                {
                    PaintStage(stage);
                    renderMonitor.Invoke(form, null);
                    var epoch = (long)renderPlanEpoch.GetValue(stage)!;
                    var frameSamples = new List<double>();
                    var monitorSamples = new List<double>();
                    var builds = renderer.BlockTileCacheBuilds;
                    var draws = renderer.BlockTileCacheDraws;
                    var composition = stage.Scene;
                    var compositionChanges = 0;
                    var exposure = MinecraftArtworkExposure(scene, stage.Frame);
                    var exposureChanges = 0;
                    var minVisibleObjects = int.MaxValue;
                    var maxVisibleObjects = 0;
                    var gpu = stage.GpuAccelerationActive;
                    foreach (var frame in Enumerable.Range(3, 18).Concat(Enumerable.Range(1, 19).Reverse()))
                    {
                        var nextExposure = MinecraftArtworkExposure(scene, frame);
                        var stepEpoch = (long)renderPlanEpoch.GetValue(stage)!;
                        var stepBuilds = renderer.BlockTileCacheBuilds;
                        var started = Stopwatch.GetTimestamp();
                        var painted = stage.RenderedFrameCount;
                        mouseMove.Invoke(timeline, [Pointer(frame)]);
                        if (stage.RenderedFrameCount == painted) PaintStage(stage);
                        frameSamples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                        if (!ReferenceEquals(stage.Scene, composition)) compositionChanges++;
                        if (nextExposure == exposure)
                        {
                            Require(ReferenceEquals(stage.Scene, composition) && (long)renderPlanEpoch.GetValue(stage)! == stepEpoch,
                                $"The {group} / {mode} drag invalidated unchanged terrain at frame {frame}.");
                        }
                        else
                        {
                            exposureChanges++;
                            Require(BlockCount(stage.Scene, frame, stage.SceneCompositionResult) == BlockCount(scene.DrawingScene, frame),
                                $"The {group} / {mode} drag presented the wrong terrain exposure at frame {frame}.");
                        }
                        composition = stage.Scene;
                        minVisibleObjects = Math.Min(minVisibleObjects, stage.LastStats.DrawnObjects);
                        maxVisibleObjects = Math.Max(maxVisibleObjects, stage.LastStats.DrawnObjects);
                        Require(stage.Frame == frame && stage.RenderedFrameCount > painted && stage.HasSelectedShotFrame,
                            $"The {group} / {mode} drag did not present camera frame {frame}.");
                        Require(scene.TryEvaluateShotSettings(shot.Id, frame, out var settings)
                            && stage.ShotFramingGizmoSettings == settings && stage.LastStats.DrawnObjects > 0,
                            $"The {group} / {mode} drag lost the camera pose or visible artwork at frame {frame}.");
                        started = Stopwatch.GetTimestamp();
                        renderMonitor.Invoke(form, null);
                        monitorSamples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                        if (nextExposure == exposure && gpu
                            && (mode == ShotWorkspacePreviewMode.CameraView || !stage.Scene.HasSymbolFilters))
                            Require(renderer.BlockTileCacheBuilds == stepBuilds,
                                $"The {group} / {mode} drag rebuilt warmed terrain batches at frame {frame}.");
                        exposure = nextExposure;
                    }
                    Require(overlay.HasPreview, $"No camera monitor frame in {group} / {mode}.");
                    frameSamples.Sort();
                    var p95 = frameSamples[(int)Math.Ceiling(frameSamples.Count * .95) - 1];
                    Console.WriteLine(FormattableString.Invariant(
                        $"minecraft_camera_scrub fixture={fixture} group={group} mode={mode} objects={stage.Scene.ObjectCount} visible={minVisibleObjects}-{maxVisibleObjects} viewport={stage.Width}x{stage.Height} direct2d={stage.LastFrameUsedDirect2D} gpu={gpu} draws={renderer.BlockTileCacheDraws - draws} tile_builds={renderer.BlockTileCacheBuilds - builds} compositions={compositionChanges} plan_invalidations={(long)renderPlanEpoch.GetValue(stage)! - epoch} avg_ms={frameSamples.Average():0.###} p95_ms={p95:0.###} max_ms={frameSamples[^1]:0.###} monitor_avg_ms={monitorSamples.Average():0.###}"));
                    Require(compositionChanges <= exposureChanges,
                        $"The {group} / {mode} drag changed composition outside terrain exposure boundaries.");
                    if (performance)
                    {
                        ReportMinecraftBudget($"{fixture}_{group}_{mode}_scrub", frameSamples, 1000d / 30, 100);
                        ReportMinecraftBudget($"{fixture}_{group}_{mode}_monitor", monitorSamples, 1000d / 30, 100);
                    }
                    // Observe Camera may retain the stationary editor artwork as a single
                    // color-composited image. Camera View must reuse the terrain chunks.
                    if (gpu && (mode == ShotWorkspacePreviewMode.CameraView || !stage.Scene.HasSymbolFilters))
                        Require(stage.LastFrameUsedDirect2D && renderer.BlockTileCacheDraws - draws >= frameSamples.Count,
                            $"The {group} / {mode} drag did not reuse the warmed terrain batches.");

                    if (checkBlankCel)
                    {
                        var populatedObjects = stage.Scene.ObjectCount;
                        mouseMove.Invoke(timeline, [Pointer(MinecraftScrubBlankFrame)]);
                        Require(stage.Frame == MinecraftScrubBlankFrame && stage.Scene.ObjectCount < populatedObjects,
                            $"The {group} / {mode} drag retained terrain from the previous exposure at the blank key.");
                        var blank = stage.Scene;
                        var blankRevision = blank.GeometryRevision;
                        mouseMove.Invoke(timeline, [Pointer(MinecraftScrubBlankFrame + 1)]);
                        Require(stage.Frame == MinecraftScrubBlankFrame + 1 && ReferenceEquals(stage.Scene, blank)
                            && stage.Scene.GeometryRevision == blankRevision && stage.HeldBlockScrubFrame == MinecraftScrubBlankFrame,
                            "Consecutive blank keys rebuilt the camera composition or advanced the terrain exposure.");
                        mouseMove.Invoke(timeline, [Pointer(1)]);
                        Require(stage.Frame == 1 && stage.Scene.ObjectCount == populatedObjects,
                            $"The {group} / {mode} drag did not restore the populated exposure when reversing.");
                    }
                }
                finally { mouseUp.Invoke(timeline, [Pointer(5)]); }
                Require(!timeline.IsScrubbingPlayhead && timeline.CurrentFrame == 5 && stage.Frame == 5,
                    "Releasing the ruler drag at a new position did not select the release frame.");
                if (checkBlankCel && mode == ShotWorkspacePreviewMode.CameraView)
                {
                    timeline.CurrentFrame = MinecraftScrubBlankFrame;
                    PaintStage(stage);
                    var firstPaint = renderer.BlockTileCacheBuilds;
                    Require(stage.HeldBlockScrubFrame == MinecraftScrubBlankFrame,
                        "A single-frame camera seek did not pin the new exposure before painting.");
                    timeline.CurrentFrame = MinecraftScrubBlankFrame + 1;
                    PaintStage(stage);
                    Require(stage.Frame == MinecraftScrubBlankFrame + 1 && renderer.BlockTileCacheBuilds == firstPaint,
                        "Stepping forward rebuilt the same terrain immediately after the keyframe.");
                    timeline.CurrentFrame = 5;
                }
                mouseDown.Invoke(timeline, [Pointer(3)]);
                var beforeBurst = stage.RenderedFrameCount;
                try
                {
                    foreach (var frame in new[] { 6, 15, 4, 18, 9 })
                        mouseMove.Invoke(timeline, [Pointer(frame)]);
                    Require(stage.Frame == 9 && timeline.CurrentFrame == 9 && stage.RenderedFrameCount == beforeBurst,
                        "A ruler burst blocked on rendering or did not apply its newest frame.");
                }
                finally { mouseUp.Invoke(timeline, [Pointer(11)]); }
                WaitForMinecraftStagePresentation(stage, beforeBurst);
                Require(stage.Frame == 11 && timeline.CurrentFrame == 11,
                    "The coalesced ruler paint did not settle at the release frame.");
            }
        }

        if (checkBlankCel || fixture == "package" && performance)
        {
            var toggleMonitor = RequireMethod(typeof(MainForm), "ToggleShotPreview");
            var range = scene.GetShotRange(shot.Id);
            panel.SetPreviewMode(ShotWorkspacePreviewMode.ObserveCamera, enabled: true);
            stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
            foreach (var expanded in new[] { false, true })
            {
                if (expanded != overlay.Expanded) toggleMonitor.Invoke(form, null);
                Application.DoEvents();
                renderMonitor.Invoke(form, null);
                Require(overlay.Visible && overlay.HasPreview && overlay.Expanded == expanded,
                    "The camera monitor did not reach its requested size.");
                VerifyMinecraftCameraPlayback(form, stage, timeline, overlay, renderer, shot, range.StartFrame,
                    range.EndFrame, project.PlaybackFps, fixture + (expanded ? "_observe_expanded" : "_observe_compact"), performance);
            }
        }
        if (importedAssetId is not null)
        {
            var toggleMonitor = RequireMethod(typeof(MainForm), "ToggleShotPreview");
            var wasExpanded = overlay.Expanded;
            if (wasExpanded) toggleMonitor.Invoke(form, null);
            try
            {
                renderMonitor.Invoke(form, null);
                Require(overlay.Visible && overlay.HasPreview && !overlay.GpuPreviewActive,
                    "The compact camera monitor did not present a bitmap.");
                var range = scene.GetShotRange(shot.Id);
                VerifyMinecraftCameraPlayback(form, stage, timeline, overlay, renderer, shot,
                    range.StartFrame, range.EndFrame, project.PlaybackFps, fixture + "_bitmap_monitor", performance: true);
            }
            finally
            {
                if (wasExpanded) toggleMonitor.Invoke(form, null);
            }
        }
    }

    private static void VerifyMinecraftPackageNavigation(MainForm form, StageControl stage, Direct2DStageRenderer renderer,
        string fixture = "package")
    {
        var view = stage.CaptureViewState();
        if (fixture == "package")
        {
            stage.Fit();
            PaintStage(stage);
        }
        var wheel = RequireMethod(typeof(MainForm), "StageMouseWheel");
        var mouseDown = RequireMethod(typeof(StageControl), "OnMouseDown");
        var mouseMove = RequireMethod(typeof(StageControl), "OnMouseMove");
        var mouseUp = RequireMethod(typeof(StageControl), "OnMouseUp");
        var pan = new List<double>();
        var wheelGaps = new List<double>();
        var wheelResponses = new List<double>();
        var visible = 0;
        var draws = renderer.BlockTileCacheDraws;
        var builds = renderer.BlockTileCacheBuilds;
        var uploads = renderer.BlockTileBitmapUploads;
        var anchor = new Point(stage.Width / 2, stage.Height / 2);
        try
        {
            var pointer = anchor;
            MouseEventArgs PanPointer() => new(MouseButtons.Middle, 1, pointer.X, pointer.Y, 0);
            mouseDown.Invoke(stage, [PanPointer()]);
            try
            {
                for (var index = 0; index < 32; index++)
                {
                    var started = Stopwatch.GetTimestamp();
                    var painted = stage.RenderedFrameCount;
                    var previous = stage.CaptureViewState();
                    var dx = index % 16 < 8 ? 19 : -19;
                    pointer.Offset(dx, dx / 3);
                    mouseMove.Invoke(stage, [PanPointer()]);
                    var inputMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    Require(stage.CaptureViewState() != previous, "The middle-button pan did not move the viewport.");
                    WaitForMinecraftStagePresentation(stage, painted);
                    pan.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    if (index == 0)
                        Console.WriteLine(FormattableString.Invariant(
                            $"minecraft_{fixture}_first_pan elapsed_ms={pan[0]:0.###} input_ms={inputMilliseconds:0.###} wait_ms={pan[0] - inputMilliseconds:0.###} render_ms={stage.LastFrameRenderMilliseconds:0.###} commands_ms={stage.LastDirect2DCommandMilliseconds:0.###} present_ms={stage.LastDirect2DPresentMilliseconds:0.###} terrain_builds={renderer.BlockTileCacheBuilds - builds} terrain_uploads={renderer.BlockTileBitmapUploads - uploads}"));
                    visible = Math.Max(visible, stage.LastStats.DrawnObjects);
                }
            }
            finally { mouseUp.Invoke(stage, [PanPointer()]); }
            var pannedView = stage.CaptureViewState();
            Require(stage.LastFrameUsedDirect2D && !stage.Capture, "The package pan did not settle on Direct2D.");

            var last = 0L;
            var wheelInput = 0L;
            EventHandler recordWheelFrame = (_, _) =>
            {
                var now = Stopwatch.GetTimestamp();
                if (last == 0) wheelResponses.Add(Stopwatch.GetElapsedTime(wheelInput, now).TotalMilliseconds);
                else wheelGaps.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
                visible = Math.Max(visible, stage.LastStats.DrawnObjects);
            };
            stage.FrameRendered += recordWheelFrame;
            try
            {
                for (var index = 0; index < 4; index++)
                {
                    var delta = index < 2 ? 120 : -120;
                    last = 0;
                    wheelInput = Stopwatch.GetTimestamp();
                    wheel.Invoke(form, [stage, new MouseEventArgs(MouseButtons.None, 0, anchor.X, anchor.Y, delta)]);
                    var elapsed = Stopwatch.StartNew();
                    do
                    {
                        Application.DoEvents();
                        Thread.Sleep(1);
                    }
                    while ((stage.SmoothZoomActive || elapsed.ElapsedMilliseconds < 100) && elapsed.ElapsedMilliseconds < 3000);
                }
            }
            finally { stage.FrameRendered -= recordWheelFrame; }
            Require(stage.LastFrameUsedDirect2D && visible > 0 && wheelGaps.Count > 0,
                "The package navigation check did not present terrain during wheel zoom on Direct2D.");
            Require(!stage.SmoothZoomActive && Math.Abs(stage.CaptureViewState().Zoom - pannedView.Zoom) < .001f,
                "The package wheel zoom did not settle back at its starting scale.");
            Require(wheelResponses.Count == 4, "Each wheel input must produce a visible response.");
            Console.WriteLine(FormattableString.Invariant(
                $"minecraft_package_navigation viewport={stage.Width}x{stage.Height} objects={stage.Scene.ObjectCount} peak_visible={visible} reference={stage.RendersReferenceProjection} direct2d={stage.LastFrameUsedDirect2D} hardware={stage.GpuAccelerationActive} draws={renderer.BlockTileCacheDraws - draws} builds={renderer.BlockTileCacheBuilds - builds}"));
            ReportMinecraftBudget(fixture + "_navigation_pan", pan, 1000d / 60, 50);
            ReportMinecraftBudget(fixture + "_navigation_wheel_gap", wheelGaps, 1000d / 60, 50);
            ReportMinecraftBudget(fixture + "_navigation_wheel_response", wheelResponses, 50, 50);
        }
        finally
        {
            stage.RestoreViewState(view);
            PaintStage(stage);
        }
    }
}
