using System.Diagnostics;
using System.Drawing.Imaging;
using System.Security.Cryptography;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private const int LargeTerrainFaces = 160 * 96 * 2;

    private static void VerifyLargeBitmapComposition(VectorProject project, SceneDefinition scene,
        SceneShotDefinition shot, string directory)
    {
        const int frames = 24;
        var grid = scene.BlockGrid!;
        var cell = grid.CellSize;
        var drawing = scene.DrawingScene;
        var path = Path.Combine(directory, "orientation.png");
        using (var texture = new Bitmap(16, 16))
        {
            using var graphics = Graphics.FromImage(texture);
            graphics.Clear(Color.Coral);
            graphics.FillRectangle(Brushes.DarkGreen, 0, 0, 8, 16);
            texture.Save(path, ImageFormat.Png);
        }
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        Require(project.TryAddImageAssetFromSource("Orientation", path, hash, 16, 16, 100,
            BitmapImageImportSettings.Default with { FilterMode = ImageFilterMode.Point }, out var asset),
            "Could not add the ordinary bitmap.");
        var art = new BitmapObjectData { ImageAssetId = asset!.Id, PlacedSize = new(12 * cell, 8 * cell) };
        var middle = scene.AddLayer(project, "Between terrain slabs");
        var foreground = scene.AddLayer(project, "Keyed bitmap");
        var symbols = scene.AddLayer(project, "Tinted symbol");
        Require(project.TryMoveSceneLayer(scene.Id, middle.Id, 1)
            && project.TryMoveSceneLayer(scene.Id, foreground.Id, 0)
            && project.TryMoveSceneLayer(scene.Id, symbols.Id, 0), "Could not interleave the artwork layers.");
        scene.SetLayerParallax(foreground.Id, 1000, enabled: true);
        foreach (var track in scene.Timeline.Tracks.ToArray()) scene.Timeline.SetTrackDuration(track.Id, frames + 1);
        var layer = Array.IndexOf(drawing.LayerIds, foreground.Id);
        drawing.AddBitmapObject(Array.IndexOf(drawing.LayerIds, middle.Id), new(0, 20 * cell), art);
        drawing.AddBitmapObject(layer, new(-20 * cell, 0), art);
        var symbol = project.AddDrawingObject("Bitmap symbol");
        symbol.Scene.AddBitmapObject(0, PointF.Empty, art);
        Require(project.TryAddSceneInstance(scene.Id, symbol.Id, new(20 * cell, 0), 0, symbols.Id, out var item),
            "Could not add the editable symbol.");
        var instance = item!;
        var rasters = project.ImageAssets.ToDictionary(image => image.Id,
            image => BitmapImageRasterizer.Decode(image.SourcePath, image.ImportSettings));
        var target = new VectorScene();
        target.CreateEmpty();
        using var camera = new StageControl(target)
        {
            Size = new(960, 540), BitmapImageResolver = id => rasters[id],
            BitmapImageKeyResolver = id => rasters[id].Key, BitmapImageSamplingProvider = _ => BitmapSampling.Point
        };
        camera.ConfigureReferenceView(scene);
        camera.InitializeAnimationShotTarget();
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(camera)!;
        var anchor = shot.Settings with { OrthographicSize = 108 * cell, AspectRatio = SceneShotAspectRatio.Landscape16To9 };
        var minimumDrawn = int.MaxValue;
        int Capture(int frame, bool exposed = false)
        {
            var composition = SceneCompositionBuilder.Build(target, scene, project.DrawingObjects, frame);
            camera.SetSceneCompositionResult(composition, target, requestPaint: false);
            camera.Frame = frame;
            var settings = anchor with { X = anchor.X + (frame % 2 == 0 ? 8 : -8) * cell };
            Require(renderer.TryCapturePlanarShotPreview(camera, settings, camera.Size, anchor, out var image)
                && image is not null, $"Missing large shot at frame {frame}.");
            using (image)
            {
                minimumDrawn = Math.Min(minimumDrawn, renderer.LastPlanarShotStats.DrawnObjects);
                var corners = settings.ResolveWorldFrameCorners(camera.CanvasWorldWidth, camera.CanvasWorldHeight);
                int Sample(float x, float y) => image!.GetPixel(
                    (int)((x * cell - corners[0].X) / (corners[1].X - corners[0].X) * camera.Width),
                    (int)((y * cell - corners[0].Y) / (corners[3].Y - corners[0].Y) * camera.Height)).ToArgb();
                var flipped = frame % 2 != 0;
                // At Z=1000 the artwork follows half the camera displacement. The symbol stays at Z=0.
                var center = -20 + (flipped ? -4 : 4);
                var left = Sample(center - 3, 0);
                var right = Sample(center + 3, 0);
                var tint = Sample(flipped ? 24 : 16, 0);
                var behind = Sample(-3, 20);
                var terrain = Sample(-12, 20);
                Require(left == (flipped ? Color.Coral : Color.DarkGreen).ToArgb()
                    && right == (flipped ? Color.DarkGreen : Color.Coral).ToArgb()
                    && (frame == 0 || Sample(center + 6.4f, 3) == right)
                    && tint == (flipped ? Color.Red : Color.Lime).ToArgb()
                    && terrain == Color.DarkSlateBlue.ToArgb()
                    && behind == (exposed ? Color.DarkGreen.ToArgb() : terrain),
                    $"Large shot {frame} lost orientation, parallax, tint or occlusion ({left:X8}, {right:X8}, {tint:X8}, {behind:X8}).");
                return Sample(34.25f, 20.5f);
            }
        }

        void EditSymbol(int frame)
        {
            var odd = frame % 2 != 0;
            var tint = SymbolFlashColorTransform.FromTint((odd ? Color.Red : Color.Lime).ToArgb(), 1);
            Require(instance.SetStateAtFrame(0, instance.EvaluateState(0) with
            {
                X = (odd ? 24 : 16) * cell, Filters = new SymbolFilters { ColorTransform = tint }
            }), "The symbol edit did not change its pose and tint.");
        }

        EditSymbol(0);
        Capture(0);
        var builds = renderer.BlockTileCacheBuilds;
        var uploads = renderer.BlockTileBitmapUploads;
        var draws = renderer.BlockTileCacheDraws;
        var reuses = renderer.BlockTileCompositionReuses;
        var samples = new List<double>();
        for (var frame = 1; frame <= frames; frame++)
        {
            var start = Stopwatch.GetTimestamp();
            Require(frame % 2 == 0 ? drawing.MaterializeAutoKeyframeInPlace(layer, frame)
                : drawing.InsertTimelineKeyframe(layer, frame), $"Could not key frame {frame}.");
            var index = drawing.GetCelObjectIndices(layer, frame).Single();
            var bounds = drawing.GetRawObjectWorldBounds(index);
            var warp = VectorScene.TransformBitmapDistortions(bounds, [], point => new(
                (frame % 2 == 0 ? point.X : -40 * cell - point.X) + point.Y * .25f, point.Y));
            Require(drawing.SetObjectDistortions(index, warp), "Could not deform the keyed bitmap.");
            EditSymbol(frame);
            Capture(frame);
            samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        var reused = renderer.BlockTileCompositionReuses - reuses;
        Console.WriteLine($"minecraft_composition case=large_edit viewport={camera.Width}x{camera.Height} objects={target.ObjectCount} min_drawn={minimumDrawn} gpu={camera.GpuAccelerationActive} tile_draws={renderer.BlockTileCacheDraws - draws} tile_builds={renderer.BlockTileCacheBuilds - builds} tile_uploads={renderer.BlockTileBitmapUploads - uploads} reuses={reused}");
        ReportMinecraftBudget("large_edit", samples, MinecraftInteractiveBudget, 100);
        Require(builds > 0 && uploads > 0 && camera.GpuAccelerationActive && minimumDrawn == LargeTerrainFaces + 4
            && renderer.BlockTileCacheBuilds == builds && renderer.BlockTileBitmapUploads == uploads
            && renderer.BlockTileCacheDraws - draws >= frames && reused >= frames,
            "Artwork edits lost the warm terrain passes.");

        var undo = drawing.CreateSnapshot();
        // The front slab follows half of the eight-cell camera movement on even frames.
        var key = grid.Encode(new(110, 68, 15)); // maxZ 31 minus front block Z 16
        var tile = Enumerable.Range(0, drawing.ObjectCount).Single(index =>
            drawing.TryGetBitmapObjectData(index, out var bitmap) && bitmap.BlockGridKey == key);
        var original = undo.BitmapObjectView[tile];
        Require(drawing.TryUpdateBitmapObject(tile, original.WithAppearance(0, 0, 0, imageAssetId: asset.Id)),
            "Could not change the visible block.");
        var changed = Capture(frames);
        Require(changed == Color.DarkGreen.ToArgb() && renderer.BlockTileCacheBuilds > builds
            && renderer.BlockTileBitmapUploads > uploads, $"Changed tile pixel {changed:X8} or cache counters are stale.");
        var keyed = drawing.GetCelObjectIndices(layer, frames).Single();
        drawing.RemoveObjects([keyed]);
        Require(drawing.GetCelObjectIndices(layer, frames).Count == 0, "The edit did not remove the keyed placement.");
        drawing.RestoreSnapshot(undo);
        Require(Capture(frames) == Color.DarkSlateBlue.ToArgb(), "Undo did not restore the original terrain pixels.");
        var beforeReorder = renderer.BlockTileCacheBuilds;
        Require(project.TryMoveSceneLayer(scene.Id, middle.Id, 0), "Could not expose the interleaved layer.");
        Capture(frames, exposed: true);
        Require(renderer.BlockTileCacheBuilds > beforeReorder, "Layer reordering retained stale terrain passes.");
        var manifest = ProjectVaultStore.Save(project, Path.Combine(directory, "Large", "Large.v2dProject"));
        var restored = ProjectVaultStore.Load(manifest).Scenes.Single(s => s.Id == scene.Id);
        var source = restored.DrawingScene;
        var restoredLayer = Array.IndexOf(source.LayerIds, foreground.Id);
        var restoredKey = source.GetCelObjectIndices(restoredLayer, frames).Single();
        var keys = Enumerable.Range(1, frames).Select(frame => source.GetCelObjectIndices(restoredLayer, frame).Single())
            .Where(index => source.TryGetBitmapObjectData(index, out var placement) && placement.ImageAssetId == asset.Id
                && source.TryGetObjectDistortionsView(index, out _)).Distinct().Count();
        var faces = source.GetActiveObjectIndices(frames).ToArray().Count(index =>
            source.TryGetBitmapObjectData(index, out var data) && data.BlockGridKey is >= 0);
        Require(faces == LargeTerrainFaces && keys == frames && restored.BlockGrid is not null
            && restored.Instances.Single().Id == instance.Id && source.SetObjectDistortions(restoredKey, [])
            && source.TryGetObjectDistortions(source.GetCelObjectIndices(restoredLayer, frames - 1).Single(), out _),
            "Reopened artwork lost its editable bitmap, independent Cels, symbol or terrain.");
        Console.WriteLine($"minecraft_editability faces={faces} keys={keys} texture=true undo=true reorder=true reopen=true");
    }
}
