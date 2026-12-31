namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void RunDensePlanarPanRegression()
    {
        // Three host ranges like an imported Flash scene. Mix many short strokes
        // with transparent paths, gradients, isolated colors and a backdrop blend.
        const int layers = 675, count = 16_200;
        var host = new VectorScene();
        host.CreateEmpty(3);
        host.AddPathObject(1, [new(-800, -500), new(900, -500), new(600, 500)],
            0, Color.Gold, Color.Transparent, 3);
        var art = new VectorScene();
        art.CreateEmpty(layers);
        using (art.BeginBulkObjectAppend(count, Enumerable.Range(0, layers).ToArray()))
        {
            for (int i = 0; i < count; i++)
            {
                var layer = i % layers;
                var x = (i % 180 - 90) * 265f;
                var y = (i / 180 - 45) * 295f;
                if (i % 4 != 0)
                    art.AddFreehandStroke(layer, [new(x, y), new(x + 170, y + 100), new(x + 280, y - 10)],
                        40, Color.Coral, false, 3);
                else
                {
                    var path = art.AddPathObject(layer, [new(x, y), new(x + 410, y), new(x + 160, y + 330)],
                        0, Color.FromArgb(170, Color.Blue), Color.Transparent, 3);
                    if (i % 268 == 0) art.SetGradientPaint(path, GradientKind.Linear,
                        [new GradientStop(0, Color.Red), new GradientStop(1, Color.Lime)]);
                }
            }
        }
        for (int i = 0; i < layers; i += 20)
            art.SetLayerSymbolFilters(i, new SymbolFilters { ColorTransform = new SymbolFlashColorTransform
                { Enabled = true, RedMultiplier = .4f, GreenMultiplier = 1, BlueMultiplier = 1 } });
        art.SetLayerBlendMode(42, LayerBlendMode.Multiply);
        using var form = new Form { ClientSize = new Size(1920, 1080), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(host) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        stage.BindUnderlayScene(art, new Dictionary<int, (int, int)> { [0] = (0, 225), [1] = (225, 225), [2] = (450, 225) });
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        PaintStage(stage);
        var initial = CaptureStageGpuPixels(stage);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var times = new double[24];
        var visible = new int[times.Length];
        var redrawn = new int[times.Length];
        long strokeBuilds = 0, strokeReuses = 0;
        for (int i = 0; i < times.Length; i++)
        {
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var sign = i < 12 ? 1 : -1;
            stage.Pan(9 * sign, 3 * sign);
            PaintStage(stage);
            times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            visible[i] = stage.LastStats.DrawnObjects;
            redrawn[i] = visible[i] - renderer.LastPlanarPanReusedObjects;
            strokeBuilds += renderer.LastFreehandGeometryBuilds;
            strokeReuses += renderer.LastFreehandGeometryReuses;
            AssertTimeline(stage.LastFrameUsedDirect2D && visible[i] >= 14_000
                && visible[i] == stage.LastStats.VisibleObjects, "Planar pan dropped artwork or changed renderer.");
        }
        Console.WriteLine($"planar_pan_gpu={stage.Width}x{stage.Height},drawn={visible.Min()}..{visible.Max()},samples={times.Length}," +
            $"redrawn={redrawn.Min()}..{redrawn.Max()},first_ms={times[0]:F3},avg_ms={times.Average():F3}," +
            $"p95_ms={times.Order().ElementAt(22):F3},max_ms={times.Max():F3}");
        AssertTimeline(redrawn.All(n => n > 0 && n < count / 4), "Planar pan did not reuse the visible interior on every frame.");
        Console.WriteLine($"planar_pan_strokes built={strokeBuilds} reused={strokeReuses}");
        AssertTimeline(strokeBuilds > 0 && strokeReuses > 0, "A dense pan stopped reusing edge stroke geometry.");
        AssertTimeline(initial.AsSpan().SequenceEqual(CaptureStageGpuPixels(stage)), "Round-trip planar pan changed pixels.");
        ComparePan(19, -7);
        ComparePan(-43, 0);
        ComparePan(0, 11);
        // Change stored words directly, with no revision bump. Include the
        // final partial block, a point outside the current view and a draw order.
        art.TranslateObjectsForPreview([count - 1], 100_000, 0);
        CheckRebuild(9, 3, "moving last stroke outside the view");
        AssertTimeline(art.TryGetFreehandLocalPoints(count - 1, out var points), "Missing last stroke.");
        points[^1].X += 1;
        CheckRebuild(9, 3, "offscreen point edit in the last block");
        art.ObjectOrder[8101] += 1L << 32;
        CheckRebuild(9, 3, "direct object order edit");
        art.StrokeArgb[8101] = Color.Yellow.ToArgb();
        CheckRebuild(9, 3, "direct stroke edit");
        art.UpdateLayerColorTransform(0, art.GetLayerSymbolFilters(0).ColorTransform with { GreenMultiplier = .3f });
        CheckRebuild(9, 3, "layer color edit");
        art.TranslateObjectsForPreview([8101], 0, 200);
        CheckRebuild(9, 3, "geometry edit");
        CheckRebuild(.5f, 0, "subpixel motion");
        stage.ZoomAt(new Point(stage.Width / 2, stage.Height / 2), 1.25f);
        CheckRebuild(9, 3, "zoom");
        stage.Frame++;
        CheckRebuild(9, 3, "frame");
        // OnResize otherwise paints synchronously before the pan, seeding
        // an already valid surface at the new size.
        stage.DeferResizePaint = true;
        try { form.ClientSize = new Size(1960, 1100); }
        finally { stage.DeferResizePaint = false; }
        AssertTimeline(stage.ClientSize == new Size(1960, 1100), "Stage did not resize.");
        CheckRebuild(9, 3, "resize");
        renderer.ReleaseTarget();
        CheckRebuild(9, 3, "device reset");

        void CheckRebuild(float x, float y, string change)
        {
            stage.Pan(x, y);
            PaintStage(stage);
            AssertTimeline(stage.LastFrameUsedDirect2D && renderer.LastPlanarPanReusedObjects == 0,
                $"Planar pan retained a stale frame after {change}.");
        }

        void ComparePan(int x, int y)
        {
            var before = CaptureStageGpuPixels(stage);
            stage.Pan(x, y);
            var actual = CaptureStageGpuPixels(stage);
            AssertTimeline(renderer.LastPlanarPanReusedObjects > 0, "Pixel comparison did not capture a moving frame.");
            RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
            var settled = CaptureStageGpuPixels(stage);
            AssertTimeline(!stage.VectorPreviewActive && renderer.LastPlanarPanReusedObjects == 0,
                "The settled view must rerasterize the artwork.");
            stage.NavigationPreviewEnabled = false;
            var expected = CaptureStageGpuPixels(stage);
            AssertTimeline(renderer.LastPlanarPanReusedObjects == 0 && settled.AsSpan().SequenceEqual(expected),
                $"Settled planar pan changed pixels at ({x}, {y}).");
            // Direct2D may round curve coverage differently when rasterizing at
            // another origin. Require the exact old pixels in the overlap and
            // the exact new raster in the exposed strips, including the AA rim.
            var shifted = stage.ClientRectangle;
            shifted.Offset(x, y);
            var copy = Rectangle.Intersect(stage.ClientRectangle, shifted);
            copy.Inflate(x == 0 ? 0 : -2, y == 0 ? 0 : -2);
            for (int row = copy.Top; row < copy.Bottom; row++)
                before.AsSpan(((row - y) * stage.Width + copy.Left - x) * 4, copy.Width * 4)
                    .CopyTo(expected.AsSpan((row * stage.Width + copy.Left) * 4));
            AssertTimeline(actual.AsSpan().SequenceEqual(expected), $"Incorrect planar pan overlap or edge at ({x}, {y}).");
            stage.NavigationPreviewEnabled = true;
            PaintStage(stage);
        }
    }
}
