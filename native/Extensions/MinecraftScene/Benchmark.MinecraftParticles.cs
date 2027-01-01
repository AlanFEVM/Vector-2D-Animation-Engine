namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void VerifyMinecraftParticleFrames(MinecraftSectionImport.Plan plan, string directory)
    {
        var project = new VectorProject();
        var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
        var grid = scene.BlockGrid!;
        var cell = new SceneBlockGrid.Cell(3, 0, 0);
        var material = grid.Get(cell);
        var textureId = grid.Palette[material].AssetId!;
        using var source = new Bitmap(project.FindImageAsset(textureId)!.SourcePath);
        var items = McParticleCatalog.Items;
        Require(items.Select(i => i.Id).Distinct().Count() == 122 && items.Count(i => i.Mode == "preset") == 6,
            "Incomplete particle catalog.");
        foreach (var item in items)
        {
            using var preview = new McParticleSimulation(new() { Id = item.Id }, source, 24);
            var first = preview.Frame(0);
            _ = preview.Frame(8);
            Require(first.Count > 0 && first.SequenceEqual(preview.Frame(0)), $"Particle seek changed {item.Id}.");
        }
        var config = new McParticleSettings { Id = "block_break", Seed = 124, Delay = 2,
            Duration = 12, Cracks = true, Drop = true };
        var effect = new McParticleEffect(config, 24, grid.ArtworkCenter(cell), grid.CellSize, textureId, null, 0);
        var before = scene.CreateLayerSnapshot();
        var previous = scene.Timeline.CreateSnapshot();
        foreach (var track in scene.Timeline.Tracks.ToArray())
            scene.Timeline.SetTrackDuration(track.Id, 41);
        MinecraftBlockEditing.ApplyKeyframedStroke(project, scene, grid, 26, 0, [new(cell, -1)]);
        var layer = scene.AddLayer(project, "Particles");
        scene.MoveLayer(project, layer.Id, 0);
        scene.ParticleColliders = [new(10, 20, 200, 300)];
        // Supply a known asset to isolate frame ownership from import settings.
        McParticleFrames.Write(scene, layer, effect, source, 24, _ => textureId);
        scene.SynchronizeTimelineTracks();
        Verify(scene);
        var path = ProjectVaultStore.Save(project, Path.Combine(directory, "Particles", "Particles.v2dProject"));
        var reopened = ProjectVaultStore.Load(path).Scenes.Single(s => s.Id == scene.Id);
        Verify(reopened);
        var changed = effect with { Settings = config with { Duration = 3, Drop = false } };
        McParticleFrames.Write(scene, layer, changed, source, 24, _ => textureId);
        Require(!scene.Timeline.EvaluateTargetExposure(layer.Id, 29).HasContent
            && scene.DrawingScene.GetCelObjectIndices(0, 26).Count == config.Count, "Particle replacement kept old Cels.");
        scene.RestoreLayerSnapshot(before);
        scene.Timeline.RestoreSnapshot(previous);
        Require(scene.FindLayer(layer.Id) is null && scene.ParticleColliders.Length == 0
            && grid.Get(cell) == material, "Particle rollback damaged the source.");

        void Verify(SceneDefinition owner)
        {
            var terrain = owner.BlockGrid!;
            var particles = owner.FindLayer(layer.Id)!;
            var index = Array.IndexOf(owner.DrawingScene.LayerIds, layer.Id);
            Require(terrain.GridAtFrame(owner.Timeline, 25).Get(cell) == material
                && terrain.GridAtFrame(owner.Timeline, 26).Get(cell) == -1, "Break leaked into an earlier exposure.");
            Require(owner.ParticleColliders is [{ X: 10, Height: 300 }] && particles.Particle?.Settings == config
                && particles.Particle.ContentStamp == McParticleFrames.Stamp(owner, particles), "Lost editable particle settings.");
            Require(!owner.Timeline.EvaluateTargetExposure(layer.Id, 23).HasContent
                && owner.DrawingScene.GetCelObjectIndices(index, 24).Count == 1
                && owner.DrawingScene.GetCelObjectIndices(index, 26).Count == config.Count + 1
                && owner.Timeline.EvaluateTargetExposure(layer.Id, 37).HasContent
                && !owner.Timeline.EvaluateTargetExposure(layer.Id, 38).HasContent, "Wrong particle exposure interval.");
        }
    }
}
