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
        AssertTimeline(stage.LastFrameUsedDirect2D && stage.VectorPreviewActive && renderer.VectorGroupReuses > before,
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
        RunDrawingDistortGpuRegression();
        RunComposedVectorNavigationRegression();
        RunRectangularSelectionRegression();
        RunDenseOutlineRegression();
        RunInstanceClickRegression();
        RunSceneTranslationHistoryRegression();
        RunDrawingUnderlayFrameRegression();
        RunDrawingFramePresentationRegression();
        RunFilteredVectorTransformRegression();
        RunMaskedVectorGroupRegression();
        RunTimelineGroupReuseRegression();
        RunMaskedUnderlayPlaybackRegression();
        RunNestedFlashEffectRegression();
        RunIsolatedFlashZoomRegression();
        RunSymbolReferenceCoverageRegression();
        RunParallelMeshStrokeRegression();
        RunRetainedMeshRegression();
        RunDarkenMeshReleaseRegression();
        RunVectorLoopCacheRegression();
        RunSingleVectorPlaybackRegression();
    }

    private static void RunDrawingDistortGpuRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        var index = scene.AppendObject(0, PointF.Empty, new SizeF(4000, 3000), 0, 50,
            Color.CornflowerBlue, Color.Navy, 8, ShapeKind.Rectangle);
        scene.CompleteDeferredBuild();
        using var form = new Form { ClientSize = new Size(640, 420), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(scene) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        PaintStage(stage);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var original = CaptureStageGpuPixels(stage);
        var guide = DistortWarp.FromBounds(scene.GetObjectWorldBounds(index));
        var warp = guide.WithEnvelope(guide.Envelope.WithHandle(TransformHandleKind.TopRight,
            guide.Envelope.TopRight, new PointF(3000, -2300)));
        stage.SetDistortPreview(scene, new Dictionary<int, DistortWarp[]> { [index] = [warp] }, editingStrokes: true);
        var preview = CaptureStageGpuPixels(stage);
        AssertTimeline(renderer.DistortPreviewDraws >= 2 && !original.AsSpan().SequenceEqual(preview)
            && stage.DistortVectorBuildCount == 1 && stage.LastStats.DrawnObjects == 1,
            "The GPU preview must draw fill and stroke from one fitted path.");
        renderer.ReleaseTarget();
        PaintStage(stage);
        AssertTimeline(preview.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)) && stage.DistortVectorBuildCount == 1,
            "Recreating the device changed the preview or recalculated its curves.");
        AssertTimeline(stage.GetDistortGeometryForCommit(scene, index, [warp]).HasValue
            && !stage.GetDistortGeometryForCommit(scene, index, [guide]).HasValue,
            "The release cache accepted a different envelope or lost the visible preview.");
        AssertTimeline(scene.CommitObjectDistortions([(index, new[] { warp })], stage.GetDistortGeometryForCommit),
            "Failed to commit the GPU preview.");
        stage.ClearDistortPreview();
        var committed = CaptureStageGpuPixels(stage);
        AssertTimeline(!scene.HasObjectDistortions && !committed.AsSpan().SequenceEqual(original)
            && stage.DistortVectorBuildCount == 1 && stage.LastStats.DrawnObjects == 1,
            "The committed shape did not return to normal Direct2D rendering.");
        Console.WriteLine("distort_gpu_preview=ok,fill_stroke=ok,device_reset=ok,commit=ok,curve_builds=1");
    }

    private static void RunRectangularSelectionRegression()
    {
        var art = new VectorScene();
        art.CreateEmpty();
        int Add(float x) => art.AddObject(0, new PointF(x, 0), new SizeF(800, 800),
            0, 0, Color.Coral, Color.Transparent, 4, ShapeKind.Ellipse);
        var a = Add(-2000);
        var b = Add(-800);
        var c = Add(1800);
        art.ObjectImportedComponent[a] = art.ObjectImportedComponent[b] = 7;
        using var form = new Form { ClientSize = new Size(640, 420), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(art) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        stage.ConfigureSelectionArrows(new SelectionArrowSettings(), true);
        PaintStage(stage);
        var plain = CaptureStageGpuPixels(stage);
        stage.SetSelectionState([a, b], b, []);
        AssertTimeline(stage.TryGetVectorSelectionBoxes(out var single) && single.Count == 1
            && !stage.HitTestSelectionExtent(Point.Round(stage.WorldToScreen(-2000, 0))),
            "Multiple paths of one imported component must share a box.");
        stage.SetSelectionState([a, b, c], c, []);
        AssertTimeline(stage.TryGetVectorSelectionBoxes(out var boxes) && boxes.Count == 2,
            "Panel drag hit testing needs the component and the loose drawing extents.");
        var gap = Point.Round(stage.WorldToScreen(500, 0));
        var outer = RectangleF.Union(boxes[0], boxes[1]);
        var margin = 4f * stage.DeviceDpi / 96f;
        outer.Inflate(margin, margin);
        AssertTimeline(!boxes[0].Contains(gap) && !boxes[1].Contains(gap)
            && stage.HitTestSelectionExtent(gap)
            && stage.HitTestSelectionExtent(Point.Round(stage.WorldToScreen(1800, 0)))
            && stage.HitTestSelectionExtent(new Point((int)Math.Ceiling(outer.Left), (int)Math.Ceiling(outer.Top)))
            && !stage.HitTestSelectionExtent(new Point((int)Math.Floor(outer.Right) + 1, gap.Y)),
            "A panel drop must still be able to use the padded selection extent.");
        using var overlay = new Bitmap(stage.Width, stage.Height);
        byte[] CaptureSelection()
        {
            using var graphics = Graphics.FromImage(overlay);
            graphics.Clear(Color.Transparent);
            RequireMethod(typeof(StageControl), "DrawSelection").Invoke(stage, [graphics]);
            return CaptureStageGpuPixels(stage);
        }
        void CheckHiddenBoxes()
        {
            var pixels = CaptureSelection();
            foreach (var point in new[] { new PointF(gap.X, outer.Top), boxes[1].Location })
            {
                var sample = Point.Round(point);
                for (var y = sample.Y - 1; y <= sample.Y + 1; y++)
                for (var x = sample.X - 1; x <= sample.X + 1; x++)
                {
                    var pos = (y * stage.Width + x) * 4;
                    AssertTimeline(plain.AsSpan(pos, 4).SequenceEqual(pixels.AsSpan(pos, 4))
                        && overlay.GetPixel(x, y).A == 0, "Hidden selection boxes left a member or outer edge.");
                }
            }
            AssertTimeline(stage.HitTestSelectionExtent(gap), "A hidden box changed the panel drag extent.");
        }
        CheckHiddenBoxes();
        stage.ConfigureSelectionArrows(new SelectionArrowSettings(), false);
        CheckHiddenBoxes();
        var center = Point.Round(stage.WorldToScreen(1800, 0));
        void CheckMixedSelection(bool transform)
        {
            var expected = RectangleF.Union(boxes[0], boxes[1]);
            AssertTimeline(stage.TryGetVectorSelectionOverlay(out var visible)
                && visible.Count == (transform ? 1 : 2) && visible[0] == boxes[0]
                && (transform || visible[1] == expected),
                "Only the component should have a member box inside the selection.");
            var pixels = CaptureSelection();
            void CheckPixels(Point point, bool painted, string message)
            {
                var gpu = 0;
                var gdi = 0;
                for (var y = point.Y - 2; y < point.Y + 2; y++)
                for (var x = point.X - 2; x < point.X + 2; x++)
                {
                    var pos = (y * stage.Width + x) * 4;
                    if (!plain.AsSpan(pos, 4).SequenceEqual(pixels.AsSpan(pos, 4))) gpu++;
                    if (overlay.GetPixel(x, y).A > 0) gdi++;
                }
                AssertTimeline(painted ? gpu > 0 && gdi > 0 : gpu == 0 && gdi == 0, message);
            }
            CheckPixels(Point.Round(new PointF(gap.X, expected.Top)), true, "Missing shared outer frame.");
            CheckPixels(Point.Round(new PointF(boxes[0].Right, center.Y)), true, "Missing component frame.");
            CheckPixels(Point.Round(new PointF(boxes[1].Left, boxes[1].Top + boxes[1].Height * .15f)),
                false, "Loose artwork received an interior rectangle.");
            CheckPixels(center, true, "Loose selection lost its stipple.");
            CheckPixels(Point.Round(stage.WorldToScreen(-2000, 0)), false, "Component received stipple.");
        }
        foreach (var objectArrow in new[] { true, false })
        {
            stage.ConfigureSelectionArrows(new SelectionArrowSettings { ShowVectorSelectionBoxes = true }, objectArrow);
            CheckMixedSelection(transform: false);
        }
        stage.ConfigureSelectionArrows(new SelectionArrowSettings(), true);
        CheckHiddenBoxes();
        stage.ConfigureSelectionArrows(new SelectionArrowSettings(), false);
        stage.SetTransformOverlay(true, RectangleF.Union(art.GetObjectWorldBounds(a), art.GetObjectWorldBounds(c)));
        CheckMixedSelection(transform: true);
        stage.SetSelectionState([a, b], b, []);
        AssertTimeline(stage.TryGetVectorSelectionOverlay(out var members) && members.Count == 0,
            "One component must not receive a second frame for each of its paths.");
        stage.ConfigureSelectionArrows(new SelectionArrowSettings(), true);
        stage.SetSelectionState([c], c, []);
        var toolBounds = art.GetObjectWorldBounds(c);
        var corner = Point.Round(boxes[1].Location);
        void CheckToolHandle()
        {
            var pixels = CaptureSelection();
            var pos = (corner.Y * stage.Width + corner.X) * 4;
            AssertTimeline(!plain.AsSpan(pos, 4).SequenceEqual(pixels.AsSpan(pos, 4))
                && overlay.GetPixel(corner.X, corner.Y).A > 0, "Hiding selection boxes also hid a tool handle.");
        }
        stage.SetTransformOverlay(true, toolBounds);
        CheckToolHandle();
        stage.SetTransformOverlay(false, RectangleF.Empty);
        stage.SetDistortOverlay(true, DistortEnvelope.FromBounds(toolBounds));
        CheckToolHandle();
        stage.SetDistortOverlay(false, default);
        stage.SetSelectionState([], -1, []);
        AssertTimeline(plain.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)), "Stale object box after clearing.");
        stage.SetSelectionState([c], c, []);
        AssertTimeline(!stage.TryGetVectorSelectionBoxes(out _), "A whole raw ellipse received an instance box.");
        var stippled = CaptureStageGpuPixels(stage);
        using (var graphics = Graphics.FromImage(overlay))
        {
            graphics.Clear(Color.Transparent);
            RequireMethod(typeof(StageControl), "DrawSelection").Invoke(stage, [graphics]);
        }
        var gpuDots = 0;
        var gdiDots = 0;
        for (var y = center.Y - 2; y < center.Y + 2; y++)
        for (var x = center.X - 2; x < center.X + 2; x++)
        {
            var pos = (y * stage.Width + x) * 4;
            if (!plain.AsSpan(pos, 4).SequenceEqual(stippled.AsSpan(pos, 4))) gpuDots++;
            if (overlay.GetPixel(x, y).A > 0) gdiDots++;
        }
        AssertTimeline(gpuDots is > 0 and < 16 && gdiDots is > 0 and < 16,
            "A whole raw ellipse needs stipple on both GPU and GDI.");
        stage.SetSelectionState([], -1, []);
        stage.SetLayerContentHighlightLayer(0, Color.Magenta);
        AssertTimeline(stage.IsLayerBoxRepresentative(a) != stage.IsLayerBoxRepresentative(b)
            && stage.IsLayerBoxRepresentative(c) && stage.LayerOuterBox() is not null,
            "Layer highlight split the imported component or omitted the outer box.");
        stage.SetLayerContentHighlightObjects([a, b], Color.Magenta);
        AssertTimeline(stage.LayerOuterBox() is null, "One symbol must not get a second box.");

        var symbol = new VectorScene();
        symbol.CreateEmpty();
        var fill = symbol.AddPathObject(0, [new(-1400, -500), new(-400, -500), new(-400, 500), new(-1400, 500)],
            0, Color.Coral, Color.Transparent, 4);
        var stroke = symbol.AddFreehandStroke(0, [new(400, 0), new(1400, 0)], 500, Color.Blue, false, 4);
        symbol.ObjectImportedComponent[fill] = symbol.ObjectImportedComponent[stroke] = 7;
        stage.BindScene(symbol, editingSymbol: true);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        var clean = CaptureStageGpuPixels(stage);
        foreach (var x in new[] { -900, 900 })
        {
            var hit = MainForm.HitTestSelectionArrow(symbol, new PointF(x, 0), stage.Frame, 1);
            AssertTimeline(hit.IsValid && hit.Key.ObjectIndex == (x < 0 ? fill : stroke), "Missing symbol part.");
            stage.SetSelectionState([hit.Key.ObjectIndex], hit.Key.ObjectIndex, [hit], hit);
            stage.ConfigureSelectionArrows(new SelectionArrowSettings(), false);
            AssertTimeline(!stage.TryGetVectorSelectionOverlay(out _) && stage.TryGetVectorSelectionBoxes(out var pathBoxes)
                && pathBoxes.Count == 1, "White arrow lost its path selection box.");
            stage.ConfigureSelectionArrows(new SelectionArrowSettings(), true);
            AssertTimeline(!stage.TryGetVectorSelectionBoxes(out _), "An editable symbol part received a box.");
            var pixels = CaptureStageGpuPixels(stage);
            using (var graphics = Graphics.FromImage(overlay))
            {
                graphics.Clear(Color.Transparent);
                RequireMethod(typeof(StageControl), "DrawSelection").Invoke(stage, [graphics]);
            }
            foreach (var sample in new[] { x, -x })
            {
                var point = Point.Round(stage.WorldToScreen(sample, 0));
                int gpu = 0, gdi = 0;
                for (var row = point.Y - 3; row < point.Y + 3; row++)
                for (var col = point.X - 3; col < point.X + 3; col++)
                {
                    var pos = (row * stage.Width + col) * 4;
                    if (!clean.AsSpan(pos, 4).SequenceEqual(pixels.AsSpan(pos, 4))) gpu++;
                    if (overlay.GetPixel(col, row).A > 0) gdi++;
                }
                AssertTimeline(sample == x ? gpu is > 0 and < 36 && gdi is > 0 and < 36 : gpu == 0 && gdi == 0,
                    $"Unexpected symbol stipple for {hit.Key.Kind}, sample={sample}, GPU={gpu}, GDI={gdi}.");
            }
        }

        stage.SetSelectionState([fill, stroke], stroke, []);
        AssertTimeline(!stage.TryGetVectorSelectionBoxes(out _) && !stage.HitTestSelectionExtent(
                Point.Round(stage.WorldToScreen(0, 0))) && stage.GetObjectArrowStippleMask().Contours.Length > 0,
            "Raw artwork should stipple without a draggable box in the gap.");
        var union = RectangleF.Union(symbol.GetObjectWorldBounds(fill), symbol.GetObjectWorldBounds(stroke));
        foreach (var objectArrow in new[] { true, false })
        {
            stage.ConfigureSelectionArrows(new SelectionArrowSettings { ShowVectorSelectionBoxes = true }, objectArrow);
            AssertTimeline(stage.TryGetVectorSelectionOverlay(out var frames) && frames.Count == 1
                && frames[0] == stage.WorldToScreenBounds(union) && stage.ShowLooseArtworkStipple,
                "Loose fill and stroke should share one frame with either arrow.");
        }
        stage.SetTransformOverlay(true, union);
        AssertTimeline(stage.TryGetVectorSelectionOverlay(out var inner) && inner.Count == 0
            && stage.TransformBoundsVisible && stage.ShowLooseArtworkStipple,
            "Free Transform should stipple loose artwork with only the interactive frame.");
        Console.WriteLine("rectangular_selection=ok default=off toggle=ok loose=outer_only grouped=members gpu=ok gdi=ok");
    }

    private static void RunDenseOutlineRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var covered = host.AddPathObject(0, [new(-500, -500), new(500, -500), new(500, 500), new(-500, 500)],
            0, Color.Coral, Color.Transparent, 3);
        host.AddObject(0, PointF.Empty, new SizeF(1600, 1600), 0, 0, Color.Blue, 0, ShapeKind.Rectangle);
        host.RebuildGeometryIndex();
        var art = new VectorScene();
        art.CreateEmpty();
        for (var i = 0; i < 512; i++)
        {
            var x = (i % 32 - 16) * 360;
            var y = i / 32 * 160 + 1200;
            art.AddPathObject(0, [new(x, y), new(x + 200, y + 100), new(x, y + 100)],
                0, Color.Coral, Color.Transparent, 3);
        }
        using var form = new Form { ClientSize = new Size(640, 420), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.BindUnderlayScene(art, new Dictionary<int, (int, int)> { [0] = (0, 1) });
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        PaintStage(stage);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var plain = CaptureStageGpuPixels(stage);
        stage.SetLayerContentHighlightObjects([covered], Color.Lime);
        AssertTimeline(plain.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)), "Covered path leaked a highlight.");
        var all = Enumerable.Range(0, art.ObjectCount).ToArray();
        stage.SetLayerContentHighlightLayer(0, Color.Lime, all);
        var highlighted = CaptureStageGpuPixels(stage);
        AssertTimeline(stage.LayerHighlightUnderlayContours.All(c => c.Length == 4 && c[0].Y == c[1].Y
                && c[1].X == c[2].X && c[2].Y == c[3].Y && c[3].X == c[0].X)
            && stage.LayerOuterBox() is { } outer && outer.Contains(art.GetObjectWorldBounds(0))
            && outer.Contains(art.GetObjectWorldBounds(511)), "Layer selection should box each triangle and the full set.");
        var uploads = renderer.OutlineUploads;
        AssertTimeline(uploads == 1 && stage.LayerHighlightUnderlayContours.Length == 512,
            "Missing dense GPU outline batch.");
        for (int i = 0; i < art.ObjectCount; ++i)
        {
            var b = art.GetObjectWorldBounds(i);
            var p = Point.Round(stage.WorldToScreen(b.Left + b.Width / 2, b.Top));
            var green = (p.Y * stage.Width + p.X) * 4 + 1;
            AssertTimeline(highlighted[green] > plain[green] || highlighted[green - stage.Width * 4] > plain[green - stage.Width * 4],
                $"Missing outline {i} at {p}.");
        }
        stage.Pan(4, 3);
        stage.ZoomAt(new Point(320, 210), 1.1f, interactivePreview: true);
        var zoomed = CaptureStageGpuPixels(stage);
        AssertTimeline(stage.LayerContentHighlightVisible && renderer.OutlineDraws >= 2 && renderer.OutlineUploads == uploads
            && !zoomed.AsSpan().SequenceEqual(highlighted), "Navigation lost or rebuilt GPU outlines.");
        RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
        art.TranslateObjectsForPreview([0], 0, -500);
        stage.SetLayerContentHighlightLayer(0, Color.Cyan, all);
        var edited = CaptureStageGpuPixels(stage);
        AssertTimeline(renderer.OutlineUploads == uploads + 1 && !edited.AsSpan().SequenceEqual(zoomed),
            "Changing a contour retained old vertices.");
        renderer.ReleaseTarget();
        PaintStage(stage);
        var recreated = CaptureStageGpuPixels(stage);
        AssertTimeline(edited.AsSpan().SequenceEqual(recreated) && renderer.OutlineUploads == uploads + 2,
            $"Device reset changed the outline. Uploads={renderer.OutlineUploads}, expected={uploads + 2}.");
        stage.ClearLayerContentHighlight();
        AssertTimeline(!edited.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)), "Stale layer highlight after clear.");
        Console.WriteLine("dense_outline=ok contours=512");
    }

    private static void RunInstanceClickRegression()
    {
        using var form = CreateOffscreenSnapPointForm();
        var type = typeof(MainForm);
        var project = (VectorProject)RequireField(type, "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(type, "_stage").GetValue(form)!;
        var scene = project.Scenes[0];
        scene.Dimension = SceneDimension.TwoD;
        scene.DrawingScene.AddObject(0, new PointF(-2400, -1800), new SizeF(400, 300),
            0, 0, Color.Coral, Color.Transparent, 4, ShapeKind.Rectangle);
        var art = project.DrawingObjects[0];
        art.Scene.CreateEmpty();
        art.Scene.AddObject(0, PointF.Empty, new SizeF(800, 600), 0, 0, Color.Teal, Color.Transparent, 4, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddSceneInstance(scene.Id, art.Id, PointF.Empty, 0, out _), "Missing click fixture.");
        ((WorkspaceTabs)RequireField(type, "_workspaceTabs").GetValue(form)!).SelectedView = WorkspaceView.SceneEditor;
        form.Show();
        Application.DoEvents();
        RequireMethod(type, "BindSceneEditStage", [typeof(bool)]).Invoke(form, [true]);
        AssertTimeline(ReferenceEquals(stage.Scene, scene.DrawingScene) && stage.UnderlayScene is not null,
            "Click fixture needs the editable scene and a composed underlay.");
        RequireField(type, "_tool").SetValue(form, ToolMode.ObjectSelect);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        var result = RequireField(type, "_sceneCompositionResult");
        var original = result.GetValue(form);
        var revision = stage.PlanarContentRevision;
        var center = Point.Round(stage.WorldToScreen(0, 0));
        void Mouse(string method, int dx) => RequireMethod(type, method).Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, center.X + dx, center.Y, 0)]);
        Mouse("StageMouseDown", 0);
        AssertTimeline(stage.DrawingObjectSelectionVisible && RequireField(type, "_spatialTransformEditSession").GetValue(form) is null,
            "Click did not select the instance or started an edit before dragging.");
        AssertTimeline(!stage.LayerContentHighlightVisible && stage.TryGetVectorSelectionBoxes(out var boxes)
            && boxes.Count == 1, "Click highlighted unrelated layer objects.");
        Mouse("StageMouseUp", 0);
        Mouse("StageMouseDown", 120);
        Mouse("StageMouseUp", 120);
        AssertTimeline(!stage.DrawingObjectSelectionVisible && ReferenceEquals(original, result.GetValue(form))
            && stage.PlanarContentRevision == revision, "Select or deselect invalidated the artwork.");
        Mouse("StageMouseDown", 0);
        Mouse("StageMouseMove", 60);
        Mouse("StageMouseUp", 60);
        AssertTimeline(scene.Instances.Single().EvaluatePosition(0).X > 0, "First drag failed to move the selected instance.");
        RequireMethod(type, "UndoLastEdit", Type.EmptyTypes).Invoke(form, null);
        AssertTimeline(scene.Instances.Single().EvaluatePosition(0) == PointF.Empty, "First drag failed to undo.");
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        Mouse("StageMouseDown", 120);
        Mouse("StageMouseUp", 120);
        var beforeMarquee = stage.PlanarContentRevision;
        void MarqueeMouse(string method, int dx, int dy) => RequireMethod(type, method).Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, center.X + dx, center.Y + dy, 0)]);
        MarqueeMouse("StageMouseDown", -55, -45);
        MarqueeMouse("StageMouseMove", 55, 45);
        MarqueeMouse("StageMouseUp", 55, 45);
        AssertTimeline(stage.DrawingObjectSelectionVisible && stage.PlanarContentRevision == beforeMarquee,
            "Marquee missed the instance or invalidated unchanged artwork.");
        var selectDrawing = RequireMethod(type, "SetSelection", [typeof(int), typeof(bool)]);
        var selectInstance = RequireMethod(type, "SetSceneInstanceSelection",
            [typeof(DrawingObjectInstanceDefinition), typeof(bool)]);
        RequireMethod(type, "ActivateTool").Invoke(form, [ToolMode.Transform]);
        var localCenter = new PointF(-2400, -1800);
        void ShiftClick(Point covered, TransformHandleKind expected)
        {
            AssertTimeline(stage.HitTestTransformHandle(covered) == expected, "Missing handle over test artwork.");
            var dx = covered.X - center.X;
            var dy = covered.Y - center.Y;
            var saved = new byte[256];
            AssertTimeline(SelectionPickingGetKeyboardState(saved), "Unable to capture keyboard state.");
            try
            {
                var shift = saved.ToArray();
                shift[0x10] = shift[0xA0] = 0x80;
                foreach (var key in new[] { 0x11, 0x12, 0xA2, 0xA3, 0xA4, 0xA5 }) shift[key] = 0;
                AssertTimeline(SelectionPickingSetKeyboardState(shift), "Unable to press Shift.");
                MarqueeMouse("StageMouseDown", dx, dy);
                MarqueeMouse("StageMouseMove", dx + 1, dy);
                MarqueeMouse("StageMouseUp", dx + 1, dy);
            }
            finally
            {
                AssertTimeline(SelectionPickingSetKeyboardState(saved), "Unable to restore keyboard state.");
            }
        }
        RequireField(type, "_transformFocus").SetValue(form, localCenter);
        RequireMethod(type, "UpdateTransformOverlay").Invoke(form, null);
        ShiftClick(Point.Round(stage.WorldToScreen(-2400, -1800)), TransformHandleKind.Focus);
        AssertTimeline(stage.DrawingObjectSelectionVisible && stage.SelectedObjects.Contains(0)
            && stage.TransformBounds.Contains(localCenter) && stage.TransformBounds.Contains(PointF.Empty)
            && stage.TryGetVectorSelectionOverlay(out var mixed) && mixed.Count == 1 && mixed[0].Contains(center),
            "Shift-click through the pivot must add local art and wrap both members.");
        ShiftClick(Point.Round(stage.WorldToScreen(-2500, -1875)), TransformHandleKind.TopLeft);
        AssertTimeline(stage.DrawingObjectSelectionVisible && stage.SelectedObjects.Count == 0,
            "The second Shift-click must remove only the covered drawing.");
        selectDrawing.Invoke(form, [0, false]);
        RequireField(type, "_transformFocus").SetValue(form, PointF.Empty);
        RequireMethod(type, "UpdateTransformOverlay").Invoke(form, null);
        ShiftClick(center, TransformHandleKind.Focus);
        AssertTimeline(stage.DrawingObjectSelectionVisible && stage.SelectedObjects.Contains(0)
            && stage.TryGetVectorSelectionOverlay(out mixed) && mixed.Count == 1 && mixed[0].Contains(center),
            "An instance under a drawing pivot must be added without losing the drawing.");
        foreach (var arrow in new[] { ToolMode.ObjectSelect, ToolMode.Select })
        {
            RequireMethod(type, "ActivateTool").Invoke(form, [arrow]);
            selectDrawing.Invoke(form, [0, false]);
            selectInstance.Invoke(form, [scene.Instances.Single(), true]);
            var gap = Point.Round(stage.WorldToScreen(-1500, -400));
            var gx = gap.X - center.X;
            var gy = gap.Y - center.Y;
            MarqueeMouse("StageMouseDown", gx, gy);
            MarqueeMouse("StageMouseMove", gx + 20, gy + 20);
            AssertTimeline(stage.MarqueeVisible, "A gap in a mixed selection must start a marquee.");
            MarqueeMouse("StageMouseUp", gx + 35, gy + 20);
            AssertTimeline(scene.DrawingScene.X[0] == -2400 && scene.Instances.Single().EvaluatePosition(0) == PointF.Empty,
                "Marquee from a gap moved the selection.");
        }
        foreach (var (tool, point) in new[]
        {
            (ToolMode.Select, center),
            (ToolMode.Select, Point.Round(stage.WorldToScreen(-2325, -1750))),
            (ToolMode.Transform, center),
            (ToolMode.Transform, Point.Round(stage.WorldToScreen(-2325, -1750))),
            (ToolMode.Transform, Point.Round(stage.WorldToScreen(-1500, -400)))
        })
        {
            RequireMethod(type, "ActivateTool").Invoke(form, [tool]);
            selectDrawing.Invoke(form, [0, false]);
            selectInstance.Invoke(form, [scene.Instances.Single(), true]);
            var x = point.X - center.X;
            var y = point.Y - center.Y;
            MarqueeMouse("StageMouseDown", x, y);
            MarqueeMouse("StageMouseMove", x + 20, y);
            AssertTimeline(!stage.MarqueeVisible, "A selection move unexpectedly started a marquee.");
            MarqueeMouse("StageMouseUp", x + 35, y);
            var delta = scene.Instances.Single().EvaluatePosition(0);
            AssertTimeline(delta.X > 0 && Math.Abs(scene.DrawingScene.X[0] + 2400 - delta.X) < .01f
                && stage.TryGetVectorSelectionBoxes(out var moved) && moved.Count == 2,
                "Dragging a member or the Free Transform frame must move the entire mixed selection.");
            AssertTimeline(RequireMethod(type, "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
                && scene.DrawingScene.X[0] == -2400 && scene.Instances.Single().EvaluatePosition(0) == PointF.Empty,
                "One undo must restore both local art and the instance.");
        }

        // Six separate placements leave a transparent gap away from the pivot and handles.
        for (var i = 1; i < 6; i++)
            AssertTimeline(project.TryAddSceneInstance(scene.Id, art.Id, new PointF(i % 3 * 1800, i / 3 * 2400), 0, out _),
                "Missing Free Transform placement.");
        RequireMethod(type, "BindSceneEditStage", [typeof(bool)]).Invoke(form, [false]);
        RequireMethod(type, "ActivateTool").Invoke(form, [ToolMode.Transform]);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        RequireMethod(type, "SetSceneInstanceSelection",
            [typeof(IEnumerable<DrawingObjectInstanceDefinition>), typeof(DrawingObjectInstanceDefinition)])
            .Invoke(form, [scene.Instances.ToArray(), scene.Instances[0]]);
        var starts = scene.Instances.ToDictionary(item => item.Id, item => item.EvaluatePosition(0));
        var inside = Point.Round(stage.WorldToScreen(900, 950));
        AssertTimeline(stage.TryGetVectorSelectionOverlay(out var frames) && frames.Count == 6
            && frames.All(box => !box.Contains(inside))
            && RequireMethod(type, "SelectionTransformHandle").Invoke(form, [inside]) is TransformHandleKind.Move,
            "Hovering in the empty part of the six-instance frame must indicate a move.");
        var startX = inside.X - center.X;
        var startY = inside.Y - center.Y;
        MarqueeMouse("StageMouseDown", startX, startY);
        MarqueeMouse("StageMouseMove", startX + 30, startY);
        AssertTimeline(!stage.MarqueeVisible, "A transform frame drag must not start a marquee.");
        MarqueeMouse("StageMouseUp", startX + 30, startY);
        var shiftX = scene.Instances[0].EvaluatePosition(0).X - starts[scene.Instances[0].Id].X;
        AssertTimeline(shiftX > 0 && scene.Instances.All(item =>
            Math.Abs(item.EvaluatePosition(0).X - starts[item.Id].X - shiftX) < .01f)
            && stage.TryGetVectorSelectionOverlay(out frames) && frames.Count == 6,
            "Dragging a gap must move all six instances and preserve the selection.");
        AssertTimeline(RequireMethod(type, "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
            && scene.Instances.All(item => item.EvaluatePosition(0) == starts[item.Id]),
            "One undo must restore the six placements.");
        Console.WriteLine("instance_click=ok clear=ok undo=ok marquee=ok mixed_drag=ok frame_drag=ok");
    }

    private static void RunSceneTranslationHistoryRegression()
    {
        using var form = CreateOffscreenSnapPointForm();
        var type = typeof(MainForm);
        var project = (VectorProject)RequireField(type, "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(type, "_stage").GetValue(form)!;
        var scene = project.Scenes[0];
        scene.Dimension = SceneDimension.TwoD;
        scene.DrawingScene.AddObject(0, new PointF(-2400, -1800), new SizeF(400, 300),
            0, 0, Color.Coral, Color.Transparent, 4, ShapeKind.Rectangle);
        var symbol = project.DrawingObjects[0];
        symbol.Scene.CreateEmpty();
        symbol.Scene.AddPathObject(0, [new(-500, -400), new(500, -400), new(500, 400), new(-500, 400)],
            0, Color.Teal, Color.Transparent, 4);
        symbol.Scene.AddFreehandStroke(0, [new(-80, -200), new(20, -330), new(160, -250)], 32, Color.Gold, false, 3);
        var other = project.AddDrawingObject("Stationary artwork");
        for (int i = 0; i < 512; i++)
        {
            var x = 3400 + i % 32 * 25;
            var y = i / 32 * 25;
            other.Scene.AddPathObject(0, [new(x, y), new(x + 21, y), new(x, y + 20)],
                0, Color.Sienna, Color.Transparent, 3);
        }
        AssertTimeline(project.TryAddSceneInstance(scene.Id, other.Id, PointF.Empty, 0, out var sibling),
            "Missing static placement.");
        AssertTimeline(project.TryAddSceneInstance(scene.Id, symbol.Id, new(.375f, .625f), 0, out var root),
            "Missing fractional placement.");
        ((WorkspaceTabs)RequireField(type, "_workspaceTabs").GetValue(form)!).SelectedView = WorkspaceView.SceneEditor;
        form.Show();
        Application.DoEvents();
        RequireMethod(type, "BindSceneEditStage", [typeof(bool)]).Invoke(form, [true]);
        ((TimelineStrip)RequireField(type, "_timeline").GetValue(form)!).AutoKeyframeEnabled = false;
        RequireField(type, "_tool").SetValue(form, ToolMode.ObjectSelect);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        var result = RequireField(type, "_sceneCompositionResult");
        SceneCompositionResult Current() => (SceneCompositionResult)result.GetValue(form)!;
        var original = Current();
        var center = Point.Round(stage.WorldToScreen(0, 0));
        void Mouse(string method, int dx) => RequireMethod(type, method).Invoke(form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, center.X + dx, center.Y, 0)]);
        void Check(bool expectReuse)
        {
            var actual = stage.UnderlayScene!;
            var fresh = VectorScene.CreateForImport();
            var expected = SceneCompositionBuilder.Build(fresh, scene, project.DrawingObjects, 0,
                includeDirectDrawing: false, compositeWithHostLayers: true);
            AssertTimeline(ReferenceEquals(Current().ObjectPoses, original.ObjectPoses) == expectReuse
                && actual.ObjectCount == fresh.ObjectCount && actual.VirtualAtomCount == fresh.VirtualAtomCount
                && actual.LayerCount == fresh.LayerCount && actual.MaxHalfExtent == fresh.MaxHalfExtent,
                "Scene translation failed to reuse or invalidate the derived frame.");
            for (var i = 0; i < actual.ObjectCount; i++)
            {
                AssertTimeline(actual.ObjectLayer[i] == fresh.ObjectLayer[i] && actual.ObjectOrder[i] == fresh.ObjectOrder[i]
                    && actual.X[i] == fresh.X[i] && actual.Y[i] == fresh.Y[i]
                    && (actual.CompositionBounds?[i] ?? actual.GetObjectWorldBounds(i)) == fresh.GetObjectWorldBounds(i)
                    && actual.GetObjectBoundaryContours(i).SelectMany(c => c)
                        .SequenceEqual(fresh.GetObjectBoundaryContours(i).SelectMany(c => c))
                    && Current().ObjectOwners[i] == expected.ObjectOwners[i],
                    $"Partial composition diverged from a full build at object {i}.");
            }
        }
        Mouse("StageMouseDown", 0);
        Mouse("StageMouseMove", 40);
        Mouse("StageMouseMove", 70);
        Mouse("StageMouseUp", 70);
        AssertTimeline(root!.X > 1, "Translation fixture missed the selected placement.");
        Check(true);
        RequireMethod(type, "UndoLastEdit", Type.EmptyTypes).Invoke(form, null);
        AssertTimeline(root.X == .375f && root.Y == .625f, "Undo lost sub-unit precision.");
        Check(true);
        RequireMethod(type, "RedoLastEdit", Type.EmptyTypes).Invoke(form, null);
        Check(true);
        RequireMethod(type, "UndoLastEdit", Type.EmptyTypes).Invoke(form, null);
        Mouse("StageMouseDown", 0);
        Mouse("StageMouseMove", 50);
        sibling!.X += 200;
        Mouse("StageMouseUp", 50);
        Check(false);
    }

    private static void RunDrawingUnderlayFrameRegression()
    {
        using var form = CreateOffscreenSnapPointForm();
        var type = typeof(MainForm);
        var project = (VectorProject)RequireField(type, "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(type, "_stage").GetValue(form)!;
        var scene = project.Scenes[0];
        scene.Dimension = SceneDimension.TwoD;
        scene.DrawingScene.AddObject(0, new PointF(-2400, -1800), new SizeF(400, 300),
            0, 0, Color.Coral, Color.Transparent, 4, ShapeKind.Rectangle);
        var art = project.DrawingObjects[0];
        art.Scene.CreateEmpty();
        art.Scene.AddObject(0, PointF.Empty, new SizeF(800, 600), 0, 0, Color.Teal, Color.Transparent, 4, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddSceneInstance(scene.Id, art.Id, PointF.Empty, 0, out _), "Missing underlay fixture.");
        foreach (var track in scene.Timeline.Tracks.ToArray()) scene.Timeline.SetTrackDuration(track.Id, 4);
        ((WorkspaceTabs)RequireField(type, "_workspaceTabs").GetValue(form)!).SelectedView = WorkspaceView.SceneEditor;
        form.Show();
        Application.DoEvents();
        RequireMethod(type, "BindSceneEditStage", [typeof(bool)]).Invoke(form, [true]);
        var set = RequireMethod(type, "SetFrame");
        var reused = RequireField(type, "_lastSceneCompositionReused");
        VectorScene Seek(int frame)
        {
            set.Invoke(form, [frame, true, true, false]);
            AssertTimeline(stage.Frame == frame && ReferenceEquals(stage.Scene, scene.DrawingScene),
                "Seeking replaced the editable host or missed the requested frame.");
            return stage.UnderlayScene ?? throw new InvalidOperationException("Missing drawing underlay.");
        }
        var first = Seek(1);
        var originalX = first.X[0];
        Seek(0);
        AssertTimeline(ReferenceEquals(first, Seek(1)) && (bool)reused.GetValue(form)!,
            "Seeking back did not reuse the immutable underlay.");
        Seek(0);
        scene.Instances.Single().X += 600;
        var movedX = Seek(1).X[0];
        AssertTimeline(!(bool)reused.GetValue(form)! && movedX != originalX,
            "An instance edit reused stale underlay geometry.");
        Seek(0);
        var source = art.Timeline.Tracks.First();
        art.Timeline.SetTrackDuration(source.Id, source.Duration + 1);
        Seek(1);
        AssertTimeline(!(bool)reused.GetValue(form)!, "A symbol timeline edit reused the old underlay.");
        var instance = scene.Instances.Single();
        Seek(0);
        instance.SetPositionAtFrame(1, new PointF(1200, 0));
        var keyed = Seek(1).X[0];
        Seek(0);
        instance.SetPositionAtFrame(1, new PointF(1800, 0));
        AssertTimeline(Seek(1).X[0] != keyed && !(bool)reused.GetValue(form)!,
            "Replacing a placement key without changing the key count must discard stale frames.");
        Seek(0);
        instance.RemoveStateKeyframe(1);
        AssertTimeline(Seek(1).X[0] == movedX && !(bool)reused.GetValue(form)!,
            "Removing a placement key should restore the held pose.");
        var child = project.AddDrawingObject("Nested source");
        child.Scene.AddObject(0, PointF.Empty, new SizeF(80, 60), 0, 0,
            Color.White, Color.Transparent, 4, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddDrawingObjectInstance(art.Id, child.Id, PointF.Empty, out var nested),
            "Could not create nested placement.");
        Seek(0);
        Seek(1);
        Seek(0);
        AssertTimeline((bool)reused.GetValue(form)!, "Nested underlay was not reusable.");
        nested!.X += 50;
        Seek(1);
        AssertTimeline(!(bool)reused.GetValue(form)!, "Nested placement edit reused stale content.");
        Seek(0);
        child.SetAnchor(new PointF(10, 0));
        Seek(1);
        AssertTimeline(!(bool)reused.GetValue(form)!, "Changing a nested anchor reused stale content.");
        Seek(0);
        child.Scene.AddObject(0, PointF.Empty, new SizeF(100, 60), 0, 0,
            Color.Gold, Color.Transparent, 4, ShapeKind.Rectangle);
        Seek(1);
        AssertTimeline(!(bool)reused.GetValue(form)!, "Changing nested geometry reused stale content.");
        Seek(0);
        art.RestoreInstanceSnapshot(art.CreateInstanceSnapshot());
        Seek(1);
        AssertTimeline(!(bool)reused.GetValue(form)!, "Replacement placements must be watched even at equal count.");
        // Two equally heavy exposures exceed the shared one-million-atom
        // budget. The transient frame must still bind its own live geometry.
        art.Scene.AddObject(0, PointF.Empty, new SizeF(80, 60), 0, 0,
            Color.White, Color.Transparent, 515_751, ShapeKind.Rectangle);
        var retained = Seek(0);
        var overflow = Seek(1);
        AssertTimeline(retained.VirtualAtomCount > 500_000 && retained.VirtualAtomCount == overflow.VirtualAtomCount
            && !ReferenceEquals(retained, overflow) && !(bool)reused.GetValue(form)!,
            "The equal-weight fixture did not exercise a distinct over-budget exposure.");
        AssertTimeline(ReferenceEquals(retained, Seek(0)) && (bool)reused.GetValue(form)!,
            "An equal-weight exposure evicted the cached composition.");
        AssertTimeline(!ReferenceEquals(overflow, Seek(1)) && !(bool)reused.GetValue(form)!,
            "The frame history retained both over-budget compositions.");
        instance.X += 100;
        AssertTimeline(!ReferenceEquals(retained, Seek(0)) && !(bool)reused.GetValue(form)!,
            "An over-budget exposure kept a stale neighboring composition after editing.");
        Console.WriteLine("drawing_underlay_frame_reuse=ok");
    }

    private static void RunDrawingFramePresentationRegression()
    {
        using var form = CreateOffscreenSnapPointForm();
        var type = typeof(MainForm);
        var project = (VectorProject)RequireField(type, "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(type, "_stage").GetValue(form)!;
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var scene = project.Scenes[0];
        scene.Dimension = SceneDimension.TwoD;
        var host = scene.DrawingScene;
        host.AddFreehandStroke(0, [new(-800, -900), new(800, -900)], 120, Color.Lime, false, 3);
        var symbol = project.DrawingObjects[0];
        symbol.Scene.CreateEmpty();
        for (int i = 0; i < 512; i++)
        {
            int x = (i % 32 - 16) * 80, y = (i / 32 - 8) * 80;
            symbol.Scene.AddPathObject(0, [new(x, y), new(x + 60, y), new(x, y + 60)],
                0, Color.Coral, Color.Transparent, 3);
        }
        AssertTimeline(project.TryAddSceneInstance(scene.Id, symbol.Id, PointF.Empty, 0, out _),
            "Could not add the drawing frame fixture.");
        var instance = scene.Instances.Single();
        instance.SetPositionAtFrame(1, new PointF(480, 0));
        foreach (var track in scene.Timeline.Tracks.ToArray()) scene.Timeline.SetTrackDuration(track.Id, 2);
        ((WorkspaceTabs)RequireField(type, "_workspaceTabs").GetValue(form)!).SelectedView = WorkspaceView.SceneEditor;
        form.Show();
        Application.DoEvents();
        RequireMethod(type, "BindSceneEditStage", [typeof(bool)]).Invoke(form, [true]);
        var set = RequireMethod(type, "SetFrame");
        void Seek(int frame) => set.Invoke(form, [frame, true, true, false]);
        Seek(0);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 64, CameraY = 0 });
        PaintStage(stage);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        PaintStage(stage);
        var first = CaptureStageGpuPixels(stage);
        AssertTimeline(stage.HasDrawingFrame && stage.LastStats.DrawnObjects >= 512,
            "The dense drawing did not produce an editable GPU frame. " + renderer.MeshFailure);
        var tick = RequireMethod(type, "TickDrawingPreparation");
        var worker = RequireField(type, "_drawingWorker");
        var frames = (System.Collections.IList)RequireField(type, "_sceneFrameCompositions").GetValue(form)!;
        bool IsPrepared(int frame)
        {
            foreach (object entry in frames)
                if ((int)entry.GetType().GetProperty("Frame")!.GetValue(entry)! == frame
                    && stage.HasPreparedDrawing(RequireField(entry.GetType(), "ImageKey").GetValue(entry)!))
                    return true;
            return false;
        }
        var timer = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            tick.Invoke(form, null);
            Thread.Sleep(16);
            Application.DoEvents();
        // An earlier job for the pre-resize camera may already have exited.
        // Wait for this view's published frame under the original time limit.
        } while (!IsPrepared(1) && timer.ElapsedMilliseconds < 10000);
        tick.Invoke(form, null);
        var images = (System.Collections.IList)RequireField(typeof(Direct2DStageRenderer), "_drawingFrames").GetValue(renderer)!;
        AssertTimeline(IsPrepared(0) && IsPrepared(1) && images.Count == 2,
            "The prepared camera did not retain both exposures or left an older camera in the prefetch budget.");
        var hits = renderer.DrawingFrameHits;
        var direct = renderer.DrawingFrameDirectPresents;
        var uploads = renderer.MeshUploads;
        byte[] CaptureSeek(int frame)
        {
            var gpu = (StageGpuDevice)RequireField(typeof(Direct2DStageRenderer), "_gpuDevice").GetValue(renderer)!;
            var before = stage.RenderedFrameCount;
            byte[]? pixels = null;
            gpu.CaptureBeforePresent = context => pixels = ReadStageGpuPixels(context, stage.ClientSize);
            try { Seek(frame); }
            finally { gpu.CaptureBeforePresent = null; }
            AssertTimeline(stage.RenderedFrameCount == before + 1 && stage.LastFrameUsedDirect2D && pixels is not null,
                $"Cached seek failed: renders={stage.RenderedFrameCount - before}, D2D={stage.LastFrameUsedDirect2D}, " +
                $"captured={pixels is not null}, hits={renderer.DrawingFrameHits - hits}, prepared={stage.HasDrawingFrame}, " +
                $"worker={worker.GetValue(form) is Thread { IsAlive: true }}, elapsed={timer.ElapsedMilliseconds}ms.");
            return pixels!;
        }
        var second = CaptureSeek(1);
        AssertTimeline(renderer.DrawingFrameHits == hits + 1 && renderer.MeshUploads == uploads
            && !first.AsSpan().SequenceEqual(second) && ReferenceEquals(stage.Scene, host)
            && stage.Frame == 1 && host.EditFrame == 1 && stage.LastStats.DrawnObjects >= 512,
            "The prepared frame did not switch pixels and editable content together.");
        AssertTimeline(first.AsSpan().SequenceEqual(CaptureSeek(0)) && renderer.DrawingFrameHits == hits + 2,
            "Returning to the first drawing frame changed its pixels.");
        AssertTimeline(stage.LayerContentHighlightVisible && renderer.DrawingFrameDirectPresents == direct,
            "The live layer highlight must be rendered on top of both cached frames.");
        RequireMethod(type, "DismissStageLayerContentHighlight").Invoke(form, null);
        var clean = CaptureStageGpuPixels(stage);
        AssertTimeline(!first.AsSpan().SequenceEqual(clean), "Dismissing the highlight did not change the pixels.");
        direct = renderer.DrawingFrameDirectPresents;
        hits = renderer.DrawingFrameHits;
        second = CaptureSeek(1);
        AssertTimeline(!clean.AsSpan().SequenceEqual(second) && clean.AsSpan().SequenceEqual(CaptureSeek(0))
            && renderer.DrawingFrameDirectPresents == direct + 2,
            "The clean frames did not round-trip through direct presentation.");
        stage.SetPenAnchorGuides(PointF.Empty, true, true, false, false);
        var overlaid = CaptureStageGpuPixels(stage);
        AssertTimeline(!clean.AsSpan().SequenceEqual(overlaid) && renderer.DrawingFrameDirectPresents == direct + 2
            && renderer.DrawingFrameHits > hits + 2,
            "A direct present concealed the active guide.");
        stage.ClearPenAnchorGuides();
        AssertTimeline(clean.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "Removing the guide did not restore the clean frame.");
        hits = renderer.DrawingFrameHits;
        instance.SetPositionAtFrame(1, new PointF(-640, 0));
        Seek(1);
        var edited = CaptureStageGpuPixels(stage);
        AssertTimeline(!second.AsSpan().SequenceEqual(edited) && renderer.DrawingFrameHits == hits,
            "A placement edit reused stale GPU pixels.");
        stage.Pan(9, 0);
        AssertTimeline(!edited.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "Changing the camera reused stale GPU pixels.");
        var cursor = new Point(stage.Width / 2 + 23, stage.Height / 2 - 51);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1.0036058f, CameraX = 0, CameraY = 0 });
        var initial = stage.CaptureViewState();
        stage.ZoomAt(cursor, 1.25f);
        stage.ZoomAt(cursor, .8f);
        AssertTimeline(stage.CaptureViewState() == initial, "Round-trip zoom accumulated camera rounding error.");
        stage.ZoomAt(cursor, 1.25f);
        stage.Pan(7, -9);
        var anchored = stage.ScreenToWorld(cursor);
        stage.ZoomAt(cursor, .8f);
        var afterPan = stage.ScreenToWorld(cursor);
        AssertTimeline(stage.CaptureViewState() != initial && Math.Abs(anchored.X - afterPan.X) < .01f
            && Math.Abs(anchored.Y - afterPan.Y) < .01f, "Zoom restored an anchor from before a pan.");
        Console.WriteLine("drawing_frame_background_pixels_and_edits=ok");
        RunMixedDrawingHistoryRegression();
        RunDrawingPanRegression();
        RunDensePathFrameRegression();
    }

    private static void RunDensePathFrameRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var art = new VectorScene();
        art.CreateEmpty();
        void AddRing(int i)
        {
            var points = new PointF[1024];
            for (int j = 0; j < points.Length; j++)
            {
                var angle = j * MathF.Tau / points.Length;
                points[j] = new PointF((i % 3 - 1) * 2400 + 840 * MathF.Cos(angle),
                    (i / 3 - 1) * 2400 + 840 * MathF.Sin(angle));
            }
            art.AddPathObject(0, points, 0, Color.Teal, Color.Transparent, (uint)points.Length);
        }
        AddRing(0);
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 1) }
        };
        using var form = new Form { ClientSize = new Size(480, 320), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        stage.SetSceneCompositionResult(composition, art, preserveWorkspaceFrameCache: true);
        stage.BindCachedDrawingUnderlay(art, composition, composition, 0);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        PaintStage(stage); // Ensure the swap chain exists even when Show did not paint.
        var small = CaptureStageGpuPixels(stage);
        AssertTimeline(!stage.HasDrawingFrame, "A small path unnecessarily occupied a drawing frame.");
        for (int i = 1; i < 8; i++) AddRing(i);
        var dense = CaptureStageGpuPixels(stage);
        var hits = renderer.DrawingFrameHits;
        AssertTimeline(stage.HasDrawingFrame && stage.LastStats.DrawnObjects == 8
            && !small.AsSpan().SequenceEqual(dense) && dense.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage))
            && renderer.DrawingFrameHits == hits + 1, "Dense path replay changed pixels or missed its frame.");
        AddRing(8);
        var edited = CaptureStageGpuPixels(stage);
        AssertTimeline(!dense.AsSpan().SequenceEqual(edited) && stage.LastStats.DrawnObjects == 9
            && renderer.DrawingFrameHits == hits + 1, "Adding a path reused stale pixels.");
        // A gap in the nested placements can still expose a complex editable
        // host. No empty scene should be bound into the picking or paint tree.
        stage.BindScene(art);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        var gap = new SceneCompositionResult();
        stage.SetSceneCompositionResult(gap, host, preserveWorkspaceFrameCache: true);
        stage.BindCachedDrawingUnderlay(host, gap, gap, 0);
        var original = CaptureStageGpuPixels(stage);
        hits = renderer.DrawingFrameHits;
        AssertTimeline(stage.UnderlayScene is null && !stage.HasLayeredUnderlay
            && stage.HasDrawingFrame && stage.LastStats.DrawnObjects == 9
            && original.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)) && renderer.DrawingFrameHits == hits + 1,
            "An empty exposure failed to replay its editable vector host.");
        art.TranslateObjectsForPreview([0], 500, 0);
        AssertTimeline(!original.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage))
            && renderer.DrawingFrameHits == hits + 1, "A host edit left stale empty-exposure pixels.");
        stage.SetSceneCompositionResult(new SceneCompositionResult(), host, preserveWorkspaceFrameCache: true);
        AssertTimeline(!stage.HasDrawingFrame, "A different composition reused a previous exposure.");
        stage.SetSceneCompositionResult(gap, host, preserveWorkspaceFrameCache: true);
        // Keep pure red and blue exclusive to the bitmap checked below.
        host.AddPathObject(0, [new(0, 0), new(100, 0), new(100, 200)], 0, Color.Purple, Color.Transparent, 3);
        AssertTimeline(!stage.HasDrawingFrame, "An empty exposure survived newly added artwork.");
        stage.BindScene(host);
        AssertTimeline(!stage.IsBoundEmptyExposure && !stage.HasDrawingFrame, "A scene switch retained an empty exposure.");

        // Even a small collection of expensive paths can include a bitmap.
        // Require the same asset proof and sampling checks as the larger case.
        var bitmap = new BitmapImageRaster(new BitmapImageRasterKey("dense-red", 8, 8));
        for (int i = 0; i < bitmap.Pixels.Length; i += 4)
            bitmap.Pixels[i + 2] = bitmap.Pixels[i + 3] = 255;
        stage.BitmapImageResolver = _ => bitmap;
        stage.BitmapImageKeyResolver = _ => bitmap.Key;
        // The middle ring is opaque. Leave the bitmap visible beside it.
        var bitmapIndex = host.AddBitmapObject(0, new PointF(4400, 0), new BitmapObjectData
            { ImageAssetId = "dense", PlacedSize = new SizeF(1000, 1000) });
        stage.SetSceneCompositionResult(composition, art, preserveWorkspaceFrameCache: true);
        stage.BindCachedDrawingUnderlay(art, composition, new object(), 0);
        var red = CaptureStageGpuPixels(stage);
        static bool ContainsPixel(byte[] pixels, uint argb) =>
            System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels).Contains(argb);
        AssertTimeline(ContainsPixel(red, 0xFFFF0000), "Missing red bitmap.");
        AssertTimeline(stage.HasDrawingFrame && red.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "A dense path mixed with an image failed to replay.");
        bitmap = new BitmapImageRaster(new BitmapImageRasterKey("dense-blue", 8, 8));
        for (int i = 0; i < bitmap.Pixels.Length; i += 4)
            bitmap.Pixels[i] = bitmap.Pixels[i + 3] = 255;
        AssertTimeline(!stage.HasDrawingFrame, "A dense path retained a stale bitmap key.");
        var blue = CaptureStageGpuPixels(stage);
        AssertTimeline(!red.AsSpan().SequenceEqual(blue) && ContainsPixel(blue, 0xFF0000FF),
            "A dense path retained the previous bitmap after an asset change.");

        // Mask membership is independent of the host and artwork revisions.
        // Use the same image key throughout, including after a clip disappears.
        var mask = new VectorScene();
        mask.CreateEmpty();
        mask.AddPathObject(0, [new(-6000, -5000), new(0, -5000), new(0, 5000), new(-6000, 5000)],
            0, Color.White, Color.Transparent, 4);
        void SetClips(int ring, int frame = 0) => stage.SetSceneCompositionMaskClips(
            [new(art, mask, frame, new HashSet<int> { ring }), new(host, mask, 0, new HashSet<int> { bitmapIndex })],
            preserveWorkspaceFrameCache: true);
        SetClips(4);
        AssertTimeline(!stage.HasDrawingFrame, "A new scene mask was ignored.");
        var clipped = CaptureStageGpuPixels(stage);
        hits = renderer.DrawingFrameHits;
        SetClips(4);
        AssertTimeline(stage.HasDrawingFrame,
            $"Clipped scene not retained. Path {renderer.LastSceneDrawPath}, stats {stage.LastStats}.");
        AssertTimeline(!blue.AsSpan().SequenceEqual(clipped) && !ContainsPixel(clipped, 0xFF0000FF),
            $"The host clip did not hide the bitmap. Unchanged {blue.AsSpan().SequenceEqual(clipped)}.");
        AssertTimeline(clipped.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)) && renderer.DrawingFrameHits == hits + 1,
            "An unchanged pair of external masks failed to replay its clipped pixels.");
        SetClips(3);
        AssertTimeline(!stage.HasDrawingFrame && !clipped.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "A reassigned mask retained the old target pixels.");
        SetClips(3, -1);
        AssertTimeline(!stage.HasDrawingFrame, "A blank mask exposure reused a visible clip.");
        var hidden = CaptureStageGpuPixels(stage);
        mask.TranslateObjectsForPreview([0], 6000, 0);
        AssertTimeline(!stage.HasDrawingFrame && !hidden.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "An external mask edit retained the old bitmap pixels.");
        stage.SetSceneCompositionMaskClips([], preserveWorkspaceFrameCache: true);
        AssertTimeline(!stage.HasDrawingFrame && blue.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "Removing the last external clip did not restore the full drawing.");

        // One shared mask and individual equivalent masks must produce the
        // same pixels, including unmasked objects between the targets.
        int[] rings = [0, 1, 3, 4, 5, 7, 8];
        stage.SetSceneCompositionMaskClips([new(art, mask, 0, rings.ToHashSet())],
            preserveWorkspaceFrameCache: true);
        var shared = CaptureStageGpuPixels(stage);
        stage.SetSceneCompositionMaskClips(rings.Select(i =>
            new SceneCompositionMaskClip(art, mask, 0, new HashSet<int> { i })), preserveWorkspaceFrameCache: true);
        AssertTimeline(!stage.HasDrawingFrame && !shared.AsSpan().SequenceEqual(blue)
            && shared.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "A shared scene mask changed per-object coverage or painter order.");
        Console.WriteLine("dense_path_frame_pixels_and_edits=ok");
    }

    private static void RunDrawingPanRegression()
    {
        CheckDrawingPan(false);
        CheckDrawingPan(true);
    }

    private static void CheckDrawingPan(bool masked)
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var art = new VectorScene();
        art.CreateEmpty(masked ? 2 : 1);
        // Freehand-only artwork exercises the D2D object fallback without
        // relying on machine-specific triangle or video-memory exhaustion.
        for (int i = 0; i < 640; i++)
        {
            float x = VectorUnits.FromPixels(i % 40 * 13 - 260);
            float y = VectorUnits.FromPixels(i / 40 * 20 - 156);
            art.AddFreehandStroke(0, [new(x, y), new(x + 140, y + 50), new(x + 290, y)],
                40, Color.FromArgb(180, i % 2 == 0 ? Color.Coral : Color.Lime), false, 3);
        }
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, art.LayerCount) }
        };
        if (masked)
        {
            art.LayerKinds[1] = DrawingLayerKind.Mask;
            art.LayerLocked[1] = true;
            art.AddFreehandStroke(1, [new(-6500, -1800), new(0, 0), new(6500, 1800)], 2300, Color.White, false, 3);
            composition.LayerMasks = new(new() { [0] = new[] { 1 } }, new() { [1] = new[] { 1 } }, new());
        }
        using var form = new Form { ClientSize = new Size(480, 320), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = .5f };
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        stage.SetSceneCompositionResult(composition, art, preserveWorkspaceFrameCache: true);
        stage.BindCachedDrawingUnderlay(art, composition, composition, 0);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        PaintStage(stage);
        var before = CaptureStageGpuPixels(stage);
        var builds = renderer.DrawingFrameBuilds;
        stage.Pan(19, -7);
        var actual = CaptureStageGpuPixels(stage);
        var reused = renderer.LastPlanarPanReusedObjects;
        AssertTimeline(stage.LastFrameUsedDirect2D && reused > 0 && reused < stage.LastStats.DrawnObjects
            && stage.LastStats.DrawnObjects == stage.LastStats.VisibleObjects && renderer.DrawingFrameBuilds == builds,
            $"Drawing pan retained an incomplete preview or failed to reuse the interior: {reused}/{stage.LastStats.DrawnObjects}.");
        RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
        var expected = CaptureStageGpuPixels(stage);
        AssertTimeline(renderer.LastPlanarPanReusedObjects == 0 && renderer.DrawingFrameBuilds > builds,
            "The moving frame entered the settled drawing cache.");
        var copy = Rectangle.Intersect(stage.ClientRectangle, new Rectangle(19, -7, stage.Width, stage.Height));
        copy.Inflate(-6, -6);
        for (int row = copy.Top; row < copy.Bottom; row++)
            before.AsSpan(((row + 7) * stage.Width + copy.Left - 19) * 4, copy.Width * 4)
                .CopyTo(expected.AsSpan((row * stage.Width + copy.Left) * 4));
        AssertTimeline(actual.AsSpan().SequenceEqual(expected), "Incorrect drawing pan interior or exposed edge.");
        stage.Pan(.5f, 0);
        PaintStage(stage);
        AssertTimeline(renderer.LastPlanarPanReusedObjects == 0, "A fractional pan borrowed unaligned drawing pixels.");
        stage.Pan(-.5f, 0);
        art.TranslateObjectsForPreview([330], 50, 180);
        stage.Pan(4, 0);
        PaintStage(stage);
        AssertTimeline(renderer.LastPlanarPanReusedObjects == 0, "A drawing pan retained edited geometry.");
        Console.WriteLine($"drawing_pan_edges_and_edits=ok,masked={masked},reused={reused}");
    }

    private static void RunMixedDrawingHistoryRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        host.AddFreehandStroke(0, [new(-500, -800), new(500, -800)], 50, Color.Coral, false, 3);
        foreach (var track in host.Timeline.Tracks.ToArray()) host.Timeline.SetTrackDuration(track.Id, 2);
        var mixed = new VectorScene();
        mixed.CreateEmpty();
        mixed.AddBitmapObject(0, PointF.Empty, new BitmapObjectData
        {
            ImageAssetId = "frame-test", PlacedSize = new SizeF(1000, 1000)
        });
        var vectors = MakeVectors(mixed);
        static VectorScene MakeVectors(VectorScene? mixed = null)
        {
            var art = new VectorScene();
            art.CreateEmpty();
            for (int i = 0; i < 512; i++)
            {
                int x = (i % 32 - 16) * 55, y = (i / 32 - 8) * 55;
                if (i < 127) mixed?.AddFreehandStroke(0, [new(x, y), new(x + 40, y)], 24, Color.Lime, false, 3);
                art.AddPathObject(0, [new(x, y), new(x + 40, y), new(x, y + 40)],
                    0, Color.Blue, Color.Transparent, 3);
            }
            return art;
        }
        var image = MakeImage(0);
        var sampling = BitmapSampling.Linear;
        using var form = new Form { ClientSize = new Size(480, 320), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host)
        {
            Dock = DockStyle.Fill, WorldGridOpacity = 0, BitmapImageResolver = _ => image,
            BitmapImageKeyResolver = _ => image.Key, BitmapImageSamplingProvider = _ => sampling
        };
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        var draw = RequireMethod(typeof(StageControl), "DrawGdiFrame");
        var compositions = new[] { MakeComposition(), MakeComposition() };
        VectorScene? externalMask = null;
        var targets = Enumerable.Range(0, vectors.ObjectCount).ToHashSet();
        void Bind(int frame)
        {
            var art = frame == 0 ? mixed : vectors;
            var result = compositions[frame];
            stage.SetSceneCompositionResult(result, art, preserveWorkspaceFrameCache: true);
            stage.BindCachedDrawingUnderlay(art, result, result, frame);
            if (externalMask is not null)
                stage.SetSceneCompositionMaskClips(frame == 1
                    ? [new SceneCompositionMaskClip(art, externalMask, 0, targets)] : [],
                    preserveWorkspaceFrameCache: true);
            host.EditFrame = stage.Frame = frame;
        }
        Bind(0);
        bool decoded = false;
        stage.BitmapImageResolver = _ => { decoded = true; return image; };
        stage.BitmapImageKeyResolver = _ => decoded ? image.Key : null;
        AssertTimeline(Direct2DStageRenderer.TryCaptureDrawingSources(stage, out var verified)
            && verified is { Count: 1 } && verified["frame-test"] == (image.Key, sampling),
            "The first decode did not establish the bitmap's source key.");
        stage.BitmapImageKeyResolver = _ => null;
        AssertTimeline(!Direct2DStageRenderer.TryCaptureDrawingSources(stage, out _),
            "A decoded bitmap without a source proof entered the history.");
        var staleKey = MakeImage(2).Key;
        stage.BitmapImageKeyResolver = _ => staleKey;
        AssertTimeline(!Direct2DStageRenderer.TryCaptureDrawingSources(stage, out _),
            "An inconsistent bitmap source entered the history.");
        stage.BitmapImageResolver = _ => image;
        stage.BitmapImageKeyResolver = _ => image.Key;
        PaintStage(stage);
        var blue = CaptureStageGpuPixels(stage);
        AssertTimeline(stage.HasDrawingFrame && stage.LastStats.DrawnObjects > 1, "The ordinary bitmap frame was not retained.");
        Bind(1);
        var other = CaptureStageGpuPixels(stage);
        Bind(0);
        AssertTimeline(!blue.SequenceEqual(other) && blue.SequenceEqual(CaptureStageGpuPixels(stage)),
            "The GPU changed the mixed drawing on a round trip.");
        image = MakeImage(2);
        AssertTimeline(!stage.HasDrawingFrame && !blue.SequenceEqual(CaptureStageGpuPixels(stage)),
            "The GPU retained the previous bitmap after its source changed.");
        mixed.SetLayerSymbolFilters(0, RegressionSymbolFilters);
        int[] Draw(int frame, bool reuse)
        {
            Bind(frame);
            using var target = new Bitmap(stage.Width, stage.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(target)) draw.Invoke(stage, [graphics]);
            AssertTimeline(stage.LastGdiBaseFrameCacheReuses == (reuse ? 1 : 0)
                && stage.LastGdiBaseFrameCacheBuilds == (reuse ? 0 : 1) && stage.LastStats.DrawnObjects > 1,
                $"Mixed software frame {frame} expected reuse={reuse}, drawn={stage.LastStats.DrawnObjects}.");
            var pixels = new int[target.Width * target.Height];
            CopyBitmapPixels(target, pixels);
            return pixels;
        }
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var gpu = (StageGpuDevice)RequireField(typeof(Direct2DStageRenderer), "_gpuDevice").GetValue(renderer)!;
        byte[] PresentSoftware()
        {
            byte[]? pixels = null;
            gpu.CaptureBeforePresent = context => pixels = ReadStageGpuPixels(context, stage.ClientSize);
            try
            {
                AssertTimeline(renderer.TryPresentSoftwareFrame(stage, preparedFrame: true) && pixels is not null,
                    "The complete software frame was not presented.");
                return pixels!;
            }
            finally { gpu.CaptureBeforePresent = null; }
        }
        var red = Draw(0, false);
        var uploaded = PresentSoftware();
        var uploadHits = renderer.SoftwareUploadHits;
        AssertTimeline(uploaded.SequenceEqual(PresentSoftware()) && renderer.SoftwareUploadHits == uploadHits + 1,
            "An unchanged full-resolution software upload could not be replayed.");
        stage.SetMarquee(new Point(18, 12), new Point(140, 110));
        var marquee = PresentSoftware();
        AssertTimeline((stage.MarqueeOverlayActive || !uploaded.SequenceEqual(marquee))
            && renderer.SoftwareUploadHits == uploadHits + 1, "A cached upload hid the live marquee.");
        stage.ClearMarquee();
        stage.SetPenAnchorGuides(PointF.Empty, true, true, false, false);
        AssertTimeline(!uploaded.SequenceEqual(PresentSoftware()) && renderer.SoftwareUploadHits == uploadHits + 1,
            "The live drawing guides were absent from the software upload.");
        stage.ClearPenAnchorGuides();
        AssertTimeline(uploaded.SequenceEqual(PresentSoftware()) && renderer.SoftwareUploadHits == uploadHits + 2
            && red.SequenceEqual(Draw(0, true)), "A transient overlay contaminated the upload or GDI output.");
        var margin = stage.ComputeGdiBaseFrameOverscan();
        Bind(1);
        PaintStage(stage);
        AssertTimeline(stage.LastFrameUsedDirect2D && red.SequenceEqual(Draw(0, true)),
            "A GPU frame discarded or changed the neighboring software image.");
        var filled = vectors;
        vectors = new VectorScene();
        vectors.CreateEmpty();
        Bind(1);
        PaintStage(stage);
        AssertTimeline(stage.UnderlayScene is null && stage.LastStats.DrawnObjects <= host.ObjectCount
            && red.SequenceEqual(Draw(0, true)), "An empty drawing exposure replayed or evicted its neighbor.");
        vectors = filled;
        vectors.SetLayerSymbolFilters(0, RegressionSymbolFilters);
        var plain = Draw(1, false);
        AssertTimeline(margin != stage.ComputeGdiBaseFrameOverscan() && !red.SequenceEqual(plain)
            && red.SequenceEqual(Draw(0, true)) && plain.SequenceEqual(Draw(1, true)),
            "Different panning margins changed the retained software frames.");
        Draw(0, true);
        vectors = MakeVectors();
        vectors.SetLayerSymbolFilters(0, RegressionSymbolFilters);
        compositions[1].LayerMasks = new([], [], []);
        AssertTimeline(plain.SequenceEqual(Draw(1, true)), "Rebuilt layer IDs prevented exact software reuse.");
        Draw(0, true);
        vectors = MakeVectors();
        vectors.SetLayerSymbolFilters(0, RegressionSymbolFilters);
        vectors.LayerOpacity[0] = 0.25f;
        compositions[1].LayerMasks = new([], [], []);
        AssertTimeline(!plain.SequenceEqual(Draw(1, false)), "Changed layer opacity reused an earlier projection.");
        sampling = BitmapSampling.Point;
        Draw(0, false);
        image = MakeImage(0);
        AssertTimeline(!red.SequenceEqual(Draw(0, false)), "The software frame retained a replaced bitmap.");
        uploadHits = renderer.SoftwareUploadHits;
        AssertTimeline(!uploaded.SequenceEqual(PresentSoftware()) && renderer.SoftwareUploadHits == uploadHits,
            "The GPU retained the previous software upload after an asset edit.");
        externalMask = new VectorScene();
        externalMask.CreateEmpty();
        externalMask.AddPathObject(0, [new(-900, -450), new(0, -450), new(0, 450), new(-900, 450)],
            0, Color.White, Color.Transparent, 4);
        var clipped = Draw(1, false);
        Draw(0, true);
        AssertTimeline(clipped.SequenceEqual(Draw(1, true)), "Restored external mask pixels changed.");
        Draw(0, true);
        externalMask.AddPathObject(0, [new(0, -450), new(900, -450), new(900, 450), new(0, 450)],
            0, Color.White, Color.Transparent, 4);
        AssertTimeline(!clipped.SequenceEqual(Draw(1, false)), "Changed mask geometry reused stale pixels.");
        Draw(0, true);
        targets.Remove(0);
        Draw(1, false);
        // A pending warp on frame zero must never publish provisional
        // pixels or discard the independent completed frame next to it.
        externalMask = null;
        stage.SetSceneCompositionMaskClips([], preserveWorkspaceFrameCache: true);
        image = new BitmapImageRaster(new BitmapImageRasterKey("frame-warp", 512, 512));
        for (var i = 0; i < image.Pixels.Length; i += 4)
            image.Pixels[i + 1] = image.Pixels[i + 3] = 255;
        var source = mixed.GetRawObjectWorldBounds(0);
        mixed.SetObjectDistortions(0, [new DistortWarp(TransformOverlayFrame.FromBounds(source), new DistortEnvelope(
            new PointF(source.Left - 50, source.Top), new PointF(source.Right, source.Top + 35),
            new PointF(source.Right + 150, source.Bottom), new PointF(source.Left, source.Bottom)))]);
        Bind(0);
        PaintStage(stage);
        var pending = RequireField(typeof(StageControl), "_pendingDistortBake").GetValue(stage);
        AssertTimeline(pending is not null && RequireField(typeof(StageControl), "_currentProjection").GetValue(stage) is null,
            "The frame history accepted an unfinished background warp.");
        vectors.LayerOpacity[0] = 0.6f;
        var neighbor = Draw(1, false);
        var task = (Task)pending!.GetType().GetProperty("Task",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(pending)!;
        AssertTimeline(task.Wait(TimeSpan.FromSeconds(15)), "The adjacent frame warp did not finish.");
        RequireMethod(typeof(StageControl), "PollBitmapDistortion").Invoke(stage, null);
        var final = Draw(0, false);
        AssertTimeline(stage.DistortResultBakeCompletedCount == 1 && stage.LastGdiDistortResultReuses > 0
            && neighbor.SequenceEqual(Draw(1, true)) && final.SequenceEqual(Draw(0, true)),
            "Completing an adjacent warp discarded a finished frame or changed its pixels.");
        vectors = MakeVectors();
        compositions[1] = MakeComposition();
        Bind(1);
        PaintStage(stage);
        AssertTimeline(stage.LastFrameUsedDirect2D, "The neighboring vector frame did not use Direct2D.");
        mixed.LayerOpacity[0] = 0.6f;
        Draw(0, false);
        AssertTimeline(stage.DistortResultBakeAttemptCount == 1 && stage.LastGdiDistortResultReuses > 0,
            "An intervening GPU frame forced the same image to bake again.");
        stage.BindScene(host);
        AssertTimeline((long)RequireField(typeof(StageControl), "_distortResultCacheBytes").GetValue(stage)! == 0,
            "Rebinding a scene retained detached native images.");
        // The whole batch must be submitted by one paint. Do not pump a
        // timer or issue another draw to start each subsequent object.
        for (int i = 1; i < 5; i++)
        {
            var id = mixed.AddBitmapObject(0, new PointF(i * 35, i * -30), new BitmapObjectData
                { ImageAssetId = "frame-test", PlacedSize = new SizeF(1000, 1000) });
            var rect = mixed.GetRawObjectWorldBounds(id);
            mixed.SetObjectDistortions(id, [new DistortWarp(TransformOverlayFrame.FromBounds(rect), new DistortEnvelope(
                new PointF(rect.Left - 15, rect.Top), new PointF(rect.Right, rect.Top + i * 5),
                new PointF(rect.Right + 40, rect.Bottom), new PointF(rect.Left, rect.Bottom)))]);
        }
        var attempts = stage.DistortResultBakeAttemptCount;
        var completed = stage.DistortResultBakeCompletedCount;
        Bind(0);
        PaintStage(stage);
        var head = RequireField(typeof(StageControl), "_pendingDistortBake");
        AssertTimeline(stage.DistortResultBakeAttemptCount == attempts + 5 && head.GetValue(stage) is not null
            && RequireField(typeof(StageControl), "_currentProjection").GetValue(stage) is null,
            "The first paint failed to enqueue the composed warps or published a provisional frame.");
        Bind(1);
        PaintStage(stage);
        AssertTimeline(stage.LastFrameUsedDirect2D, "The queued warps blocked the adjacent GPU exposure.");
        while (head.GetValue(stage) is { } queued)
        {
            var job = (Task)queued.GetType().GetProperty("Task",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(queued)!;
            AssertTimeline(job.Wait(TimeSpan.FromSeconds(15)), "A composed warp did not finish.");
            RequireMethod(typeof(StageControl), "PollBitmapDistortion").Invoke(stage, null);
        }
        AssertTimeline(stage.DistortResultBakeCompletedCount == completed + 5,
            "The adjacent GPU exposure cancelled or lost an unfinished warp.");
        AssertTimeline(((System.Collections.IDictionary)RequireField(typeof(StageControl), "_distortResultCache")
            .GetValue(stage)!).Count == 0, "A detached result retained its old scene.");
        var batched = Draw(0, false);
        AssertTimeline(stage.LastGdiDistortResultReuses >= 5 && batched.SequenceEqual(Draw(0, true)),
            "Composed warps did not reuse the completed pixels.");
        stage.BindScene(host);
        var synchronous = Draw(0, false);
        AssertTimeline(batched.Length == synchronous.Length, "Background warp dimensions changed on redraw.");
        if (!batched.SequenceEqual(synchronous))
        {
            var changes = Enumerable.Range(0, batched.Length).Where(i => batched[i] != synchronous[i]);
            var first = changes.First();
            throw new InvalidOperationException($"Background warps differ from a synchronous redraw. "
                + $"Pixels={changes.Count()}, first=({first % stage.Width},{first / stage.Width}), "
                + $"background={batched[first]:X8}, synchronous={synchronous[first]:X8}.");
        }
        Console.WriteLine("mixed_drawing_gpu_software_frames_and_sources=ok");

        static SceneCompositionResult MakeComposition() => new()
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 1) }
        };
        static BitmapImageRaster MakeImage(int channel)
        {
            var raster = new BitmapImageRaster(new BitmapImageRasterKey($"frame-image-{channel}", 8, 8));
            for (int i = 0; i < raster.Pixels.Length; i += 4)
                raster.Pixels[i + channel] = raster.Pixels[i + 3] = 255;
            return raster;
        }
    }

    private static void RunParallelMeshStrokeRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var art = new VectorScene();
        art.CreateEmpty();
        art.AddPathObject(0, [new(-1700, -900), new(1700, -900), new(0, 900)],
            0, Color.Navy, Color.Transparent, 3);
        art.AddPathObjectContours(0,
            [[new(-900, -450), new(900, -450), new(900, 450), new(-900, 450)],
             [new(-500, -250), new(500, -250), new(500, 250), new(-500, 250)]],
            0, Color.FromArgb(160, Color.Coral), Color.Transparent, 8);
        var curve = CreateNavigationBrushContour(new PointF(500, 60), 140);
        AssertTimeline(art.AppendPathBezierObjectContours(0, [curve], 0, Color.Purple,
            Color.Transparent, (uint)curve.Length) >= 0, "Missing curved fill.");
        art.CompleteDeferredBuild();
        for (int i = 0; i < 512; i++)
        {
            float x = (i % 32 - 16) * 90, y = (i / 32 - 8) * 100;
            var stroke = art.AddFreehandStroke(0,
                [new(x, y), new(x + 60, y - 45), new(x + 120, y + 20), new(x + 140, y - 30)],
                16 + i / 32f, Color.FromArgb(190, i % 2 == 0 ? Color.Gold : Color.Coral), false, 4);
            if (i % 3 != 0)
                art.SetSvgStrokeStyle(stroke, new(SvgNativeCap.Square, SvgNativeJoin.Bevel, 3));
        }
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 1) }
        };
        using var form = new Form { ClientSize = new Size(640, 420), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.SetSceneCompositionResult(composition, art);
        stage.BindUnderlayComposition(art, composition);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        byte[] serial;
        using (ParallelBatch.PushWorkerLimit(1))
        {
            form.Controls.Add(stage);
            form.Show();
            Application.DoEvents();
            stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
            PaintStage(stage);
            serial = CaptureStageGpuPixels(stage);
            AssertTimeline(renderer.PreparedStrokeCount == 0 && renderer.PreparedFillCount == 0 && renderer.MeshVertices > 0
                && stage.LastStats.DrawnObjects >= 512, "The serial stroke fixture was not drawn. " + renderer.MeshFailure);
        }
        var vertices = renderer.MeshVertices;
        var uploads = renderer.MeshUploads;
        renderer.ReleaseTarget();
        PaintStage(stage);
        var parallel = CaptureStageGpuPixels(stage);
        AssertTimeline(serial.AsSpan().SequenceEqual(parallel) && renderer.MeshVertices == vertices
            && renderer.MeshUploads == uploads + 1
            && (ParallelBatch.MaximumWorkerCount == 1 || renderer.PreparedStrokeCount == 512 && renderer.PreparedFillCount == 3),
            $"Batching changed pixels, vertex count or draw order. Strokes={renderer.PreparedStrokeCount} fills={renderer.PreparedFillCount}. {renderer.MeshFailure}");
        Console.WriteLine($"parallel_mesh_strokes=ok prepared={renderer.PreparedStrokeCount} fills={renderer.PreparedFillCount} vertices={vertices}");
    }

    private static void RunRetainedMeshRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var hostStroke = host.AddFreehandStroke(0, [new(2000, -1000), new(3200, -1000)], 150,
            Color.Lime, false, 3);
        var art = new VectorScene();
        art.CreateEmpty(layers: 8);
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
        const string imageId = "retained-mesh-bitmap";
        var image = new BitmapImageRaster(new BitmapImageRasterKey(imageId, 8, 8));
        for (int i = 0; i < image.Pixels.Length; i += 4)
        {
            image.Pixels[i] = 255;
            image.Pixels[i + 3] = 255;
        }
        art.AddBitmapObject(7, new PointF(0, 1100), new BitmapObjectData
        {
            ImageAssetId = imageId, PlacedSize = new SizeF(2000, 600)
        });
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 8) },
            LayerMasks = new(new() { [1] = new[] { 0 } }, new() { [0] = new[] { 0 } }, new())
        };
        using var form = new Form { ClientSize = new Size(560, 360), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host)
        {
            Dock = DockStyle.Fill, WorldGridOpacity = 0, BitmapImageResolver = id => id == imageId ? image : null
        };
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
        var bitmapPoint = stage.WorldToScreen(800, 1100);
        var strokePoint = stage.WorldToScreen(0, 1100);
        int bitmapPixel = ((int)bitmapPoint.Y * stage.Width + (int)bitmapPoint.X) * 4;
        int strokePixel = ((int)strokePoint.Y * stage.Width + (int)strokePoint.X) * 4;
        AssertTimeline(stage.LastFrameUsedDirect2D
            && original[bitmapPixel] > 240 && original[bitmapPixel + 2] < 15
            && original[strokePixel] < 15 && original[strokePixel + 2] > 240,
            "The ordinary bitmap must stay in its layer order beside retained vectors.");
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

    private static void RunTimelineGroupReuseRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty(2, 16);
        host.LayerKinds[0] = DrawingLayerKind.Mask;
        host.LayerLocked[0] = true;
        for (int i = 0; i < 128; i++)
            host.AddFreehandStroke(1, [new(i * 10, 1000), new(i * 10, 1200)], 8, Color.Lime, false, 3);
        using var form = new Form { ClientSize = new Size(560, 360), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        stage.SetReference3DPlaybackActive(true);
        byte[] Draw(int frame, Color paint, int edge)
        {
            var art = new VectorScene();
            art.CreateEmpty(3, 16);
            art.LayerKinds[0] = DrawingLayerKind.Mask;
            art.LayerLocked[0] = true;
            art.LayerKinds[1] = DrawingLayerKind.Folder;
            art.LayerParentIds[2] = art.LayerIds[1];
            art.SetLayerBlendMode(1, LayerBlendMode.Isolate);
            art.SetLayerSymbolFilters(1, new SymbolFilters
                { ColorTransform = SymbolFlashColorTransform.Identity with
                    { Mode = SymbolColorEffectMode.Advanced, RedMultiplier = 0.8f, GreenOffset = 0.1f, AlphaMultiplier = 0.75f } });
            art.AddPathObject(0, [new(-900, -900), new(edge, -900), new(edge, 900), new(-900, 900)],
                0, Color.White, Color.Transparent, 4);
            art.AddPathObject(2, [new(-1200, -1200), new(1200, -1200), new(1200, 1200), new(-1200, 1200)],
                0, paint, Color.Transparent, 4);
            var composition = new SceneCompositionResult
            {
                HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [1] = (0, 3) },
                LayerMasks = new(new() { [2] = new[] { 0 } }, new() { [0] = new[] { 0 } }, new())
            };
            stage.SetSceneCompositionResult(composition, art);
            stage.BindUnderlayComposition(art, composition);
            stage.Frame = frame;
            if (frame == 0) PaintStage(stage); // Create the swap chain after the first complete binding.
            return CaptureStageGpuPixels(stage);
        }
        var first = Draw(0, Color.Red, 0);
        var hits = renderer.VectorGroupReuses;
        var held = Draw(1, Color.Red, 0);
        AssertTimeline(first.AsSpan().SequenceEqual(held) && renderer.VectorGroupReuses > hits
            && renderer.ComposedVectorPasses > 0 && stage.LastStats.DrawnObjects >= 128,
            "A held masked frame failed to reuse the same visible groups.");
        var changed = Draw(2, Color.Blue, 0);
        var expanded = Draw(3, Color.Blue, 800);
        AssertTimeline(!changed.AsSpan().SequenceEqual(held) && !changed.AsSpan().SequenceEqual(expanded),
            "A new fill or mask coverage reused the previous frame.");
        renderer.ClearVectorGroups();
        AssertTimeline(expanded.AsSpan().SequenceEqual(Draw(4, Color.Blue, 800)),
            "Replaying a changed mask differed from a full render.");
        stage.SetReference3DPlaybackActive(false);
        host.LayerMaskIds[1] = host.LayerIds[0];
        PaintStage(stage);
        AssertTimeline(!stage.LastFrameUsedDirect2D, "A local linked mask used the independent range renderer.");
        Console.WriteLine("timeline_group_held_fill_mask_rebind_fallback=ok");
    }

    private static void RunMaskedUnderlayPlaybackRegression()
    {
        using var form = CreateOffscreenSnapPointForm();
        var type = typeof(MainForm);
        var project = (VectorProject)RequireField(type, "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(type, "_stage").GetValue(form)!;
        var scene = project.Scenes[0];
        scene.Dimension = SceneDimension.TwoD;
        var layer = scene.Layers[0];
        var symbol = project.DrawingObjects[0];
        symbol.Scene.AddPathObject(0, [new(-500, -500), new(500, -500), new(0, 500)],
            0, Color.Orange, Color.Transparent, 3);
        AssertTimeline(project.TryAddSceneInstance(scene.Id, symbol.Id, PointF.Empty, 0, out var instance),
            "Missing playback placement.");
        instance!.SetPositionAtFrame(1, new PointF(300, 0));
        var empty = scene.AddLayer(project, "Mask target");
        AssertTimeline(project.TryAddSceneMaskLayer(scene.Id, empty.Id, out _), "Missing scene mask.");
        scene.SetActiveLayer(layer.Id);
        var index = Array.IndexOf(scene.DrawingScene.LayerIds, layer.Id);
        for (int i = 0; i < 128; i++)
            scene.DrawingScene.AddFreehandStroke(index, [new(i * 8, 0), new(i * 8, 160)], 8, Color.Coral, false, 3);
        foreach (var track in scene.Timeline.Tracks.ToArray()) scene.Timeline.SetTrackDuration(track.Id, 18);
        ((WorkspaceTabs)RequireField(type, "_workspaceTabs").GetValue(form)!).SelectedView = WorkspaceView.SceneEditor;
        form.Show();
        Application.DoEvents();
        RequireMethod(type, "BindSceneEditStage", [typeof(bool)]).Invoke(form, [true]);
        var tick = RequireMethod(type, "TickIdleVectorPlayback");
        var idle = RequireField(type, "_idleVectorPlayback");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 8000)
        {
            tick.Invoke(form, null);
            if (idle.GetValue(form) is { } worker &&
                ((PlaybackCompositionPreloadMetrics)worker.GetType().GetProperty("Metrics")!.GetValue(worker)!).ReadyFrames >= 3)
                break;
            Thread.Sleep(5);
        }
        var timeline = (TimelineStrip)RequireField(type, "_timeline").GetValue(form)!;
        var dragging = RequireField(typeof(TimelineStrip), "_draggingPlayhead");
        var original = stage.UnderlayScene!.X[0];
        dragging.SetValue(timeline, true);
        try { timeline.CurrentFrame = 1; }
        finally { dragging.SetValue(timeline, false); }
        AssertTimeline(stage.Frame == 1 && stage.UnderlayScene!.X[0] != original
            && (bool)RequireField(type, "_lastSceneCompositionReused").GetValue(form)!,
            "The scrub did not adopt its exact prepared frame.");
        RequireMethod(type, "TogglePlayback").Invoke(form, null);
        AssertTimeline(form.PlaybackCompositionPreloadStatus == "prepared_underlay",
            $"Masked playback failed to adopt its prepared underlay: {form.PlaybackCompositionPreloadStatus}");
        var seek = RequireMethod(type, "SetFrame");
        seek.Invoke(form, [2, true, false, false]);
        AssertTimeline(stage.Frame == 2 && ReferenceEquals(stage.Scene, scene.DrawingScene)
            && stage.UnderlayScene is { ObjectCount: 1 }, "Prepared playback changed the host or lost its instance.");
        var x = stage.UnderlayScene!.X[0];
        RequireMethod(type, "StopPlayback").Invoke(form, null);
        AssertTimeline(ReferenceEquals(stage.Scene, scene.DrawingScene) && stage.UnderlayScene?.X[0] == x
            && !form.PlaybackCompositionPreloadActive, "Playback did not restore the editor composition.");
        Console.WriteLine("masked_timeline_preload_handoff_stop=ok");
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
        AssertTimeline(stage.LastFrameUsedDirect2D && stage.VectorPreviewActive && renderer.VectorGroupReuses > hits && renderer.FilteredRangeUploads == uploads,
            "An in-bounds zoom rebuilt the masked frame during navigation.");
        RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
        var settled = Capture();
        renderer.ClearVectorGroups();
        AssertTimeline(!stage.VectorPreviewActive && settled.AsSpan().SequenceEqual(Capture()),
            "Settled masked pixels differ from an uncached frame at the new scale.");
        uploads = renderer.FilteredRangeUploads;
        stage.ZoomAt(new Point(230, 160), 2.2f, interactivePreview: true);
        var detailed = Capture();
        AssertTimeline(stage.LastFrameUsedDirect2D && renderer.FilteredRangeUploads > uploads,
            "The GPU kept enlarging a low-resolution masked tile after a large zoom.");
        RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
        renderer.ClearVectorGroups();
        AssertTimeline(detailed.AsSpan().SequenceEqual(Capture()),
            "Large-zoom masked preview pixels do not match a full redraw.");
        Console.WriteLine("composed_gpu_large_zoom_exact_pixels=ok");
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

    private static void RunIsolatedFlashZoomRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var art = new VectorScene();
        art.CreateEmpty(layers: 5);
        art.LayerKinds[0] = art.LayerKinds[1] = DrawingLayerKind.Folder;
        art.LayerKinds[3] = DrawingLayerKind.Mask;
        art.LayerParentIds[1] = art.LayerParentIds[3] = art.LayerParentIds[4] = art.LayerIds[0];
        art.LayerParentIds[2] = art.LayerIds[1];
        art.SetLayerBlendMode(0, LayerBlendMode.Isolate);
        art.SetLayerBlendMode(1, LayerBlendMode.LinearDodge);
        var filters = new SymbolFilters
        {
            Blur = SymbolBlurFilter.Default with { BlurX = 4, BlurY = 4, FlashCompatible = true, Quality = 3 },
            Glow = SymbolGlowFilter.Default with { BlurX = 4, BlurY = 4, QuantizedBlur = true, ColorArgb = Color.Red.ToArgb() },
            ColorTransform = new SymbolFlashColorTransform
                { Enabled = true, RedMultiplier = 1, GreenMultiplier = 1, BlueMultiplier = 1, AlphaMultiplier = .3984375f }
        };
        art.SetLayerSymbolFilters(1, filters);
        PointF[] box = [new(-2000, -2000), new(2000, -2000), new(2000, 2000), new(-2000, 2000)];
        var lamp = art.AddPathObject(2, box, 0, Color.White, Color.Transparent, 3);
        art.SetGradientPaint(lamp, GradientKind.Radial,
            [new GradientStop(0, Color.White), new GradientStop(1, Color.Transparent)],
            PointF.Empty, new PointF(2000, 0));
        var mask = art.AddPathObject(3, box, 0, Color.Black, Color.Transparent, 3);
        art.SetLayerLocked(3, true);
        art.AddPathObject(4, box, 0, Color.Blue, Color.Transparent, 3);
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 5) },
            LayerMasks = new(new() { [4] = new[] { 3 } }, new() { [3] = new[] { 3 } }, new())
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
        var initial = CaptureStageGpuPixels(stage);
        var p = stage.WorldToScreen(1300, 0);
        int pixel = ((int)p.Y * stage.Width + (int)p.X) * 4;
        AssertTimeline(renderer.IsolatedMeshDraws > 0 && initial[pixel] > 240 && initial[pixel + 1] > 75,
            $"Expected a bright translucent lamp over blue. BGRA={Convert.ToHexString(initial.AsSpan(pixel, 4))} {renderer.MeshFailure}");
        var uploads = renderer.MeshUploads;
        var tiles = renderer.FilteredRangeUploads;
        foreach (var factor in new[] { 9f, 2f, 1f / 18f })
        {
            var draws = renderer.IsolatedMeshDraws;
            stage.ZoomAt(new Point(280, 180), factor, interactivePreview: true);
            var zoomed = CaptureStageGpuPixels(stage);
            AssertTimeline(renderer.IsolatedMeshDraws > draws && renderer.MeshUploads == uploads
                && renderer.FilteredRangeUploads == tiles && zoomed[(180 * stage.Width + 280) * 4 + 1] > 75,
                "Wheel zoom lost the light or rebuilt the isolated Flash mesh at a precision boundary.");
        }
        art.SetLayerSymbolFilters(1, filters with { Glow = filters.Glow with { ColorArgb = Color.Lime.ToArgb() } });
        stage.Invalidate();
        var green = CaptureStageGpuPixels(stage);
        AssertTimeline(green[pixel + 1] > initial[pixel + 1] && green[pixel + 2] < initial[pixel + 2],
            "The isolated mesh reused a stale glow color.");

        // In-place editing keeps an isolated, masked Flash parent behind the
        // editable artwork, even when only the child or veil changes.
        var view = stage.CaptureViewState();
        var reference = stage.CaptureSymbolEditingReference("unplaced", System.Numerics.Matrix3x2.Identity, nested: false);
        var editable = new VectorScene();
        editable.CreateEmpty();
        var veil = stage.SymbolEditingVeilOpacityPercent;
        stage.BindScene(editable, editingSymbol: true, enteringSymbol: true);
        stage.SetSymbolEditingReference(reference);
        stage.SymbolEditingVeilOpacityPercent = 0;
        var background = CaptureStageGpuPixels(stage);
        AssertTimeline(renderer.LastSymbolReferenceDrawnLive && background.AsSpan().SequenceEqual(green),
            "An isolated Flash reference differed from the GPU scene before editing.");
        var parentDraws = renderer.IsolatedMeshDraws;
        editable.AddObject(0, PointF.Empty, new SizeF(600, 600), 0, 0, Color.Red, 4, ShapeKind.Rectangle);
        stage.Invalidate();
        var edited = CaptureStageGpuPixels(stage);
        var center = (180 * stage.Width + 280) * 4;
        AssertTimeline(renderer.IsolatedMeshDraws == parentDraws && edited[center + 2] > 240 && edited[center] < 15
            && edited.AsSpan(pixel, 4).SequenceEqual(background.AsSpan(pixel, 4)),
            "Editing the foreground rebuilt or changed the captured Flash parent.");
        stage.SymbolEditingVeilOpacityPercent = 75;
        var dimmed = CaptureStageGpuPixels(stage);
        AssertTimeline(renderer.IsolatedMeshDraws == parentDraws && dimmed[pixel] < edited[pixel] - 50
            && dimmed.AsSpan(center, 4).SequenceEqual(edited.AsSpan(center, 4)),
            "Changing the veil rebuilt the Flash parent or dimmed the editable child.");
        stage.ZoomAt(new Point(280, 180), 1.5f, interactivePreview: true);
        var zoom = CaptureStageGpuPixels(stage);
        AssertTimeline(renderer.LastSymbolReferenceDrawnLive && renderer.IsolatedMeshDraws > parentDraws
            && !zoom.AsSpan().SequenceEqual(dimmed), "The Flash reference was not redrawn at the new camera.");
        stage.BindScene(host);
        stage.SetSceneCompositionResult(composition, art);
        stage.BindUnderlayComposition(art, composition);
        stage.SymbolEditingVeilOpacityPercent = veil;
        stage.RestoreViewState(view);
        AssertTimeline(green.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "Leaving the symbol did not restore the masked Flash scene.");
        Console.WriteLine("symbol_reference_filtered_mesh_pixels=ok");

        art.TranslateObjectsForPreview([mask], -3000, 0);
        stage.Invalidate();
        var moved = CaptureStageGpuPixels(stage);
        AssertTimeline(moved[pixel] < green[pixel] - 50, "A moved mask retained the old isolated backdrop.");
        renderer.ClearVectorGroups();
        stage.Invalidate();
        AssertTimeline(moved.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "Rebuilding the isolated mesh changed its final pixels.");
    }

    private static void RunSymbolReferenceCoverageRegression()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var art = new VectorScene();
        art.CreateEmpty(layers: 2);
        art.LayerKinds[0] = DrawingLayerKind.Folder;
        art.LayerParentIds[1] = art.LayerIds[0];
        art.SetLayerSymbolFilters(0, new SymbolFilters { ColorTransform = new SymbolFlashColorTransform
            { Enabled = true, RedMultiplier = 1, GreenMultiplier = .4f, BlueMultiplier = 1, AlphaMultiplier = 1 } });
        for (int i = 0; i < 512; i++)
        {
            float x = i == 0 ? 0 : i == 1 ? 15000 : 30000 + 1000 * (i % 32);
            float y = i < 2 ? 0 : 1000 * (i / 32);
            art.AddPathObject(1, [new(x - 400, y - 400), new(x + 400, y - 400),
                new(x + 400, y + 400), new(x - 400, y + 400)], 0,
                i == 0 ? Color.Red : Color.Blue, Color.Transparent, 3);
        }
        var composition = new SceneCompositionResult
        {
            HostLayerRanges = new Dictionary<int, (int Start, int Count)> { [0] = (0, 2) }
        };
        using var form = new Form { ClientSize = new Size(560, 360), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.SetSceneCompositionResult(composition, art);
        stage.BindUnderlayComposition(art, composition);
        var reference = stage.CaptureSymbolEditingReference("unplaced", System.Numerics.Matrix3x2.Identity, nested: false);
        var editable = new VectorScene();
        editable.CreateEmpty();
        stage.BindScene(editable, editingSymbol: true, enteringSymbol: true);
        stage.SetSymbolEditingReference(reference);
        stage.SymbolEditingVeilOpacityPercent = 0;
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        PaintStage(stage);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var initial = CaptureStageGpuPixels(stage);
        var center = (180 * stage.Width + 280) * 4;
        var uploads = renderer.MeshUploads;
        AssertTimeline(uploads > 0 && initial[center + 2] > 240 && initial[center] < 15,
            "The local symbol reference mesh missed the initial red tile.");
        stage.Pan(-10, 0);
        CaptureStageGpuPixels(stage);
        AssertTimeline(renderer.MeshUploads == uploads, "A small pan recompiled the symbol background.");
        stage.Pan(-590, 0);
        var far = CaptureStageGpuPixels(stage);
        AssertTimeline(renderer.MeshUploads > uploads && far[center] > 240 && far[center + 2] < 15,
            "The symbol reference did not collect a newly visible blue tile.");
        stage.ZoomAt(new Point(280, 180), .4f, interactivePreview: true);
        var wide = CaptureStageGpuPixels(stage);
        var left = center - 240 * 4;
        AssertTimeline(wide[left + 2] > 240 && wide[left] < 15 && wide[center] > 240,
            "Zooming out clipped artwork beyond the previous reference bounds.");
        renderer.ReleaseTarget();
        PaintStage(stage);
        AssertTimeline(wide.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "Recreating the device changed the symbol reference.");
        Console.WriteLine("symbol_reference_mesh_coverage=ok");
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
        stage.ZoomAt(anchor, 1.15f, interactivePreview: true);
        RenderStagePixels(stage, draw, stage.Size);
        AssertTimeline(stage.LastGdiBaseFrameZoomPreviews == 1, "A small wheel step failed to reuse the current raster.");
        stage.ZoomAt(anchor, 1.15f, interactivePreview: true);
        var refreshed = RenderStagePixels(stage, draw, stage.Size);
        AssertTimeline(stage.LastGdiBaseFrameZoomPreviews == 0 && stage.LastGdiBaseFrameCacheBuilds == 1,
            "Cumulative wheel zoom kept stretching the original GDI raster.");
        RequireMethod(typeof(StageControl), "ClearGdiBaseFrameCache").Invoke(stage, null);
        AssertTimeline(CompareStagePixels(refreshed, RenderStagePixels(stage, draw, stage.Size)).Equal,
            "GDI raster refresh at the new scale changed visible pixels.");
        settle.Invoke(stage, [true]);
        RenderStagePixels(stage, draw, stage.Size);
        Console.WriteLine("composed_gdi_cumulative_zoom_exact_pixels=ok");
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

    private static void RunSingleVectorPlaybackRegression()
    {
        using var form = new MainForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-3000, -3000), Size = new Size(1280, 900) };
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var artwork = project.DrawingObjects[0];
        for (var i = 0; i < 512; i++)
            artwork.Scene.AddFreehandStroke(0, [new(i, 0), new(i, 100)], 10, Color.Coral, false, 3);
        var scene = project.Scenes[0];
        AssertTimeline(project.TryAddSceneInstance(scene.Id, artwork.Id, PointF.Empty, 0, out _),
            "Could not place the dense vector playback fixture.");
        foreach (var track in scene.Timeline.Tracks.ToArray()) scene.Timeline.SetTrackDuration(track.Id, 3);
        form.Show();
        ((WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!).SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        var simulate = RequireMethod(typeof(MainForm), "UpdateSimulation");
        var tick = RequireMethod(typeof(MainForm), "TickIdleVectorPlayback");
        var idle = RequireField(typeof(MainForm), "_idleVectorPlayback");
        for (var run = 0; run < 2; run++)
        {
            tick.Invoke(form, null);
            tick.Invoke(form, null);
            var worker = idle.GetValue(form) ?? throw new InvalidOperationException("Single playback skipped idle preparation.");
            var metrics = worker.GetType().GetProperty("Metrics")!;
            AssertTimeline(SpinWait.SpinUntil(() =>
                ((PlaybackCompositionPreloadMetrics)metrics.GetValue(worker)!).ReadyFrames == 3, TimeSpan.FromSeconds(8)),
                "Idle playback did not prepare the start and both subsequent frames.");
            RequireMethod(typeof(MainForm), "TogglePlayback").Invoke(form, null);
            AssertTimeline(stage.Frame == 0 && ReferenceEquals(worker,
                RequireField(typeof(MainForm), "_playbackCompositionPreloader").GetValue(form)),
                "Single playback did not adopt the prepared range.");
            simulate.Invoke(form, [30, 1d / 300]);
            AssertTimeline(stage.Frame == 1 && stage.ReusableVectorPlaybackScene is not null,
                "A late update skipped the middle frame of the silent vector clip.");
            simulate.Invoke(form, [30, 1d / 300]);
            AssertTimeline(stage.Frame == 2 && !stage.PlaybackActive && !form.PlaybackCompositionPreloadActive,
                "Single playback did not stop and release the prepared range.");
        }
        Console.WriteLine("vector_single_playback_restart=ok");
    }

    private static void RunVectorLoopCacheRegression()
    {
        var a = new VectorScene();
        var b = new VectorScene();
        a.CreateEmpty();
        b.CreateEmpty();
        a.AddFreehandStroke(0, [new(-500, 0), new(500, 0)], 160, Color.Coral, false, 3);
        b.AddFreehandStroke(0, [new(0, -500), new(0, 500)], 160, Color.Teal, false, 3);
        using var form = new Form { ClientSize = new Size(320, 240), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(a) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var composition = new SceneCompositionResult();
        stage.SetSceneCompositionResult(composition, a);
        PaintStage(stage);
        stage.SetReference3DPlaybackActive(true);
        byte[] ShowFrame(VectorScene scene, int frame)
        {
            stage.SetReference3DPlaybackComposition(scene, composition, null, null);
            stage.ReusableVectorPlaybackScene = scene;
            stage.SetReference3DPlaybackFrame(frame);
            stage.InvalidatePreservingWorkspaceFrameCache();
            return CaptureStageGpuPixels(stage);
        }
        var first = ShowFrame(a, 0);
        var second = ShowFrame(b, 1);
        AssertTimeline(!first.AsSpan().SequenceEqual(second), "Playback did not present distinct vector frames.");
        AssertTimeline(first.AsSpan().SequenceEqual(ShowFrame(a, 0)) && stage.LastDirect2DWorkspaceFrameCacheHits == 1,
            "A loop did not reuse the original vector frame exactly.");
        // Test the planar presenter independently of the GPU workspace cache above.
        var gpuOptics = stage.Reference3DGpuOpticsEnabled;
        stage.Reference3DGpuOpticsEnabled = false;
        using var worker = new StageControl(new VectorScene()) { Size = stage.Size };
        worker.ConfigureReference3DPlaybackPreparation(a, composition, 0,
            stage.CaptureReference3DPlaybackPreparationState());
        using var original = (IDisposable?)worker.PrepareCompositedPlaybackFrame();
        AssertTimeline(original is not null, "An unfiltered vector frame was not prepared.");
        stage.SetReference3DPlaybackComposition(a, composition, null,
            Direct2DStageRenderer.CopyFilteredPlaybackFrame(original));
        using var target = new Bitmap(stage.Width, stage.Height);
        using var output = Graphics.FromImage(target);
        AssertTimeline(renderer.TryRenderReference3DPlaybackGdi(stage, output, out var stats),
            $"First vector presentation failed ({renderer.LastReference3DPlaybackGdiStatus}).");
        AssertTimeline(stats.DrawnObjects == 1, $"Vector presentation drew {stats.DrawnObjects} objects.");
        AssertTimeline(renderer.TryRenderReference3DPlaybackGdi(stage, output, out _),
            $"Repeat vector presentation failed ({renderer.LastReference3DPlaybackGdiStatus}).");
        stage.Reference3DGpuOpticsEnabled = true;
        AssertTimeline(!renderer.TryRenderReference3DPlaybackGdi(stage, output, out _)
            && renderer.LastReference3DPlaybackGdiStatus == "gpu_optics",
            "Planar playback replaced GPU optics.");
        stage.Reference3DGpuOpticsEnabled = false;
        composition.LayerMasks = new(new() { [0] = new[] { 0 } }, new() { [0] = Array.Empty<int>() }, new());
        AssertTimeline(!renderer.TryRenderReference3DPlaybackGdi(stage, output, out _),
            "A vector surface survived a change of mask plan.");
        composition.LayerMasks = SceneCompositionMaskPlan.Empty;
        stage.DollyReferenceCameraByPixels(-50);
        AssertTimeline(!renderer.TryRenderReference3DPlaybackGdi(stage, output, out _),
            "A vector surface survived a change of camera.");
        stage.Reference3DGpuOpticsEnabled = gpuOptics;
        AssertTimeline(!first.AsSpan().SequenceEqual(ShowFrame(a, 0)) && stage.LastDirect2DWorkspaceFrameCacheHits == 0,
            "Playback reused a vector frame after zoom.");
        stage.SetReference3DPlaybackActive(false);
        AssertTimeline(renderer.Reference3DWorkspaceFrameCacheEntryCount == 0,
            "Playback retained vector surfaces after stopping.");
        Console.WriteLine("vector_loop_pixels_zoom_stop=ok");
    }
}
