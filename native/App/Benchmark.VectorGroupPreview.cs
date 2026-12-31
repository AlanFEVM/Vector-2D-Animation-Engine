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
        RunDrawingUnderlayFrameRegression();
        RunFilteredVectorTransformRegression();
        RunMaskedVectorGroupRegression();
        RunNestedFlashEffectRegression();
        RunIsolatedFlashZoomRegression();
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
        var moved = Seek(1);
        AssertTimeline(!(bool)reused.GetValue(form)! && moved.X[0] != originalX,
            "An instance edit reused stale underlay geometry.");
        Seek(0);
        var source = art.Timeline.Tracks.First();
        art.Timeline.SetTrackDuration(source.Id, source.Duration + 1);
        Seek(1);
        AssertTimeline(!(bool)reused.GetValue(form)!, "A symbol timeline edit reused the old underlay.");
        Console.WriteLine("drawing_underlay_frame_reuse=ok");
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
        art.TranslateObjectsForPreview([mask], -3000, 0);
        stage.Invalidate();
        var moved = CaptureStageGpuPixels(stage);
        AssertTimeline(moved[pixel] < green[pixel] - 50, "A moved mask retained the old isolated backdrop.");
        renderer.ClearVectorGroups();
        stage.Invalidate();
        AssertTimeline(moved.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)),
            "Rebuilding the isolated mesh changed its final pixels.");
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
