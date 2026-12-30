using System.Runtime.InteropServices;
using Vector2D.RenderCore;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void RunDenseCellCollectionRegression()
    {
        const int count = 65_536;
        var scene = new VectorScene();
        scene.CreateEmpty(3);
        using (scene.BeginBulkObjectAppend(count, [0, 1, 2]))
        {
            for (var i = 0; i < count; ++i)
            {
                var layer = i % 4 == 0 ? 1 : 0;
                scene.AddObject(layer, new PointF(80, 80), new SizeF(16, 16), 0, 1, Color.Red, 4, ShapeKind.Rectangle);
            }
        }
        // Force a packed single-cell run, followed by appends. Keep the viewport
        // partial to exercise collection again when switching back to frame 0.
        scene.RebuildGeometryIndex();
        scene.AddObject(2, new PointF(80, 80), new SizeF(12, 12), 0, 0, Color.Blue, 4);
        scene.AddObject(2, new PointF(500, 500), new SizeF(12, 12), 0, 0, Color.Blue, 4);
        for (var i = 0; i < count; ++i)
        {
            scene.ObjectOrder[i] = (i % 31) switch
            {
                0 => long.MinValue, 1 => long.MaxValue, 2 => -1,
                _ => unchecked((long)i * 0x517cc1b727220a95L)
            };
            scene.ObjectSubOrder[i] = (i % 7 - 3) * .25;
        }
        AssertTimeline(scene.InsertTimelineBlankKeyframe(0, 10), "Could not create a sparse exposure.");
        var bounds = new RectangleF(40, 40, 80, 80);
        var buffer = new SceneRenderOrderBuffer();
        var dense = Check(0);
        var sparse = Check(10);
        scene.SetLayerVisible(2, false);
        Check(0);
        Console.WriteLine($"render_order_dense={count},dense_batches={dense},sparse_batches={sparse},serial_and_reference=ok");

        int Check(int frame)
        {
            var expected = CollectRenderCommandsReference(scene, bounds, frame, out var visible, out var atoms, out var area);
            var commands = new List<long>(expected.Length);
            var scanned = 0;
            using (ParallelBatch.PushWorkerLimit(1))
            {
                Collect();
                scanned = buffer.ScannedCount;
                AssertTimeline(buffer.LastCollectBatchCount == 1, "Collection exceeded the worker limit.");
            }
            Collect();
            AssertTimeline(buffer.ScannedCount == scanned && scanned >= visible
                && (ParallelBatch.MaximumWorkerCount == 1 || buffer.LastCollectBatchCount > 1),
                "Dense or sparse collection lost a partition.");
            return buffer.LastCollectBatchCount;

            void Collect()
            {
                buffer.Collect(scene, bounds, frame);
                commands.Clear();
                var drawn = buffer.Draw(scene, int.MaxValue,
                    i => commands.Add(RenderCommand(i, SceneRenderPass.Fill)),
                    i => commands.Add(RenderCommand(i, SceneRenderPass.Stroke)));
                AssertTimeline(drawn == visible && buffer.VisibleCount == visible && buffer.VisibleAtoms == atoms
                    && buffer.VisibleBoundsArea == area && commands.SequenceEqual(expected),
                    $"Incorrect draw order, bounds or counts on frame {frame}.");
            }
        }
    }

    private static void RunFilterKernelRegression()
    {
        const int width = 521, height = 259, count = width * height;
        var random = new Random(710);
        var input = new byte[count];
        random.NextBytes(input);
        var bytes = new byte[count];
        var reference = new byte[count];
        var plane = input.Select(b => b / 255f).ToArray();
        var actual = new float[count];
        var expected = new float[count];
        AssertTimeline(!FilterKernels.TryFlashBlur(input, input, width, height, true, 0, 255, 765, 1)
            && !FilterKernels.TryBlur(plane, actual, width + 1, height, true, 1, 0, 1d / 3, 1),
            "The native blur accepted an overlapping or undersized image.");
        if (!FilterKernels.Available)
        {
            Console.WriteLine("filter_kernels=managed");
            return;
        }

        int cases = 0;
        foreach (var workers in new[] { 1, ParallelBatch.MaximumWorkerCount })
        foreach (var horizontal in new[] { false, true })
        {
            foreach (var kernel in new[] { 1.01, 2, 3, 42.25, 255 })
            {
                double radius = (kernel - 1) / 2;
                int whole = (int)Math.Ceiling(radius) - 1, weight = (int)Math.Floor((radius - whole) * 255);
                SymbolFilterRasterizer.FlashAxisManaged(input, reference, width, height, horizontal, whole, weight, 255 * kernel);
                AssertTimeline(FilterKernels.TryFlashBlur(input, bytes, width, height, horizontal, whole, weight, 255 * kernel, workers)
                    && bytes.AsSpan().SequenceEqual(reference), $"Flash axis differs at width {kernel}.");
                cases++;
            }
            foreach (var radius in new[] { .001, 1, 7.5, 65.125, 950, int.MaxValue })
            {
                int whole = (int)radius;
                double fraction = radius - whole, inverse = 1 / (2 * radius + 1);
                SymbolFilterRasterizer.BoxBlurManaged(plane, expected, width, height, horizontal, whole, fraction, inverse);
                AssertTimeline(FilterKernels.TryBlur(plane, actual, width, height, horizontal, whole, fraction, inverse, workers)
                    && MemoryMarshal.AsBytes(actual.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(expected.AsSpan())),
                    $"Floating point axis differs at radius {radius}.");
                cases++;
            }
        }
        Console.WriteLine($"filter_kernels=native,cases={cases},exact_bytes=ok");
    }
}
