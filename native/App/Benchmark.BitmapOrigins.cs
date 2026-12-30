using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.DXGI;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void RunShiftedBlockNavigationRegression()
    {
        var definition = new SceneDefinition(initialFrameCount: 1);
        var scene = definition.DrawingScene;
        scene.CreateEmpty(3, 1);
        const int columns = 24, rows = 12, area = columns * rows;
        var positions = Enumerable.Range(0, area).Select(index => (long)index)
            .Concat(Enumerable.Range(0, area).Select(index => 16L * area + index)).ToArray();
        var layers = Enumerable.Range(0, 17).ToDictionary(depth => depth,
            depth => scene.LayerIds[depth == 16 ? 2 : 0]);
        var grid = new SceneBlockGrid(new SceneBlockGridSnapshot
        {
            Columns = columns, Rows = rows, CellPixels = 16, SectionDepth = 17, Layers = layers,
            Palette = [new("front", "front", false), new("rear", "rear", true)],
            Positions = positions, Materials = Enumerable.Range(0, positions.Length).Select(index => index / area).ToArray(),
            LayerOffsets = new() { [scene.LayerIds[0]] = new PointF(215, 92) }
        });
        definition.BlockGrid = grid;
        foreach (var key in positions)
        {
            var cell = grid.Decode(key);
            var layer = cell.Depth == 16 ? 2 : 0;
            scene.AddBitmapObject(layer, grid.ArtworkCenter(cell), new BitmapObjectData
            {
                ImageAssetId = layer == 0 ? "front" : "rear", BlockGridKey = key,
                PlacedSize = new SizeF(grid.CellSize, grid.CellSize)
            });
        }
        scene.CompleteDeferredBuild();
        var front = new BitmapImageRaster(new("shifted-front", 16, 16));
        var rear = new BitmapImageRaster(new("shifted-rear", 16, 16));
        for (var i = 0; i < front.Pixels.Length; i += 4)
        {
            front.Pixels[i + 2] = front.Pixels[i + 3] = 128;
            rear.Pixels[i + 1] = rear.Pixels[i + 3] = 255;
        }
        using var host = new Form { ClientSize = new Size(640, 480), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(scene)
        {
            Dock = DockStyle.Fill,
            BitmapImageResolver = id => id == "front" ? front : rear,
            BitmapImageKeyResolver = id => id == "front" ? front.Key : rear.Key,
            BitmapImageSamplingProvider = _ => BitmapSampling.Point
        };
        host.Controls.Add(stage); host.Show(); Application.DoEvents();
        stage.ConfigureReferenceView(definition);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1f, CameraX = 0, CameraY = 0 });
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var previous = Environment.GetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE");
        try
        {
            ComparePixels(null);
            ComparePixels(new SceneBlockChunk(0, 0, 0));
            scene.AddObject(1, PointF.Empty, new SizeF(160, 120), 0, 0, Color.Blue, 1, ShapeKind.Rectangle);
            scene.CompleteDeferredBuild();
            ComparePixels(null);
            PaintStage(stage);
            var builds = renderer.BlockTileCacheBuilds;
            var uploads = renderer.BlockTileBitmapUploads;
            var draws = renderer.BlockTileCacheDraws;
            for (var step = 0; step < 8; step++)
            {
                stage.Pan(4.3f, -2.2f);
                stage.ZoomAt(new Point(320, 240), 1.025f, interactivePreview: true);
                PaintStage(stage);
                AssertTimeline(renderer.DrewBlockTilesThisFrame, "Translated terrain lost its chunk cache during navigation.");
            }
            AssertTimeline(renderer.BlockTileCacheBuilds == builds && renderer.BlockTileBitmapUploads == uploads
                && renderer.BlockTileCacheDraws >= draws + 8, "Navigation rebuilt translated terrain chunks.");
            AssertTimeline(scene.MoveLayer(0, 2), "Could not reorder the translated terrain layer.");
            ComparePixels(null);
            AssertTimeline(renderer.BlockTileBitmapUploads == uploads,
                "Reordering translated terrain uploaded chunks whose pixels were unchanged.");
            Console.WriteLine("shifted_block_navigation=layer_order,alpha,isolation,interleaved_artwork,camera_reuse,reorder_reuse");
        }
        finally { Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", previous); }

        void ComparePixels(SceneBlockChunk? focus)
        {
            stage.SetBlockChunkFocus(focus);
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", "1");
            stage.Invalidate(); PaintStage(stage); PaintStage(stage);
            var expected = CaptureStageGpuPixels(stage);
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", null);
            stage.Invalidate(); PaintStage(stage); PaintStage(stage);
            var actual = CaptureStageGpuPixels(stage);
            AssertTimeline(stage.LastFrameUsedDirect2D && renderer.DrewBlockTilesThisFrame,
                "Translated terrain must retain block batching in both scene and chunk views.");
            AssertTimeline(actual.Zip(expected, (a, b) => Math.Abs(a - b)).Max() <= 1,
                "Translated chunk batching changed the painter order or the placement pixels.");
        }
    }

    private static void RunBlockMoveLayerFeedbackRegression()
    {
        var root = CreateTemporaryDirectory("block-move-feedback");
        var previous = Environment.GetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER");
        try
        {
            var path = Path.Combine(root, "tile.png");
            using (var image = new Bitmap(16, 16))
            {
                using var graphics = Graphics.FromImage(image);
                graphics.Clear(Color.FromArgb(170, Color.Coral));
                graphics.FillRectangle(Brushes.DarkGreen, 0, 0, 8, 8);
                image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            var scene = new VectorScene();
            scene.CreateEmpty(2, 1);
            var grid = new SceneBlockGrid(new SceneBlockGridSnapshot
            {
                Columns = 8, Rows = 8, CellPixels = 16,
                Layers = new() { [0] = scene.LayerIds[0], [1] = scene.LayerIds[1] },
                Palette = [new("tile", "tile", true)],
                Positions = Enumerable.Range(0, 128).Select(index => (long)index).ToArray(),
                Materials = new int[128]
            });
            var selected = new List<int>();
            for (var layer = 0; layer < 2; layer++)
            for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
            {
                var index = scene.AddBitmapObject(layer, new PointF((x - 3.5f) * grid.CellSize, (y - 3.5f) * grid.CellSize),
                    new BitmapObjectData { ImageAssetId = "tile", BlockGridKey = layer * 64 + y * 8 + x,
                        PlacedSize = new SizeF(grid.CellSize, grid.CellSize) });
                if (layer == 1) selected.Add(index);
            }
            scene.CompleteDeferredBuild();
            using var host = new Form { ClientSize = new Size(640, 480), ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
            using var stage = new StageControl(scene)
            {
                Dock = DockStyle.Fill,
                BitmapImageResolver = _ => BitmapImageRasterizer.Decode(path,
                    BitmapImageImportSettings.Default with { FilterMode = ImageFilterMode.Point }),
                BitmapImageKeyResolver = _ => BitmapImageRasterizer.TryGetSourceKey(new FileInfo(path),
                    BitmapImageImportSettings.Default with { FilterMode = ImageFilterMode.Point }, out var key) ? key : null,
                BitmapImageSamplingProvider = _ => BitmapSampling.Point
            };
            host.Controls.Add(stage); host.Show(); Application.DoEvents(); stage.Fit(); PaintStage(stage);
            stage.SetBlockChunkSelectionGrid(grid);
            stage.SetLayerContentHighlightLayer(1, Color.Cyan, blockGrid: grid);
            AssertTimeline(stage.LayerContentHighlightVisible, "The active MC layer must be outlined before selection.");
            stage.SetSelection(selected);
            AssertTimeline(!stage.LayerContentHighlightVisible, "A selected MC chunk must hide the active layer outlines.");
            var first = selected[0];
            AssertTimeline(stage.HitTestLayerHighlightChunk(new PointF(scene.X[first], scene.Y[first]), first).Count == selected.Count,
                "Hiding the layer outlines must preserve chunk picking.");
            stage.SetSelection(Array.Empty<int>());
            AssertTimeline(stage.LayerContentHighlightVisible, "Clearing the selection must restore the active layer outlines.");
            stage.SetSelection(selected);
            stage.ClearLayerContentHighlight();
            stage.BeginSelectionMoveFeedback(selected);
            var session = scene.BeginTransformSession(selected);
            foreach (var offset in new[] { 95f, -137f })
            {
                scene.ApplyTranslationSessionForPreview(session, offset, offset / 2);
                stage.Invalidate();
                AssertTimeline(stage.TryGetBlockMoveLayerCoverage(0, out var contours) && contours.Length != 0,
                    "Moving a block layer did not prepare its shared occluder mask.");
                Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER", "1");
                PaintStage(stage); PaintStage(stage);
                var expected = CaptureStageGpuPixels(stage);
                Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER", null);
                stage.Invalidate(); PaintStage(stage); PaintStage(stage);
                var actual = CaptureStageGpuPixels(stage);
                AssertTimeline(stage.LastFrameUsedDirect2D && actual.SequenceEqual(expected),
                    "Batching block movement feedback changed the GPU pixels.");
            }
            Console.WriteLine("block_move_feedback=layer_mask,pixel_identical,translated");
        }
        finally
        {
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER", previous);
            BitmapImageRasterizer.ClearCache(); DeleteTemporaryDirectory(root);
        }
    }

    private static byte[] CaptureStageGpuPixels(StageControl stage)
    {
        var renderer = RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var gpu = (StageGpuDevice?)RequireField(typeof(Direct2DStageRenderer), "_gpuDevice").GetValue(renderer)
            ?? throw new InvalidOperationException("The Stage GPU pixel capture requires a hardware swap chain.");
        byte[]? pixels = null;
        gpu.CaptureBeforePresent = context => pixels = ReadStageGpuPixels(context, stage.ClientSize);
        try { PaintStage(stage); }
        finally { gpu.CaptureBeforePresent = null; }
        AssertTimeline(stage.LastFrameUsedDirect2D && pixels is not null,
            "The Stage GPU pixel capture did not read a completed Direct2D frame.");
        return pixels!;
    }

    private static byte[] ReadStageGpuPixels(ID2D1DeviceContext context, Size size)
    {
        using var image = context.Target;
        using var source = image!.QueryInterface<ID2D1Bitmap>();
        using var readback = context.CreateBitmap(new Vortice.Mathematics.SizeI(size.Width, size.Height), IntPtr.Zero, 0,
            new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        readback.CopyFromBitmap(Point.Empty, source, new Rectangle(Point.Empty, size)).CheckError();
        var mapped = readback.Map(MapOptions.Read);
        try
        {
            var pixels = new byte[checked(size.Width * size.Height * 4)];
            for (var row = 0; row < size.Height; row++)
                Marshal.Copy(IntPtr.Add(mapped.Bits, checked(row * (int)mapped.Pitch)), pixels,
                    row * size.Width * 4, size.Width * 4);
            return pixels;
        }
        finally { readback.Unmap(); }
    }

    private static void RunBitmapOriginCacheRegression()
    {
        var root = CreateTemporaryDirectory("bitmap-origin-cache");
        var policy = Environment.GetEnvironmentVariable("VECTOR_DISABLE_BITMAP_ORIGIN_CACHE");
        try
        {
            var path = Path.Combine(root, "origin.png");
            SaveImage(Color.FromArgb(180, Color.Coral));
            BitmapImageRasterizer.ClearCache();
            var scene = new VectorScene(); scene.CreateEmpty();
            for (var index = 0; index < 3; index++)
                scene.AddBitmapObject(0, new PointF(index * 600 - 600, index * 80),
                    new BitmapObjectData { ImageAssetId = "origin", PlacedSize = new SizeF(1200, 800) });
            using var host = new Form { ClientSize = new Size(640, 480), ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
            using var stage = new StageControl(scene) { Dock = DockStyle.Fill,
                BitmapImageResolver = _ => BitmapImageRasterizer.Decode(path, BitmapImageImportSettings.Default),
                BitmapImageKeyResolver = _ => BitmapImageRasterizer.TryGetSourceKey(new FileInfo(path),
                    BitmapImageImportSettings.Default, out var key) ? key : null };
            host.Controls.Add(stage); host.Show(); Application.DoEvents(); PaintStage(stage);
            stage.BeginSelectionMoveFeedback([0, 1, 2]);
            var session = scene.BeginTransformSession([0, 1, 2]);
            scene.ApplyTranslationSessionForPreview(session, 250, -75);
            var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
            ComparePixels();
            var builds = renderer.BitmapOriginBuilds;
            AssertTimeline(builds > 0 && renderer.BitmapOriginReuses > 0, "Frozen bitmap origins were not cached/reused.");
            SaveImage(Color.FromArgb(130, Color.DodgerBlue));
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(2));
            ComparePixels();
            AssertTimeline(renderer.BitmapOriginBuilds > builds, "A changed source did not invalidate frozen bitmap origins.");
            builds = renderer.BitmapOriginBuilds;
            stage.RestoreViewState(stage.CaptureViewState() with { Zoom = stage.Zoom * 1.25f });
            ComparePixels();
            AssertTimeline(renderer.BitmapOriginBuilds > builds, "A changed camera did not invalidate frozen bitmap origins.");
            stage.ClearSelectionFillDragFront(); PaintStage(stage);
            AssertTimeline(RequireField(typeof(Direct2DStageRenderer), "_bitmapOriginTarget").GetValue(renderer) is null,
                "Ending a drag retained its frozen origin render target.");
            Console.WriteLine("bitmap_origin_cache=pixel_identical,source_invalidation=ok,camera_invalidation=ok,cleanup=ok");

            void ComparePixels()
            {
                Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_ORIGIN_CACHE", "1");
                stage.Invalidate();
                PaintStage(stage); PaintStage(stage); var expected = CaptureStageGpuPixels(stage);
                Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_ORIGIN_CACHE", null);
                stage.Invalidate();
                PaintStage(stage); PaintStage(stage); var actual = CaptureStageGpuPixels(stage);
                var delta = actual.Zip(expected, (a, b) => Math.Abs(a - b)).Max();
                if (delta != 0)
                {
                    Directory.CreateDirectory("artifacts");
                    SavePixels(expected, "artifacts/bitmap-origin-reference.png");
                    SavePixels(actual, "artifacts/bitmap-origin-actual.png");
                }
                AssertTimeline(stage.LastFrameUsedDirect2D && delta == 0,
                    $"Caching frozen bitmap origins changed GPU pixels (delta={delta}).");
            }

            void SavePixels(byte[] pixels, string file)
            {
                using var image = new Bitmap(stage.Width, stage.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                var data = image.LockBits(stage.ClientRectangle, System.Drawing.Imaging.ImageLockMode.WriteOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                try
                {
                    for (var row = 0; row < stage.Height; row++)
                        Marshal.Copy(pixels, row * stage.Width * 4, IntPtr.Add(data.Scan0, row * data.Stride), stage.Width * 4);
                }
                finally { image.UnlockBits(data); }
                image.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }

            void SaveImage(Color color)
            {
                using var image = new Bitmap(128, 96);
                using (var graphics = Graphics.FromImage(image))
                { graphics.Clear(color); graphics.FillRectangle(Brushes.Navy, 10, 12, 25, 20); }
                image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_ORIGIN_CACHE", policy);
            BitmapImageRasterizer.ClearCache(); DeleteTemporaryDirectory(root);
        }
    }
}
