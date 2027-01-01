using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    static partial void RunMinecraftBlockEditingRegression()
    {
        RunExplicitGpuRegression(VerifyGroundCoverNavigation);
        VerifyBiomeTintImport();
        VerifyPropagation();
        VerifyLightingQuality();
        VerifyFoliageOcclusion();
        VerifyFoliageProjection();
        VerifyShaftSkyAttenuation();
        VerifyShaftWidthScaling();
        VerifyNightVision();
        var temporary = Directory.CreateTempSubdirectory("v2d-block-grid-");
        try
        {
            var source = Path.Combine(temporary.FullName, "section.json");
            var blocks = from x in Enumerable.Range(0, 6) from z in Enumerable.Range(0, 2)
                select new { x, y = 4, z, id = "test:stone", faceSky = 0, faceBlock = 15 };
            var bound = new { minX = 0, minY = 0, minZ = 0, maxX = 5, maxY = 4, maxZ = 1 };
            File.WriteAllText(source, System.Text.Json.JsonSerializer.Serialize(new
            {
                bounds = bound, front = "maxZ", skyDarken = 11, dayTime = 18000,
                blocks = blocks.Append(new { x = 3, y = 1, z = 0, id = "test:stone", faceSky = 15, faceBlock = 15 })
            }));
            WriteTexture("stone", Color.Gray);
            WriteTexture("torch", Color.Gold);
            WriteTexture("dirt", Color.SaddleBrown);
            WriteTexture("oak_log", Color.SaddleBrown);
            VerifyMinecraftBlock3D(temporary.FullName);
            RunMinecraftCameraScrubRegression(temporary.FullName);
            VerifyTreeSurfaceLighting(temporary.FullName);
            VerifyChunks(temporary.FullName);
            VerifyReopenedChunkWithDeletedTexture(temporary.FullName);
            VerifyHorizon(temporary.FullName);
            VerifyDeepSkylight(temporary.FullName);
            VerifySurfaceWall(temporary.FullName);
            VerifyVerticalShaft(temporary.FullName);
            VerifyWideShaftProjection(temporary.FullName);
            var project = new VectorProject();
            const SceneBlockLightQuality quality = SceneBlockLightQuality.HighDetailed;
            var plan = MinecraftSectionImport.Prepare(source, temporary.FullName, "", 16, true, default, editable: true, quality: quality);
            var flat = MinecraftSectionImport.Prepare(source, temporary.FullName, "", 16, true, default, quality: quality);
            var unlit = MinecraftSectionImport.Prepare(source, temporary.FullName, "", 16, false, default, editable: true, quality: quality);
            VerifyMinecraftParticleFrames(unlit, temporary.FullName);
            Require(plan.MissingCount == 0 && plan.Tiles.SequenceEqual(flat.Tiles)
                && unlit.Tiles.All(tile => (tile.ShadowCorners | tile.WarmLightCorners) == 0),
                "Initial lighting should match in both modes and respect its toggle.");

            var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
            Require(scene.Canvas is { BackgroundKind: SceneBackgroundKind.None, Environment.Minutes: 0 },
                "Imported dayTime should preset midnight without enabling the environment.");
            var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing block grid.");
            var torch = Enumerable.Range(0, grid.Palette.Count).Single(i => grid.Palette[i].Name == MinecraftLightMaterials.Torch);
            var roof = new SceneBlockGrid.Cell(3, 0, 0);
            var front = new SceneBlockGrid.Cell(3, 3, 0);
            var face = front with { Depth = 1 };
            var point = new SceneBlockGrid.Cell(1, 3, 0);
            var torchCell = new SceneBlockGrid.Cell(2, 3, 0);
            var stone = grid.Get(roof);
            var dark = ReadFace(scene, face);
            Require(project.ImageAssets.Count == 2 && grid.Shadows.Count == 0 && dark.ShadowCorners != 0 && dark.WarmLightCorners == 0,
                "Lighting must ignore measured game brightness and must not require shadow assets.");

            Require(MinecraftBlockEditing.Apply(project, scene, front, stone), "Cover block.");
            Require(!TryReadFace(scene, face, out _), "Hidden block should not project.");
            Require(MinecraftBlockEditing.Apply(project, scene, front, -1), "Reveal block.");
            Require(ReadFace(scene, face).ShadowCorners == dark.ShadowCorners, "Revealed block changed its original lighting.");

            Require(MinecraftBlockEditing.Apply(project, scene, roof, -1), "Open the roof.");
            Require(ReadFace(scene, face).ShadowCorners < dark.ShadowCorners, "No skylight entered an edited opening.");
            Require(MinecraftBlockEditing.Apply(project, scene, roof, stone), "Close the roof.");
            Require(ReadFace(scene, face).ShadowCorners == dark.ShadowCorners, "Skylight remained after closing the roof.");

            Require(MinecraftBlockEditing.Apply(project, scene, torchCell, torch), "Stamp torch.");
            var torchLit = ReadFace(scene, face);
            Require(torchLit.WarmLightCorners != 0 && torchLit.ShadowCorners < dark.ShadowCorners,
                "Stamping a torch did not update another visible bitmap.");
            Require(MinecraftBlockEditing.ApplyLight(project, scene, point, 15), "Add a light point.");
            Require(MinecraftBlockEditing.Apply(project, scene, torchCell, -1), "Erase torch.");
            var pointLit = ReadFace(scene, face);
            Require(pointLit.WarmLightCorners != 0 && pointLit.ShadowCorners < dark.ShadowCorners,
                "The other source was lost when the torch was removed.");

            var manifest = ProjectVaultStore.Save(project, Path.Combine(temporary.FullName, "Fixture", "Fixture.v2dProject"));
            var reopened = ProjectVaultStore.Load(manifest);
            var restored = reopened.Scenes.Single(item => item.Id == scene.Id);
            var restoredBitmap = ReadFace(restored, face);
            Require(restored.BlockGrid is { LightQuality: quality } savedGrid && savedGrid.GetLight(point) == 15
                && restoredBitmap.WarmLightCorners == pointLit.WarmLightCorners
                && restoredBitmap.ShadowCorners == pointLit.ShadowCorners, "Light point or rendered values were not preserved on reopen.");
            Require(MinecraftBlockEditing.ApplyLight(reopened, restored, point, 0), "Remove a reopened light point.");
            var unlitBitmap = ReadFace(restored, face);
            Require(unlitBitmap.ShadowCorners == dark.ShadowCorners && unlitBitmap.WarmLightCorners == 0,
                "The last removed source left stale light on the stage.");

            var raster = new BitmapImageRaster(new BitmapImageRasterKey("mc-light-test", 2, 1));
            Array.Fill(raster.Pixels, (byte)128);
            var shaded = BitmapImageRasterizer.ApplyShadow(raster, torchLit.ShadowCorners, torchLit.WarmLightCorners);
            var neutral = BitmapImageRasterizer.ApplyShadow(raster, torchLit.ShadowCorners);
            var region = new Rectangle(0, 0, 1, 1);
            Require(shaded.Pixels[0] < shaded.Pixels[2] && shaded.Pixels[3] == 128 && shaded.Pixels[7] == 128
                && raster.Pixels[0] == 128 && shaded.Key != neutral.Key
                && ReferenceEquals(shaded, BitmapImageRasterizer.ApplyShadow(raster, torchLit.ShadowCorners, torchLit.WarmLightCorners))
                && BitmapImageRasterizer.RegionRasterKey(shaded.Key, region) != BitmapImageRasterizer.RegionRasterKey(neutral.Key, region),
                "Light shading altered alpha or did not isolate warm raster caches.");

            void WriteTexture(string name, Color color)
            {
                using var image = new Bitmap(2, 2);
                using (var graphics = Graphics.FromImage(image)) graphics.Clear(color);
                image.Save(Path.Combine(temporary.FullName, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        finally { DeleteTemporaryDirectory(temporary.FullName); }
        if (Environment.GetEnvironmentVariable("VECTOR_MC_VERIFY_SECTION") is { Length: > 0 } section)
            VerifyImportedMinecraftSection(section);
        Console.WriteLine("minecraft_block_lighting=sky,around_corners,occlusion,multiple_sources,incremental_full,quality,stage_stamps,raster,save_open");

        static BitmapObjectData ReadFace(SceneDefinition scene, SceneBlockGrid.Cell cell) =>
            TryReadFace(scene, cell, out var data) ? data : throw new InvalidOperationException("Missing projected block.");

        static bool TryReadFace(SceneDefinition scene, SceneBlockGrid.Cell cell, out BitmapObjectData data)
        {
            var sceneGrid = scene.BlockGrid ?? throw new InvalidOperationException("Missing block grid after load.");
            for (var i = 0; i < scene.DrawingScene.ObjectCount; i++)
                if (scene.DrawingScene.TryGetBitmapObjectData(i, out var bitmap) && bitmap.BlockGridKey == sceneGrid.Encode(cell))
                { data = bitmap; return true; }
            data = null!;
            return false;
        }
    }

    private static void VerifyGroundCoverNavigation()
    {
        var directory = CreateTemporaryDirectory("mc-ground-cover-navigation");
        var previousTileCache = Environment.GetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE");
        try
        {
            WriteTexture("stone", Color.LimeGreen);
            WriteTexture("pink_petals", Color.HotPink);
            WriteTexture("leaf_litter", Color.White);
            WriteTexture("wildflowers", Color.Gold);
            const int columns = 128, rows = 48, flowerRow = 15, flowerX = 64, litterX = flowerX + 1, wildflowerX = flowerX + 2;
            var blocks = (from x in Enumerable.Range(0, columns) from row in Enumerable.Range(flowerRow + 1, rows - flowerRow - 1)
                select new { x, y = rows - 1 - row, z = 31, id = "minecraft:stone", biome = "swamp" }).ToList();
            blocks.AddRange(from x in Enumerable.Range(12, 104) where x % 3 != 2 || x == litterX select new
            {
                x, y = rows - 1 - flowerRow, z = x == litterX ? 15 : 31,
                id = x switch
                {
                    wildflowerX => "minecraft:wildflowers",
                    _ => (x & 1) == 0 ? "minecraft:pink_petals" : "minecraft:leaf_litter"
                },
                biome = "swamp"
            });
            var source = Path.Combine(directory, "ground-cover.json");
            File.WriteAllText(source, System.Text.Json.JsonSerializer.Serialize(new
            {
                bounds = new { minX = 0, minY = 0, minZ = 0, maxX = columns - 1, maxY = rows - 1, maxZ = 31 },
                front = "maxZ", blocks
            }));
            var project = new VectorProject();
            var plan = MinecraftSectionImport.Prepare(source, directory, "", 16, false, default, editable: true);
            var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
            var grid = scene.BlockGrid!;
            using var host = new Form { ClientSize = new Size(1920, 1080), ShowInTaskbar = false };
            using var stage = new StageControl(scene.DrawingScene)
            {
                Dock = DockStyle.Fill,
                BitmapImageResolver = id => project.FindImageAsset(id) is { } asset
                    ? BitmapImageRasterizer.Decode(asset.SourcePath, asset.ImportSettings) : null,
                BitmapImageKeyResolver = id => project.FindImageAsset(id) is { } asset
                    && BitmapImageRasterizer.TryGetSourceKey(new FileInfo(asset.SourcePath), asset.ImportSettings, out var key) ? key : null,
                BitmapImageSamplingProvider = _ => BitmapSampling.Point
            };
            host.Controls.Add(stage);
            stage.ConfigureReferenceView(scene);
            Require(!stage.RendersReferenceProjection, "Ground cover navigation must use the planar terrain view.");
            host.Show();
            Application.DoEvents();
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", null);
            var flower = grid.Center(new(flowerX, flowerRow, 0));
            stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 8, CameraX = flower.X, CameraY = flower.Y });
            PaintStage(stage);
            PaintStage(stage);
            var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
            Require(stage.LastFrameUsedDirect2D && renderer.DrewBlockTilesThisFrame,
                "A thin ground-cover face disabled the regular terrain cache.");
            var edge = Point.Round(stage.WorldToScreen(flower.X, flower.Y + grid.CellSize * .5f));
            var litterEdge = edge with { X = edge.X + 128 };
            var wildflowerEdge = edge with { X = edge.X + 256 };
            var pixels = CaptureStageGpuPixels(stage);
            var samplesAtEdge = new[] { edge, edge with { Y = edge.Y + 2 }, litterEdge with { Y = litterEdge.Y - 3 },
                litterEdge, wildflowerEdge, wildflowerEdge with { Y = wildflowerEdge.Y + 2 }, edge with { Y = edge.Y - 18 } };
            Require(PixelIs(edge, Color.HotPink) && PixelIs(edge with { Y = edge.Y + 2 }, Color.LimeGreen)
                && PixelIs(litterEdge with { Y = litterEdge.Y - 3 }, Color.FromArgb(0x7b, 0x53, 0x34))
                && PixelIs(wildflowerEdge, Color.Gold) && PixelIs(wildflowerEdge with { Y = wildflowerEdge.Y + 2 }, Color.LimeGreen)
                && PixelIs(litterEdge, Color.LimeGreen) && !PixelIs(edge with { Y = edge.Y - 18 }, Color.HotPink),
                $"Ground cover lost its thin shape, color, cross-chunk overlap, or layer order: {string.Join(", ", samplesAtEdge.Select(point => $"{point}={ReadPixel(point):X8}"))}.");
            using (var gdi = new Bitmap(stage.Width, stage.Height))
            {
                using (var graphics = Graphics.FromImage(gdi))
                    RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
                foreach (var point in samplesAtEdge.Take(6))
                    Require(gdi.GetPixel(point.X, point.Y).ToArgb() == ReadPixel(point),
                        $"Batched Direct2D and GDI disagree on the ground cover at {point}.");
            }

            var terrainBuilds = renderer.BlockTileCacheBuilds;
            var terrainUploads = renderer.BlockTileBitmapUploads;
            var daylight = 0;
            foreach (var minutes in new[] { 720, 0 })
            {
                var sky = new SceneEnvironmentSettings { Minutes = minutes, Clouds = false, Stars = false };
                var canvas = scene.Canvas! with { BackgroundKind = SceneBackgroundKind.MinecraftEnvironment, Environment = sky };
                stage.SetCanvasPresentation(new(canvas, null, SizeF.Empty, false));
                PaintStage(stage);
                pixels = CaptureStageGpuPixels(stage);
                var blue = Color.FromArgb(ReadPixel(new(edge.X, edge.Y - 48))).B;
                if (minutes == 720) daylight = blue;
                Require(stage.LastFrameUsedDirect2D && renderer.DrewBlockTilesThisFrame
                    && renderer.BlockTileCacheBuilds == terrainBuilds && renderer.BlockTileBitmapUploads == terrainUploads
                    && PixelIs(edge, Color.HotPink) && PixelIs(edge with { Y = edge.Y + 2 }, Color.LimeGreen)
                    && (minutes == 720 || blue + 100 < daylight),
                    "An environment edit rebuilt terrain, obscured ground cover, or left stale sky pixels.");
            }
#if BUNDLED_MC_EFFECT
            var previousEffect = SceneEnvironmentPainter.SurfaceEffect;
            try
            {
                var weather = new global::MinecraftScene.Weather();
                Directory.CreateDirectory(Path.Combine(directory, "environment"));
                Directory.CreateDirectory(Path.Combine(directory, "particle"));
                WriteTexture("environment/rain", Color.Blue);
                WriteTexture("environment/snow", Color.White);
                for (var i = 0; i < 4; i++) WriteTexture($"particle/splash_{i}", Color.Red);
                var binding = new SurfaceEffect(weather, name => MinecraftSectionImport.ReadEffectTexture(directory, name));
                SceneEnvironmentPainter.SurfaceEffect = binding;
                var rain = new SceneEnvironmentSettings { Weather = EnvironmentWeather.Rain };
                var weatherCanvas = scene.Canvas! with { BackgroundKind = SceneBackgroundKind.MinecraftEnvironment, Environment = rain };
                stage.SetCanvasPresentation(new(weatherCanvas, null, SizeF.Empty, true));
                var projection = stage.EnvironmentSurface(null)!;
                var profile = projection.Heights;
                Require(Math.Abs(profile[profile.Length / 2] - (flowerRow + 1f) / rows) < 0.001f,
                    "Rain must stop at solid terrain and pass through petals.");
                PaintStage(stage);
                stage.EnvironmentSubframeSeconds = .5;
                PaintStage(stage);
                Require(ReferenceEquals(stage.EnvironmentSurface(null), projection)
                    && renderer.BlockTileCacheBuilds == terrainBuilds && renderer.BlockTileBitmapUploads == terrainUploads,
                    "Animating rain invalidated the terrain or its collision profile.");
                var tiles = new Vector2D.ExtensionContracts.EffectTile[4096];
                foreach (var mode in new[] { 1, 2 })
                {
                    var frame = new Vector2D.ExtensionContracts.EffectFrame(mode, 1200, 675, .5);
                    var count = weather.Sample(frame, profile, tiles);
                    var first = tiles.Take(count).ToArray();
                    Require(count > 0 && first[0].Texture == mode - 1 && (mode == 1
                        ? first.Where(tile => tile.Texture >= 2).Select(tile => tile.Texture).Distinct().Count() == 4
                        : first.All(tile => tile.Texture == 1)), "Incorrect rain, snow or splash texture selection.");
                    weather.Sample(frame with { Seconds = .55 }, profile, tiles);
                    Require(tiles[0].V != first[0].V && weather.Sample(frame, profile, tiles) == count
                        && first.AsSpan().SequenceEqual(tiles.AsSpan(0, count)), "Weather UVs failed to move or replay.");
                    using var image = new Bitmap(1200, 675);
                    using (var graphics = Graphics.FromImage(image)) binding.Draw(graphics, frame, profile);
                    var ground = 675 * (flowerRow + 1) / rows;
                    Require(image.GetPixel(60, 30).ToArgb() == (mode == 1 ? Color.Blue : Color.White).ToArgb()
                        && Enumerable.Range(0, image.Width).All(x => image.GetPixel(x, ground - 1).A == 255
                            && image.GetPixel(x, ground).A == 0 && image.GetPixel(x, ground + 12).A == 0),
                        "Precipitation did not reach or passed through the ground.");
                    Require(Enumerable.Range(0, image.Width).Any(x => image.GetPixel(x, ground - 2).ToArgb() == Color.Red.ToArgb())
                        == (mode == 1), "Splash texture missing in rain or present in snow.");
                }

                // Exercise an export-style stage without a reference view, isolated from the navigation fixture.
                var (sample, _) = MinecraftSectionImport.CreateScene(new VectorProject(), plan);
                using var output = new StageControl(sample.DrawingScene);
                output.SetCanvasPresentation(new(weatherCanvas, null, SizeF.Empty, true, SurfaceScene: sample));
                var terrain = sample.BlockGrid!;
                var roof = new SceneBlockGrid.Cell(flowerX, 7, 0);
                var layer = terrain.Layers[roof.Depth];
                var chunk = SceneBlockChunk.FromCell(roof.X, roof.Y, roof.Depth);
                var stone = terrain.Get(roof with { Y = flowerRow + 1 });
                void CheckHeight(int row)
                {
                    var heights = output.EnvironmentSurface(null)!.Heights;
                    var actual = heights[heights.Length / 2];
                    Require(row < 0 ? float.IsPositiveInfinity(actual) : Math.Abs(actual - row / (float)rows) < .001f,
                        $"Weather surface at frame {output.Frame} expected row {row}, got {actual * rows}.");
                }
                CheckHeight(flowerRow + 1);
                var backRoof = roof with { Depth = 16 };
                terrain.Set(backRoof, stone);
                var layered = output.EnvironmentSurface(null)!;
                var centerX = (flowerX + .5f) * terrain.CellPixels;
                float[] Hits(SurfaceProjection view) => view.Contacts.Where(hit => hit.Left <= centerX && hit.Right > centerX)
                    .Select(hit => hit.Top / terrain.CellPixels).Order().ToArray();
                Require(Hits(layered).SequenceEqual(new float[] { roof.Y, flowerRow + 1 }),
                    "A distant canopy shadowed the foreground ground.");
                foreach (var mode in new[] { 1, 2 })
                {
                    var frame = output.SurfaceFrame(layered) with { Mode = mode };
                    var count = weather.SampleGrid(frame, layered.Heights, layered.CellSize, layered.CellSize, layered.Contacts, tiles);
                    Require(count >= columns && tiles[0].RepeatWidth == terrain.CellPixels && tiles[0].RepeatHeight == terrain.CellPixels * 4
                        && tiles.Take(count).Where(tile => tile.Texture >= 2).All(tile => tile.Width <= terrain.CellPixels / 2),
                        "Grid precipitation must follow the block scale.");
                    using var image = new Bitmap((int)frame.Width, (int)frame.Height);
                    using (var graphics = Graphics.FromImage(image)) binding.DrawTextures(graphics, frame, layered.Heights, layered, 1);
                    var ground = (flowerRow + 1) * terrain.CellPixels;
                    Require(image.GetPixel((int)centerX, ground - 1).A == 255 && image.GetPixel((int)centerX, ground).A == 0,
                        "Foreground precipitation stopped at a distant roof or passed through the ground.");
                }
                terrain.Set(backRoof, -1);
                var middleRoof = roof with { Depth = 1 };
                terrain.Set(middleRoof, stone);
                var sharedLayer = output.EnvironmentSurface(null)!;
                Require(terrain.Layers[middleRoof.Depth] == layer
                    && Hits(sharedLayer).SequenceEqual(Hits(layered))
                    && sharedLayer.Bands.SequenceEqual(layered.Bands),
                    "Combining depths on one weather layer changed exposed surfaces or precipitation coverage.");
                terrain.Set(middleRoof, -1);
                terrain.Set(roof, stone);
                CheckHeight(roof.Y);
                Require(Hits(output.EnvironmentSurface(null)!).SequenceEqual(new float[] { roof.Y }),
                    "A sheltered block on the same depth received splashes.");
                terrain.SetDepthHidden(chunk, roof.Depth, true);
                CheckHeight(flowerRow + 1);
                terrain.SetDepthHidden(chunk, roof.Depth, false);
                CheckHeight(roof.Y);
                sample.SetLayerVisible(layer, false);
                CheckHeight(-1);
                sample.SetLayerVisible(layer, true);
                var timeline = sample.DrawingScene.Timeline;
                var track = timeline.FindTrackByTargetId(layer)!;
                timeline.SetBlockCel(track, 2, terrain.CaptureCel(layer));
                terrain.Set(roof, -1);
                CheckHeight(flowerRow + 1);
                output.Frame = 2;
                CheckHeight(roof.Y);
                output.Frame = sample.FrameCount;
                CheckHeight(roof.Y);
                output.Frame = 0;
                CheckHeight(flowerRow + 1);
                var cameraProject = new VectorProject();
                var (cameraScene, _) = MinecraftSectionImport.CreateScene(cameraProject, plan);
                VerifyCameraPrecipitation(cameraProject, cameraScene, weatherCanvas, flowerRow + 1);
                Console.WriteLine("minecraft_weather=rain,snow,splash_textures,uv_replay,terrain_reuse,edit,depth,visibility,cel,held_end,backward,block_scale,layered_contacts");
            }
            finally
            {
                stage.EnvironmentSubframeSeconds = 0;
                SceneEnvironmentPainter.SurfaceEffect = previousEffect;
            }
#endif
            var moonSky = new SceneEnvironmentSettings
                { Minutes = 0, Clouds = false, Stars = false, Horizon = 100, MoonPhase = 4, MoonSize = 25 };
            var moonCanvas = scene.Canvas! with { BackgroundKind = SceneBackgroundKind.MinecraftEnvironment, Environment = moonSky };
            var bounds = stage.CanvasUnrotatedScreenBounds();
            var center = Point.Round(new PointF(bounds.Left + bounds.Width * .5f, bounds.Top + bounds.Height * .26f));
            Require(stage.ClientRectangle.Contains(center), "Moon must be visible for the texture change check.");
            foreach (var color in new[] { Color.Cyan, Color.Yellow })
            {
                var pack = Path.Combine(directory, color.Name, "Textures");
                var folder = Directory.CreateDirectory(Path.Combine(pack, "environment", "celestial", "moon"));
                using var image = new Bitmap(16, 16);
                using (var graphics = Graphics.FromImage(image))
                {
                    graphics.Clear(Color.Black);
                    using var brush = new SolidBrush(color);
                    graphics.FillRectangle(brush, 6, 6, 4, 4);
                }
                image.Save(Path.Combine(folder.FullName, "new_moon.png"), System.Drawing.Imaging.ImageFormat.Png);
                var textures = new MinecraftMoonTextures(pack);
                var moon = textures.Resolve(4);
                Require(moon is not null && moon.Pixels[3] == 0 && ReferenceEquals(moon, textures.Resolve(4))
                    && textures.Resolve(0) is null, "Moon texture lost transparency, reuse or missing-phase fallback.");
                stage.SetCanvasPresentation(new(moonCanvas, null, SizeF.Empty, false, MoonTexture: moon));
                PaintStage(stage);
                pixels = CaptureStageGpuPixels(stage);
                Require(stage.LastFrameUsedDirect2D && PixelIs(center, color) && renderer.DrewBlockTilesThisFrame
                    && renderer.BlockTileCacheBuilds == terrainBuilds && renderer.BlockTileBitmapUploads == terrainUploads,
                    $"Moon texture change left stale pixels at {center} ({ReadPixel(center):X8}) or rebuilt terrain.");
            }
            Console.WriteLine("minecraft_moon_texture=pack_switch,new_moon,transparent_edges,terrain_reused");
            stage.SetCanvasPresentation(null);

            var navigationView = stage.CaptureViewState() with { Zoom = .8f };
            var seamCell = grid.Center(new(12, flowerRow + 1, 0));
            foreach (var zoom in Enumerable.Range(200, 50).Select(extent => extent / 256f).Prepend(5.29f))
            {
                stage.RestoreViewState(stage.CaptureViewState() with
                {
                    Zoom = zoom, CameraX = seamCell.X + 1.3f, CameraY = seamCell.Y - 3.7f
                });
                PaintStage(stage);
                PaintStage(stage);
                Require(renderer.DrewBlockTilesThisFrame, "The fractional-zoom seam check must use the terrain cache.");
                pixels = CaptureStageGpuPixels(stage);
                // Test both kinds of shared edge, including half-pixel boundaries near fit zoom.
                var seamLeft = stage.WorldToScreen(seamCell.X - grid.CellSize * 2.25f, seamCell.Y);
                var seamRight = stage.WorldToScreen(seamCell.X + grid.CellSize * 8.25f, seamCell.Y + grid.CellSize);
                for (var y = (int)MathF.Ceiling(seamLeft.Y); y < (int)MathF.Floor(seamRight.Y); y++)
                    for (var x = (int)MathF.Ceiling(seamLeft.X); x < (int)MathF.Floor(seamRight.X); x++)
                        if (!PixelIs(new(x, y), Color.LimeGreen))
                            throw new InvalidOperationException($"The opaque terrain has a seam at ({x}, {y}) with zoom {zoom}: {ReadPixel(new(x, y)):X8}.");
            }

            foreach (var useTiles in new[] { true, false })
            {
                Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", useTiles ? null : "1");
                stage.RestoreViewState(navigationView);
                PaintStage(stage);
                var samples = new List<double>(48);
                var builds = renderer.BlockTileCacheBuilds;
                var uploads = renderer.BlockTileBitmapUploads;
                var minimumVisible = int.MaxValue;
                for (var frame = -8; frame < 48; frame++)
                {
                    var started = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (frame % 2 == 0) stage.Pan(frame % 4 == 0 ? 5 : -5, 1);
                    else stage.ZoomAt(edge, frame % 4 == 1 ? 1.04f : 1f / 1.04f);
                    PaintStage(stage);
                    if (frame >= 0) samples.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    minimumVisible = Math.Min(minimumVisible, stage.LastStats.DrawnObjects);
                    Require(stage.LastFrameUsedDirect2D && renderer.DrewBlockTilesThisFrame == useTiles,
                        "Pan or zoom did not use the requested Direct2D render path.");
                    if (useTiles)
                        Require(renderer.BlockTileCacheBuilds == builds && renderer.BlockTileBitmapUploads == uploads
                            && stage.LastStats.TileDraws < stage.LastStats.DrawnObjects / 3,
                            "Pan or zoom redrew all terrain objects or reuploaded the retained textures.");
                }
                samples.Sort();
                var p95 = samples[(int)Math.Ceiling(samples.Count * .95) - 1];
                Console.WriteLine(FormattableString.Invariant(
                    $"minecraft_ground_cover_navigation mode={(useTiles ? "batched" : "per_object")} objects={scene.DrawingScene.ObjectCount} min_visible={minimumVisible} viewport={stage.Width}x{stage.Height} hardware={stage.GpuAccelerationActive} samples={samples.Count} builds={renderer.BlockTileCacheBuilds - builds} uploads={renderer.BlockTileBitmapUploads - uploads} avg_ms={samples.Average():0.###} p95_ms={p95:0.###} max_ms={samples[^1]:0.###}"));
            }

            bool PixelIs(Point point, Color color) => ReadPixel(point) == color.ToArgb();

            int ReadPixel(Point point) => BitConverter.ToInt32(pixels, (point.Y * stage.Width + point.X) * 4);

            void WriteTexture(string name, Color color)
            {
                using var texture = new Bitmap(16, 16);
                using (var graphics = Graphics.FromImage(texture)) graphics.Clear(color);
                texture.Save(Path.Combine(directory, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_BLOCK_TILE_CACHE", previousTileCache);
            DeleteTemporaryDirectory(directory);
        }
    }

#if BUNDLED_MC_EFFECT
    private static void VerifyCameraPrecipitation(VectorProject project, SceneDefinition scene,
        SceneCanvasSettings canvas, int groundRow)
    {
        var grid = scene.BlockGrid!;
        var cell = grid.CellSize;
        scene.SetLayerParallax(grid.Layers[0], 1000, enabled: true);
        var layer = scene.AddLayer(project, "Opaque bitmap");
        Require(project.TryMoveSceneLayer(scene.Id, layer.Id, 0), "Could not place the test bitmap above terrain.");
        var assetId = grid.Palette[grid.Get(new(grid.Columns / 2, groundRow - 1, 0))].AssetId!;
        scene.DrawingScene.AddBitmapObject(Array.IndexOf(scene.DrawingScene.LayerIds, layer.Id), PointF.Empty,
            new BitmapObjectData { ImageAssetId = assetId, PlacedSize = new(64 * cell, 48 * cell) });
        var target = new VectorScene();
        target.CreateEmpty();
        var composition = SceneCompositionBuilder.Build(target, scene, project.DrawingObjects, 0);
        var rasters = project.ImageAssets.ToDictionary(image => image.Id,
            image => BitmapImageRasterizer.Decode(image.SourcePath, image.ImportSettings));
        using var host = new Form { ClientSize = new Size(1024, 480), ShowInTaskbar = false };
        using var stage = new StageControl(target)
        {
            Dock = DockStyle.Fill, BitmapImageResolver = id => rasters[id],
            BitmapImageKeyResolver = id => rasters[id].Key, BitmapImageSamplingProvider = _ => BitmapSampling.Point
        };
        host.Controls.Add(stage);
        stage.ConfigureReferenceView(scene);
        stage.SetSceneCompositionResult(composition, target, requestPaint: false);
        var anchor = new SceneShotSettings { Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic,
            OrthographicSize = grid.Rows * cell, Parallax = new() { Enabled = true } };
        stage.SetShotFramingGizmo(anchor, "Rain");
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
        host.Show();
        Application.DoEvents();
        foreach (var shot in new[] { anchor, anchor with { Y = 6 * cell }, anchor with { Z = -3000 } })
        {
            stage.SetShotFramingGizmo(shot, "Rain");
            foreach (var weather in new[] { EnvironmentWeather.Clear, EnvironmentWeather.Rain })
            {
                var settings = canvas with { Environment = canvas.Environment! with { Weather = weather } };
                stage.SetCanvasPresentation(new(settings, null, SizeF.Empty, true));
                var pixels = CaptureStageGpuPixels(stage);
                Require(stage.TryGetShotWorkspaceFrame(out var corners), "Missing weather camera frame.");
                var bounds = RectangleF.FromLTRB(corners[0].X, corners[0].Y, corners[2].X, corners[2].Y);
                Check("workspace", bounds, (x, y) => BitConverter.ToInt32(pixels, (y * stage.Width + x) * 4));
                using var software = new Bitmap(stage.Width, stage.Height);
                using (var graphics = Graphics.FromImage(software))
                    RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
                Check("GDI", bounds, (x, y) => software.GetPixel(x, y).ToArgb());
                Require(stage.TryCaptureShotPreview(shot, stage.Size, out var image, anchor)
                    && stage.LastShotPreviewCaptureBackend == "planar-d2d" && image is not null, "Missing Direct2D weather preview.");
                using (image) Check("monitor", new RectangleF(PointF.Empty, image!.Size), (x, y) => image.GetPixel(x, y).ToArgb());

                void Check(string backend, RectangleF frame, Func<int, int, int> pixel)
                {
                    // At depth 1000 the ground moves by half the pan. Dolly to -3000 scales it by 1.5.
                    var row = shot.Z == -3000 ? grid.Rows / 2f + (groundRow - grid.Rows / 2f) * 1.5f
                        : groundRow - shot.Y / cell * .5f;
                    var x = (int)(frame.Left + frame.Width / 2);
                    int At(float y) => pixel(x, (int)(frame.Top + y * frame.Height / grid.Rows));
                    var above = At(row - 1.5f);
                    var below = At(row + 1.5f);
                    var expected = weather == EnvironmentWeather.Rain ? Color.Blue : Color.HotPink;
                    Require(above == expected.ToArgb() && below == Color.HotPink.ToArgb(),
                        $"{backend} {weather} camera Y={shot.Y} Z={shot.Z} ground={row} above={above:X8} below={below:X8}.");
                }
            }
        }
        foreach (var rotation in new[] { 25, 0 })
        {
            if (rotation == 0) scene.BlockGrid = null;
            var shot = anchor with { RotationDegrees = rotation };
            SurfaceProjection? projection = null;
            stage.RenderShotPreviewScene(shot, stage.Size, anchor, (_, _, surface) =>
            {
                projection = surface;
                return default;
            });
            Require(projection is { CellSize: 0 }
                && Math.Abs(projection.Width / projection.Height - stage.Width / (float)stage.Height) < .001f,
                "Camera rotation stretched the screen-space rain texture.");
            Require(stage.TryCaptureShotPreview(shot, stage.Size, out var image, anchor)
                && image is not null, "Missing screen-space rain preview.");
            using (image) Require(image!.GetPixel(image.Width / 2, image.Height / 2).ToArgb() == Color.Blue.ToArgb(),
                $"Bitmap covered rain at rotation={rotation}, grid={scene.BlockGrid is not null}.");
        }
        Console.WriteLine("minecraft_weather_camera=opaque_bitmap,clear,rain,parallax,dolly,rotated,no_grid,workspace_d2d,monitor_d2d,workspace_gdi");
    }
#endif

    private static void VerifyReopenedChunkWithDeletedTexture(string directory)
    {
        var source = Path.Combine(directory, "deleted-texture.json");
        File.WriteAllText(source, """
            {"bounds":{"minX":0,"minY":0,"minZ":0,"maxX":3,"maxY":1,"maxZ":1},"front":"maxZ",
             "blocks":[{"x":0,"y":1,"z":1,"id":"test:dirt","occlude":false},
                       {"x":1,"y":1,"z":1,"id":"test:stone"}]}
            """);
        var project = new VectorProject();
        var plan = MinecraftSectionImport.Prepare(source, directory, "", 16, true, default, editable: true);
        var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
        var grid = scene.BlockGrid!;
        var deleted = new SceneBlockGrid.Cell(0, 0, 0);
        var existing = new SceneBlockGrid.Cell(1, 0, 0);
        var empty = new SceneBlockGrid.Cell(2, 0, 0);
        var deletedMaterial = grid.Get(deleted);
        var stone = grid.Get(existing);
        var assetId = grid.Palette[deletedMaterial].AssetId!;
        scene.DrawingScene.RemoveObjects(scene.DrawingScene.FindBitmapObjectsUsingImageAsset(assetId));
        Require(project.TryRemoveImageAsset(assetId, out _), "Could not delete the MC texture from the Vault.");

        var manifest = ProjectVaultStore.Save(project, Path.Combine(directory, "DeletedTexture", "DeletedTexture.v2dProject"));
        var reopened = ProjectVaultStore.Load(manifest);
        var restored = reopened.Scenes.Single(item => item.Id == scene.Id);
        var restoredGrid = restored.BlockGrid!;
        Require(restoredGrid.Get(deleted) == deletedMaterial && reopened.FindImageAsset(assetId) is null,
            "The loaded grid must reproduce the missing texture from the saved Vault.");
        IReadOnlyList<MinecraftBlockEditing.CellEdit> edits = [new(existing, -1), new(empty, stone)];
        Require(MinecraftBlockEditing.ApplyCells(reopened, restored, edits) == 2
            && restoredGrid.Get(existing) == -1 && restoredGrid.Get(empty) == stone
            && restoredGrid.Get(deleted) == deletedMaterial,
            "A deleted texture must not prevent adding or erasing nearby blocks after reopening.");
        Require(MinecraftBlockEditing.Apply(reopened, restored, deleted, -1) && restoredGrid.Get(deleted) == -1,
            "Erasing a cell whose Vault texture was deleted must succeed without a bitmap placement.");
    }

    private static void VerifyChunks(string directory)
    {
        var path = Path.Combine(directory, "chunks.json");
        var roof = from x in Enumerable.Range(8, 16) from z in Enumerable.Range(62, 2)
            select new { x, y = 31, z, id = "test:stone" };
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new
        {
            bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 31, maxY = 31, maxZ = 63 },
            front = "maxZ",
            blocks = roof.Append(new { x = 16, y = 0, z = 62, id = "test:stone" })
                .Append(new { x = 20, y = 31, z = 0, id = "test:stone" })
                .Append(new { x = 20, y = 5, z = 0, id = "test:stone" })
        }));
        var project = new VectorProject();
        var plan = MinecraftSectionImport.Prepare(path, directory, "", 16, true, default, editable: true, nightVision: true);
        var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
        var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing chunk grid.");
        var chunks = SceneBlockChunk.Enumerate(grid).ToArray();
        Require(chunks.Length == 16 && chunks.Take(4).SequenceEqual(new SceneBlockChunk[] { new(0, 0), new(1, 0), new(0, 1), new(1, 1) })
            && SceneBlockChunk.FromCell(15, 31) == chunks[2] && SceneBlockChunk.FromCell(16, 31) == chunks[3]
            && chunks.All(chunk => chunk.Bounds(grid).Width == 16 * grid.CellSize),
            "A 32 by 32 by 64 terrain must have four independently addressable chunks per slab.");
        Require(scene.Layers.Count == 4 && grid.Layers[15] != grid.Layers[16] && grid.Layers[0] == grid.Layers[15],
            "A 64-block deep section must create exactly four actual scene layers, including air.");
        var rear = new SceneBlockGrid.Cell(20, 0, 63);
        Require(!plan.Tiles.Any(tile => tile.Cell == rear) && plan.ChunkTiles?.Any(tile => tile.Cell == rear) == true
            && Warmth(scene, grid, rear) == 0, "The rear slab must keep its projected face behind the front slab.");
        VerifyMinecraftFrontPaintOrder(scene, plan);
        var first = new SceneBlockChunkTimeline(scene, grid, chunks[2]);
        var second = new SceneBlockChunkTimeline(scene, grid, chunks[^1]);
        using var timeline = new TimelineStrip(first);
        second.SynchronizeTimelineTracks();
        Require(timeline.VisibleTrackRowCount == 16 && first.Timeline.Tracks.Select(track => first.LayerName(track.TargetId))
            .SequenceEqual(Enumerable.Range(0, 16).Select(SceneBlockChunk.DepthLabel))
            && second.Timeline.Tracks.Select(track => second.LayerName(track.TargetId))
                .SequenceEqual(Enumerable.Range(48, 16).Select(SceneBlockChunk.DepthLabel))
            && !ReferenceEquals(first.Timeline, second.Timeline),
            "Chunk timelines must present their own depth tracks from nearest to farthest.");
        var torch = Enumerable.Range(0, grid.Palette.Count).Single(index => grid.Palette[index].Name == MinecraftLightMaterials.Torch);
        var source = new SceneBlockGrid.Cell(15, 31, 0);
        var sample = new SceneBlockGrid.Cell(16, 31, 1);
        var sampleAir = sample with { Depth = 0 };
        Require(grid.Lighting().Shade(sample).Warmth == 0 && MinecraftBlockEditing.Apply(project, scene, source, torch)
            && grid.Lighting().Block(sampleAir) == 13 && Warmth(scene, grid, sample) != 0,
            "The torch should light the adjacent chunk and update the projected block.");
        var manifest = ProjectVaultStore.Save(project, Path.Combine(directory, "Chunks", "Chunks.v2dProject"));
        var reopened = ProjectVaultStore.Load(manifest);
        var restored = reopened.Scenes.Single(item => item.Id == scene.Id);
        Require(restored.BlockGrid is { NightVision: true } saved && SceneBlockChunk.Enumerate(saved).SequenceEqual(chunks)
            && saved.Get(source) == torch && Warmth(restored, saved, sample) != 0,
            "Chunk identity and lighting must survive reopening.");
        VerifyChunkWorkbench(reopened, restored, restored.BlockGrid!, chunks.Take(4).ToArray(), directory);
        Console.WriteLine("minecraft_chunks=four_slabs,sixteen_depth_tracks,cross_chunk_lighting,save_open,workbench");

        static uint Warmth(SceneDefinition definition, SceneBlockGrid blocks, SceneBlockGrid.Cell cell)
        {
            for (var i = 0; i < definition.DrawingScene.ObjectCount; i++)
                if (definition.DrawingScene.TryGetBitmapObjectData(i, out var bitmap) && bitmap.BlockGridKey == blocks.Encode(cell))
                    return bitmap.WarmLightCorners;
            throw new InvalidOperationException("Missing chunk block.");
        }
    }

    private static void VerifyChunkWorkbench(VectorProject project, SceneDefinition scene, SceneBlockGrid grid,
        IReadOnlyList<SceneBlockChunk> chunks, string directory)
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000)
        };
        form.Show();
        Application.DoEvents();
        ((System.Windows.Forms.Timer)RequireField(typeof(MainForm), "_timer").GetValue(form)!).Stop();
        RequireMethod(typeof(MainForm), "LoadProjectDocument", [typeof(VectorProject), typeof(string)])
            .Invoke(form, [project, ""]);
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        tabs.SelectedView = WorkspaceView.SceneEditor;
        RequireMethod(typeof(MainForm), "SelectScenePreservingHistory", [typeof(int)])
            .Invoke(form, [project.Scenes.ToList().IndexOf(scene)]);
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        stage.SetReferenceViewDirection(ReferenceViewDirection.Front, ReferenceCameraMotion.Immediate);
        stage.Fit();
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
        var down = RequireMethod(typeof(MainForm), "StageMouseDown", [typeof(object), typeof(MouseEventArgs)]);
        var doubleClick = RequireMethod(typeof(MainForm), "StageMouseDoubleClick", [typeof(object), typeof(MouseEventArgs)]);
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var originalAutoKey = timeline.AutoKeyframeEnabled;
        timeline.AutoKeyframeEnabled = false;
        Require(timeline.SelectSingleLayerTarget(grid.Layers[0]), "Could not select the front chunk layer.");
        var front = grid.Center(new(12, 0, 0));
        var rear = grid.Center(new(20, 26, 63));
        Require(stage.GetBlockLayerHighlightRuns().Any(run => run.Contains(front))
            && !stage.GetBlockLayerHighlightRuns().Any(run => run.Contains(rear)),
            "Selecting the outer front slab must highlight only its placed cells.");
        VerifyOuterMinecraftLayerScrub(timeline, stage, scene.DrawingScene, grid.Layers[0]);
        var camera = scene.AddShot("Terrain scrub camera", scene.FrameCount);
        scene.UpdateShotAtFrame(camera.Id, 0, camera.Settings with
        {
            Kind = SceneShotCameraKind.TwoD,
            Projection = CameraProjection.Orthographic
        });
        Require(timeline.SelectSingleLayerTarget(camera.Id), "Could not select the camera in All.");
        var terrainLayer = Array.IndexOf(scene.DrawingScene.LayerIds, grid.Layers[0]);
        var terrainFace = Enumerable.Range(0, scene.DrawingScene.ObjectCount)
            .First(index => scene.DrawingScene.ObjectLayer[index] == terrainLayer);
        RequireField(typeof(TimelineStrip), "_draggingPlayhead").SetValue(timeline, true);
        try
        {
            timeline.CurrentFrame = 4;
            Require(ReferenceEquals(stage.Scene, scene.DrawingScene) && stage.HeldBlockScrubFrame == 4
                && stage.HasSelectedShotFrame && !scene.DrawingScene.IsObjectActive(terrainFace, stage.Frame),
                "Selecting a camera in All must keep the terrain on its direct surface across a blank key.");
            timeline.CurrentFrame = 3;
            Require(stage.Frame == 3 && stage.HeldBlockScrubFrame == 0
                && scene.DrawingScene.IsObjectActive(terrainFace, stage.Frame),
                "Camera scrubbing backward must restore the populated terrain exposure.");
        }
        finally
        {
            var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(timeline, null)!;
            var left = (int)layout.GetType().GetProperty("TrackLeft")!.GetValue(layout)!;
            RequireMethod(typeof(TimelineStrip), "OnMouseUp", [typeof(MouseEventArgs)])
                .Invoke(timeline, [new MouseEventArgs(MouseButtons.Left, 1,
                    left + 2 * timeline.FrameWidth + timeline.FrameWidth / 2, 0, 0)]);
        }
        timeline.CurrentFrame = 0;
        Require(timeline.SelectSingleLayerTarget(grid.Layers[0]), "Could not return from the camera to the front terrain layer.");
        Console.WriteLine("minecraft_camera_in_all_scrub=direct_surface,blank,backward");
        VerifyOuterMinecraftLayerVisibility(timeline, stage, scene, grid);
        var outlines = new HashSet<PointF>();
        var corners = new PointF[4];
        var click = Point.Empty;
        foreach (var chunk in chunks)
        {
            var bounds = chunk.Bounds(grid);
            var x = bounds.X + bounds.Width * .5f;
            var y = bounds.Y + bounds.Height * .5f;
            click = Point.Round(stage.WorldToScreen(x, y));
            if (stage.UsesReferenceProjection
                && stage.TryProjectScenePosition(new System.Numerics.Vector3(x, y, 0), out var projected, out _))
                click = Point.Round(projected);
            down.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, click.X, click.Y, 0)]);
            Require(stage.TryGetBlockChunkOutline(corners) && !stage.BlockChunkEditing && outlines.Add(corners[0]),
                "Stage clicks should select four distinct chunk outlines.");
        }
        Require(timeline.SelectSingleLayerTarget(grid.Layers[48]), "Could not select the rear chunk layer.");
        Require(stage.GetBlockLayerHighlightRuns().Any(run => run.Contains(rear))
            && !stage.GetBlockLayerHighlightRuns().Any(run => run.Contains(front)),
            "Selecting another outer slab must replace the stage highlight.");
        click = Point.Round(stage.WorldToScreen(rear.X, rear.Y));
        if (stage.UsesReferenceProjection
            && stage.TryProjectScenePosition(new System.Numerics.Vector3(rear.X, rear.Y, 0), out var projectedRear, out _))
            click = Point.Round(projectedRear);
        doubleClick.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 2, click.X, click.Y, 0)]);
        Require(timeline.Context is SceneBlockChunkTimeline editor
            && editor.Chunk == (chunks[^1] with { Z = 3 })
            && timeline.VisibleTrackRowCount == 16 && stage.BlockChunkIsolationActive,
            "Stage double-click must enter the chunk and show only its depth tracks.");
        var back = (Button)RequireField(typeof(MainForm), "_symbolEditingReturnButton").GetValue(form)!;
        Require(back.Visible && back.Text == UiLocalization.T("Back to scene"),
            "The chunk editor must expose the ordinary symbol breadcrumb return button.");
        Require(stage.TryGetBlockChunkEditingMask(corners), "The active chunk must create an editing mask.");
        Require(timeline.BoundTimeline.FindTrack(timeline.ActiveTrackId ?? "")?.TargetId == SceneBlockChunkTimeline.TargetId(63)
            && stage.GetBlockLayerHighlightRuns().Count == 1 && stage.GetBlockLayerHighlightRuns()[0].Contains(rear),
            "Double-clicking a block must select and highlight its depth inside the opened chunk after reopening.");
        var inside = Point.Round(new PointF((corners[0].X + corners[2].X) / 2,
            (corners[0].Y + corners[2].Y) / 2));
        using (var pixels = new Bitmap(stage.Width, stage.Height))
        {
            using var graphics = Graphics.FromImage(pixels);
            var drawMask = RequireMethod(typeof(StageControl), "DrawBlockChunkEditingMask", [typeof(Graphics)]);
            foreach (var (percent, expectedAlpha) in new[] { (0, 0), (40, 102), (100, 255) })
            {
                stage.SymbolEditingVeilOpacityPercent = percent;
                graphics.Clear(Color.Black);
                drawMask.Invoke(stage, [graphics]);
                Require(stage.ClientRectangle.Contains(inside) && pixels.GetPixel(inside.X, inside.Y).R == 0
                    && pixels.GetPixel(1, 1).R == expectedAlpha,
                    $"The {percent}% editing veil must fade only the stage outside the chunk.");
            }
            graphics.Clear(Color.Black);
            var rearRun = stage.GetBlockLayerHighlightRuns()[0];
            Require(stage.TryProjectBlockBounds(rearRun, corners), "Could not project the selected cell.");
            var sample = Point.Round(new PointF((corners[0].X + corners[2].X) / 2, (corners[0].Y + corners[2].Y) / 2));
            RequireMethod(typeof(StageControl), "DrawBlockLayerHighlight", [typeof(Graphics)]).Invoke(stage, [graphics]);
            Require(stage.ClientRectangle.Contains(sample) && pixels.GetPixel(sample.X, sample.Y).ToArgb() != Color.Black.ToArgb()
                && pixels.GetPixel(1, 1).ToArgb() == Color.Black.ToArgb(), "The GDI overlay did not tint the selected cell.");
            VerifyMinecraftLayerHighlightDirect2D(stage, sample);
        }
        back.PerformClick();
        Require(ReferenceEquals(timeline.Context, scene) && !stage.TryGetBlockChunkEditingMask(corners) && !back.Visible
            && stage.GetBlockLayerHighlightRuns().Any(run => run.Contains(rear)),
            "Leaving the chunk must restore the outer scene timeline.");

        var activate = RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]);
        var up = RequireMethod(typeof(MainForm), "StageMouseUp", [typeof(object), typeof(MouseEventArgs)]);
        activate.Invoke(form, [ToolMode.ObjectSelect]);
        Require(timeline.SelectSingleLayerTarget(grid.Layers[0]), "Could not select the front layer for chunk dragging.");
        RequireMethod(typeof(MainForm), "ChangeBlockSceneEditingMode", [typeof(bool)]).Invoke(form, [true]);
        var drawing = scene.DrawingScene;
        var layer = Array.IndexOf(drawing.LayerIds, grid.Layers[0]);
        var expected = drawing.GetActiveObjectIndices(stage.Frame).ToArray().Where(index =>
            drawing.ObjectLayer[index] == layer && SceneBlockChunk.TryFromArtwork(grid, drawing, index, out var chunk)
            && chunk == chunks[0]).ToHashSet();
        Require(expected.Count > 1 && drawing.ObjectCount > expected.Count, "The drag fixture must contain independent chunks.");
        var before = Enumerable.Range(0, drawing.ObjectCount).Select(index => new PointF(drawing.X[index], drawing.Y[index])).ToArray();
        var seed = expected.First();
        var start = Point.Round(stage.WorldToScreen(drawing.X[seed], drawing.Y[seed]));
        var end = new Point(start.X + 25, start.Y + 11);
        var move = RequireMethod(typeof(MainForm), "StageMouseMove", [typeof(object), typeof(MouseEventArgs)]);
        down.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0)]);
        Require(stage.Capture && stage.SelectedObjects.ToHashSet().SetEquals(expected) && !stage.LayerContentHighlightVisible,
            "A chunk click must start the whole-chunk drag and hide the other layer outlines.");
        move.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0)]);
        up.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0)]);
        Require(drawing.ObjectCount == before.Length && Enumerable.Range(0, drawing.ObjectCount).All(index =>
            (new PointF(drawing.X[index], drawing.Y[index]) != before[index]) == expected.Contains(index)),
            "Direct arrow dragging must move every tile of the selected chunk only.");
        Require((bool)RequireMethod(typeof(MainForm), "UndoLastEditCore").Invoke(form, null)!
            && Enumerable.Range(0, drawing.ObjectCount).All(index => new PointF(drawing.X[index], drawing.Y[index]) == before[index]),
            "Undo must restore the entire moved chunk.");
        Console.WriteLine("minecraft_chunk_arrow_drag=single_chunk,undo");
        RequireMethod(typeof(MainForm), "ChangeBlockSceneEditingMode", [typeof(bool)]).Invoke(form, [false]);
        Require(timeline.SelectSingleLayerTarget(grid.Layers[48]), "Restore the rear chunk track after undo.");

        const int heldFrame = 119;
        const int blankFrame = heldFrame + 1;
        var rearLayer = Array.IndexOf(drawing.LayerIds, grid.Layers[48]);
        var rearTrack = drawing.Timeline.FindTrackByTargetId(grid.Layers[48])!;
        drawing.Timeline.SetTrackDuration(rearTrack.Id, blankFrame + 1);
        Require(drawing.InsertTimelineBlankKeyframe(rearLayer, blankFrame), "Could not add the rear slab's blank Cel.");
        timeline.CurrentFrame = heldFrame;
        doubleClick.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 2, click.X, click.Y, 0)]);
        Require(timeline.Context is SceneBlockChunkTimeline && timeline.CurrentFrame == heldFrame && stage.Frame == heldFrame,
            "Opening a chunk must preserve the held frame.");
        var editCell = new SceneBlockGrid.Cell(21, 26, 63);
        var nextCell = editCell with { X = editCell.X + 1 };
        var material = grid.Get(new(20, 26, 63));
        MouseEventArgs PointerAt(SceneBlockGrid.Cell cell)
        {
            var center = grid.Center(cell);
            var target = Point.Round(stage.WorldToScreen(center.X, center.Y));
            if (stage.RendersReferenceProjection
                && stage.TryProjectScenePosition(new System.Numerics.Vector3(center.X, center.Y, 0), out var projectedTarget, out _))
                target = Point.Round(projectedTarget);
            return new MouseEventArgs(MouseButtons.Left, 1, target.X, target.Y, 0);
        }
        var diamond = MinecraftCatalogTexture.All.Single(entry => entry.Name == "minecraft:diamond_block");
        var paletteCount = grid.Palette.Count;
        var assetCount = project.ImageAssets.Count;
        var originalMaterial = grid.Get(editCell);
        form.MinecraftBlockMaterial = diamond.Index;
        activate.Invoke(form, [ToolMode.BlockPaint]);
        Require(grid.Palette.Count == paletteCount && project.ImageAssets.Count == assetCount,
            "Choosing a catalog texture must not import it.");
        down.Invoke(form, [stage, PointerAt(editCell)]);
        Require(project.ImageAssets.Count == assetCount, "A brush preview must not import a texture.");
        up.Invoke(form, [stage, PointerAt(editCell)]);
        Require(grid.Palette.Count == paletteCount + 1 && project.ImageAssets.Count == assetCount + 1
            && grid.Get(editCell) == paletteCount && grid.Palette[paletteCount].Name == diamond.Name,
            "The first placement must register the chosen texture and place its real grid index.");
        var importedId = grid.Palette[paletteCount].AssetId;
        down.Invoke(form, [stage, PointerAt(nextCell)]);
        up.Invoke(form, [stage, PointerAt(nextCell)]);
        Require(grid.Get(nextCell) == paletteCount && project.ImageAssets.Count == assetCount + 1
            && grid.Palette.Count == paletteCount + 1, "Repeated placement must reuse the imported material.");
        var undoCatalog = RequireMethod(typeof(MainForm), "UndoLastEditCore");
        Require((bool)undoCatalog.Invoke(form, null)! && (bool)undoCatalog.Invoke(form, null)!
            && grid.Get(editCell) == originalMaterial && grid.Palette.Count == paletteCount
            && project.ImageAssets.Count == assetCount, "Undo must remove the first placement and its new asset together.");
        Require((bool)RequireMethod(typeof(MainForm), "RedoLastEdit").Invoke(form, null)!
            && grid.Get(editCell) == paletteCount && grid.Palette[paletteCount].AssetId == importedId,
            "Redo must restore the original texture ID.");
        var savedCatalog = ProjectVaultStore.Save(project, Path.Combine(directory, "Catalog", "Catalog.v2dProject"));
        var loadedCatalog = ProjectVaultStore.Load(savedCatalog);
        var loadedGrid = loadedCatalog.Scenes.Single(item => item.Id == scene.Id).BlockGrid!;
        Require(loadedGrid.Palette[loadedGrid.Get(editCell)].AssetId == importedId
            && loadedCatalog.FindImageAsset(importedId) is { } savedTexture && File.Exists(savedTexture.SourcePath),
            "Reopening must resolve the placed catalog block from the managed image asset.");
        Require((bool)undoCatalog.Invoke(form, null)!, "Restore the original chunk after testing catalog placement.");
        form.MinecraftBlockMaterial = material;
        activate.Invoke(form, [ToolMode.BlockPaint]);
        down.Invoke(form, [stage, PointerAt(editCell)]);
        move.Invoke(form, [stage, PointerAt(nextCell)]);
        up.Invoke(form, [stage, PointerAt(nextCell)]);
        Require(grid.Get(editCell) == material && grid.Get(nextCell) == material,
            "Dragging the block brush at frame 119 must paint both cells in the shared grid.");
        Require(drawing.GetActiveObjectIndices(heldFrame).ToArray().Any(index => drawing.ObjectKeyframeFrame[index] == 0
            && drawing.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey == grid.Encode(nextCell)),
            "A block placed at frame 119 must be visible there through the frame 0 exposure.");
        activate.Invoke(form, [ToolMode.BlockErase]);
        down.Invoke(form, [stage, PointerAt(editCell)]);
        up.Invoke(form, [stage, PointerAt(editCell)]);
        Require(grid.Get(editCell) == -1 && grid.Get(new(20, 26, 63)) == material,
            "Erasing at frame 119 must remove the selected cell and preserve the neighbouring block.");
        timeline.CurrentFrame = blankFrame;
        Require(stage.Frame == blankFrame, "The chunk timeline must reach the blank frame.");
        down.Invoke(form, [stage, PointerAt(nextCell)]);
        up.Invoke(form, [stage, PointerAt(nextCell)]);
        Require(grid.Get(nextCell) == material, "Erasing on a blank exposure must leave the shared block grid intact.");
        Console.WriteLine("minecraft_chunk_brush_frame_119=paint_drag,visible,erase,blank_guard");

        timeline.CurrentFrame = heldFrame;
        timeline.AutoKeyframeEnabled = true;
        down.Invoke(form, [stage, PointerAt(nextCell)]);
        up.Invoke(form, [stage, PointerAt(nextCell)]);
        timeline.AutoKeyframeEnabled = originalAutoKey;
        var layerId = grid.Layers[48];
        Require(drawing.Timeline.FindTrackByTargetId(layerId)?.KeyframeAt(heldFrame)?.BlockCel is not null,
            "Auto Key must create a block keyframe on the selected terrain layer.");
        Require(grid.Get(nextCell) == material && grid.GridAtFrame(scene.Timeline, heldFrame - 1).Get(nextCell) == material
            && grid.GridAtFrame(scene.Timeline, heldFrame).Get(nextCell) == -1,
            "The new block keyframe must erase the cell at frame 119 only within its own exposure.");
        Require(HasFace(heldFrame - 1) && !HasFace(heldFrame), "The stage artwork must follow the block keyframes.");
        // The highlight normally waits before fading back in after a brush stroke.
        RequireField(typeof(StageControl), "_blockBrushHoldUntil").SetValue(stage, 0L);
        var erasedCenter = grid.ArtworkCenter(nextCell);
        Require(stage.GetBlockLayerHighlightRuns().Any(run => run.Contains(grid.ArtworkCenter(new(20, 26, 63))))
            && !stage.GetBlockLayerHighlightRuns().Any(run => run.Contains(erasedCenter)),
            "The selected depth must highlight its remaining blocks without tinting cells erased in the keyed frame.");
        timeline.CurrentFrame = heldFrame - 1;
        Require(stage.GetBlockLayerHighlightRuns().Any(run => run.Contains(erasedCenter)),
            "Scrubbing back must highlight the cell in the earlier block exposure.");
        timeline.CurrentFrame = heldFrame;
        Require((bool)RequireMethod(typeof(MainForm), "UndoLastEditCore").Invoke(form, null)! && HasFace(heldFrame),
            "Undo must restore both the block keyframe and its projected artwork.");
        Require((bool)RequireMethod(typeof(MainForm), "RedoLastEdit").Invoke(form, null)! && !HasFace(heldFrame),
            "Redo must restore the keyed block edit.");
        var packagePath = Path.Combine(directory, "BlockKeyframes.v2d");
        ProjectPackageStore.SavePackage(project, packagePath);
        var restored = ProjectPackageStore.OpenPackage(packagePath).Project.Scenes.Single(item => item.Id == scene.Id);
        Require(restored.BlockGrid!.GridAtFrame(restored.Timeline, heldFrame - 1).Get(nextCell) == material
            && restored.BlockGrid.GridAtFrame(restored.Timeline, heldFrame).Get(nextCell) == -1,
            "Saving and reopening the project must preserve both block exposures.");
        Require(restored.DrawingScene.CopyTimelineFrameFrom(restored.DrawingScene, rearLayer, heldFrame, rearLayer, blankFrame)
            && restored.Timeline.FindTrackByTargetId(layerId)?.KeyframeAt(blankFrame)?.BlockCel is not null
            && restored.BlockGrid.GridAtFrame(restored.Timeline, blankFrame).Get(nextCell) == -1,
            "Copying a key within the terrain layer must copy its grid state.");
        var restoredDrawing = restored.DrawingScene;
        var copiedFaces = Enumerable.Range(0, restoredDrawing.ObjectCount).Where(index =>
            restoredDrawing.ObjectLayer[index] == rearLayer && restoredDrawing.ObjectKeyframeFrame[index] == blankFrame
            && restoredDrawing.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey is >= 0).ToArray();
        var reserved = (long)grid.Columns * grid.Rows * grid.SectionDepth;
        Require(copiedFaces.Length > 0 && copiedFaces.All(index =>
            restoredDrawing.TryGetBitmapObjectData(index, out var bitmap)
            && restoredDrawing.ObjectOrder[index] == reserved - bitmap.BlockGridKey),
            "Copying a block key must preserve depth order so deeper solid faces cannot cover foreground plants.");
        Console.WriteLine("minecraft_chunk_brush_auto_key=isolated,undo,redo,save_open,copy");

        bool HasFace(int frame) => drawing.GetActiveObjectIndices(frame).ToArray().Any(index =>
            drawing.TryGetBitmapObjectData(index, out var data) && data.BlockGridKey == grid.Encode(nextCell));
    }

    private static void VerifyOuterMinecraftLayerScrub(TimelineStrip timeline, StageControl stage, VectorScene drawing,
        string layerId)
    {
        const int blankFrame = 4;
        var layer = Array.IndexOf(drawing.LayerIds, layerId);
        var block = Enumerable.Range(0, drawing.ObjectCount).First(index => drawing.ObjectLayer[index] == layer);
        foreach (var track in drawing.Timeline.Tracks.ToArray())
            if (track.Duration <= blankFrame + 1) drawing.Timeline.SetTrackDuration(track.Id, blankFrame + 2);
        Require(drawing.InsertTimelineBlankKeyframe(layer, blankFrame), "Could not add the scrub fixture's blank Cel.");
        timeline.BoundTimeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        Require(timeline.SelectSingleLayerTarget(layerId), "Could not select the terrain layer in All.");
        timeline.CurrentFrame = 0;
        RequireField(typeof(TimelineStrip), "_draggingPlayhead").SetValue(timeline, true);
        try
        {
            timeline.CurrentFrame = 2;
            Require(ReferenceEquals(stage.Scene, drawing) && stage.Frame == 2 && drawing.EditFrame == 2
                && stage.HeldBlockScrubFrame == 0 && drawing.IsObjectActive(block, stage.Frame),
                $"Scrubbing a selected terrain layer did not reuse its populated exposure. "
                + $"Frame={stage.Frame}, edit frame={drawing.EditFrame}, held={stage.HeldBlockScrubFrame}, "
                + $"direct={stage.CanPlayBlockSceneDirectly}, active={drawing.IsObjectActive(block, stage.Frame)}.");
            timeline.CurrentFrame = blankFrame;
            Require(ReferenceEquals(stage.Scene, drawing) && stage.Frame == blankFrame
                && drawing.EditFrame == blankFrame && stage.HeldBlockScrubFrame == blankFrame
                && !drawing.IsObjectActive(block, stage.Frame), "Scrubbing kept the old exposure at a blank keyframe.");
            timeline.CurrentFrame = blankFrame + 1;
            Require(stage.HeldBlockScrubFrame == blankFrame && !drawing.IsObjectActive(block, stage.Frame),
                "Scrubbing did not reuse the new blank exposure.");
            timeline.CurrentFrame = 0;
            Require(stage.HeldBlockScrubFrame == 0 && drawing.IsObjectActive(block, stage.Frame),
                "Crossing back into the populated key must immediately update the direct Stage surface.");
            timeline.CurrentFrame = 2;
            Require(stage.HeldBlockScrubFrame == 0 && drawing.IsObjectActive(block, stage.Frame),
                "Scrubbing backward did not restore the populated exposure.");
        }
        finally
        {
            var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(timeline, null)!;
            var ruler = (Rectangle)layout.GetType().GetProperty("RulerBounds")!.GetValue(layout)!;
            var left = (int)layout.GetType().GetProperty("TrackLeft")!.GetValue(layout)!;
            var first = (int)RequireField(typeof(TimelineStrip), "_firstVisibleFrame").GetValue(timeline)!;
            var x = left + (timeline.CurrentFrame - first) * timeline.FrameWidth + timeline.FrameWidth / 2;
            RequireMethod(typeof(TimelineStrip), "OnMouseUp", [typeof(MouseEventArgs)])
                .Invoke(timeline, [new MouseEventArgs(MouseButtons.Left, 1, x, ruler.Bottom - 3, 0)]);
        }
        Require(!timeline.IsScrubbingPlayhead && stage.HeldBlockScrubFrame is null && stage.Frame == 2,
            "Releasing the playhead did not clear the held exposure while keeping the final frame.");
        timeline.CurrentFrame = 0;
        Console.WriteLine("minecraft_outer_layer_scrub=held,blank,backward,release");
    }

    private static void VerifyOuterMinecraftLayerVisibility(TimelineStrip timeline, StageControl stage, SceneDefinition scene,
        SceneBlockGrid grid)
    {
        var frontId = grid.Layers[0];
        var rearId = grid.Layers[48];
        var trackIndex = Array.FindIndex(scene.Timeline.Tracks.ToArray(), track => track.TargetId == frontId);
        var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(timeline, null)!;
        var rowTop = (int)layout.GetType().GetProperty("RowTop")!.GetValue(layout)!;
        var position = (int)RequireMethod(typeof(TimelineStrip), "VisibleTrackPosition", [typeof(int)])
            .Invoke(timeline, [trackIndex])!;
        var scroll = (int)RequireField(typeof(TimelineStrip), "_firstVisibleTrack").GetValue(timeline)!;
        var gutterRight = (int)RequireMethod(typeof(TimelineStrip), "LayerGutterRight").Invoke(timeline, [layout])!;
        var visibilityLeft = (int)RequireMethod(typeof(TimelineStrip), "LayerControlsLeft").Invoke(timeline, [gutterRight])!;
        var click = new MouseEventArgs(MouseButtons.Left, 1, visibilityLeft + 1,
            rowTop + (position - scroll) * timeline.FrameHeight + timeline.FrameHeight / 2, 0);
        var onMouseDown = RequireMethod(typeof(TimelineStrip), "OnMouseDown", [typeof(MouseEventArgs)]);

        Require(ReferenceEquals(stage.Scene, scene.DrawingScene) && StageHasLayer(frontId) && StageHasLayer(rearId),
            "Warm the direct Stage's same-frame object cache with both MC slabs visible.");
        onMouseDown.Invoke(timeline, [click]);
        Require(!scene.IsLayerVisible(frontId) && !StageHasLayer(frontId) && StageHasLayer(rearId)
            && stage.GetBlockLayerHighlightRuns().Count == 0,
            "Hiding the MC slab must remove only that slab and its highlight at the current frame.");
        onMouseDown.Invoke(timeline, [click]);
        Require(scene.IsLayerVisible(frontId) && StageHasLayer(frontId) && StageHasLayer(rearId)
            && stage.GetBlockLayerHighlightRuns().Count > 0,
            "Showing the MC slab must restore its objects and highlight without changing frames.");
        Console.WriteLine("minecraft_outer_layer_visibility=hide,show,same_frame,highlight");

        bool StageHasLayer(string layerId)
        {
            var drawing = stage.Scene;
            var layer = Array.IndexOf(drawing.LayerIds, layerId);
            foreach (var index in drawing.GetActiveObjectIndices(stage.Frame))
                if (drawing.ObjectLayer[index] == layer) return true;
            return false;
        }
    }

    private static void VerifyMinecraftLayerHighlightDirect2D(StageControl stage, Point sample)
    {
        using var bitmap = new Bitmap(stage.Width, stage.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var dc = graphics.GetHdc();
            try
            {
                using var renderer = new Direct2DStageRenderer();
                var factory = D2D1.D2D1CreateFactory<ID2D1Factory1>(FactoryType.SingleThreaded, DebugLevel.None);
                RequireField(typeof(Direct2DStageRenderer), "_factory").SetValue(renderer, factory);
                var target = factory.CreateDCRenderTarget(new RenderTargetProperties(RenderTargetType.Default,
                    new(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                    96, 96, RenderTargetUsage.None, FeatureLevel.Default));
                RequireField(typeof(Direct2DStageRenderer), "_target").SetValue(renderer, target);
                target.BindDC(dc, new Vortice.RawRect(0, 0, stage.Width, stage.Height));
                target.BeginDraw();
                var black = new Vortice.Mathematics.Color(0f, 0f, 0f, 1f);
                target.Clear(in black);
                RequireMethod(typeof(Direct2DStageRenderer), "DrawBlockLayerHighlight", [typeof(StageControl)])
                    .Invoke(renderer, [stage]);
                target.EndDraw().CheckError();
            }
            finally { graphics.ReleaseHdc(dc); }
        }
        Require(bitmap.GetPixel(sample.X, sample.Y).ToArgb() != Color.Black.ToArgb()
            && bitmap.GetPixel(1, 1).ToArgb() == Color.Black.ToArgb(),
            "Direct2D must tint the selected cell and leave unrelated pixels unchanged.");
        Console.WriteLine("minecraft_layer_highlight_pixels=gdi,direct2d_dc");
    }

    private static void VerifyNightVision()
    {
        var normal = new SceneBlockLightVolume(5, 5, 3, SceneBlockLightQuality.HighDetailed);
        var night = new SceneBlockLightVolume(5, 5, 3, SceneBlockLightQuality.HighDetailed, nightVision: true);
        var face = new SceneBlockGrid.Cell(2, 4, 2);
        var light = face with { Depth = 1 };
        foreach (var volume in new[] { normal, night })
        {
            for (var x = 0; x < 5; x++)
                for (var z = 0; z < 3; z++) volume.Set(new(x, 0, z), true, 0, 0, 0);
            volume.Set(face, true, 0, 0, 0);
            volume.Build();
        }
        Require(night.Shade(face).Shadows < normal.Shade(face).Shadows, "Night vision did not brighten a dark face.");
        foreach (var volume in new[] { normal, night }) volume.Relight(light, false, 0, 0, 13);
        Require(night.Sky(light) == normal.Sky(light) && night.Block(light) == normal.Block(light)
            && night.Shade(face).Warmth != 0 && night.Shade(face).Warmth == normal.Shade(face).Warmth,
            "Night vision must not change actual skylight or emissive propagation.");
    }

    private static void VerifyMinecraftFrontPaintOrder(SceneDefinition scene, MinecraftSectionImport.Plan plan)
    {
        var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing block grid.");
        var drawing = scene.DrawingScene;
        var order = new SceneRenderOrderBuffer();
        var width = grid.Columns * grid.CellSize;
        var height = grid.Rows * grid.CellSize;
        order.Collect(drawing, new(-width / 2, -height / 2, width, height), 0);
        var cells = new List<SceneBlockGrid.Cell>();
        order.Draw(drawing, int.MaxValue, index =>
        {
            if (drawing.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey is >= 0)
            {
                var cell = grid.Decode(bitmap.BlockGridKey.Value);
                Require(drawing.LayerIds[drawing.ObjectLayer[index]] == grid.Layers[cell.Depth],
                    "A projected block was added to a different layer than its grid depth.");
                cells.Add(cell);
            }
        }, _ => { });
        var nearest = cells.GroupBy(cell => (cell.X, cell.Y)).ToDictionary(group => group.Key, group => group.Last().Depth);
        var expected = plan.Tiles.GroupBy(tile => (tile.X, tile.Y))
            .ToDictionary(group => group.Key, group => group.Min(tile => tile.Depth));
        var mismatch = expected.Where(pair => !nearest.TryGetValue(pair.Key, out var hit) || hit != pair.Value).Take(1).ToArray();
        Require(nearest.Count == expected.Count && mismatch.Length == 0,
            $"Grouped front painting: expected {expected.Count} cells, drawn {nearest.Count}; first mismatch: {string.Join(", ", mismatch.Select(pair => $"{pair.Key}: expected {pair.Value}, drew {nearest.GetValueOrDefault(pair.Key, -1)}"))}.");
    }

    private static void VerifyImportedMinecraftSection(string path)
    {
        var textures = MinecraftSectionImport.DefaultTextureDirectory(AppContext.BaseDirectory);
        const SceneBlockLightQuality quality = SceneBlockLightQuality.HighDetailed;
        var flat = MinecraftSectionImport.Prepare(path, textures, "", 16, true, default, quality: quality);
        var plan = MinecraftSectionImport.Prepare(path, textures, "", 16, true, default, editable: true,
            quality: quality, nightVision: true);
        Require(plan.MissingCount == 0, "The reported section is missing textures: " + string.Join(", ", plan.Missing));
        Require(flat.Tiles.Select(tile => tile.Cell).SequenceEqual(plan.Tiles.Select(tile => tile.Cell)),
            "Grouping must preserve the nearest visible cells from the original import.");
        var brighter = plan.Tiles.Zip(flat.Tiles).Count(pair => pair.First.ShadowCorners < pair.Second.ShadowCorners);
        Require(plan.Tiles.Zip(flat.Tiles).All(pair => Enumerable.Range(0, 4).All(corner =>
                (pair.First.ShadowCorners >> (corner * 8) & 255) <= (pair.Second.ShadowCorners >> (corner * 8) & 255))),
            "Night vision darkened a reported section face.");
        var project = new VectorProject();
        var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
        VerifyMinecraftFrontPaintOrder(scene, plan);
        if (Environment.GetEnvironmentVariable("VECTOR_MC_VERIFY_IMAGE") is { Length: > 0 } imagePath)
            RunExplicitGpuRegression(() => VerifyMinecraftSectionPixels(project, scene, imagePath));
        Console.WriteLine($"minecraft_reported_section={plan.Name},blocks:{plan.SourceCount},visible:{plan.Tiles.Length},night_vision_brighter:{brighter},outer_layers:{scene.Layers.Count},front_order:ok");
    }

    private static void VerifyMinecraftSectionPixels(VectorProject project, SceneDefinition scene, string imagePath)
    {
        using var host = new Form { ClientSize = new Size(960, 640), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var stage = new StageControl(scene.DrawingScene)
        {
            Dock = DockStyle.Fill,
            BitmapImageResolver = id => project.FindImageAsset(id) is { } asset
                ? BitmapImageRasterizer.Decode(asset.SourcePath, asset.ImportSettings) : null,
            BitmapImageKeyResolver = id => project.FindImageAsset(id) is { } asset
                && BitmapImageRasterizer.TryGetSourceKey(new FileInfo(asset.SourcePath), asset.ImportSettings, out var key) ? key : null,
            BitmapImageSamplingProvider = _ => BitmapSampling.Point
        };
        host.Controls.Add(stage);
        host.Show();
        Application.DoEvents();
        stage.Fit();
        PaintStage(stage);
        PaintStage(stage);
        Require(stage.LastFrameUsedDirect2D, "Reported Minecraft section did not use Direct2D.");
        var pixels = CaptureStageGpuPixels(stage);
        using var gpu = new Bitmap(stage.Width, stage.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var data = gpu.LockBits(stage.ClientRectangle, System.Drawing.Imaging.ImageLockMode.WriteOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            for (var row = 0; row < stage.Height; row++)
                System.Runtime.InteropServices.Marshal.Copy(pixels, row * stage.Width * 4,
                    IntPtr.Add(data.Scan0, row * data.Stride), stage.Width * 4);
        }
        finally { gpu.UnlockBits(data); }
        gpu.Save(imagePath, System.Drawing.Imaging.ImageFormat.Png);
        using var gdi = new Bitmap(stage.Width, stage.Height);
        using (var graphics = Graphics.FromImage(gdi))
            RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
        gdi.Save(Path.ChangeExtension(imagePath, "gdi.png"), System.Drawing.Imaging.ImageFormat.Png);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        Console.WriteLine($"minecraft_section_pixels=real_hwnd,direct2d,gdi,batched:{renderer.DrewBlockTilesThisFrame},image:{imagePath}");
    }

    private static void VerifyBiomeTintImport()
    {
        var original = new BitmapImageRaster(new BitmapImageRasterKey("biome-tint-regression", 16, 16));
        for (var i = 0; i < original.Pixels.Length; i += 4)
        {
            original.Pixels[i] = 20;
            original.Pixels[i + 1] = 90;
            original.Pixels[i + 2] = 54;
            original.Pixels[i + 3] = 128;
        }
        var tintData = new BitmapObjectData { BiomeTintArgb = unchecked((int)0xff91bd59), BiomeTintGrassSide = true };
        var tintedKey = BitmapImageRasterizer.ObjectAppearanceKey(original.Key, tintData);
        var tinted = BitmapImageRasterizer.ApplyObjectAppearance(original, tintedKey);
        var otherKey = tintedKey with { BiomeTintArgb = unchecked((int)0xff6a7039) };
        var other = BitmapImageRasterizer.ApplyObjectAppearance(original, otherKey);
        const int dirt = 16 * 4 * 6;
        Require(tinted.Pixels[3] == 128 && tinted.Pixels[1] > tinted.Pixels[2]
            && !tinted.Pixels.AsSpan(0, 4).SequenceEqual(other.Pixels.AsSpan(0, 4))
            && tinted.Pixels.AsSpan(dirt, 4).SequenceEqual(original.Pixels.AsSpan(dirt, 4))
            && tinted.Key != other.Key && ReferenceEquals(tinted, BitmapImageRasterizer.ApplyObjectAppearance(original, tintedKey)),
            "Biome tint did not preserve alpha/dirt or isolate the two color variants.");

        var temporary = Directory.CreateTempSubdirectory("v2d-mc-biome-");
        try
        {
            var source = Path.Combine(temporary.FullName, "section.json");
            File.WriteAllText(source, System.Text.Json.JsonSerializer.Serialize(new
            {
                bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 11, maxY = 0, maxZ = 0 },
                front = "maxZ",
                blocks = new object[]
                {
                    new { x = 0, y = 0, z = 0, id = "minecraft:grass_block", biome = "minecraft:plains" },
                    new { x = 1, y = 0, z = 0, id = "minecraft:grass_block", biome = "swamp" },
                    new { x = 2, y = 0, z = 0, id = "minecraft:grass_block" },
                    new { x = 3, y = 0, z = 0, id = "minecraft:oak_leaves", biome = "minecraft:jungle" },
                    new { x = 4, y = 0, z = 0, id = "minecraft:grass_block_top", biome = "plains" },
                    new { x = 5, y = 0, z = 0, id = "minecraft:grass_block", biome = "plains", props = new { snowy = "true" } },
                    new { x = 6, y = 0, z = 0, id = "minecraft:cherry_leaves", biome = "jungle" },
                    new { x = 7, y = 0, z = 0, id = "minecraft:leaf_litter", biome = "minecraft:forest" },
                    new { x = 8, y = 0, z = 0, id = "minecraft:leaf_litter", biome = "pale_garden" },
                    new { x = 9, y = 0, z = 0, id = "minecraft:leaf_litter" },
                    new { x = 10, y = 0, z = 0, id = "minecraft:wildflowers", biome = "swamp" },
                    new { x = 11, y = 0, z = 0, id = "minecraft:leaf_litter", biome = "example:custom_biome" }
                }
            }));
            var names = new[] { "grass_block_side", "grass_block_top", "grass_block_snow", "oak_leaves", "cherry_leaves", "leaf_litter", "wildflowers" };
            for (var i = 0; i < names.Length; i++)
            {
                using var image = new Bitmap(16, 16);
                image.SetPixel(0, 0, Color.FromArgb(i, 0, 0));
                image.Save(Path.Combine(temporary.FullName, names[i] + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            var plan = MinecraftSectionImport.Prepare(source, temporary.FullName, "", 16, false, default, editable: true);
            var tiles = plan.Tiles.OrderBy(tile => tile.X).ToArray();
            const int plainsGrass = unchecked((int)0xff91bd59), swampGrass = unchecked((int)0xff6a7039),
                jungleFoliage = unchecked((int)0xff30bb0b);
            Require(plan.MissingCount == 0 && plan.Textures.Count == names.Length
                && Path.GetFileName(plan.Textures[tiles[0].TextureKey].Path) == "grass_block_side.png"
                && Path.GetFileName(plan.Textures[tiles[5].TextureKey].Path) == "grass_block_snow.png"
                && tiles[0] is { BiomeTintArgb: plainsGrass, BiomeTintGrassSide: true }
                && tiles[1] is { BiomeTintArgb: swampGrass, BiomeTintGrassSide: true }
                && tiles[2] is { BiomeTintArgb: null, BiomeTintGrassSide: false }
                && tiles[3] is { BiomeTintArgb: jungleFoliage, BiomeTintGrassSide: false }
                && tiles[4] is { BiomeTintArgb: plainsGrass, BiomeTintGrassSide: false }
                && tiles[5] is { TextureSuffix: "_snow", BiomeTintArgb: null }
                && tiles[6].BiomeTintArgb is null,
                "Biome tint did not distinguish grass sides, tops, snowy grass, foliage and untinted faces.");
            const int forestLitter = unchecked((int)0xffa36d46), paleLitter = unchecked((int)0xffa0a69c),
                plainsLitter = unchecked((int)0xffa37546);
            Require(tiles[7] is { BiomeTintArgb: forestLitter, Occludes: false }
                && tiles[8] is { BiomeTintArgb: paleLitter, Occludes: false }
                && tiles[9].BiomeTintArgb == plainsLitter && tiles[11].BiomeTintArgb == plainsLitter
                && tiles[10] is { BiomeTintArgb: null, Occludes: false },
                "Ground cover did not preserve the biome colormap, biome override, plains fallback and untinted wildflowers.");

            var project = new VectorProject();
            var (scene, assets) = MinecraftSectionImport.CreateScene(project, plan);
            var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing biome test block grid.");
            var plains = grid.Get(tiles[0].Cell);
            var swamp = grid.Get(tiles[1].Cell);
            var grassBitmap = ReadFace(scene, grid, tiles[0].Cell);
            Require(assets.Length == plan.Textures.Count && plains != swamp
                && grid.Palette[plains].AssetId == grid.Palette[swamp].AssetId
                && grid.Palette[plains].BiomeTintArgb == grassBitmap.BiomeTintArgb
                && grassBitmap.BiomeTintGrassSide,
                "Grass biomes did not share their original asset or preserve tint in the grid and bitmap.");

            Require(MinecraftBlockEditing.Apply(project, scene, tiles[0].Cell, swamp),
                "Could not substitute a same-texture material with a different biome tint.");
            var changed = ReadFace(scene, grid, tiles[0].Cell);
            Require(changed.ImageAssetId == grassBitmap.ImageAssetId && changed.BiomeTintArgb == tiles[1].BiomeTintArgb
                && changed.BiomeTintGrassSide, "A tint-only block substitution did not update its bitmap.");

            var manifest = ProjectVaultStore.Save(project, Path.Combine(temporary.FullName, "Fixture", "Fixture.v2dProject"));
            var reopened = ProjectVaultStore.Load(manifest);
            var restored = reopened.Scenes.Single(item => item.Id == scene.Id);
            var restoredGrid = restored.BlockGrid ?? throw new InvalidOperationException("Missing reopened biome test block grid.");
            var restoredBitmap = ReadFace(restored, restoredGrid, tiles[0].Cell);
            var restoredMaterial = restoredGrid.Palette[restoredGrid.Get(tiles[0].Cell)];
            Require(restoredMaterial.BiomeTintArgb == changed.BiomeTintArgb && restoredMaterial.BiomeTintGrassSide
                && restoredBitmap.BiomeTintArgb == changed.BiomeTintArgb && restoredBitmap.BiomeTintGrassSide,
                "Reopening did not preserve the side tint in both the grid and bitmap.");

            var forestCell = tiles[7].Cell;
            var paleCell = tiles[8].Cell;
            var wildflowerCell = tiles[10].Cell;
            var forestMaterial = restoredGrid.Get(forestCell);
            var paleMaterial = restoredGrid.Get(paleCell);
            var forestBitmap = ReadFace(restored, restoredGrid, forestCell);
            var paleBitmap = ReadFace(restored, restoredGrid, paleCell);
            var wildflowerBitmap = ReadFace(restored, restoredGrid, wildflowerCell);
            var stripSize = SceneBlockGrid.FaceSize(restoredGrid.CellSize, true);
            Require(forestMaterial != paleMaterial && forestBitmap.ImageAssetId == paleBitmap.ImageAssetId
                && restoredGrid.Palette[forestMaterial].BiomeTintArgb == forestLitter
                && restoredGrid.Palette[paleMaterial].BiomeTintArgb == paleLitter
                && forestBitmap.BiomeTintArgb == forestLitter && paleBitmap.BiomeTintArgb == paleLitter
                && forestBitmap.PlacedSize == stripSize && paleBitmap.PlacedSize == stripSize
                && wildflowerBitmap.PlacedSize == stripSize && wildflowerBitmap.BiomeTintArgb is null,
                "Reopening did not preserve the thin ground cover and its shared textures and colors.");
            Require(MinecraftBlockEditing.Apply(reopened, restored, wildflowerCell, -1) && restoredGrid.Get(wildflowerCell) == -1
                && restoredGrid.Get(paleCell) == paleMaterial,
                "Erasing thin wildflowers did not remove only their original grid cell.");

            File.Delete(Path.Combine(temporary.FullName, "leaf_litter.png"));
            var missing = MinecraftSectionImport.Prepare(source, temporary.FullName, "", 16, false, default, editable: true);
            Require(missing.MissingCount == 1 && missing.GridTiles!.Where(tile => tile.Id == "minecraft:leaf_litter")
                .All(tile => tile.BiomeTintArgb is null), "The missing leaf-litter texture received a biome tint.");
        }
        finally { DeleteTemporaryDirectory(temporary.FullName); }

        static BitmapObjectData ReadFace(SceneDefinition scene, SceneBlockGrid grid, SceneBlockGrid.Cell cell)
        {
            for (var i = 0; i < scene.DrawingScene.ObjectCount; i++)
                if (scene.DrawingScene.TryGetBitmapObjectData(i, out var bitmap) && bitmap.BlockGridKey == grid.Encode(cell))
                    return bitmap;
            throw new InvalidOperationException("Missing biome test bitmap.");
        }
    }

    private static void VerifyLightingQuality()
    {
        var low = Build(SceneBlockLightQuality.Low);
        var medium = Build(SceneBlockLightQuality.Medium);
        var high = Build(SceneBlockLightQuality.High);
        var detailed = Build(SceneBlockLightQuality.HighDetailed);
        var buried = new SceneBlockGrid.Cell(3, 5, 0);
        var edge = new SceneBlockGrid.Cell(3, 2, 0);
        Require((low.Shade(buried).Shadows & 255) == 219
            && low.Shade(buried).Shadows > medium.Shade(buried).Shadows
            && medium.Shade(buried).Shadows > high.Shade(buried).Shadows,
            "Lighting grades did not preserve low or progressively reveal the shaded cut texture.");
        Require(high.Shade(edge).Shadows < high.Shade(buried).Shadows,
            "The cut-face fill removed the terrain edge gradient.");
        var leftFace = high.Shade(edge).Shadows;
        var rightFace = high.Shade(edge with { X = edge.X + 1 }).Shadows;
        Require((leftFace >> 8 & 255) == (rightFace & 255) && (leftFace >> 24) == (rightFace >> 16 & 255),
            "Adjacent cut faces showed a discontinuity at their shared edge.");
        Require(high.Sky(buried with { Depth = 1 }) == 0 && high.Block(buried with { Depth = 1 }) == 0,
            "Display fill propagated into the unlit cave.");
        Require(detailed.Shade(buried) == high.Shade(buried), "Detailed shading changed the cut-face fill.");

        var cave = new SceneBlockLightVolume(8, 8, 4, SceneBlockLightQuality.HighDetailed);
        for (var z = 0; z < 4; z++)
            for (var x = 0; x < 8; x++)
                cave.Set(new(x, 0, z), true, 0, 0, 0);
        var recess = new SceneBlockGrid.Cell(4, 5, 3);
        var ledge = new SceneBlockGrid.Cell(2, 3, 1);
        cave.Set(recess, true, 0, 0, 0);
        cave.Build();
        var clear = cave.Shade(recess);
        cave.Relight(ledge, true, 0, 0, 0);
        var shadow = cave.Shade(recess);
        Require(cave.Sky(recess with { Depth = 2 }) == 0 && (shadow.Shadows & 255) > (clear.Shadows & 255)
            && shadow.Shadows >> 8 == clear.Shadows >> 8,
            "A nearby ledge should shade only the corresponding corner without introducing light.");
        cave.Relight(ledge, false, 0, 0, 0);
        Require(cave.Shade(recess) == clear, "Removing the ledge left stale detail shading.");

        static SceneBlockLightVolume Build(SceneBlockLightQuality quality)
        {
            var volume = new SceneBlockLightVolume(8, 8, 2, quality);
            for (var x = 0; x < 8; x++)
            {
                volume.Set(new(x, 2, 1), true, 0, 0, 0);
                for (var y = 2; y < 8; y++) volume.Set(new(x, y, 0), true, 0, 0, 0);
            }
            volume.Build();
            return volume;
        }
    }

    private static void VerifyPropagation()
    {
        const int width = 51, height = 20, depth = 35;
        var volume = new SceneBlockLightVolume(width, height, depth);
        var states = new Dictionary<SceneBlockGrid.Cell, (bool Opaque, int Filter, int Emission)>();
        for (var z = 0; z < depth; z++)
            for (var x = 0; x < width; x++) Seed(new(x, 0, z));
        for (var y = 1; y < height; y++)
            for (var z = 0; z < depth; z++) Seed(new(24, y, z));
        volume.Build();
        var left = new SceneBlockGrid.Cell(22, 3, 15);
        var right = new SceneBlockGrid.Cell(30, 3, 15);
        var door = new SceneBlockGrid.Cell(24, 3, 17);
        var sample = new SceneBlockGrid.Cell(25, 3, 15);
        Edit(left, emission: 14);
        Require(volume.Block(sample) == 0, "Block light leaked through a sealed solid wall.");
        Edit(door);
        Require(volume.Block(sample) == 7, "Block light did not follow the seven-cell route around the corner.");
        Edit(right, emission: 15);
        Require(volume.Block(sample) == 10, "Overlapping sources should keep the stronger light.");
        Edit(right);
        Require(volume.Block(sample) == 7, "Source removal discarded the remaining lamp.");
        Edit(door, opaque: true);
        Require(volume.Block(sample) == 0, "Closing the opening left stale block light.");
        Edit(new(18, 0, 15));
        Require(volume.Sky(new(18, height - 1, 15)) == 15 && volume.Sky(new(17, height - 1, 15)) == 14,
            "Unobstructed sky should descend without loss and spread sideways with loss.");
        Edit(new(18, 0, 15), filter: 2);
        Require(volume.Sky(new(18, 0, 15)) == 13 && volume.Sky(new(18, 2, 15)) == 11, "Light filter lost its attenuation.");
        Edit(new(18, 0, 15), opaque: true);
        Require(volume.Sky(new(18, height - 1, 15)) == 0, "Closing the roof left stale sky at the bottom.");

        void Seed(SceneBlockGrid.Cell cell)
        {
            states.Add(cell, (true, 0, 0));
            volume.Set(cell, true, 0, 0, 0);
        }

        void Edit(SceneBlockGrid.Cell cell, bool opaque = false, int filter = 0, int emission = 0)
        {
            states[cell] = (opaque, filter, emission);
            volume.Relight(cell, opaque, filter, emission, 0);
            var full = new SceneBlockLightVolume(width, height, depth);
            foreach (var (position, state) in states) full.Set(position, state.Opaque, state.Filter, state.Emission, 0);
            full.Build();
            for (var z = 0; z < depth; z++)
                for (var y = 0; y < height; y++)
                    for (var x = 0; x < width; x++)
                    {
                        var sample = new SceneBlockGrid.Cell(x, y, z);
                        Require(volume.Sky(sample) == full.Sky(sample) && volume.Block(sample) == full.Block(sample),
                            "Incremental light must match a full rebuild.");
                    }
        }
    }

    /// <summary>
    /// The horizon is one row per column, and only the front slice uses the cross-section fill: a
    /// block drawn onto that slice stays exposed instead of being shaded as if it were buried.
    /// Natural cave columns and columns the editor digs open then shade a revealed face the same way.
    /// </summary>
    private static void VerifyHorizon(string directory)
    {
        var source = Path.Combine(directory, "horizon.json");
        File.WriteAllText(source, System.Text.Json.JsonSerializer.Serialize(new
        {
            bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 3, maxY = 7, maxZ = 0 },
            front = "maxZ",
            blocks = new object[]
            {
                // maxY = 7, so screenY = 7 - y. Column 0 reaches the top of the section.
                new { x = 0, y = 7, z = 0, id = "test:stone" },
                new { x = 0, y = 6, z = 0, id = "test:stone" },
                new { x = 0, y = 5, z = 0, id = "test:stone" },
                // Column 1 stops three rows down: screenY 0-2 is air above its horizon.
                new { x = 1, y = 4, z = 0, id = "test:stone" },
                new { x = 1, y = 3, z = 0, id = "test:stone" },
                // Column 2 has its top block buried, so the mark lifts the surface row above it.
                new { x = 2, y = 7, z = 0, id = "test:stone" },
                new { x = 2, y = 6, z = 0, id = "test:stone", covered = true },
                // Column 3 is a full column.
                new { x = 3, y = 7, z = 0, id = "test:stone" },
                new { x = 3, y = 6, z = 0, id = "test:stone" },
                new { x = 3, y = 5, z = 0, id = "test:stone" },
                new { x = 3, y = 4, z = 0, id = "test:stone" },
                new { x = 3, y = 3, z = 0, id = "test:stone" },
                new { x = 3, y = 2, z = 0, id = "test:stone" }
            }
        }));
        var plan = MinecraftSectionImport.Prepare(source, directory, "", 16, true, default, editable: true);
        Require(plan.Horizon is { Length: 4 }, "The import must record one horizon row per column.");
        var project = new VectorProject();
        var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
        var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing horizon block grid.");
        Require(grid.Horizon(0, 0) == 0 && grid.Horizon(1, 0) == 3
            && grid.Horizon(2, 0) == 0 && grid.Horizon(3, 0) == 0,
            $"Horizon rows must be one entry per column: {grid.Horizon(0, 0)},{grid.Horizon(1, 0)},{grid.Horizon(2, 0)},{grid.Horizon(3, 0)}.");
        Require(grid.Capture().Horizon?.Length == grid.Columns, "Saved grids must keep one horizon row per column.");
        Require(plan.Tiles.All(tile => tile.ShadowCorners == grid.Lighting().Shade(tile.Cell, grid.IsCrossSectionCell(tile.Cell)).Shadows),
            "Import and editing must use the same terrain horizon.");

        var drawn = new SceneBlockGrid.Cell(1, 2, 0);
        grid.Set(drawn, 0);
        Require(!grid.IsCrossSectionCell(drawn) && grid.IsCrossSectionCell(drawn with { Y = 3 })
            && !grid.IsCrossSectionCell(drawn with { Y = 3, Depth = 1 }),
            "The horizon must separate surface additions from the front cut through the terrain.");

        // Legacy payloads stored one entry per cell; each column collapses to its topmost row.
        var captured = grid.Capture();
        var baseline = new SceneBlockGrid(captured);
        Require(baseline.Horizon(0, 0) == grid.Horizon(0, 0), "A captured grid must round-trip through its snapshot.");
        var legacyRows = new int[captured.Columns * captured.Rows];
        Array.Fill(legacyRows, -1);
        legacyRows[2 * captured.Columns] = 2;
        legacyRows[5 * captured.Columns + 1] = 5;
        var legacy = new SceneBlockGrid(new()
        {
            Columns = captured.Columns, Rows = captured.Rows, CellPixels = captured.CellPixels,
            SectionDepth = captured.SectionDepth, Layers = captured.Layers, Palette = captured.Palette,
            Shadows = captured.Shadows, ProceduralLighting = captured.ProceduralLighting,
            LightDepth = captured.LightDepth, LightQuality = captured.LightQuality, NightVision = captured.NightVision,
            LightPoints = captured.LightPoints, Positions = captured.Positions, Materials = captured.Materials,
            HiddenDepths = captured.HiddenDepths, LockedDepths = captured.LockedDepths,
            CrossSection = captured.CrossSection, Horizon = legacyRows
        });
        Require(legacy.Horizon(0, 0) == 2 && legacy.Horizon(1, 0) == 5 && legacy.Horizon(2, 0) == -1,
            "Legacy per-cell horizons must collapse to the topmost row of each column.");

        // A dug column and a natural cave column reveal the same face with the same light.
        var cave = new SceneBlockGrid(new()
        {
            Columns = 2, Rows = 3, CellPixels = 16, SectionDepth = 2,
            Layers = new() { [0] = "front", [1] = "back" },
            Palette = new[] { new BlockGridMaterial("stone", null, true) },
            ProceduralLighting = true, LightDepth = 2, LightQuality = SceneBlockLightQuality.HighDetailed,
            Positions = new long[] { 0, 6, 7, 8, 9, 10, 11 }, Materials = new int[7],
            Horizon = new[] { 0, -1 }
        });
        var sealedFace = cave.Lighting().Shade(new SceneBlockGrid.Cell(0, 0, 1));
        cave.Set(new SceneBlockGrid.Cell(0, 0, 0), -1);
        var dug = cave.Lighting().Shade(new SceneBlockGrid.Cell(0, 0, 1));
        var natural = cave.Lighting().Shade(new SceneBlockGrid.Cell(1, 0, 1));
        Require(dug == natural && dug != sealedFace,
            "A dug column and a natural cave column must shade the revealed face the same way.");
        Console.WriteLine("minecraft_horizon=per_column,terrain_fill,legacy_migration,dug_equals_natural");
    }

    private static void VerifyDeepSkylight(string directory)
    {
        var source = Path.Combine(directory, "deep-skylight.json");
        File.WriteAllText(source, """
            {"generator":"orthocamera","front":"minX",
             "bounds":{"minX":0,"maxX":17,"minY":0,"maxY":31,"minZ":0,"maxZ":2},
             "blocks":[
               {"x":0,"y":30,"z":1,"id":"test:stone","occlude":false,"faceSky":15},
               {"x":0,"y":2,"z":1,"id":"test:stone","occlude":true,"faceSky":0},
               {"x":0,"y":3,"z":0,"id":"test:stone","occlude":true,"faceSky":15},
               {"x":0,"y":3,"z":1,"id":"test:stone","occlude":true,"faceSky":15},
               {"x":0,"y":3,"z":2,"id":"test:stone","occlude":true,"faceSky":15},
               {"x":16,"y":31,"z":1,"id":"test:stone","occlude":true,"faceSky":15},
               {"x":17,"y":0,"z":1,"id":"test:stone","occlude":true,"faceSky":15}
             ]}
            """);
        var plan = MinecraftSectionImport.Prepare(source, directory, "", 16, true, default, editable: true);
        var project = new VectorProject();
        var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
        var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing deep skylight grid.");
        var roof = new SceneBlockGrid.Cell(1, 0, 16);
        var farFace = new SceneBlockGrid.Cell(1, 31, 17);
        var front = new SceneBlockGrid.Cell(1, 29, 0);
        Require(grid.Horizon(1, 0) == 28 && !grid.IsCrossSectionCell(front with { Y = 1 }),
            "A non-occluding block must not pull the terrain horizon upward.");
        var initial = ReadShadows(farFace);
        Require(grid.Lighting().Sky(farFace with { Depth = 16 }) == 14
            && (initial & 255) < 120, "An exposed far slab sampled the front opening instead of the adjacent air.");
        var stone = grid.Get(roof);
        Require(MinecraftBlockEditing.Apply(project, scene, roof, -1)
            && grid.Lighting().Sky(farFace with { Depth = 16 }) == 15 && ReadShadows(farFace) < initial,
            "Opening a high roof must update the exposed bitmap down the whole shaft.");
        Require(MinecraftBlockEditing.Apply(project, scene, roof, stone) && ReadShadows(farFace) == initial,
            "Closing the roof left stale far-slab brightness.");
        var beforeTorch = ReadLighting(front);
        Require(MinecraftBlockEditing.ApplyLight(project, scene, front with { Y = 30 }, 15)
            && grid.Lighting().Block(front with { Y = 30 }) == 15
            && ReadLighting(front) == beforeTorch && beforeTorch.Warmth == 0
            && ReadLighting(front) == grid.Lighting().Shade(front, grid.IsCrossSectionCell(front)),
            "A neighbouring light changed the brightness or warmth of the front cut.");
        Require(MinecraftBlockEditing.ApplyLight(project, scene, front with { Y = 30 }, 0)
            && ReadLighting(front) == beforeTorch, "Removing the light left stale front-cut lighting.");
        Console.WriteLine("minecraft_deep_skylight=local_front_air,vertical_relight,front_cut_isolation");

        uint ReadShadows(SceneBlockGrid.Cell cell) => ReadLighting(cell).Shadows;

        SceneBlockLightVolume.Face ReadLighting(SceneBlockGrid.Cell cell)
        {
            for (var index = 0; index < scene.DrawingScene.ObjectCount; index++)
                if (scene.DrawingScene.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey == grid.Encode(cell))
                    return new(bitmap.ShadowCorners, bitmap.WarmLightCorners);
            throw new InvalidOperationException("Missing projected skylight bitmap.");
        }
    }

    private static void VerifyFoliageProjection()
    {
        var cell = new SceneBlockGrid.Cell(5, 6, 8);
        var front = BlockGridMaterial.LeafTextureVariant("minecraft:oak_leaves", false, cell);
        var back = BlockGridMaterial.LeafTextureVariant("minecraft:oak_leaves", false, cell with { Depth = 9 });
        Require(front >= BitmapObjectData.FirstLeafTextureOffset && back >= BitmapObjectData.FirstLeafTextureOffset
            && front != back && BlockGridMaterial.LeafTextureVariant("minecraft:oak_log", true, cell) == 0,
            "Consecutive leaf depths must use different masks without changing solid block textures.");
        var source = new BitmapImageRaster(new BitmapImageRasterKey("minecraft-leaf-mask", 4, 4));
        for (var i = 4; i < source.Pixels.Length; i += 4)
        {
            source.Pixels[i + 2] = 192;
            source.Pixels[i + 3] = 255;
        }
        var frontRaster = Raster(front, 0);
        var backRaster = Raster(back, 0x80808080);
        var pixelStarts = Enumerable.Range(0, 16).Select(pixel => pixel * 4);
        var gap = pixelStarts.Single(i => frontRaster.Pixels[i + 3] == 0);
        var backGap = pixelStarts.Single(i => backRaster.Pixels[i + 3] == 0);
        Require(frontRaster.Key != backRaster.Key && backGap != gap
            && backRaster.Pixels[gap + 3] == 255 && backRaster.Pixels[gap + 2] == 96,
            "The rear leaf should expose a shaded opaque texel through a front gap and retain its own cutout.");

        BitmapImageRaster Raster(byte variant, uint shadow) => BitmapImageRasterizer.ApplyObjectAppearance(source,
            BitmapImageRasterizer.ObjectAppearanceKey(source.Key, new() { LeafTextureVariant = variant, ShadowCorners = shadow }));
    }

    private static void VerifyFoliageOcclusion()
    {
        var leaf = new SceneBlockGrid.Cell(4, 4, 4);
        var neighbour = new SceneBlockGrid.Cell(3, 4, 3);
        var solid = new SceneBlockGrid.Cell(3, 5, 4);
        foreach (var quality in Enum.GetValues<SceneBlockLightQuality>())
            foreach (var nightVision in new[] { false, true })
            {
                var volume = new SceneBlockLightVolume(9, 9, 9, quality, nightVision);
                volume.Set(leaf, false, 1, 0, 0, foliage: true);
                volume.Set(neighbour, false, 1, 0, 0);
                volume.Set(solid, true, 0, 0, 0);
                volume.Build();
                var beforeLeaf = volume.Shade(leaf);
                var beforeSolid = volume.Shade(solid);
                var sky = volume.Sky(neighbour);
                volume.Relight(neighbour, false, 1, 0, 0, foliage: true);
                var shadedLeaf = volume.Shade(leaf);
                var shadedSolid = volume.Shade(solid);
                Require(volume.Sky(neighbour) == sky && sky > 0
                    && (shadedLeaf.Shadows & 255) > (beforeLeaf.Shadows & 255)
                    && (shadedSolid.Shadows & 255) > (beforeSolid.Shadows & 255),
                    "Foliage should cast directional partial occlusion on leaves and solids while retaining light transmission.");
                Require((shadedLeaf.Shadows >> 8 & 255) == (beforeLeaf.Shadows >> 8 & 255),
                    "A leaf on the left should not darken the opposite upper corner.");
                volume.Relight(neighbour, false, 1, 0, 0);
                Require(volume.Shade(leaf) == beforeLeaf && volume.Shade(solid) == beforeSolid,
                    "Replacing foliage with an equally transmissive material retained canopy shading.");
            }
        Console.WriteLine("minecraft_foliage_occlusion=partial_transmission,leaf_and_solid_receivers,corner_direction,relight");
    }

    private static void VerifyTreeSurfaceLighting(string directory)
    {
        var source = Path.Combine(directory, "surface-trees.json");
        var ground = from column in Enumerable.Range(0, 64)
            from height in Enumerable.Range(0, 2)
            from depth in Enumerable.Range(0, 2)
            where column != 3 || height != 0 || depth != 1
            select new { x = column, y = height, z = depth, id = "test:dirt" };
        var trunks = Enumerable.Range(2, 8).Select(height => new { x = 2, y = height, z = 1, id = "minecraft:oak_log" });
        File.WriteAllText(source, System.Text.Json.JsonSerializer.Serialize(new
        {
            bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 63, maxY = 11, maxZ = 1 },
            front = "maxZ",
            blocks = ground.Concat(trunks).Append(new { x = 3, y = 0, z = 1, id = "minecraft:oak_log" })
        }));
        foreach (var quality in Enum.GetValues<SceneBlockLightQuality>())
            foreach (var nightVision in new[] { false, true })
            {
                var plan = MinecraftSectionImport.Prepare(source, directory, "", 16, true, default,
                    editable: true, quality: quality, nightVision: nightVision);
                var project = new VectorProject();
                var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
                var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing tree block grid.");
                Require(grid.Horizon(2, 0) == 10 && grid.Horizon(40, 0) == 10,
                    "An imported tree trunk raised the terrain horizon above the ground.");
                var originals = Enumerable.Range(2, 8).Select(row => new SceneBlockGrid.Cell(2, row, 0)).ToArray();
                var additions = originals.Select(cell => cell with { X = 40 }).ToArray();
                var timber = grid.Get(originals[0]);
                Require(originals.All(cell => !grid.IsCrossSectionCell(cell)) && grid.IsCrossSectionCell(new(3, 11, 0)),
                    "Surface trunks and buried timber did not retain their distinct surface/cut classifications.");
                Require(MinecraftBlockEditing.ApplyCells(project, scene, additions.Select(cell => (cell, timber)).ToArray()) == additions.Length
                    && originals.Zip(additions).All(pair => Read(pair.First) == Read(pair.Second)),
                    $"Imported and painted trunks at the same depth use different shading ({quality}, night vision: {nightVision}).");

                var snapshot = grid.Capture();
                var legacyHorizon = (int[])snapshot.Horizon!.Clone();
                legacyHorizon[2] = 2;
                grid = new SceneBlockGrid(new()
                {
                    Columns = snapshot.Columns, Rows = snapshot.Rows, CellPixels = snapshot.CellPixels,
                    SectionDepth = snapshot.SectionDepth, Layers = snapshot.Layers, Palette = snapshot.Palette,
                    Shadows = snapshot.Shadows, ProceduralLighting = snapshot.ProceduralLighting,
                    LightDepth = snapshot.LightDepth, LightQuality = snapshot.LightQuality, NightVision = snapshot.NightVision,
                    LightPoints = snapshot.LightPoints, Positions = snapshot.Positions, Materials = snapshot.Materials,
                    HiddenDepths = snapshot.HiddenDepths, LockedDepths = snapshot.LockedDepths,
                    CrossSection = snapshot.CrossSection, Horizon = legacyHorizon
                });
                scene.BlockGrid = grid;
                Require(grid.Horizon(2, 0) == 10 && legacyHorizon[2] == 2,
                    "Legacy tree horizons were not migrated without modifying the source snapshot.");
                var drawing = scene.DrawingScene;
                var originalKeys = originals.Select(grid.Encode).ToHashSet();
                var indices = Enumerable.Range(0, drawing.ObjectCount).Where(index =>
                    drawing.TryGetBitmapObjectData(index, out var bitmap)
                    && bitmap.BlockGridKey is { } key && originalKeys.Contains(key)).ToArray();
                var order = drawing.ObjectOrder.Take(drawing.ObjectCount).ToArray();
                var objectCount = drawing.ObjectCount;
                drawing.UpdateBlockLighting(indices.Select(index => (index, 0x88888888u, 0u)));
                Require(MinecraftBlockEditing.RefreshLighting(scene) >= originals.Length
                    && originals.Zip(additions).All(pair => Read(pair.First) == Read(pair.Second))
                    && drawing.ObjectCount == objectCount && order.SequenceEqual(drawing.ObjectOrder.Take(objectCount)),
                    "Refreshing legacy trunk shading changed block order/count or retained stale shadows.");
                var revision = drawing.GeometryRevision;
                Require(MinecraftBlockEditing.RefreshLighting(scene) == 0 && drawing.GeometryRevision == revision,
                    "Refreshing unchanged block lighting was not idempotent.");

                grid = new SceneBlockGrid(grid.Capture());
                scene.BlockGrid = grid;
                drawing.UpdateBlockLighting(indices.Select(index => (index, 0x88888888u, 0u)));
                Require(MinecraftBlockEditing.ApplyLight(project, scene, new(60, 2, 0), 15)
                    && originals.Zip(additions).All(pair => Read(pair.First) == Read(pair.Second)),
                    "The first distant edit did not refresh saved lighting outside its local relight region.");
                Require(MinecraftBlockEditing.Apply(project, scene, new(8, 10, 0), timber), "Replace a ground cell with timber.");
                var encoded = System.Text.Json.JsonSerializer.Serialize(grid.Capture());
                var decoded = System.Text.Json.JsonSerializer.Deserialize<SceneBlockGridSnapshot>(encoded)!;
                var restored = new SceneBlockGrid(decoded);
                Require(decoded.HorizonVersion == SceneBlockGrid.CurrentHorizonVersion
                    && restored.Horizon(8, 0) == 10 && restored.IsCrossSectionCell(new(8, 10, 0)),
                    "Restoring a corrected horizon moved it again after a later timber edit.");

                SceneBlockLightVolume.Face Read(SceneBlockGrid.Cell cell)
                {
                    for (var index = 0; index < scene.DrawingScene.ObjectCount; index++)
                        if (scene.DrawingScene.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey == grid.Encode(cell))
                            return new(bitmap.ShadowCorners, bitmap.WarmLightCorners);
                    throw new InvalidOperationException("Missing tree face.");
                }
            }
        Require(new[] { "minecraft:oak_log", "minecraft:stripped_birch_log", "minecraft:oak_wood",
                "minecraft:crimson_stem", "minecraft:warped_hyphae", "minecraft:bamboo_block" }.All(BlockGridMaterial.IsTreeTrunk)
            && !BlockGridMaterial.IsTreeTrunk("minecraft:oak_planks") && !BlockGridMaterial.IsTreeTrunk("test:oak_log"),
            "Tree horizon classification included construction planks or unrelated namespaces.");
        Console.WriteLine("minecraft_tree_lighting=import_paint_parity,all_grades,night_vision,legacy_horizon,stale_refresh,stable_order,restore");
    }

    private static void VerifySurfaceWall(string directory)
    {
        var source = Path.Combine(directory, "surface-wall.json");
        var blocks = from column in Enumerable.Range(0, 20)
            from height in Enumerable.Range(0, 10)
            from depth in Enumerable.Range(0, 3)
            where column != 10 || height != 3 || depth != 1
            select new { x = column, y = height, z = depth, id = "test:dirt" };
        File.WriteAllText(source, System.Text.Json.JsonSerializer.Serialize(new
        {
            bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 19, maxY = 23, maxZ = 2 },
            front = "minZ", blocks
        }));
        var cells = (from row in Enumerable.Range(6, 8) from column in Enumerable.Range(6, 8)
            select new SceneBlockGrid.Cell(column, row, 0)).ToArray();
        foreach (var quality in Enum.GetValues<SceneBlockLightQuality>())
            foreach (var nightVision in new[] { false, true })
            {
                var plan = MinecraftSectionImport.Prepare(source, directory, "", 16, true, default,
                    editable: true, quality: quality, nightVision: nightVision);
                var project = new VectorProject();
                var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
                var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing surface wall grid.");
                var material = grid.Get(new(10, 14, 0));
                var original = Faces();
                Require(MinecraftBlockEditing.ApplyCells(project, scene, cells.Select(cell => (cell, material)).ToArray()) == 64,
                    "The 8x8 surface wall was not placed by the block brush.");
                var placed = Faces();
                Require(cells.All(cell => !grid.IsCrossSectionCell(cell)
                    && placed[grid.Encode(cell)] == new SceneBlockLightVolume.Face(0, 0)),
                    $"An exposed 8x8 surface wall shadowed its own front face ({quality}, night vision: {nightVision}).");
                var pocket = new SceneBlockGrid.Cell(9, 20, 1);
                var rear = pocket with { Depth = 2 };
                Require(grid.Get(pocket) < 0 && grid.Lighting().Sky(pocket) == 0 && grid.Lighting().Block(pocket) == 0
                    && grid.Lighting().Shade(rear, false).Shadows != 0,
                    "Front face display lighting leaked into the sealed volume or a rear face.");
                var restored = new SceneBlockGrid(grid.Capture());
                Require(cells.All(cell => restored.Lighting().Shade(cell, restored.IsCrossSectionCell(cell))
                    == placed[grid.Encode(cell)]), "Surface face lighting changed after restoring the block grid.");
                Require(MinecraftBlockEditing.ApplyCells(project, scene, cells.Select(cell => (cell, -1)).ToArray()) == 64,
                    "The 8x8 surface wall was not erased by the block brush.");
                var erased = Faces();
                Require(cells.All(cell => grid.Get(cell) < 0 && grid.Horizon(cell.X, cell.Y) == 14)
                    && original.Count == erased.Count && original.All(pair => erased[pair.Key] == pair.Value),
                    "Erasing the surface wall changed the fixed horizon or left stale terrain shading.");

                Dictionary<long, SceneBlockLightVolume.Face> Faces()
                {
                    var faces = new Dictionary<long, SceneBlockLightVolume.Face>();
                    for (var index = 0; index < scene.DrawingScene.ObjectCount; index++)
                        if (scene.DrawingScene.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey is >= 0)
                            faces.Add(bitmap.BlockGridKey.Value, new(bitmap.ShadowCorners, bitmap.WarmLightCorners));
                    return faces;
                }
            }
        Console.WriteLine("minecraft_surface_wall=8x8,all_grades,night_vision,no_self_occlusion,sealed_cave,restore,erase");
    }

    private static void VerifyVerticalShaft(string directory)
    {
        var source = Path.Combine(directory, "vertical-shaft.json");
        var blocks = from column in Enumerable.Range(0, 20)
            from height in Enumerable.Range(0, 18)
            from depth in Enumerable.Range(0, 3)
            where column != 14 || height != 7 || depth != 1
            select new { x = column, y = height, z = depth, id = "test:stone" };
        File.WriteAllText(source, System.Text.Json.JsonSerializer.Serialize(new
        {
            bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 19, maxY = 23, maxZ = 2 },
            front = "maxZ", blocks
        }));
        var shaft = Enumerable.Range(6, 14).Select(row => new SceneBlockGrid.Cell(10, row, 0)).ToArray();
        SceneBlockGrid.Cell[] walls = [new(8, 15, 0), new(9, 15, 0), new(11, 15, 0), new(12, 15, 0),
            new(10, 20, 0), new(10, 21, 0)];
        var rear = new SceneBlockGrid.Cell(10, 15, 1);
        var upperRear = rear with { Y = 8 };
        var pocket = new SceneBlockGrid.Cell(14, 16, 1);
        foreach (var quality in Enum.GetValues<SceneBlockLightQuality>())
            foreach (var nightVision in new[] { false, true })
            {
                var plan = MinecraftSectionImport.Prepare(source, directory, "", 16, true, default,
                    editable: true, quality: quality, nightVision: nightVision);
                var project = new VectorProject();
                var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
                var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing vertical shaft grid.");
                var material = grid.Get(shaft[0]);
                var original = walls.ToDictionary(cell => cell, Read);
                Require(MinecraftBlockEditing.ApplyCells(project, scene, shaft.Select(cell => (cell, -1)).ToArray()) == shaft.Length,
                    "Digging the vertical shaft did not remove every requested cell.");
                var volume = grid.Lighting();
                Require(shaft.All(cell => volume.Sky(cell) == 15) && grid.Get(pocket) < 0
                    && volume.Sky(pocket) == 0 && volume.Block(pocket) == 0,
                    "Shaft skylight decayed vertically or leaked through solid rock into a sealed air pocket.");
                Require(walls.All(cell => grid.IsOpaque(cell) && volume.Sky(cell) == 0 && Read(cell) == original[cell]),
                    $"Shaft skylight spilled onto the artificial cut outside the shaft ({quality}, night vision: {nightVision}).");
                var opened = Read(rear);
                var upperOpened = Read(upperRear);
                Require(opened == volume.Shade(rear, false) && opened.Warmth == 0,
                    "The exposed rear face did not use the shaft's attenuated skylight sample.");
                Require(Enumerable.Range(0, 4).All(corner =>
                    (upperOpened.Shadows >> (corner * 8) & 255) < (opened.Shadows >> (corner * 8) & 255)),
                    $"Projected shaft walls stayed equally bright at different depths ({quality}, night vision: {nightVision}).");
                if (nightVision || quality is SceneBlockLightQuality.High or SceneBlockLightQuality.HighDetailed)
                {
                    var section = Read(walls[0]);
                    Require(Enumerable.Range(0, 4).All(corner =>
                        (opened.Shadows >> (corner * 8) & 255) >= (section.Shadows >> (corner * 8) & 255) + 24),
                        $"The shaft wall merged into the artificial section fill ({quality}, night vision: {nightVision}).");
                }
                var restored = new SceneBlockGrid(grid.Capture());
                Require(restored.Lighting().Sky(shaft[^1]) == 15
                    && restored.Lighting().Shade(rear, false) == opened
                    && restored.Lighting().Shade(upperRear, false) == upperOpened
                    && walls.All(cell => restored.Lighting().Shade(cell, restored.IsCrossSectionCell(cell)) == original[cell]),
                    "Restoring the grid lost the fixed horizon used to keep shaft display fill inside its bounds.");
                Require(MinecraftBlockEditing.Apply(project, scene, shaft[0], material)
                    && volume.Sky(shaft[^1]) == 0 && Read(rear).Shadows > opened.Shadows,
                    "Closing the shaft mouth left stale skylight below the roof.");
                Require(MinecraftBlockEditing.Apply(project, scene, shaft[0], -1)
                    && volume.Sky(shaft[^1]) == 15 && Read(rear) == opened && Read(upperRear) == upperOpened,
                    "Reopening the shaft did not restore its rear-face lighting.");
                Require(MinecraftBlockEditing.ApplyCells(project, scene, shaft.Select(cell => (cell, material)).ToArray()) == shaft.Length
                    && walls.All(cell => Read(cell) == original[cell]),
                    "Filling the shaft left stale shading outside the excavation.");

                SceneBlockLightVolume.Face Read(SceneBlockGrid.Cell cell)
                {
                    for (var index = 0; index < scene.DrawingScene.ObjectCount; index++)
                        if (scene.DrawingScene.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey == grid.Encode(cell))
                            return new(bitmap.ShadowCorners, bitmap.WarmLightCorners);
                    throw new InvalidOperationException("Missing vertical shaft bitmap.");
                }
            }
        Console.WriteLine("minecraft_vertical_shaft=unattenuated_sky,attenuated_wall_display,no_cut_spill,sealed_pocket,restore,close,reopen,fill");
    }

    private static void VerifyShaftSkyAttenuation()
    {
        var shallow = new SceneBlockGrid.Cell(8, 8, 4);
        var middle = shallow with { Y = 28 };
        var deep = shallow with { Y = 64 };
        foreach (var quality in Enum.GetValues<SceneBlockLightQuality>())
            foreach (var nightVision in new[] { false, true })
            {
                var narrow = Build(quality, nightVision, false);
                var wide = Build(quality, nightVision, true);
                var upper = narrow.Shade(shallow, false);
                var centre = narrow.Shade(middle, false);
                var lower = narrow.Shade(deep, false);
                Require(Enumerable.Range(0, 4).All(corner => Corner(upper, corner) < Corner(centre, corner)
                    && Corner(centre, corner) <= Corner(lower, corner)),
                    $"A narrow shaft did not darken continuously with depth ({quality}, night vision: {nightVision}).");
                Require(narrow.Sky(deep with { Depth = 3 }) == 15 && narrow.Block(deep with { Depth = 3 }) == 0
                    && Corner(wide.Shade(deep with { Depth = 6 }, false), 0) < Corner(lower, 0),
                    "Display attenuation changed actual skylight or failed to account for the wider opening.");
                var skySample = deep with { Depth = 3 };
                narrow.Relight(skySample, false, 0, 0, 15);
                var torch = narrow.Shade(deep, false);
                Require(torch.Shadows < lower.Shadows && torch.Warmth > 0 && narrow.Block(skySample) == 15,
                    "Shaft sky attenuation suppressed a local torch or its warm light.");
                if (nightVision || quality is SceneBlockLightQuality.High or SceneBlockLightQuality.HighDetailed)
                {
                    var section = narrow.Shade(deep with { X = 6, Depth = 3 }, true);
                    Require(Enumerable.Range(0, 4).All(corner => Corner(torch, corner) < Corner(section, corner)),
                        "Shaft contrast must not cap a torch-lit wall below the artificial section brightness.");
                }
                narrow.Relight(skySample, false, 0, 0, 0);
                Require(narrow.Shade(deep, false) == lower, "Removing the torch left stale attenuated shaft shading.");
                var roof = new SceneBlockGrid.Cell(8, 4, 3);
                narrow.Relight(roof, true, 0, 0, 0);
                // In the deepest cells the remaining display light can round down to the
                // sealed face's 8-bit value. Check the visual change where it is measurable.
                Require(narrow.Sky(skySample) == 0 && narrow.Shade(shallow, false).Shadows > upper.Shadows
                    && narrow.Shade(deep, false).Shadows >= lower.Shadows,
                    "Closing the shaft did not darken it after warming the sky-visibility cache.");
                narrow.Relight(roof, false, 0, 0, 0);
                Require(narrow.Shade(deep, false) == lower,
                    "Reopening the shaft did not restore the depth-dependent display shading.");
                for (var row = 4; row < 80; row++) narrow.Relight(new(7, row, 3), false, 0, 0, 0);
                var expanded = narrow.Shade(deep, false);
                Require(expanded.Shadows < lower.Shadows,
                    "Widening the shaft did not invalidate its cached sky visibility.");
                narrow.Build();
                Require(narrow.Shade(deep, false) == expanded,
                    "Incremental shaft attenuation disagreed with a full lighting rebuild.");

                var open = new SceneBlockLightVolume(17, 80, 9, quality, nightVision);
                open.Set(deep, true, 0, 0, 0);
                open.Build();
                Require(open.Shade(deep, false).Shadows == 0,
                    "Open outdoor faces were darkened solely because of their absolute height.");
            }
        Console.WriteLine("minecraft_shaft_attenuation=depth,width,all_grades,night_vision,torch,close,reopen,widen,incremental_full,outdoors");

        static uint Corner(SceneBlockLightVolume.Face face, int corner) => face.Shadows >> (corner * 8) & 255;

        static SceneBlockLightVolume Build(SceneBlockLightQuality quality, bool nightVision, bool wide)
        {
            var volume = new SceneBlockLightVolume(17, 80, 9, quality, nightVision);
            for (var row = 4; row < 80; row++)
                for (var column = 0; column < 17; column++)
                    for (var depth = 0; depth < 9; depth++)
                    {
                        var air = wide ? column is >= 5 and <= 11 && depth is >= 1 and <= 5 : column == 8 && depth == 3;
                        if (!air) volume.Set(new(column, row, depth), true, 0, 0, 0);
                    }
            volume.Build();
            return volume;
        }
    }

    private static void VerifyWideShaftProjection(string directory)
    {
        var source = Path.Combine(directory, "wide-shaft.json");
        var blocks = from column in Enumerable.Range(0, 42)
            from height in Enumerable.Range(0, 40)
            from depth in Enumerable.Range(0, 2)
            where depth == 0 || column is 0 or 41
            select new { x = column, y = height, z = depth, id = "test:stone" };
        File.WriteAllText(source, System.Text.Json.JsonSerializer.Serialize(new
        {
            bounds = new { minX = 0, minY = 0, minZ = 0, maxX = 41, maxY = 47, maxZ = 1 },
            front = "maxZ", blocks
        }));
        foreach (var quality in Enum.GetValues<SceneBlockLightQuality>())
            foreach (var nightVision in new[] { false, true })
            {
                var plan = MinecraftSectionImport.Prepare(source, directory, "", 16, true, default,
                    editable: true, quality: quality, nightVision: nightVision);
                var project = new VectorProject();
                var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
                var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing wide shaft grid.");
                var wall = Enumerable.Range(8, 28).Select(row => new SceneBlockGrid.Cell(0, row, 0)).ToArray();
                var material = grid.Get(wall[0]);
                var rear = new SceneBlockGrid.Cell(36, 36, 1);
                var before = Read();
                Require(MinecraftBlockEditing.ApplyCells(project, scene, wall.Select(cell => (cell, -1)).ToArray()) == wall.Length,
                    "Opening a wide shaft's side did not remove the full wall.");
                var after = Read();
                var rebuilt = new SceneBlockGrid(grid.Capture());
                Require(after.Shadows < before.Shadows && after == rebuilt.Lighting().Shade(rear, false),
                    "A width change left stale projected shading beyond the ordinary block-light radius.");
                Require(MinecraftBlockEditing.ApplyCells(project, scene, wall.Select(cell => (cell, material)).ToArray()) == wall.Length
                    && Read() == before, "Restoring a wide shaft's side did not restore the far wall's display lighting.");

                SceneBlockLightVolume.Face Read()
                {
                    for (var index = 0; index < scene.DrawingScene.ObjectCount; index++)
                        if (scene.DrawingScene.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey == grid.Encode(rear))
                            return new(bitmap.ShadowCorners, bitmap.WarmLightCorners);
                    throw new InvalidOperationException("Missing wide shaft rear face.");
                }
            }
        Console.WriteLine("minecraft_wide_shaft_projection=far_wall,invalidate,incremental_full,restore");
    }

    private static void VerifyShaftWidthScaling()
    {
        var sampleSky = RequireMethod(typeof(SceneBlockLightVolume), "FaceSky", [typeof(SceneBlockGrid.Cell)]);
        float ReadSky(SceneBlockLightVolume volume, SceneBlockGrid.Cell cell) => (float)sampleSky.Invoke(volume, [cell])!;
        foreach (var quality in Enum.GetValues<SceneBlockLightQuality>())
            foreach (var nightVision in new[] { false, true })
            {
                var previous = 0f;
                float? normalized = null;
                for (var width = 1; width <= 24; width++)
                {
                    var height = 6 * width + 6;
                    var volume = new SceneBlockLightVolume(width + 2, Math.Max(32, height), 2, quality, nightVision);
                    for (var row = 4; row < Math.Max(32, height); row++)
                        for (var column = 0; column < width + 2; column++)
                        {
                            volume.Set(new(column, row, 1), true, 0, 0, 0);
                            if (column == 0 || column == width + 1)
                                volume.Set(new(column, row, 0), true, 0, 0, 0);
                        }
                    volume.Build();
                    var columnSample = 1 + (width - 1) / 2;
                    var fixedDepth = new SceneBlockGrid.Cell(columnSample, 27, 0);
                    var sky = ReadSky(volume, fixedDepth);
                    Require(sky > previous && sky - previous < .7f,
                        $"Shaft width introduced a skylight jump or a search-radius cutoff ({width}, {quality}, night vision: {nightVision}).");
                    previous = sky;
                    var scaled = fixedDepth with { Y = 3 + 6 * width };
                    var scaledSky = ReadSky(volume, scaled);
                    Require(normalized is null || Math.Abs(scaledSky - normalized.Value) < .0001f,
                        "Equal depth-to-width ratios must use the same display attenuation, independent of shaft width.");
                    normalized = scaledSky;
                    Require(volume.Sky(scaled) == 15 && volume.Block(scaled) == 0,
                        "Width-dependent display lighting changed actual sky or block-light levels.");
                    if (nightVision || quality is SceneBlockLightQuality.High or SceneBlockLightQuality.HighDetailed)
                    {
                        var rear = scaled with { Depth = 1 };
                        var face = volume.Shade(rear, false);
                        var section = volume.Shade(rear with { X = 0 }, true);
                        Require(Enumerable.Range(0, 4).All(corner =>
                            (face.Shadows >> (corner * 8) & 255) >= (section.Shadows >> (corner * 8) & 255) + 24),
                            $"A deeper wide-shaft wall merged into cut-section fill ({width}, {quality}, night vision: {nightVision}).");
                    }
                    volume.Relight(scaled, true, 0, 0, 0);
                    var edited = ReadSky(volume, fixedDepth);
                    volume.Build();
                    Require(ReadSky(volume, fixedDepth) == edited,
                        "Wide-shaft incremental display lighting disagreed with a full rebuild.");
                    volume.Relight(scaled, false, 0, 0, 0);
                    Require(ReadSky(volume, fixedDepth) == sky && ReadSky(volume, scaled) == scaledSky,
                        "Reopening a widened shaft left stale display attenuation.");
                }
            }
        Console.WriteLine("minecraft_shaft_width=1_to_24,continuous,normalized_depth,no_radius_cutoff,cut_contrast,incremental_full,reopen");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
