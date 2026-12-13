namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void RunBitmapLayerCommandsRegression()
    {
        var root = CreateTemporaryDirectory("bitmap-layer-commands");
        var previous = Environment.GetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER_COMMANDS");
        var previousChunks = Environment.GetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE");
        try
        {
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", "1");
            var path = Path.Combine(root, "tile.png");
            using (var image = new Bitmap(16, 16))
            {
                using var graphics = Graphics.FromImage(image);
                graphics.Clear(Color.Coral);
                graphics.FillRectangle(Brushes.DarkGreen, 0, 0, 8, 8);
                image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            var scene = new VectorScene();
            scene.CreateEmpty();
            for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                scene.AddBitmapObject(0, new PointF((x - 3.5f) * 400, (y - 3.5f) * 400),
                    new BitmapObjectData
                    {
                        ImageAssetId = "tile", PlacedSize = new SizeF(400, 400),
                        ShadowCorners = (x & 1) == 0 ? 0u : 0x30406080u,
                        WarmLightCorners = (y & 1) == 0 ? 0u : 0x08102030u
                    });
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
            host.Controls.Add(stage);
            host.Show();
            Application.DoEvents();
            stage.Fit();
            var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
            var clearBaseFrame = RequireMethod(typeof(Direct2DStageRenderer), "ClearBaseFrameCache");
            foreach (var zoom in new[] { 0.75f, 1f, 1.3f, 2f })
            {
                stage.RestoreViewState(stage.CaptureViewState() with { Zoom = zoom, CameraX = 37, CameraY = -19 });
                Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER_COMMANDS", "1");
                clearBaseFrame.Invoke(renderer, null);
                stage.Invalidate(); PaintStage(stage); PaintStage(stage);
                var reference = CaptureStageGpuPixels(stage);
                Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER_COMMANDS", null);
                clearBaseFrame.Invoke(renderer, null);
                stage.Invalidate(); PaintStage(stage); PaintStage(stage);
                var actual = CaptureStageGpuPixels(stage);
                AssertTimeline(stage.LastFrameUsedDirect2D, "Bitmap layer comparison did not use Direct2D.");
                for (var offset = 0; offset < actual.Length; offset += 4)
                    if (!actual.AsSpan(offset, 4).SequenceEqual(reference.AsSpan(offset, 4)))
                        throw new InvalidOperationException(
                            $"Bitmap layer cache changed pixel ({offset / 4 % stage.Width}, {offset / 4 / stage.Width}) at zoom {zoom}.");
            }
            AssertTimeline(renderer.BitmapLayerCommandBuilds >= 4,
                "Bitmap layer commands were not rebuilt at the settled zoom levels.");

            // Activate the large-scene preview and place one tile at the viewport edge.
            scene.AddBitmapObject(0, new PointF(4100, 0),
                new BitmapObjectData { ImageAssetId = "tile", PlacedSize = new SizeF(400, 400) });
            for (var index = 0; index < 320; index++)
                scene.AddBitmapObject(0, new PointF(50000 + index * 400, 50000),
                    new BitmapObjectData { ImageAssetId = "tile", PlacedSize = new SizeF(400, 400) });
            PaintStage(stage);
            var builds = renderer.BitmapLayerCommandBuilds;
            var reuses = renderer.BitmapLayerCommandReuses;
            var visible = stage.LastStats.VisibleObjects;
            stage.ZoomAt(new Point(320, 240), 1.06f, interactivePreview: true);
            PaintStage(stage);
            AssertTimeline(stage.LastStats.VisibleObjects == visible - 1,
                "The edge tile did not leave the viewport during zoom.");
            AssertTimeline(renderer.BitmapLayerCommandBuilds == builds && renderer.BitmapLayerCommandReuses > reuses,
                "Bitmap layer commands were not reused during the zoom preview.");
            RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
            PaintStage(stage);
            AssertTimeline(renderer.BitmapLayerCommandBuilds > builds,
                "Bitmap layer commands were not refreshed when the zoom preview settled.");
            renderer.ReloadRuntimeResources();
            AssertTimeline(((System.Collections.IDictionary)RequireField(typeof(Direct2DStageRenderer),
                "_bitmapLayerCommands").GetValue(renderer)!).Count == 0, "Device reset retained bitmap layer commands.");
            Console.WriteLine("bitmap_layer_commands=point_pixels,zoom_pan,preview_reuse,settled_rebuild,device_reset");
            VerifyBlockTileSeams(copied: false);
            VerifyBlockTileSeams(copied: true);
            VerifyRotatedBlockShotSeams();
            VerifyBlockTileNavigation();
            VerifyBlockTilesDuringForegroundDrag();
            VerifyBlockShotMultiplyFolder();
            VerifyTintedBlockShotParallax();
            VerifyMixedBitmapShot();

            void VerifyMixedBitmapShot()
            {
                var project = VectorProject.CreateEmpty();
                var definition = project.Scenes[0];
                definition.AddLayer(project, "Artwork");
                definition.AddLayer(project, "Backdrop");
                foreach (var track in definition.Timeline.Tracks) definition.Timeline.SetTrackDuration(track.Id, 2);
                var drawing = definition.DrawingScene;
                var grid = new SceneBlockGrid(new()
                {
                    Columns = 8, Rows = 8, CellPixels = 16,
                    Layers = new() { [0] = drawing.LayerIds[0], [1] = drawing.LayerIds[2] },
                    Palette = [new("stone", "stone", true)]
                });
                definition.BlockGrid = grid;
                var cell = grid.CellSize;
                for (var y = 0; y < 8; y++)
                for (var x = 0; x < 8; x++)
                    drawing.AddBitmapObject(2, grid.Center(new(x, y, 1)), new BitmapObjectData
                    {
                        ImageAssetId = "stone", PlacedSize = new(cell, cell), BlockGridKey = grid.Encode(new(x, y, 1))
                    });
                drawing.AddBitmapObject(0, grid.Center(new(4, 4, 0)), new BitmapObjectData
                {
                    ImageAssetId = "stone", PlacedSize = new(cell, cell), BlockGridKey = grid.Encode(new(4, 4, 0))
                });
                var art = drawing.AddBitmapObject(1, PointF.Empty, new BitmapObjectData
                {
                    ImageAssetId = "art", PlacedSize = new(4 * cell, 4 * cell)
                });
                var options = BitmapImageImportSettings.Default with { FilterMode = ImageFilterMode.Point };
                var artwork = BitmapImageRasterizer.Decode(path, options);
                var stone = BitmapImageRasterizer.Decode(Path.Combine(root, "multiply-block.png"), options);
                BitmapImageRaster Resolve(string asset) => asset == "art" ? artwork : stone;
                var settings = SceneShotSettings.Default with
                {
                    Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic,
                    AspectRatio = SceneShotAspectRatio.Landscape16To9, OrthographicSize = 6 * cell
                };
                var target = new VectorScene();
                target.CreateEmpty();
                using var camera = new StageControl(target)
                {
                    Size = new(320, 180), BitmapImageResolver = Resolve,
                    BitmapImageKeyResolver = asset => Resolve(asset).Key, BitmapImageSamplingProvider = _ => BitmapSampling.Point
                };
                camera.ConfigureReferenceView(definition);
                camera.InitializeAnimationShotTarget();
                var gpu = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(camera)!;
                CheckFrame(0, Color.DarkGreen, Color.Coral);
                var builds = gpu.BlockTileCacheBuilds;
                var uploads = gpu.BlockTileBitmapUploads;
                AssertTimeline(builds > 0 && uploads > 0 && drawing.MaterializeAutoKeyframeInPlace(1, 1),
                    "The mixed camera fixture did not batch terrain or create an artwork key.");
                var flip = VectorScene.TransformBitmapDistortions(drawing.GetRawObjectWorldBounds(art), [], p => new(-p.X, p.Y));
                AssertTimeline(drawing.SetObjectDistortions(art, flip), "Could not flip the keyed bitmap.");
                CheckFrame(1, Color.Coral, Color.DarkGreen);
                AssertTimeline(gpu.BlockTileCacheBuilds == builds && gpu.BlockTileBitmapUploads == uploads
                    && gpu.BlockTileCompositionReuses > 0, "Changing artwork rebuilt the surrounding terrain.");
                Console.WriteLine("mixed_bitmap_shot=foreground,backdrop,flip,auto_key,terrain_reuse");

                void CheckFrame(int frame, Color left, Color right)
                {
                    var result = SceneCompositionBuilder.Build(target, definition, project.DrawingObjects, frame);
                    camera.SetSceneCompositionResult(result, target, requestPaint: false);
                    camera.Frame = frame;
                    AssertTimeline(gpu.TryCapturePlanarShotPreview(camera, settings, camera.Size, null, out var pixels)
                        && pixels is not null, "Could not capture the mixed terrain camera.");
                    using (pixels)
                    {
                        var corners = settings.ResolveWorldFrameCorners(camera.CanvasWorldWidth, camera.CanvasWorldHeight);
                        int Sample(float x, float y) => pixels!.GetPixel(
                            (int)((x * cell - corners[0].X) / (corners[1].X - corners[0].X) * camera.Width),
                            (int)((y * cell - corners[0].Y) / (corners[3].Y - corners[0].Y) * camera.Height)).ToArgb();
                        var stoneArgb = Color.FromArgb(96, 144, 192).ToArgb();
                        AssertTimeline(Sample(-1, -1) == left.ToArgb() && Sample(1, -1) == right.ToArgb()
                            && Sample(.5f, .5f) == stoneArgb && Sample(3, 0) == stoneArgb,
                            $"Mixed shot lost bitmap orientation or terrain occlusion at frame {frame}.");
                    }
                }
            }

            void VerifyBlockTilesDuringForegroundDrag()
            {
                const int columns = 8;
                const int rows = 8;
                var definition = new SceneDefinition(initialFrameCount: 1);
                var drawing = definition.DrawingScene;
                drawing.CreateEmpty(2, 1);
                var grid = new SceneBlockGrid(new SceneBlockGridSnapshot
                {
                    Columns = columns, Rows = rows, CellPixels = 16,
                    Layers = new() { [0] = drawing.LayerIds[1] }, Palette = [new("stone", "stone", true)],
                    Positions = Enumerable.Range(0, columns * rows).Select(index => (long)index).ToArray(),
                    Materials = new int[columns * rows]
                });
                definition.BlockGrid = grid;
                var tile = new BitmapImageRaster(new("drag-checkerboard", 16, 16));
                for (var pixel = 0; pixel < 16 * 16; pixel++)
                {
                    var shade = (byte)((pixel % 16 + pixel / 16) % 2 == 0 ? 32 : 224);
                    tile.Pixels[pixel * 4] = tile.Pixels[pixel * 4 + 1] = tile.Pixels[pixel * 4 + 2] = shade;
                    tile.Pixels[pixel * 4 + 3] = 255;
                }
                for (var index = 0; index < columns * rows; index++)
                    drawing.AddBitmapObject(1, grid.ArtworkCenter(grid.Decode(index)), new BitmapObjectData
                    {
                        ImageAssetId = "stone", PlacedSize = new(grid.CellSize, grid.CellSize), BlockGridKey = index
                    });
                var foreground = drawing.AddBitmapObject(0, new PointF(0, 400), new BitmapObjectData
                {
                    ImageAssetId = "flower", PlacedSize = new(400, 200)
                });
                stage.BitmapImageResolver = _ => tile;
                stage.BitmapImageKeyResolver = _ => tile.Key;
                stage.BindScene(drawing);
                stage.ConfigureReferenceView(definition);
                stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1.307f, CameraX = 31, CameraY = -11 });
                Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", null);
                PaintStage(stage);
                PaintStage(stage); // Warm both swap-chain buffers before reading the target.
                AssertTimeline(renderer.DrewBlockTilesThisFrame, "The foreground-drag fixture must batch terrain before the move.");
                var before = CaptureStageGpuPixels(stage);
                var untouchedTerrain = Rectangle.FromLTRB(
                    (int)stage.WorldToScreen(-1200, -1200).X, (int)stage.WorldToScreen(-1200, -1200).Y,
                    (int)stage.WorldToScreen(1200, -400).X, (int)stage.WorldToScreen(1200, -400).Y);
                AssertTimeline(untouchedTerrain.Width > 0 && untouchedTerrain.Height > 0
                    && stage.ClientRectangle.Contains(untouchedTerrain), "The terrain sample must be visible.");

                stage.BeginSelectionMoveFeedback([foreground]);
                drawing.TranslateObjectsForPreview([foreground], 347, 19);
                PaintStage(stage);
                PaintStage(stage);
                AssertTimeline(stage.SelectionMoveFeedbackActive && renderer.DrewBlockTilesThisFrame,
                    "Moving an ordinary foreground object must keep the terrain batch active.");
                var during = CaptureStageGpuPixels(stage);
                stage.ClearSelectionDragPreview();
                PaintStage(stage);
                PaintStage(stage);
                AssertTimeline(renderer.DrewBlockTilesThisFrame, "Terrain must stay batched after releasing the foreground object.");
                var after = CaptureStageGpuPixels(stage);
                for (var y = untouchedTerrain.Top; y < untouchedTerrain.Bottom; y++)
                {
                    var start = (y * stage.Width + untouchedTerrain.Left) * 4;
                    var count = untouchedTerrain.Width * 4;
                    var expected = before.AsSpan(start, count);
                    AssertTimeline(expected.SequenceEqual(during.AsSpan(start, count))
                        && expected.SequenceEqual(after.AsSpan(start, count)),
                        $"Dragging a foreground object changed terrain pixels on row {y}.");
                }

                stage.BeginSelectionMoveFeedback([0]);
                PaintStage(stage);
                AssertTimeline(!renderer.DrewBlockTilesThisFrame, "A moving terrain tile must use per-object feedback.");
                stage.ClearSelectionDragPreview();
            }

            void VerifyRotatedBlockShotSeams()
            {
                var definition = new SceneDefinition(initialFrameCount: 2);
                var blocks = definition.DrawingScene;
                blocks.CreateEmpty();
                var dark = Color.FromArgb(45, 62, 79);
                var light = Color.FromArgb(167, 193, 221);
                var raster = new BitmapImageRaster(new("rotated-block-shot", 16, 16));
                for (var offset = 0; offset < raster.Pixels.Length; offset += 4)
                {
                    var texel = offset / 4;
                    var color = ((texel % 16 + texel / 16) & 1) == 0 ? dark : light;
                    raster.Pixels[offset] = color.B;
                    raster.Pixels[offset + 1] = color.G;
                    raster.Pixels[offset + 2] = color.R;
                    raster.Pixels[offset + 3] = 255;
                }
                for (var y = 0; y < 6; y++)
                    for (var x = 0; x < 6; x++)
                        blocks.AddBitmapObject(0, new PointF((x - 2.5f) * 400, (y - 2.5f) * 400),
                            new BitmapObjectData
                            {
                                ImageAssetId = "stone", PlacedSize = new(400, 400), BlockGridKey = y * 6 + x
                            });
                blocks.AddObject(0, new PointF(5000, 5000), new SizeF(400, 400), 0, 0,
                    Color.Red, 1, ShapeKind.Rectangle, 4);
                using var shotHost = new Form { ClientSize = new Size(640, 480), ShowInTaskbar = false,
                    StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
                using var shotStage = new StageControl(blocks)
                {
                    Dock = DockStyle.Fill,
                    BitmapImageResolver = _ => raster,
                    BitmapImageKeyResolver = _ => raster.Key,
                    BitmapImageSamplingProvider = _ => BitmapSampling.Point
                };
                shotStage.ConfigureReferenceView(definition);
                shotStage.SetSceneCompositionResult(new SceneCompositionResult(), blocks, requestPaint: false);
                shotHost.Controls.Add(shotStage);
                shotHost.Show();
                PaintStage(shotStage);
                AssertTimeline(shotStage.LastFrameUsedDirect2D, "Rotated terrain fixture needs a Direct2D target.");
                var shotRenderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(shotStage)!;
                var shot = SceneShotSettings.Default with
                {
                    Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic,
                    AspectRatio = SceneShotAspectRatio.Landscape16To9, OrthographicSize = 1050,
                    X = 37, Y = -19, RotationDegrees = .37f
                };
                var motion = new SceneShotMicroMotionSettings { Enabled = true, RotationDegrees = 1f };
                var size = new Size(640, 360);
                foreach (var time in new[] { 0d, 0.35, 0.9 })
                {
                    var sampled = motion.ApplyTo(shot, time, shotStage.CanvasWorldWidth, shotStage.CanvasWorldHeight);
                    var corners = sampled.ResolveWorldFrameCorners(shotStage.CanvasWorldWidth, shotStage.CanvasWorldHeight);
                    var right = (corners[1] - corners[0]) / size.Width;
                    var down = (corners[3] - corners[0]) / size.Height;
                    AssertTimeline(shotRenderer.TryCapturePlanarShotPreview(shotStage, sampled, size, null, out var preview)
                        && preview is not null, "Could not capture rotated terrain with a drawing on the same layer.");
                    using (preview)
                        for (var y = 0; y < size.Height; y++)
                            for (var x = 0; x < size.Width; x++)
                            {
                                var actual = preview!.GetPixel(x, y).ToArgb();
                                AssertTimeline(actual == dark.ToArgb() || actual == light.ToArgb(),
                                    $"Rotated terrain camera leaked a block seam at ({x}, {y}), time {time}.");
                                var world = corners[0] + right * (x + .5f) + down * (y + .5f);
                                var u = (world.X + 1200f) / 25f;
                                var v = (world.Y + 1200f) / 25f;
                                // The exact texel boundary is sensitive to floating-point rasterization.
                                if (MathF.Abs(u - MathF.Round(u)) < .03f || MathF.Abs(v - MathF.Round(v)) < .03f) continue;
                                var expected = (((int)MathF.Floor(u) + (int)MathF.Floor(v)) & 1) == 0 ? dark : light;
                                if (actual != expected.ToArgb())
                                    throw new InvalidOperationException($"Micro motion shifted the terrain texel at ({x}, {y}), time {time}.");
                            }
                }
                Console.WriteLine("block_shot_micro_motion=three_samples,nearest_neighbor,pixels_and_seams");
            }

            void VerifyBlockShotMultiplyFolder()
            {
                Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", null);
                var definition = new SceneDefinition(initialFrameCount: 2);
                var scene = definition.DrawingScene;
                scene.CreateEmpty(2, 2);
                var grid = new SceneBlockGrid(new()
                {
                    Columns = 8, Rows = 8, CellPixels = 16,
                    Layers = new() { [0] = scene.LayerIds[1] }, Palette = [new("stone", "stone", true)]
                });
                definition.BlockGrid = grid;
                var stone = Color.FromArgb(255, 96, 144, 192);
                using var texture = new Bitmap(16, 16);
                using (var graphics = Graphics.FromImage(texture)) graphics.Clear(stone);
                var texturePath = Path.Combine(root, "multiply-block.png");
                texture.Save(texturePath, System.Drawing.Imaging.ImageFormat.Png);
                var raster = BitmapImageRasterizer.Decode(texturePath,
                    BitmapImageImportSettings.Default with { FilterMode = ImageFilterMode.Point });
                stage.BitmapImageResolver = _ => raster;
                stage.BitmapImageKeyResolver = _ => raster.Key;
                for (var y = 0; y < 8; y++)
                    for (var x = 0; x < 8; x++)
                        scene.AddBitmapObject(1, grid.Center(new(x, y, 0)), new BitmapObjectData
                        {
                            ImageAssetId = "stone", PlacedSize = new(grid.CellSize, grid.CellSize), BlockGridKey = y * 8 + x
                        });
                scene.ActiveLayer = 0;
                var folder = scene.AddFolderLayer("Multiply group");
                AssertTimeline(scene.SetLayerBlendMode(folder, LayerBlendMode.Multiply), "Could not configure the Multiply folder.");
                var fill = Color.FromArgb(255, 128, 160, 224);
                var top = Color.FromArgb(128, 192, 64, 128);
                scene.AddObject(folder + 1, PointF.Empty, new SizeF(2000, 1200), 0, 0, fill, 1, ShapeKind.Rectangle, 4);
                scene.AddObject(folder + 1, PointF.Empty, new SizeF(800, 800), 0, 0, top, 1, ShapeKind.Rectangle, 4);
                var settings = SceneShotSettings.Default with
                {
                    Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic,
                    AspectRatio = SceneShotAspectRatio.Landscape16To9, OrthographicSize = 2400
                };
                stage.BindScene(scene);
                stage.ConfigureReferenceView(definition);
                stage.SetSceneCompositionResult(new SceneCompositionResult(), scene, requestPaint: false);
                stage.SetShotFramingGizmo(settings, "Multiply terrain camera");
                stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
                stage.Invalidate(); PaintStage(stage);
                AssertTimeline(stage.LastFrameUsedDirect2D && stage.LastStats.TileDraws > 0,
                    $"Multiply folder bypassed batched terrain (Direct2D={stage.LastFrameUsedDirect2D}, "
                    + $"tiles={stage.LastStats.TileDraws}, shot={stage.ShotWorkspacePreviewActive}, "
                    + $"projected={stage.RendersReferenceProjection}, retained={stage.CanRetainReferenceNavigation}, "
                    + $"layer={scene.ObjectLayer[0]}, folder={folder}, objects={stage.LastStats.DrawnObjects}).");
                AssertTimeline(renderer.TryCapturePlanarShotPreview(stage, settings, new Size(320, 180), null, out var preview)
                    && preview is not null, "Could not capture the terrain and isolated Multiply folder.");
                using (preview)
                {
                    var group = LayerBlendCompositor.CompositeColorForRegression(fill, top, LayerBlendMode.Normal);
                    var expected = LayerBlendCompositor.CompositeColorForRegression(stone, group, LayerBlendMode.Multiply);
                    var actual = preview!.GetPixel(160, 90);
                    AssertTimeline(actual.A == expected.A && Math.Abs(actual.R - expected.R) <= 1
                        && Math.Abs(actual.G - expected.G) <= 1 && Math.Abs(actual.B - expected.B) <= 1,
                        $"Camera changed the Multiply folder's overlap. Expected {expected}, got {actual}.");
                    AssertTimeline(preview.GetPixel(239, 90).ToArgb() == stone.ToArgb(),
                        "Multiply altered an uncovered terrain pixel.");
                }

                var tint = SymbolFlashColorTransform.FromTint(Color.White.ToArgb(), .2f);
                scene.SetLayerSymbolFilters(folder, new SymbolFilters { ColorTransform = tint });
                AssertTimeline(scene.SetLayerBlendMode(folder, LayerBlendMode.Isolate), "Could not isolate the tinted folder.");
                stage.HeldBlockScrubFrame = 0;
                stage.Invalidate(); PaintStage(stage);
                AssertTimeline(stage.LastFrameUsedDirect2D && stage.LastStats.TileDraws > 0,
                    "A tinted group sent the whole camera frame through software composition.");
                using var exportStage = new StageControl(scene)
                {
                    Size = new Size(320, 180),
                    BitmapImageResolver = _ => raster,
                    BitmapImageKeyResolver = _ => raster.Key,
                    BitmapImageSamplingProvider = _ => BitmapSampling.Point
                };
                exportStage.ConfigureReferenceView(definition);
                exportStage.SetSceneCompositionResult(new SceneCompositionResult(), scene, requestPaint: false);
                exportStage.InitializeAnimationShotTarget();
                var exportRenderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(exportStage)!;
                AssertTimeline(exportRenderer.TryCapturePlanarShotPreview(exportStage, settings, exportStage.Size, null, out preview)
                    && preview is not null && exportRenderer.DrewBlockTilesThisFrame,
                    "Offscreen capture did not batch the terrain beside an isolated tint.");
                using (preview)
                {
                    var artwork = LayerBlendCompositor.CompositeColorForRegression(fill, top, LayerBlendMode.Normal);
                    var expected = Color.FromArgb(Tinted(artwork.R), Tinted(artwork.G), Tinted(artwork.B));
                    var actual = preview!.GetPixel(160, 90);
                    AssertTimeline(actual.A == expected.A && Math.Abs(actual.R - expected.R) <= 1
                        && Math.Abs(actual.G - expected.G) <= 1 && Math.Abs(actual.B - expected.B) <= 1
                        && preview.GetPixel(239, 90).ToArgb() == stone.ToArgb(),
                        $"Camera tint changed the group overlap or uncovered terrain. Expected {expected}, got {actual}.");
                    static int Tinted(int channel) => (int)MathF.Round(channel * .8f + 51f);
                }
                var warmed = CaptureStageGpuPixels(stage);
                stage.Frame = 1;
                var held = CaptureStageGpuPixels(stage);
                AssertTimeline(warmed.AsSpan().SequenceEqual(held), "A held camera pose changed the presented tint pixels.");
                stage.HeldBlockScrubFrame = null;
                stage.Frame = 0;
                stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
                stage.Invalidate(); PaintStage(stage);
                AssertTimeline(stage.LastFrameUsedDirect2D && stage.LastStats.DrawnObjects > 0,
                    "Observing the camera fell back to software for a supported tint.");
                stage.SetShotFramingGizmo(settings with { Kind = SceneShotCameraKind.ThreeD }, "Spatial terrain camera");
                stage.SetReference3DPlaybackActive(active: true);
                stage.HeldBlockPlaybackFrame = 0;
                PaintStage(stage);
                AssertTimeline(!stage.Reference3DGpuOpticsEnabled,
                    "Front-view tint playback enabled optics and invalidated the monitor artwork.");
                var retainedSource = stage.CreateShotPreviewSourceState();
                AssertTimeline(renderer.TryCaptureTerrainReferenceSource(stage, out var referenceSource) && referenceSource is not null,
                    "A spatial camera monitor could not capture the tinted reference view.");
                using (referenceSource)
                {
                    AssertTimeline(stage.TryProjectScenePosition(System.Numerics.Vector3.Zero, out var center, out _),
                        "Could not project the tinted reference sample.");
                    var actual = SampleBitmap(referenceSource!, center);
                    var artwork = LayerBlendCompositor.CompositeColorForRegression(fill, top, LayerBlendMode.Normal);
                    AssertTimeline(Math.Abs(actual.R - (artwork.R * .8f + 51f)) <= 1
                        && Math.Abs(actual.G - (artwork.G * .8f + 51f)) <= 1
                        && Math.Abs(actual.B - (artwork.B * .8f + 51f)) <= 1,
                        $"The spatial monitor source lost the group tint. Got {actual}.");
                }
                AssertTimeline(stage.CreateShotPreviewSourceState() == retainedSource,
                    "Capturing the tinted terrain changed the held monitor source.");
                stage.SetReference3DPlaybackActive(active: false);
                stage.HeldBlockPlaybackFrame = null;
                stage.SetShotFramingGizmo(settings, "Multiply terrain camera");
                stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
                AssertTimeline(scene.SetLayerBlendMode(folder, LayerBlendMode.Screen), "Could not configure the fallback fixture.");
                stage.Invalidate(); PaintStage(stage);
                AssertTimeline(!stage.LastFrameUsedDirect2D && stage.LastStats.DrawnObjects > 0,
                    "An unsupported folder blend did not fall back to software composition.");
                Console.WriteLine("block_camera_multiply_folder=ok,group_overlap=ok,terrain_pixel=ok,tint=ok,held_camera=ok,observe=ok,software_fallback=ok");
            }

            void VerifyTintedBlockShotParallax()
            {
                var project = new VectorProject();
                var definition = project.Scenes[0];
                var foreground = definition.AddLayer(project, "Tinted foreground");
                var scene = new VectorScene();
                scene.CreateEmpty(2, 1);
                definition.BlockGrid = new SceneBlockGrid(new()
                {
                    Columns = 1, Rows = 1, CellPixels = 16, Layers = new() { [0] = scene.LayerIds[1] },
                    Palette = [new("stone", "stone", true)]
                });
                var stone = Color.FromArgb(255, 96, 144, 192);
                var raster = new BitmapImageRaster(new("parallax-stone", 16, 16));
                for (var offset = 0; offset < raster.Pixels.Length; offset += 4)
                {
                    raster.Pixels[offset] = stone.B;
                    raster.Pixels[offset + 1] = stone.G;
                    raster.Pixels[offset + 2] = stone.R;
                    raster.Pixels[offset + 3] = stone.A;
                }
                stage.BitmapImageResolver = _ => raster;
                stage.BitmapImageKeyResolver = _ => raster.Key;
                scene.AddBitmapObject(0, new PointF(600, 0), new BitmapObjectData
                {
                    ImageAssetId = "stone", PlacedSize = new(400, 400), BlockGridKey = 0
                });
                scene.AddBitmapObject(1, PointF.Empty, new BitmapObjectData
                {
                    ImageAssetId = "stone", PlacedSize = new(2400, 2400), BlockGridKey = 1
                });
                scene.SetLayerSymbolFilters(0, new SymbolFilters
                {
                    ColorTransform = SymbolFlashColorTransform.FromTint(Color.White.ToArgb(), .2f)
                });
                AssertTimeline(scene.SetLayerBlendMode(0, LayerBlendMode.Exclusion), "Could not set the foreground blend.");
                stage.BindScene(scene);
                stage.ConfigureReferenceView(definition);
                stage.SetSceneCompositionResult(new SceneCompositionResult([
                    new("", definition.Id) { SceneLayerId = foreground.Id },
                    new("", definition.Id) { SceneLayerId = definition.Layers.Single(layer => layer.Id != foreground.Id).Id }
                ]), scene, requestPaint: false);
                var settings = SceneShotSettings.Default with
                {
                    Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic, Z = -1000,
                    AspectRatio = SceneShotAspectRatio.Landscape16To9, OrthographicSize = 1800,
                    Parallax = new SceneShotParallaxSettings { Enabled = true, KeepSize = false }
                };
                stage.SetShotFramingGizmo(settings, "Tinted parallax");
                var size = new Size(320, 180);
                var corners = settings.ResolveWorldFrameCorners(stage.CanvasWorldWidth, stage.CanvasWorldHeight);
                var tinted = Color.FromArgb(128, 166, 205);
                var overlap = LayerBlendCompositor.CompositeColorForRegression(stone, tinted, LayerBlendMode.Exclusion);
                var plans = stage.Reference3DRenderPlanBuildCount;
                CheckDepth(0, stone, overlap);
                CheckDepth(1000, overlap, stone);
                AssertTimeline(stage.Reference3DRenderPlanBuildCount == plans,
                    "Changing the depth of a tinted bitmap layer rebuilt a spatial render plan.");
                Console.WriteLine("block_camera_tinted_parallax=ok,exclusion=ok,flat_bitmap_path=ok");

                void CheckDepth(float depth, Color expectedNear, Color expectedFar)
                {
                    definition.SetLayerParallax(foreground.Id, depth, true);
                    AssertTimeline(renderer.TryCapturePlanarShotPreview(stage, settings, size, settings, out var preview)
                        && preview is not null, "The tinted parallax camera did not use Direct2D.");
                    using (preview)
                    {
                        CheckPixel(300, expectedNear);
                        CheckPixel(600, expectedFar);
                    }

                    void CheckPixel(float worldX, Color expected)
                    {
                        var x = (int)((worldX - corners[0].X) / (corners[1].X - corners[0].X) * size.Width);
                        var actual = preview!.GetPixel(x, size.Height / 2);
                        AssertTimeline(actual.A == expected.A && Math.Abs(actual.R - expected.R) <= 1
                            && Math.Abs(actual.G - expected.G) <= 1 && Math.Abs(actual.B - expected.B) <= 1,
                            $"Parallax depth {depth} blended the wrong pixel at {worldX}. Expected {expected}, got {actual}.");
                    }
                }
            }

            void VerifyBlockTileSeams(bool copied)
            {
                var tilePath = Path.Combine(root, "opaque-block.png");
                using (var tile = new Bitmap(16, 16))
                {
                    using (var graphics = Graphics.FromImage(tile)) graphics.Clear(Color.FromArgb(45, 62, 79));
                    tile.Save(tilePath, System.Drawing.Imaging.ImageFormat.Png);
                }
                var blocks = new VectorScene();
                blocks.CreateEmpty();
                for (var y = 0; y < 6; y++)
                    for (var x = 0; x < 6; x++)
                        blocks.AddBitmapObject(0, new PointF((x - 2.5f) * 400, (y - 2.5f) * 400),
                            new BitmapObjectData
                            {
                                ImageAssetId = "block", PlacedSize = new SizeF(400, 400), BlockGridKey = y * 6 + x
                            });
                if (copied)
                {
                    var clipboard = blocks.CreateClipboardScene(Enumerable.Range(0, blocks.ObjectCount).ToArray());
                    blocks = new VectorScene();
                    blocks.CreateEmpty();
                    using (blocks.BeginBulkObjectAppend(clipboard.ObjectCount, [0]))
                        for (var index = 0; index < clipboard.ObjectCount; index++)
                        {
                            blocks.AppendClipboardObject(clipboard, index, 0, new PointF(13, -9), detachFromBlockGrid: true);
                            blocks.ObjectImportedComponent[index] = 1;
                        }
                    AssertTimeline(blocks.TryGetBitmapObjectData(0, out var tile) && tile.BlockGridKey is null && tile.AlignTileEdges,
                        "Copied tiles must retain shared pixel edges without retaining source grid ownership.");

                    var legacy = blocks.CreateSnapshot();
                    foreach (var index in legacy.BitmapObjects.Keys.ToArray())
                        legacy.BitmapObjects[index] = new BitmapObjectData { ImageAssetId = "block", PlacedSize = new SizeF(400, 400) };
                    blocks.RestoreSnapshot(legacy);
                    AssertTimeline(blocks.TryGetBitmapObjectData(0, out tile) && tile.BlockGridKey is null && tile.AlignTileEdges,
                        "A saved terrain paste from before edge alignment was added did not recover it on reopen.");
                }
                var settings = BitmapImageImportSettings.Default with { FilterMode = ImageFilterMode.Point };
                stage.BitmapImageResolver = _ => BitmapImageRasterizer.Decode(tilePath, settings);
                stage.BitmapImageKeyResolver = _ => BitmapImageRasterizer.TryGetSourceKey(new FileInfo(tilePath), settings, out var key)
                    ? key : null;
                stage.WorldGridOpacity = 0;
                stage.BindScene(blocks);
                stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 3.4563f, CameraX = 37, CameraY = -19 });
                if (copied)
                {
                    stage.SetLayerContentHighlightLayer(0, Color.White);
                    AssertTimeline(stage.LayerContentHighlightVisible && stage.LayerContentHighlightObjects.Count == 0
                        && stage.LayerHighlightChunkBounds.Count() == 1,
                        "A pasted terrain layer must highlight its piece once, without outlining every tile.");
                }
                var a = stage.WorldToScreen(-1150, -1170);
                var b = stage.WorldToScreen(1170, 1150);
                var left = Math.Max(0, (int)MathF.Ceiling(a.X) + 1);
                var top = Math.Max(0, (int)MathF.Ceiling(a.Y) + 1);
                var right = Math.Min(stage.Width, (int)MathF.Floor(b.X) - 1);
                var bottom = Math.Min(stage.Height, (int)MathF.Floor(b.Y) - 1);
                AssertTimeline(right - left > 200 && bottom - top > 200, "The block bitmap fixture was outside the viewport.");
                var commandBuilds = renderer.BitmapLayerCommandBuilds;
                foreach (var policy in new[] { "1", null })
                {
                    Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER_COMMANDS", policy);
                    clearBaseFrame.Invoke(renderer, null);
                    PaintStage(stage); PaintStage(stage);
                    AssertTimeline(stage.LastFrameUsedDirect2D, "The tile seam comparison did not use Direct2D.");
                    var pixels = CaptureStageGpuPixels(stage);
                    for (var y = top; y < bottom; y++)
                        for (var x = left; x < right; x++)
                        {
                            var offset = (y * stage.Width + x) * 4;
                            if (pixels[offset] != 79 || pixels[offset + 1] != 62 || pixels[offset + 2] != 45)
                                throw new InvalidOperationException($"Block tile seam leaked at ({x}, {y}), copied={copied}, cache disabled={policy is not null}.");
                        }
                }
                AssertTimeline(renderer.BitmapLayerCommandBuilds > commandBuilds,
                    "The tile seam check did not exercise cached bitmap layer commands.");
                using var frame = new Bitmap(stage.Width, stage.Height);
                using (var graphics = Graphics.FromImage(frame)) RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
                for (var y = top; y < bottom; y++)
                    for (var x = left; x < right; x++)
                        if (frame.GetPixel(x, y).ToArgb() != Color.FromArgb(45, 62, 79).ToArgb())
                            throw new InvalidOperationException($"GDI block tile seam leaked at ({x}, {y}), copied={copied}.");
                Console.WriteLine($"{(copied ? "pasted" : "native")}_block_bitmap_seams=direct2d,cached,software,point_sampling");
                stage.ClearLayerContentHighlight();
                if (!copied) return;

                var project = new VectorProject();
                var definition = project.Scenes[0];
                var drawing = definition.DrawingScene;
                using (drawing.BeginBulkObjectAppend(blocks.ObjectCount, [0]))
                    for (var index = 0; index < blocks.ObjectCount; index++)
                        drawing.AppendClipboardObject(blocks, index, 0, PointF.Empty);
                var converted = project.TryConvertDrawingObjectsToSymbol(definition.Id,
                    Enumerable.Range(0, drawing.ObjectCount).ToArray(), 0, out var symbol, out var instance);
                AssertTimeline(converted && instance is not null && symbol?.Scene.ObjectCount == blocks.ObjectCount,
                    "Convert to Symbol did not preserve all pasted tiles.");
                var underlay = new VectorScene();
                var composition = SceneCompositionBuilder.Build(underlay, definition, project.DrawingObjects, 0, 30m,
                    includeDirectDrawing: false, compositeWithHostLayers: true);
                stage.BindScene(drawing);
                stage.SetSceneCompositionResult(composition, underlay);
                stage.BindUnderlayScene(underlay, composition.HostLayerRanges);
                // Put neighboring tile edges at half pixels on both axes. Rounding each
                // tile from its projected center can send the same edge to different pixels.
                stage.RestoreViewState(stage.CaptureViewState() with
                {
                    CameraX = 200.32748f, CameraY = -400.32599f
                });
                var underlayIndices = Enumerable.Range(0, underlay.ObjectCount).ToArray();
                AssertTimeline(underlayIndices.Length == blocks.ObjectCount, "Converted tile composition was empty or incomplete.");
                var bounds = underlayIndices.Select(underlay.GetObjectWorldBounds).Aggregate(RectangleF.Union);
                for (var mode = 0; mode < 3; mode++)
                {
                    stage.ClearLayerContentHighlight();
                    stage.SetDrawingObjectSelectionOverlay(RectangleF.Empty);
                    if (mode == 1)
                    {
                        stage.SetLayerContentHighlightLayer(0, Color.White, underlayObjects: underlayIndices);
                        AssertTimeline(stage.LayerContentHighlightVisible && stage.LayerHighlightUnderlayContours.Length == 0
                            && stage.LayerHighlightChunkBounds.Single() == bounds,
                            "The active layer outlined individual tiles of the converted symbol.");
                    }
                    if (mode == 2)
                    {
                        stage.SetLayerContentHighlightLayer(0, Color.White, underlayObjects: underlayIndices);
                        var contours = stage.GetCompositionHighlightContours(underlay, composition, underlayIndices);
                        stage.SetDrawingObjectSelectionOverlay(bounds, contours: contours);
                        AssertTimeline(stage.DrawingObjectSelectionVisible && contours.Length == 1,
                            "Path selection outlined individual tiles of the converted symbol.");
                        AssertTimeline(!stage.LayerContentHighlightVisible && !stage.LayerHighlightChunkBounds.Any(),
                            "The layer highlight must not draw terrain boxes over an explicit symbol selection.");
                    }
                    foreach (var policy in new[] { "1", null })
                    {
                        Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER_COMMANDS", policy);
                        clearBaseFrame.Invoke(renderer, null);
                        PaintStage(stage); PaintStage(stage);
                        AssertTimeline(stage.LastFrameUsedDirect2D, "Converted tile seam check did not use Direct2D.");
                        var pixels = CaptureStageGpuPixels(stage);
                        CheckInterior((x, y) =>
                        {
                            var offset = (y * stage.Width + x) * 4;
                            return pixels[offset] == 79 && pixels[offset + 1] == 62 && pixels[offset + 2] == 45;
                        }, $"Direct2D, cached={policy is null}, overlay={mode}");
                    }
                    using (var graphics = Graphics.FromImage(frame))
                        RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
                    CheckInterior((x, y) => frame.GetPixel(x, y).ToArgb() == Color.FromArgb(45, 62, 79).ToArgb(),
                        $"GDI, overlay={mode}");
                }
                stage.SetDrawingObjectSelectionOverlay(RectangleF.Empty);
                stage.BindUnderlayScene(null);
                stage.BindScene(underlay);
                stage.SetSceneCompositionResult(composition, underlay);
                stage.SetLayerContentHighlightObjects(underlayIndices, Color.White);
                AssertTimeline(stage.LayerContentHighlightObjects.Count == 0
                    && stage.LayerHighlightChunkBounds.Single() == bounds,
                    "The flattened scene did not highlight the whole converted symbol once.");
                Console.WriteLine("converted_block_bitmap_seams=direct2d,cached,software,half_pixels,layer_highlight,instance_selection,composition_highlight");
                stage.ClearLayerContentHighlight();
                var state = instance!.EvaluateState(0);
                instance.SetStateAtFrame(0, state with
                {
                    BlendMode = LayerBlendMode.Exclusion,
                    Filters = new SymbolFilters { ColorTransform = SymbolFlashColorTransform.FromTint(Color.White.ToArgb(), .2f) }
                });
                var tinted = Color.FromArgb(87, 101, 114);
                CheckTintedTerrain(tinted);

                var duplicateLayer = definition.AddLayer(project, "Overlapping terrain");
                AssertTimeline(project.TryAddSceneInstance(definition.Id, instance.DrawingObjectId, state.Position, state.Z,
                    duplicateLayer.Id, out var duplicate) && duplicate is not null,
                    "Could not place the copied terrain on a different layer.");
                duplicate!.SetStateAtFrame(0, instance.EvaluateState(0));
                CheckTintedTerrain(LayerBlendCompositor.CompositeColorForRegression(tinted, tinted, LayerBlendMode.Exclusion));

                AssertTimeline(project.TryRemoveSceneInstance(definition.Id, duplicate.Id, out _)
                    && project.TryAddSceneInstance(definition.Id, instance.DrawingObjectId, state.Position, state.Z,
                        instance.SceneLayerId, out duplicate) && duplicate is not null,
                    "Could not put both tinted terrain instances on the same layer.");
                var shifted = instance.EvaluateState(0) with { X = state.X + 400 };
                duplicate!.SetStateAtFrame(0, shifted);
                var excluded = LayerBlendCompositor.CompositeColorForRegression(tinted, tinted, LayerBlendMode.Exclusion);
                CheckTintedTerrain(excluded, partialOverlap: true);
                instance.BlendMode = LayerBlendMode.Normal;
                duplicate.BlendMode = LayerBlendMode.Normal;
                CheckTintedTerrain(tinted, partialOverlap: true);
                Console.WriteLine("tinted_terrain_same_layer_overlap=normal,exclusion,direct2d,gdi");
                stage.BindUnderlayScene(null);
                stage.SetSceneCompositionResult(null);

                void CheckTintedTerrain(Color expected, bool partialOverlap = false)
                {
                    composition = SceneCompositionBuilder.Build(underlay, definition, project.DrawingObjects, 0, 30m,
                        includeDirectDrawing: false, compositeWithHostLayers: true);
                    stage.BindScene(drawing);
                    stage.SetSceneCompositionResult(composition, underlay);
                    stage.BindUnderlayScene(underlay, composition.HostLayerRanges);
                    foreach (var zoom in new[] { 3.4563f, .1f })
                    {
                        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = zoom, CameraX = 200, CameraY = -400 });
                        stage.Pan(2.25f, -1.25f);
                        clearBaseFrame.Invoke(renderer, null);
                        PaintStage(stage); PaintStage(stage);
                        AssertTimeline(stage.LastFrameUsedDirect2D, "Tinted terrain fell back to software during navigation.");
                        var pixels = CaptureStageGpuPixels(stage);
                        using (var graphics = Graphics.FromImage(frame))
                            RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
                        CheckPixels(expected, partialOverlap ? -700 : -1100, 1110);
                        // At the far zoom, the exposed strips are only two pixels wide.
                        // Sample their interiors at the closer zoom to avoid testing snapped edges.
                        if (partialOverlap && zoom > 1f)
                        {
                            CheckPixels(tinted, -1180, -820);
                            CheckPixels(tinted, 1220, 1580);
                        }

                        void CheckPixels(Color expectedColor, int left, int right) => CheckInterior((x, y) =>
                        {
                            var offset = (y * stage.Width + x) * 4;
                            var software = frame.GetPixel(x, y);
                            return Math.Abs(pixels[offset] - expectedColor.B) <= 1 && Math.Abs(pixels[offset] - software.B) <= 1
                                && Math.Abs(pixels[offset + 1] - expectedColor.G) <= 1 && Math.Abs(pixels[offset + 1] - software.G) <= 1
                                && Math.Abs(pixels[offset + 2] - expectedColor.R) <= 1 && Math.Abs(pixels[offset + 2] - software.R) <= 1;
                        }, $"{definition.Instances.Count} tinted instances with {instance.BlendMode} at zoom {zoom}", left, right);
                    }
                }

                void CheckInterior(Func<int, int, bool> tilePixel, string scenario, int left = -1100, int right = 1110)
                {
                    var first = stage.WorldToScreen(left, -1100);
                    var last = stage.WorldToScreen(right, 1100);
                    var startX = Math.Max(0, (int)MathF.Ceiling(first.X));
                    var endX = Math.Min(stage.Width, (int)last.X);
                    AssertTimeline(startX < endX, $"No visible terrain pixels to compare for {scenario}.");
                    for (var y = Math.Max(0, (int)MathF.Ceiling(first.Y)); y < Math.Min(stage.Height, (int)last.Y); y++)
                        for (var x = startX; x < endX; x++)
                            if (!tilePixel(x, y))
                                throw new InvalidOperationException($"Converted block tile seam at ({x}, {y}), {scenario}.");
                }
            }

            void VerifyBlockTileNavigation()
            {
                const float cell = 400;
                var definition = new SceneDefinition(initialFrameCount: 12);
                var grid = definition.DrawingScene;
                grid.CreateEmpty(2, 12);
                var opaque = new BitmapImageRaster(new("opaque-block-navigation", 16, 16));
                var leaf = new BitmapImageRaster(new("alpha-block-navigation", 16, 16));
                for (var offset = 0; offset < opaque.Pixels.Length; offset += 4)
                {
                    opaque.Pixels[offset] = 79;
                    opaque.Pixels[offset + 1] = 62;
                    opaque.Pixels[offset + 2] = 45;
                    opaque.Pixels[offset + 3] = 255;
                    leaf.Pixels[offset + 2] = leaf.Pixels[offset + 3] = 128;
                }
                for (var y = 0; y < 12; y++)
                    for (var x = 0; x < 24; x++)
                        grid.AddBitmapObject(1, new PointF((x - 11.5f) * cell, (y - 5.5f) * cell),
                            new BitmapObjectData
                            {
                                ImageAssetId = "stone", PlacedSize = new(cell, cell), BlockGridKey = y * 24 + x
                            });
                grid.AddBitmapObject(0, new PointF(-.5f * cell, -.5f * cell),
                    new BitmapObjectData { ImageAssetId = "leaf", PlacedSize = new(cell, cell) });
                stage.BitmapImageResolver = asset => asset == "stone" ? opaque : leaf;
                stage.BitmapImageKeyResolver = asset => asset == "stone" ? opaque.Key : leaf.Key;
                stage.BindScene(grid);
                stage.ConfigureReferenceView(definition);
                // Cross the dense zoom threshold while preserving the regular lattice.
                for (var x = 0; x < 32; x++)
                    grid.AddBitmapObject(1, new PointF((x + 25.5f) * cell, .5f * cell),
                        new BitmapObjectData { ImageAssetId = "stone", PlacedSize = new(cell, cell) });
                stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1.307f, CameraX = 31, CameraY = -11 });
                var previousBitmapLayer = Environment.GetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER");
                try
                {
                    Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", "1");
                    Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER_COMMANDS", "1");
                    Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER", "1");
                    clearBaseFrame.Invoke(renderer, null);
                    PaintStage(stage); PaintStage(stage);
                    var expected = CaptureStageGpuPixels(stage);
                    Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", null);
                    clearBaseFrame.Invoke(renderer, null);
                    var startingBuilds = renderer.BlockTileCacheBuilds;
                    PaintStage(stage); PaintStage(stage);
                    var actual = CaptureStageGpuPixels(stage);
                    AssertTimeline(stage.LastFrameUsedDirect2D && renderer.BlockTileCacheBuilds == startingBuilds + 1
                        && stage.LastStats.TileDraws is >= 2 and <= 4, "Regular bitmap terrain did not use sparse block chunks.");
                    PixelAgrees(expected, actual, stage.WorldToScreen(-.5f * cell, -.5f * cell));
                    PixelAgrees(expected, actual, stage.WorldToScreen(3.5f * cell, .5f * cell));
                    PixelAgrees(expected, actual, stage.WorldToScreen(4.5f * cell, .5f * cell));

                    var startingDraws = renderer.BlockTileCacheDraws;
                    for (var step = 0; step < 8; step++)
                    {
                        stage.Pan(7.4f, -3.7f);
                        stage.ZoomAt(new Point(350, 220), 1.017f, interactivePreview: true);
                        PaintStage(stage);
                    }
                    AssertTimeline(renderer.BlockTileCacheBuilds == startingBuilds + 1
                        && renderer.BlockTileCacheDraws >= startingDraws + 8,
                        "Pan/zoom rebuilt the world-space chunk cache.");

                    RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
                    stage.SetLayerContentHighlightLayer(1, Color.Cyan);
                    var highlightedCount = stage.LayerContentHighlightObjects.Count;
                    AssertTimeline(highlightedCount >= 24 && stage.LayerContentHighlightVisible,
                        "Dense tile layer was not highlighted at rest.");
                    stage.ZoomAt(new Point(310, 230), 1.017f, interactivePreview: true);
                    AssertTimeline(stage.ZoomLodPreviewActive && !stage.LayerContentHighlightVisible,
                        "Dense bitmap layer highlight ran during interactive zoom.");
                    PaintStage(stage);
                    RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
                    AssertTimeline(stage.LayerContentHighlightVisible && stage.LayerContentHighlightObjects.Count == highlightedCount,
                        "Zoom settlement did not restore the layer highlight.");
                    stage.Pan(3, -2);
                    AssertTimeline(!stage.LayerContentHighlightVisible, "Dense bitmap layer highlight ran during panning.");
                    RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
                    AssertTimeline(stage.LayerContentHighlightVisible, "Pan settlement did not restore the layer highlight.");
                    stage.ClearLayerContentHighlight();

                    VerifyBlockShotPreview();

                    var buildsBeforeRelight = renderer.BlockTileCacheBuilds;
                    var beforeRelightUploads = renderer.BlockTileBitmapUploads;
                    grid.UpdateBlockLighting([(0, 0x70707070u, 0u)]);
                    PaintStage(stage);
                    AssertTimeline(renderer.BlockTileCacheBuilds == buildsBeforeRelight + 1
                        && renderer.BlockTileBitmapUploads == beforeRelightUploads + 1,
                        "Relighting one chunk must rebuild only its bitmap.");
                    var beforePathChangeDraws = renderer.BlockTileCacheDraws;
                    stage.BitmapImageKeyResolver = _ => null;
                    PaintStage(stage);
                    AssertTimeline(renderer.BlockTileCacheBuilds == buildsBeforeRelight + 1
                        && renderer.BlockTileCacheDraws == beforePathChangeDraws + 1,
                        "Cold path stamps with unchanged image bytes discarded the block chunks.");
                    opaque = new BitmapImageRaster(new("changed-block-navigation", 16, 16));
                    PaintStage(stage);
                    AssertTimeline(renderer.BlockTileCacheBuilds == buildsBeforeRelight + 2, "A changed source did not update the block chunks.");

                    AssertTimeline(grid.InsertTimelineBlankKeyframe(0, 4), "Could not add the terrain playback fixture's blank Cel.");
                    stage.SetReference3DPlaybackActive(active: true);
                    try
                    {
                        stage.Frame = 1;
                        PaintStage(stage);
                        var playbackBuilds = renderer.BlockTileCacheBuilds;
                        var playbackUploads = renderer.BlockTileBitmapUploads;
                        var playbackDraws = renderer.BlockTileCacheDraws;
                        var heldObjects = stage.LastStats.DrawnObjects;
                        for (var frame = 2; frame < 4; frame++)
                        {
                            stage.Frame = frame;
                            PaintStage(stage);
                        }
                        AssertTimeline(stage.LastFrameUsedDirect2D && renderer.BlockTileCacheDraws >= playbackDraws + 2
                            && renderer.BlockTileCacheBuilds == playbackBuilds && renderer.BlockTileBitmapUploads == playbackUploads,
                            "Held terrain Cels did not reuse the playback tile cache.");
                        stage.Frame = 4;
                        PaintStage(stage);
                        AssertTimeline(renderer.DrewBlockTilesThisFrame && renderer.BlockTileCacheBuilds == playbackBuilds + 1
                            && stage.LastStats.DrawnObjects == heldObjects - 1,
                            "The playback tile cache retained a block from the previous Cel.");
                        stage.Frame = 0;
                        PaintStage(stage);
                        AssertTimeline(renderer.DrewBlockTilesThisFrame && stage.LastStats.DrawnObjects == heldObjects,
                            "Looping terrain playback did not restore the populated Cel.");
                    }
                    finally
                    {
                        stage.SetReference3DPlaybackActive(active: false);
                        stage.Frame = 0;
                    }

                    var drawsBeforeOffGrid = renderer.BlockTileCacheDraws;
                    grid.AddBitmapObject(1, new PointF(41, 73),
                        new BitmapObjectData { ImageAssetId = "leaf", PlacedSize = new(cell, cell) });
                    PaintStage(stage);
                    AssertTimeline(renderer.BlockTileCacheDraws == drawsBeforeOffGrid,
                        "An untagged bitmap outside the grid was batched as terrain.");
                    renderer.ReloadRuntimeResources();
                    AssertTimeline(RequireField(typeof(Direct2DStageRenderer), "_blockTiles").GetValue(renderer) is null,
                        "Device reset retained GPU block chunks.");
                }
                finally
                {
                    Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER_COMMANDS", null);
                    Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER", previousBitmapLayer);
                    Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", previousChunks);
                }
                Console.WriteLine("block_tile_navigation=point_pixels,alpha,painter_order,camera_reuse,relight,asset_change,playback_exposures,off_grid,device_reset");

                void VerifyBlockShotPreview()
                {
                    var shot = SceneShotSettings.Default with
                    {
                        Kind = SceneShotCameraKind.TwoD,
                        AspectRatio = SceneShotAspectRatio.Landscape16To9,
                        Projection = CameraProjection.Orthographic,
                        OrthographicSize = 6400
                    };
                    var buildsBeforeCapture = renderer.BlockTileCacheBuilds;
                    var drawsBeforeCapture = renderer.BlockTileCacheDraws;
                    var viewport = stage.CaptureViewState();
                    var size = new Size(320, 180);
                    var expectedStone = Color.FromArgb(255, 45, 62, 79);
                    var originalKeyResolver = stage.BitmapImageKeyResolver!;
                    var stagePaintRequested = false;
                    var stagePaintsBeforeCapture = stage.RenderedFrameCount;
                    stage.BitmapImageKeyResolver = asset =>
                    {
                        if (!stagePaintRequested)
                        {
                            stagePaintRequested = true;
                            stage.Refresh();
                        }
                        return originalKeyResolver(asset);
                    };
                    try
                    {
                        foreach (var settings in new[] { shot, shot with { X = 800, OrthographicSize = 5600 } })
                        {
                            AssertTimeline(stage.TryCaptureShotPreview(settings, size, out var bitmap),
                                "Could not capture the terrain through the 2D camera.");
                            using (bitmap)
                                AssertTimeline(bitmap?.GetPixel(170, 96).ToArgb() == expectedStone.ToArgb(),
                                    "The terrain camera capture changed the stone color inside the frame.");
                        }
                    }
                    finally { stage.BitmapImageKeyResolver = originalKeyResolver; }
                    AssertTimeline(stagePaintRequested && stage.RenderedFrameCount == stagePaintsBeforeCapture,
                        "The Stage rendered while the camera monitor owned its renderer.");
                    stage.Update();
                    AssertTimeline(stage.RenderedFrameCount > stagePaintsBeforeCapture && stage.LastFrameUsedDirect2D,
                        "The deferred Stage paint did not run after the camera capture.");
                    AssertTimeline(stage.CaptureViewState() == viewport
                        && renderer.BlockTileCacheBuilds == buildsBeforeCapture + 1
                        && renderer.BlockTileCacheDraws >= drawsBeforeCapture + 2,
                        "Camera pan/zoom rebuilt terrain chunks or changed the editor viewport.");

                    stage.SetShotFramingGizmo(shot, "Terrain camera");
                    try
                    {
                        foreach (var mode in new[] { ShotWorkspacePreviewMode.LockCamera, ShotWorkspacePreviewMode.CameraView })
                        {
                            stage.SetShotWorkspacePreviewMode(mode);
                            PaintStage(stage);
                            AssertTimeline(stage.LastFrameUsedDirect2D && renderer.DrewBlockTilesThisFrame
                                && stage.LastStats.TileDraws > 0, $"{mode} did not draw terrain in chunks.");
                        }
                        var originalSize = host.ClientSize;
                        try
                        {
                            host.ClientSize = new Size(originalSize.Width + 96, originalSize.Height + 48);
                            PaintStage(stage);
                            AssertTimeline(stage.LastFrameUsedDirect2D && stage.LastStats.TileDraws > 0,
                                "Resizing the camera view lost the terrain batch.");
                        }
                        finally { host.ClientSize = originalSize; }
                    }
                    finally
                    {
                        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
                        stage.ClearShotFramingGizmo();
                    }
                    AssertTimeline(renderer.BlockTileCacheBuilds == buildsBeforeCapture + 1,
                        "Switching camera preview modes or resizing discarded the terrain chunks.");
                }

                void PixelAgrees(byte[] expected, byte[] actual, PointF sample)
                {
                    var offset = ((int)sample.Y * stage.Width + (int)sample.X) * 4;
                    for (var channel = 0; channel < 4; channel++)
                        if (Math.Abs(expected[offset + channel] - actual[offset + channel]) > 1)
                            throw new InvalidOperationException(
                                $"Block chunk changed a cell center at {sample}: BGRA expected={Convert.ToHexString(expected.AsSpan(offset, 4))}, actual={Convert.ToHexString(actual.AsSpan(offset, 4))}.");
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER_COMMANDS", previous);
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", previousChunks);
            BitmapImageRasterizer.ClearCache();
            DeleteTemporaryDirectory(root);
        }
    }
}
