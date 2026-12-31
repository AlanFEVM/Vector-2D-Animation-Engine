using Vector2D.RenderCore;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private sealed class TriangleRecorder : SharpGen.Runtime.CallbackBase, ID2D1TessellationSink
    {
        internal readonly List<Triangle> Items = [];
        internal int Calls;
        public void AddTriangles(Triangle[] triangles)
        {
            Calls++;
            Items.AddRange(triangles);
        }
        public void Close() { }
    }

    private static void RunTessellationBatchRegression()
    {
        using var factory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        using var path = factory.CreatePathGeometry();
        // More than two full native batches, followed by a partial tail.
        AddTriangles(path, 521);
        static void AddTriangles(ID2D1PathGeometry geometry, int count)
        {
            using var sink = geometry.Open();
            for (int i = 0; i < count; i++)
            {
                sink.BeginFigure(new System.Numerics.Vector2(i * 3, 0), FigureBegin.Filled);
                sink.AddLine(new System.Numerics.Vector2(i * 3 + 1, 2));
                sink.AddLine(new System.Numerics.Vector2(i * 3 + 2, 0));
                sink.EndFigure(FigureEnd.Closed);
            }
            sink.Close();
        }
        using var reference = new TriangleRecorder();
        using var actual = new TriangleRecorder();
        path.Tessellate(System.Numerics.Matrix3x2.Identity, .01f, reference);
        TriangleBuilder.Tessellate(path, .01f, actual);
        AssertTimeline(reference.Items.Count >= 521 && reference.Items.SequenceEqual(actual.Items),
            "The native tessellation callback changed triangle positions or order.");
        if (FilterKernels.Export("v2d_tessellate_v1") != 0)
            AssertTimeline(actual.Calls == (actual.Items.Count + 255) / 256, "The final triangle batch was lost.");
        using var indexed = new TriangleBuilder.IndexSink();
        AssertTimeline(indexed.Collect(path, .01f), "Missing indexed tessellation.");
        var mesh = indexed.Copy();
        AssertTimeline(mesh.Indices.Length == reference.Items.Count * 3, "Incorrect indexed tessellation size.");
        for (int i = 0; i < reference.Items.Count; i++)
        {
            var t = reference.Items[i];
            AssertTimeline(mesh.Points[mesh.Indices[3 * i]] == t.Point1
                && mesh.Points[mesh.Indices[3 * i + 1]] == t.Point2
                && mesh.Points[mesh.Indices[3 * i + 2]] == t.Point3, "Tessellation order changed.");
        }
        using var oversized = factory.CreatePathGeometry();
        AddTriangles(oversized, 8193);
        AssertTimeline(!indexed.Collect(oversized, .01f), "Oversized tessellation returned a partial worker mesh.");
        indexed.AddTriangles(new Triangle[8193]);
        AssertTimeline(indexed.Collect(path, .01f) && mesh.Indices.SequenceEqual(indexed.Copy().Indices),
            "Oversized tessellation contaminated the next shape.");
        Console.WriteLine($"mesh_tessellation=ok triangles={actual.Items.Count} direct={reference.Calls} batched={actual.Calls} oversized=ok");
    }

    private static void RunIndependentRenderCoreRegression()
    {
        RunTessellationBatchRegression();
        var list = new DisplayList();
        Vertex[] points = [new(default, default, default), new(new(1, 2), default, default)];
        var id = list.Define(new Figure(points, false, false));
        points[1] = new(new(2, 3), default, default);
        AssertTimeline(id != list.Define(new Figure(points, false, false)), "Changed vertices reused a path.");
        points[1] = new(new(1, 2), default, default);
        AssertTimeline(id == list.Define(new Figure(points, false, false)), "Submitted vertices were not isolated.");

        var scene = new VectorScene();
        scene.CreateEmpty();
        var paths = new VectorScene();
        paths.CreateEmpty();
        var image = new BitmapImageRaster(new("render-core", 24, 24));
        for (var p = 0; p < image.Pixels.Length; p += 4)
        {
            image.Pixels[p] = (byte)(p / 4);
            image.Pixels[p + 2] = 150;
            image.Pixels[p + 3] = 255;
        }
        for (var i = 0; i < 128; i++)
        {
            var x = (i % 16 - 7.5f) * 800;
            var y = i / 16 * 550 - 4200;
            scene.AddBitmapObject(0, new PointF(x, y), new BitmapObjectData
                { ImageAssetId = "image", PlacedSize = new(425, 325) });
            y += 4600;
            paths.AddFreehandStroke(0, [new(x, y), new(x + 250, y + 100)], 50, Color.Coral, false, 3);
            paths.AddFreehandStroke(0, [new(x, y + 160), new(x + 230, y + 220)], 35, Color.Blue, false, 3);
        }
        using var form = new Form { ClientSize = new Size(640, 480), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(scene)
        {
            Dock = DockStyle.Fill, WorldGridOpacity = 0, NavigationPreviewEnabled = false,
            BitmapImageResolver = _ => image, BitmapImageKeyResolver = _ => image.Key,
            BitmapImageSamplingProvider = _ => BitmapSampling.Linear
        };
        stage.BindUnderlayScene(paths, new Dictionary<int, (int, int)> { [0] = (0, 1) });
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        stage.RestoreViewState(stage.CaptureViewState() with { CameraX = 0, CameraY = 0, Zoom = 1 });
        stage.SetLayerContentHighlightLayer(0, Color.Lime, Enumerable.Range(0, paths.ObjectCount).ToArray());
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var clear = RequireMethod(typeof(Direct2DStageRenderer), "ClearBaseFrameCache");
        PaintStage(stage);
        var reference = Capture(true);
        var actual = Capture(false);
        var delta = actual.Zip(reference, (a, b) => Math.Abs(a - b)).Max();
        AssertTimeline(delta <= 1 && stage.LastStats.DrawnObjects == 384 && renderer.CoreSpriteBatches > 0
            && renderer.CoreLayerBuilds > 0, $"Core drawing path failed, delta={delta}, count={stage.LastStats.DrawnObjects}, layers={renderer.CoreLayerBuilds}, sprites={renderer.CoreSpriteBatches}.");
        var reused = renderer.CoreLayerReuses;
        var highlights = renderer.CoreHighlightReuses;
        stage.Pan(5, 3);
        var panned = Capture(false);
        AssertTimeline(renderer.CoreLayerReuses > reused && renderer.CoreHighlightReuses > highlights
            && !actual.AsSpan().SequenceEqual(panned), "Core did not translate and reuse the outlines and art.");
        var builds = renderer.CoreLayerBuilds;
        paths.TranslateObjectsForPreview([0], 0, 325);
        var edited = Capture(false);
        AssertTimeline(renderer.CoreLayerBuilds > builds && !edited.AsSpan().SequenceEqual(panned),
            "Core retained stale object geometry.");
        renderer.ReleaseTarget();
        PaintStage(stage);
        AssertTimeline(edited.AsSpan().SequenceEqual(Capture(false)), "Device recreation changed core pixels.");
        var batches = renderer.CoreSpriteBatches;
        scene.X[0] = scene.X[1];
        scene.RebuildGeometryIndex();
        var overlap = Capture(false);
        AssertTimeline(renderer.CoreSpriteBatches == batches && overlap.AsSpan().SequenceEqual(Capture(true)),
            "Overlapping objects must retain ordered occlusion.");
        // Simulate messages pumped while an outer paint is resolving its first asset.
        // The inner paints must neither submit nor release that frame's target.
        var nested = false;
        var submittedInside = false;
        var retry = false;
        var painting = RequireField(typeof(StageControl), "_paintInProgress");
        stage.Invalidated += (_, _) =>
        {
            if (nested && !(bool)painting.GetValue(stage)!) retry = true;
        };
        stage.BitmapImageResolver = _ =>
        {
            if (!nested && (bool)painting.GetValue(stage)!)
            {
                nested = true;
                var before = stage.RenderedFrameCount;
                using var graphics = stage.CreateGraphics();
                using var paint = new PaintEventArgs(graphics, stage.ClientRectangle);
                var onPaint = RequireMethod(typeof(StageControl), "OnPaint");
                onPaint.Invoke(stage, [paint]);
                onPaint.Invoke(stage, [paint]);
                submittedInside = stage.RenderedFrameCount != before;
            }
            return image;
        };
        renderer.ReleaseTarget();
        PaintStage(stage);
        AssertTimeline(nested && !submittedInside && retry && stage.LastFrameUsedDirect2D,
            "Nested paint re-entered the render target or lost the deferred repaint.");
        AssertTimeline(overlap.AsSpan().SequenceEqual(Capture(false)), "Deferred repaint changed core pixels.");
        Console.WriteLine($"render_core=ok objects=384 delta={delta} pan=ok edit=ok reset=ok overlap=ok nested=ok");

        byte[] Capture(bool legacy)
        {
            renderer.DisableRenderCoreForRegression = legacy;
            clear.Invoke(renderer, null);
            stage.Invalidate();
            return CaptureStageGpuPixels(stage);
        }
    }
}
