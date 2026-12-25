namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void RunVectorGroupPreviewRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var artwork = new VectorScene();
        artwork.CreateEmpty();
        for (var i = 0; i < 512; i++)
        {
            var x = (i % 32 - 16) * 300f;
            var y = (i / 32 - 8) * 400f;
            artwork.AddFreehandStroke(0, [new(x, y), new(x + 200, y)], 100, Color.Coral, false, 3);
        }
        using var form = new Form { ClientSize = new Size(640, 420), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.BindUnderlayScene(artwork, new Dictionary<int, (int, int)> { [0] = (0, 1) });
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        renderer.ClearVectorGroups();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        PaintStage(stage);
        var timer = RequireField(typeof(Direct2DStageRenderer), "_vectorWarmup");
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (timer.GetValue(renderer) != null && wait.ElapsedMilliseconds < 2000)
        {
            Thread.Sleep(16);
            Application.DoEvents();
        }
        var before = renderer.VectorGroupReuses;
        stage.Pan(5, 3);
        PaintStage(stage);
        AssertTimeline(renderer.VectorGroupReuses > before && stage.LastStats.DrawnObjects == 512,
            "First pan after idle did not reuse the prepared vector group.");
        before = renderer.VectorGroupReuses;
        stage.Pan(7, 2);
        var panned = CaptureStageGpuPixels(stage);
        AssertTimeline(renderer.VectorGroupReuses > before && stage.LastStats.DrawnObjects == 512,
            "An integer pan must reuse the complete vector group.");
        artwork.TranslateObjectsForPreview([0], 0, 200);
        stage.PulseVectorPreview();
        stage.Invalidate();
        var moved = CaptureStageGpuPixels(stage);
        AssertTimeline(!panned.AsSpan().SequenceEqual(moved), "Vector preview retained a stale stroke.");
        before = renderer.VectorGroupReuses;
        stage.ZoomAt(new Point(320, 210), 1.1f, interactivePreview: true);
        PaintStage(stage);
        AssertTimeline(stage.VectorPreviewActive && renderer.VectorGroupReuses > before,
            "An interactive zoom should reuse unchanged vector groups.");
        RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
        var settled = CaptureStageGpuPixels(stage);
        stage.NavigationPreviewEnabled = false;
        var reference = CaptureStageGpuPixels(stage);
        AssertTimeline(!stage.VectorPreviewActive && settled.AsSpan().SequenceEqual(reference),
            "Settled vector pixels differ from a full redraw.");
        stage.Pan(1, 1);
        PaintStage(stage);
        AssertTimeline(!stage.VectorPreviewActive, "Disabled navigation preview should not cache vectors.");
        RunComposedVectorNavigationRegression();
        RunFilteredVectorTransformRegression();
        RunMaskedVectorGroupRegression();
        RunNestedFlashEffectRegression();
        RunRetainedMeshRegression();
        RunDarkenMeshReleaseRegression();
    }

    private static void RunRetainedMeshRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var hostStroke = host.AddFreehandStroke(0, [new(2000, -1000), new(3200, -1000)], 150,
            Color.Lime, false, 3);
        var art = new VectorScene();
        art.CreateEmpty(layers: 7);
        art.LayerKinds[0] = DrawingLayerKind.Mask;
        art.LayerKinds[2] = DrawingLayerKind.Folder;
        art.LayerParentIds[3] = art.LayerIds[2];
        art.LayerKinds[5] = DrawingLayerKind.Folder;
        art.LayerParentIds[6] = art.LayerIds[5];
        art.SetLayerBlendMode(5, LayerBlendMode.Isolate);
        art.SetLayerSymbolFilters(5, new SymbolFilters { ColorTransform = new SymbolFlashColorTransform
            { Enabled = true, RedMultiplier = .5f, GreenMultiplier = 1, BlueMultiplier = 1 } });
        var tinted = art.AddFreehandStroke(6, [new(-2100, 2000), new(-1600, 2000)], 200, Color.Cyan, false, 3);
        var mask = art.AddPathObject(0, [new(-1500, -500), new(1500, -500), new(1500, 500), new(-1500, 500)],
            0, Color.Black, Color.Transparent, 3);
        art.SetLayerLocked(0, true);
        for (var i = 0; i < 512; i++)
        {
            var x = (i % 32 - 16) * 150f;
            var y = (i / 32 - 8) * 70f;
            art.AddFreehandStroke(1, [new(x, y), new(x + 100, y)], 45, Color.Coral, false, 3);
        }
        var glowing = art.AddFreehandStroke(3, [new(-600, -1200), new(600, -1200)], 130, Color.White, false, 3);
        var stroke = art.AddFreehandStroke(4, [new(-600, 1100), new(600, 1100)], 100, Color.Yellow, false, 3);
        art.SetLayerBlendMode(2, LayerBlendMode.Isolate);
        art.SetLayerSymbolFilters(2, new SymbolFilters { Glow = SymbolGlowFilter.Default with { QuantizedBlur = true } });
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 7) },
            LayerMasks = new(new() { [1] = new[] { 0 } }, new() { [0] = new[] { 0 } }, new())
        };
        using var form = new Form { ClientSize = new Size(560, 360), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.SetSceneCompositionResult(composition, art);
        stage.BindUnderlayComposition(art, composition);
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        byte[] Read() => CaptureStageGpuPixels(stage);
        PaintStage(stage);
        var original = Read();
        var uploads = renderer.MeshUploads;
        AssertTimeline(uploads > 0 && renderer.MeshDraws > 0 && renderer.MeshVertices > 0,
            "Missing retained vectors. " + renderer.MeshFailure);
        var historyHits = renderer.MeshHistoryHits;
        var originalStroke = art.StrokeArgb[stroke];
        art.StrokeArgb[stroke] = Color.Magenta.ToArgb();
        stage.Frame = 1;
        var alternate = Read();
        AssertTimeline(!original.AsSpan().SequenceEqual(alternate) && renderer.MeshUploads > uploads,
            "Changing the frame paint reused the wrong retained mesh.");
        uploads = renderer.MeshUploads;
        art.StrokeArgb[stroke] = originalStroke;
        var rasterBuilds = renderer.FilterRasterBuilds;
        var rasterHits = renderer.FilterRasterReuses;
        stage.Frame = 0;
        var restored = Read();
        AssertTimeline(original.AsSpan().SequenceEqual(restored) && renderer.MeshHistoryHits > historyHits
            && renderer.MeshUploads == uploads, "Returning to the first frame lost pixels or uploaded its mesh twice.");
        AssertTimeline(rasterBuilds > 0 && renderer.FilterRasterBuilds == rasterBuilds
            && renderer.FilterRasterReuses > rasterHits, "Frame return recomputed a retained glow.");
        var draws = renderer.MeshDraws;
        var reuses = renderer.MeshPanReuses;
        stage.Pan(5, 3);
        var shifted = Read();
        AssertTimeline(renderer.MeshPanReuses > reuses && renderer.MeshDraws == draws
            && !original.AsSpan().SequenceEqual(shifted), "Integer pan failed to reuse the retained surface.");
        stage.Pan(-5, -3);
        AssertTimeline(original.AsSpan().SequenceEqual(Read()), "Round-trip pan changed the original pixels.");
        stage.Pan(180, 0);
        var beyond = Read();
        AssertTimeline(renderer.MeshDraws > draws && renderer.HostMeshDraws > 0
            && !original.AsSpan().SequenceEqual(beyond), "Crossing a cache edge did not refresh the mesh.");
        stage.Pan(-180, 0);
        AssertTimeline(original.AsSpan().SequenceEqual(Read()), "Pan across a cache edge left stale pixels.");
        stage.Pan(5, 3);
        stage.ZoomAt(new Point(280, 180), 1.25f, interactivePreview: true);
        var zoomed = Read();
        AssertTimeline(!original.AsSpan().SequenceEqual(zoomed) && renderer.MeshUploads == uploads,
            "Navigation did not reuse the retained geometry.");
        var session = art.BeginTransformSession([stroke]);
        art.ApplyTranslationSessionForPreview(session, 0, 250);
        stage.PulseVectorPreview(transforming: true);
        stage.Invalidate();
        var moved = Read();
        AssertTimeline(!zoomed.AsSpan().SequenceEqual(moved) && renderer.MeshPoseUpdates > 0
            && renderer.MeshUploads == uploads, "Rigid transform lost the pose or rebuilt the mesh.");
        // Recomposition can invalidate the pose before the transform timer expires.
        // Capture that first committed frame separately from the idle repaint.
        art.TranslateObjectsForPreview([mask], 600, 0);
        stage.Invalidate();
        AssertTimeline(stage.VectorTransformPreviewActive && !stage.Capture,
            "Expected an uncaptured transform before the idle repaint.");
        var committed = Read();
        var committedUploads = renderer.MeshUploads;
        RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
        var masked = Read();
        AssertTimeline(committedUploads > uploads && renderer.MeshUploads == committedUploads
            && committed.AsSpan().SequenceEqual(masked),
            "The first committed frame must use the same mesh and pixels as the idle repaint.");
        AssertTimeline(!moved.AsSpan().SequenceEqual(masked) && renderer.MeshUploads > uploads,
            "Mask edit failed to invalidate the retained triangles.");
        host.TranslateObjectsForPreview([hostStroke], 0, 500);
        stage.Invalidate();
        var edited = Read();
        AssertTimeline(!masked.AsSpan().SequenceEqual(edited), "Host edit left stale pan pixels.");
        stage.Pan(8, -4);
        Read();
        stage.Pan(-8, 4);
        AssertTimeline(edited.AsSpan().SequenceEqual(Read()), "Panning lost the host edit.");
        var poses = renderer.MeshPoseUpdates;
        var colorSession = art.BeginTransformSession([tinted]);
        art.ApplyTranslationSessionForPreview(colorSession, 3600, 0);
        stage.PulseVectorPreview(transforming: true);
        stage.Invalidate();
        var translated = Read();
        var point = stage.WorldToScreen(1750, 2000);
        var pixel = ((int)point.Y * stage.Width + (int)point.X) * 4;
        AssertTimeline(renderer.MeshPoseUpdates > poses && translated[pixel] > 225
            && translated[pixel + 1] > 225 && translated[pixel + 2] < 30,
            "The isolated color group clipped a translated stroke at its former bounds.");
        var beforeBatch = art.GeometryRevision;
        var uploadsBefore = renderer.MeshUploads;
        var lastPose = renderer.MeshPoseUpdates;
        var originalX = art.X[glowing];
        art.ApplyTranslationSessionForPreview(art.BeginTransformSession([glowing]), 2400.5f, 0, composedInstance: true);
        AssertTimeline(art.X[glowing] == originalX + 2400.5f, "Composed translation rounded a child separately.");
        art.ApplyTranslationSessionForPreview(colorSession, 3000, 0);
        art.PublishRigidPreviewBatch(beforeBatch, [glowing, tinted]);
        stage.PulseVectorPreview(transforming: true);
        stage.Invalidate();
        var batch = Read();
        var location = stage.WorldToScreen(2400, -1200);
        var sample = ((int)location.Y * stage.Width + (int)location.X) * 4;
        AssertTimeline(renderer.MeshPoseUpdates > lastPose && renderer.MeshUploads == uploadsBefore
            && batch[sample] > 225 && batch[sample + 1] > 225 && batch[sample + 2] > 225,
            "Batch translation rebuilt the mesh or clipped the glowing stroke.");
        renderer.ClearVectorGroups();
        AssertTimeline(renderer.MeshHistoryCount == 0, "A full reset retained old GPU meshes.");
        Console.WriteLine("retained_mesh_camera_pose_mask=ok");
    }

    private static void RunDarkenMeshReleaseRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var art = new VectorScene();
        art.CreateEmpty(layers: 5);
        art.LayerKinds[0] = DrawingLayerKind.Folder;
        art.LayerParentIds[1] = art.LayerParentIds[2] = art.LayerIds[0];
        art.SetLayerBlendMode(0, LayerBlendMode.Isolate);
        art.SetLayerBlendMode(1, LayerBlendMode.Darken);
        PointF[] box = [new(-600, -600), new(600, -600), new(600, 600), new(-600, 600)];
        art.AddPathObject(1, box, 0, Color.Red, Color.Transparent, 3);
        art.AddPathObject(2, box, 0, Color.Blue, Color.Transparent, 3);
        var lens = art.AddPathObject(3, [new(800, -400), new(1600, -400), new(1600, 400), new(800, 400)],
            0, Color.Red, Color.Transparent, 3);
        art.SetGradientPaint(lens, GradientKind.Linear,
            [new GradientStop(0, Color.FromArgb(80, Color.Red)), new GradientStop(1, Color.FromArgb(200, Color.White))],
            new PointF(800, 0), new PointF(1600, 0));
        // A composition mask routes this through the mixed mesh and blend pass.
        art.LayerKinds[4] = DrawingLayerKind.Mask;
        art.AddPathObject(4, [new(700, -500), new(1500, -500), new(1500, 900), new(700, 900)],
            0, Color.Black, Color.Transparent, 3);
        art.SetLayerLocked(4, true);
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 5) },
            LayerMasks = new(new() { [3] = new[] { 4 } }, new() { [4] = new[] { 4 } }, new())
        };
        using var form = new Form { ClientSize = new Size(560, 360), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.SetSceneCompositionResult(composition, art);
        stage.BindUnderlayComposition(art, composition);
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        PaintStage(stage);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var first = CaptureStageGpuPixels(stage);
        var center = stage.WorldToScreen(0, 0);
        int pixel = ((int)center.Y * stage.Width + (int)center.X) * 4;
        AssertTimeline(renderer.MeshUploads > 0 && renderer.ComposedVectorPasses > 0
            && first[pixel] < 10 && first[pixel + 1] < 10 && first[pixel + 2] < 10 && first[pixel + 3] > 245,
            $"Expected black from Darken. BGRA={Convert.ToHexString(first.AsSpan(pixel, 4))}, " +
            $"uploads={renderer.MeshUploads}, passes={renderer.ComposedVectorPasses}, error={renderer.MeshFailure}");
        art.TranslateObjectsForPreview([lens], 0, 600);
        stage.PulseVectorPreview(transforming: true);
        stage.Invalidate();
        var committed = CaptureStageGpuPixels(stage);
        RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
        AssertTimeline(!first.AsSpan().SequenceEqual(committed)
            && committed.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "The translucent gradient beside a Darken group changed after release.");
        Console.WriteLine("darken_mesh_release=ok");
    }

    private static void RunMaskedVectorGroupRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var art = new VectorScene();
        art.CreateEmpty(layers: 4);
        art.LayerKinds[0] = DrawingLayerKind.Mask;
        art.LayerKinds[2] = DrawingLayerKind.Folder;
        art.LayerParentIds[3] = art.LayerIds[2];
        var mask = art.AddPathObject(0, [new(-2500, -2500), new(2500, -2500), new(2500, 2500), new(-2500, 2500)],
            0, Color.Black, Color.Transparent, 3);
        art.SetLayerLocked(0, true);
        for (var i = 0; i < 512; i++)
        {
            var x = (i % 32 - 16) * 300f;
            var y = (i / 32 - 8) * 250f;
            art.AddFreehandStroke(1, [new(x, y), new(x + 200, y)], 100, Color.Coral, false, 3);
        }
        art.AddFreehandStroke(3, [new(-800, -1000), new(800, -1000)], 150, Color.White, false, 3);
        art.SetLayerBlendMode(2, LayerBlendMode.Isolate);
        var glow = SymbolGlowFilter.Default with { ColorArgb = Color.Blue.ToArgb() };
        art.SetLayerSymbolFilters(2, new SymbolFilters { Glow = glow });
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 4) },
            LayerMasks = new(new() { [1] = new[] { 0 } }, new() { [0] = new[] { 0 } }, new())
        };
        using var form = new Form { ClientSize = new Size(560, 360), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.SetSceneCompositionResult(composition, art);
        stage.BindUnderlayComposition(art, composition);
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        byte[] Capture()
        {
            stage.Invalidate();
            return CaptureStageGpuPixels(stage);
        }
        PaintStage(stage);
        var first = Capture();
        var hits = renderer.VectorGroupReuses;
        var reused = renderer.FilteredRangeReuses;
        AssertTimeline(first.AsSpan().SequenceEqual(Capture()) && renderer.ComposedVectorPasses > 0
            && renderer.VectorGroupReuses > hits && renderer.FilteredRangeReuses > reused,
            "A repeated masked composition failed to reuse both sources or changed pixels.");
        stage.Pan(5, 3);
        var panned = Capture();
        art.TranslateObjectsForPreview([mask], 1000, 0);
        var moved = Capture();
        AssertTimeline(!moved.AsSpan().SequenceEqual(panned), "A moved mask retained stale artwork.");
        art.SetLayerSymbolFilters(2, new SymbolFilters { Glow = glow with { ColorArgb = Color.Red.ToArgb() } });
        var red = Capture();
        AssertTimeline(!red.AsSpan().SequenceEqual(moved), "A changed glow retained the previous filter tile.");
        renderer.ClearVectorGroups();
        AssertTimeline(red.AsSpan().SequenceEqual(Capture()), "A rebuilt masked group changed pixels.");
        hits = renderer.VectorGroupReuses;
        var uploads = renderer.FilteredRangeUploads;
        stage.ZoomAt(new Point(230, 160), 1.8f, interactivePreview: true);
        PaintStage(stage);
        AssertTimeline(stage.VectorPreviewActive && renderer.VectorGroupReuses > hits && renderer.FilteredRangeUploads == uploads,
            "An in-bounds zoom rebuilt the masked frame during navigation.");
        RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
        var settled = Capture();
        renderer.ClearVectorGroups();
        AssertTimeline(!stage.VectorPreviewActive && settled.AsSpan().SequenceEqual(Capture()),
            "Settled masked pixels differ from an uncached frame at the new scale.");
        art.SetLayerBlendMode(2, LayerBlendMode.Multiply);
        stage.Invalidate();
        PaintStage(stage);
        AssertTimeline(!stage.LastFrameUsedDirect2D, "A backdrop-dependent masked group bypassed full composition.");
        var session = art.BeginTransformSession([mask]);
        var angle = art.Angle[mask];
        AssertTimeline(art.TryPreviewPathRotation(session, p => new(-p.Y, p.X), MathF.PI / 2)
            && art.TryPreviewPathRotation(session, p => new(-p.X, -p.Y), MathF.PI)
            && art.Angle[mask] == angle + MathF.PI, "Rotation preview accumulated previous samples.");
        art.ApplyTransformSession(session, p => new(p.X * 2, p.Y), false);
        AssertTimeline(!art.TryPreviewPathRotation(session, p => p, 0), "Non-rigid geometry reused the initial rotation pose.");
        Console.WriteLine("composed_gpu_mask_filter_reuse_rotation=ok");
    }

    private static void RunNestedFlashEffectRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var art = new VectorScene();
        art.CreateEmpty(layers: 7);
        foreach (int folder in new[] { 0, 1, 3 })
        {
            art.LayerKinds[folder] = DrawingLayerKind.Folder;
            art.SetLayerBlendMode(folder, folder == 1 ? LayerBlendMode.LinearDodge : LayerBlendMode.Isolate);
        }
        art.LayerParentIds[1] = art.LayerParentIds[3] = art.LayerParentIds[5] = art.LayerIds[0];
        art.LayerParentIds[2] = art.LayerIds[1];
        art.LayerParentIds[4] = art.LayerIds[3];
        art.LayerOpacity[1] = .3984375f;
        var blur = SymbolBlurFilter.Default with { FlashCompatible = true, Quality = 3 };
        var glow = SymbolGlowFilter.Default with { QuantizedBlur = true, ColorArgb = Color.Blue.ToArgb() };
        art.SetLayerSymbolFilters(1, new SymbolFilters { Blur = blur });
        art.SetLayerSymbolFilters(3, new SymbolFilters { Blur = blur, Glow = glow });
        var light = art.AddFreehandStroke(2, [new(-500, 0), new(500, 0)], 150, Color.Yellow, false, 3);
        art.AddFreehandStroke(4, [new(0, -500), new(0, 500)], 150, Color.White, false, 3);
        art.AddFreehandStroke(5, [new(-800, 0), new(800, 0)], 450, Color.MidnightBlue, false, 3);
        art.AddFreehandStroke(6, [new(-800, 900), new(800, 900)], 200, Color.Coral, false, 3);
        using var form = new Form { ClientSize = new Size(560, 360), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.BindUnderlayScene(art, new Dictionary<int, (int, int)> { [0] = (0, 7) });
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        byte[] Capture()
        {
            stage.Invalidate();
            return CaptureStageGpuPixels(stage);
        }
        // The off-screen window may not receive WM_PAINT before the first capture.
        PaintStage(stage);
        AssertTimeline(stage.LastFrameUsedDirect2D && renderer.FilteredRangeUploads > 0,
            "The first nested Flash paint did not upload an isolated Direct2D tile.");
        var first = Capture();
        var hits = renderer.FilteredRangeReuses;
        var groups = renderer.VectorGroupReuses;
        AssertTimeline(first.AsSpan().SequenceEqual(Capture()) && stage.LastFrameUsedDirect2D
            && renderer.FilteredRangeReuses > hits && renderer.VectorGroupReuses > groups,
            "A nested additive blur forced full software composition or lost the independent background.");
        art.SetLayerSymbolFilters(3, new SymbolFilters { Blur = blur, Glow = glow with { ColorArgb = Color.Red.ToArgb() } });
        var red = Capture();
        AssertTimeline(!first.AsSpan().SequenceEqual(red), "A nested glow edit retained stale pixels.");
        var builds = renderer.FilterRasterBuilds;
        var reuses = renderer.FilterRasterReuses;
        art.SetLayerSymbolFilters(3, new SymbolFilters { Blur = blur, Glow = glow });
        stage.Frame = 1;
        AssertTimeline(first.AsSpan().SequenceEqual(Capture()) && renderer.FilterRasterReuses > reuses
            && renderer.FilterRasterBuilds == builds, "A matching nested glow was rebuilt across frame bindings.");
        art.SetLayerSymbolFilters(3, new SymbolFilters { Blur = blur, Glow = glow with { ColorArgb = Color.Red.ToArgb() } });
        stage.Frame = 0;
        AssertTimeline(red.AsSpan().SequenceEqual(Capture()) && renderer.FilterRasterBuilds == builds,
            "Alternating nested filter variants evicted one another.");
        art.TranslateObjectsForPreview([light], 0, 650);
        var moved = Capture();
        renderer.ClearVectorGroups();
        AssertTimeline(!red.AsSpan().SequenceEqual(moved) && moved.AsSpan().SequenceEqual(Capture()),
            "A moved additive blur diverged from a fresh composition.");
        art.SetLayerBlendMode(0, LayerBlendMode.LinearDodge);
        stage.Invalidate();
        PaintStage(stage);
        AssertTimeline(!stage.LastFrameUsedDirect2D, "An additive root lost the host backdrop.");
    }

    private static void RunFilteredVectorTransformRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        host.AddLayer();
        var artwork = new VectorScene();
        artwork.CreateEmpty();
        for (var i = 0; i < 512; i++)
        {
            var x = (i % 32 - 16) * 150f;
            var y = (i / 32 - 8) * 150f + 1800;
            artwork.AddFreehandStroke(0, [new(x, y), new(x + 100, y)], 60, Color.Coral, false, 3);
        }
        artwork.ActiveLayer = artwork.AddLayer();
        var stroke = artwork.AddFreehandStroke(artwork.ActiveLayer, [new(-800, -1000), new(800, -1000)], 150, Color.White, false, 3);
        var folder = artwork.AddFolderLayer();
        AssertTimeline(stroke >= 0 && artwork.GetLayerParentIndex(artwork.ObjectLayer[stroke]) == folder,
            "The glow fixture must place its white stroke inside the filtered folder.");
        artwork.SetLayerBlendMode(folder, LayerBlendMode.Isolate);
        var glow = SymbolGlowFilter.Default with { ColorArgb = Color.Blue.ToArgb() };
        artwork.SetLayerSymbolFilters(folder, new SymbolFilters { Glow = glow });
        using var form = new Form { ClientSize = new Size(560, 360), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.BindUnderlayScene(artwork, new Dictionary<int, (int, int)> { [0] = (0, 1), [1] = (folder, 2) });
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        PaintStage(stage);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        byte[] Preview()
        {
            stage.PulseVectorPreview(transforming: true);
            stage.Invalidate();
            return CaptureStageGpuPixels(stage);
        }
        // Ordinary glow now uploads on initial paint, before a transform starts.
        var initialHits = renderer.FilteredRangeReuses;
        var first = Preview();
        AssertTimeline(renderer.FilteredRangeReuses == initialHits + 1 && renderer.FilteredRangeUploads == 1 && stage.LastStats.DrawnObjects == 513,
            "The independent glow range or its sibling artwork was lost.");
        artwork.TranslateObjectsForPreview([0], 0, 300);
        var moved = Preview();
        AssertTimeline(renderer.FilteredRangeReuses == initialHits + 2 && !first.AsSpan().SequenceEqual(moved),
            "Moving a sibling failed to reuse the isolated filter or retained stale artwork.");
        artwork.SetLayerSymbolFilters(folder, new SymbolFilters { Glow = glow with { ColorArgb = Color.Red.ToArgb() } });
        var red = Preview();
        AssertTimeline(renderer.FilteredRangeUploads == 2 && !red.AsSpan().SequenceEqual(moved),
            "A changed glow color retained stale pixels.");
        artwork.TranslateObjectsForPreview([stroke], 600, 0);
        var translated = Preview();
        AssertTimeline(renderer.FilteredRangeUploads == 3 && !red.AsSpan().SequenceEqual(translated),
            "A moved filtered stroke retained stale pixels.");
        renderer.ClearVectorGroups();
        AssertTimeline(translated.AsSpan().SequenceEqual(Preview()), "Rebuilding the filtered preview changed pixels.");
        artwork.SetLayerBlendMode(folder, LayerBlendMode.Multiply);
        stage.Invalidate();
        PaintStage(stage);
        AssertTimeline(!stage.LastFrameUsedDirect2D, "A backdrop-dependent filter bypassed full composition.");
        artwork.SetLayerBlendMode(folder, LayerBlendMode.Isolate);
        artwork.SetLayerSymbolFilters(folder, new SymbolFilters { ColorTransform = new SymbolFlashColorTransform
            { Enabled = true, RedMultiplier = 1, GreenMultiplier = .4f, BlueMultiplier = .25f } });
        renderer.ClearVectorGroups();
        var tinted = Preview();
        var beforeReuse = renderer.VectorGroupReuses;
        var repeated = Preview();
        AssertTimeline(stage.LastFrameUsedDirect2D && stage.LastStats.DrawnObjects == 513
            && renderer.VectorGroupReuses > beforeReuse && tinted.AsSpan().SequenceEqual(repeated),
            "An isolated colour effect prevented ordinary sibling reuse or changed the output.");
        artwork.TranslateObjectsForPreview([stroke], -500, 300);
        var changed = Preview();
        AssertTimeline(!changed.AsSpan().SequenceEqual(tinted), "A colour group reused stale transform pixels.");
        RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
        var settled = CaptureStageGpuPixels(stage);
        stage.NavigationPreviewEnabled = false;
        AssertTimeline(settled.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "A colour-group transform left stale pixels after settling.");
        Console.WriteLine("filtered_vector_transform=ok");
    }

    private static void RunComposedVectorNavigationRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var artwork = new VectorScene();
        artwork.CreateEmpty();
        for (var i = 0; i < 512; i++)
        {
            var x = (i % 32 - 16) * 180f;
            var y = (i / 32 - 8) * 220f;
            artwork.AddFreehandStroke(0, [new(x, y), new(x + 100, y)], 60, Color.Coral, false, 3);
        }
        artwork.SetLayerSymbolFilters(0, new SymbolFilters { Blur = SymbolBlurFilter.Default });
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 1) }
        };
        using var stage = new StageControl(host) { Size = new Size(480, 320), WorldGridOpacity = 0 };
        stage.SetSceneCompositionResult(composition, artwork);
        stage.BindUnderlayComposition(artwork, composition);
        stage.SetLayerContentHighlightLayer(0, Color.Lime, Enumerable.Range(0, 512).ToArray());
        var draw = RequireMethod(typeof(StageControl), "DrawGdiFrame", [typeof(Graphics)]);
        var settle = RequireMethod(typeof(StageControl), "EndZoomLodPreview");
        var anchor = new Point(230, 150);
        RenderStagePixels(stage, draw, stage.Size);
        AssertTimeline(stage.LayerContentHighlightVisible && stage.LastStats.DrawnObjects == 512,
            "The filtered vector fixture did not render with its layer highlight.");
        stage.Pan(6, 4);
        RenderStagePixels(stage, draw, stage.Size);
        AssertTimeline(!stage.LayerContentHighlightVisible && stage.LastGdiBaseFrameCacheReuses == 1,
            "Pan rebuilt the composed artwork or stroked the dense overlay.");
        stage.ZoomAt(anchor, 1.1f, interactivePreview: true);
        RenderStagePixels(stage, draw, stage.Size);
        AssertTimeline(stage.LastGdiBaseFrameZoomPreviews == 1 && stage.LastStats.DrawnObjects == 512,
            "Zoom failed to reuse the dense composition.");
        settle.Invoke(stage, [true]);
        var settled = RenderStagePixels(stage, draw, stage.Size);
        AssertTimeline(stage.LayerContentHighlightVisible && stage.LastGdiBaseFrameCacheBuilds == 1,
            "Settling did not restore the overlay and redraw at the new scale.");
        RequireMethod(typeof(StageControl), "ClearGdiBaseFrameCache").Invoke(stage, null);
        var fresh = RenderStagePixels(stage, draw, stage.Size);
        AssertTimeline(CompareStagePixels(settled, fresh).Equal, "Settled vector pixels differ from a fresh render.");
        stage.ZoomAt(anchor, 1.05f, interactivePreview: true);
        artwork.TranslateObjectsForPreview([256], 100, 200);
        RenderStagePixels(stage, draw, stage.Size);
        AssertTimeline(stage.LastGdiBaseFrameZoomPreviews == 0 && stage.LastGdiBaseFrameCacheBuilds == 1,
            "A changed instance reused the old zoom preview.");
        settle.Invoke(stage, [true]);
        stage.NavigationPreviewEnabled = false;
        stage.ZoomAt(anchor, 1.1f, interactivePreview: true);
        RenderStagePixels(stage, draw, stage.Size);
        AssertTimeline(stage.LastGdiBaseFrameZoomPreviews == 0 && stage.LayerContentHighlightVisible,
            "Disabling preview did not preserve full vector rendering.");
        Console.WriteLine("composed_vector_navigation=ok");
    }
}
