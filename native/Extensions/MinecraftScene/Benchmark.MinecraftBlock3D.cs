using System.Numerics;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void VerifyMinecraftBlock3D(string directory)
    {
        var source = Path.Combine(directory, "orientations.json");
        File.WriteAllText(source, """
            {"front":"minX","bounds":{"minX":0,"maxX":1,"minY":0,"maxY":1,"minZ":0,"maxZ":2},"blocks":[
              {"x":0,"y":0,"z":0,"id":"test:oak_log","props":{"lit":false,"axis":"x"}},
              {"x":0,"y":0,"z":1,"id":"test:oak_log","props":{"axis":"y","lit":false}},
              {"x":0,"y":0,"z":2,"id":"test:oak_log","props":{"axis":"x","lit":"false"}}]}
            """);
        var plan = MinecraftSectionImport.Prepare(source, directory, "", 16, false, default, editable: true);
        var project = new VectorProject();
        var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
        var manifest = ProjectVaultStore.Save(project, Path.Combine(directory, "Orientations", "States.v2dProject"));
        var grid = ProjectVaultStore.Load(manifest).Scenes.Single(s => s.Id == scene.Id).BlockGrid!;
        var x = grid.Palette[grid.Get(new(0, 1, 0))];
        var y = grid.Palette[grid.Get(new(1, 1, 0))];
        Require(grid.SectionFront == "minX" && x.BlockId == "test:oak_log" && x.BlockProperties == "axis=x,lit=false"
            && y.BlockProperties == "axis=y,lit=false" && x.AssetId is not null && x.AssetId == y.AssetId
            && grid.Get(new(0, 1, 0)) == grid.Get(new(2, 1, 0)), "Shared textures lost their distinct states on reopen.");

        var assets = Path.Combine(directory, "assets", "test");
        var states = Directory.CreateDirectory(Path.Combine(assets, "blockstates"));
        var models = Directory.CreateDirectory(Path.Combine(assets, "models", "block"));
        File.WriteAllText(Path.Combine(states.FullName, "oak_log.json"), """
            {"variants":{"axis=y":{"model":"test:block/child"},"axis=x":{"model":"test:block/child","x":90,"y":90}}}
            """);
        File.WriteAllText(Path.Combine(models.FullName, "child.json"), """
            {"parent":"test:block/base","textures":{"cap":"test:block/top"}}
            """);
        File.WriteAllText(Path.Combine(models.FullName, "base.json"), """
            {"ambientocclusion":false,"elements":[{"shade":false,"from":[0,0,0],"to":[16,16,16],"faces":{"up":{"texture":"#cap","cullface":"up"}}}]}
            """);
        using var resources = new MinecraftBlockModels(directory);
        var cap = resources.Resolve(x.BlockId!, x.BlockProperties!, 0).Single();
        Require(cap.Texture == "test:block/top" && cap.CullFace == Vector3.UnitX && !cap.Shade && !cap.AmbientOcclusion
            && MinecraftChunkSpace.Orient(cap.CullFace, grid.SectionFront) == -Vector3.UnitZ
            && resources.Resolve(y.BlockId!, y.BlockProperties!, 0).Single().CullFace == Vector3.UnitY,
            "Variant, model inheritance or section rotation was lost.");
        var space = MinecraftChunkSpace.For(grid, default);
        Require(space.Size == new Vector3(3, 2, 2) && space.At(new(.5f, .5f, 1.5f)) == new SceneBlockGrid.Cell(0, 1, 0),
            "Partial chunk coordinates do not match the section.");
        using var mesh = new MinecraftBlockMesh(grid, space, _ => null, resources);
        mesh.Build();
        Require(mesh.Pick(new(1.5f, 4, 1.5f), -Vector3.UnitY) is { Cell: { X: 1, Y: 1, Depth: 0 } }
            && mesh.Pick(new(.5f, 4, 1.5f), -Vector3.UnitY) is null, "Picking ignored model orientation.");

        var camera = MinecraftBlockCamera.Create(space.Size, new(900, 560), .58f, .48f, .008f, new(.6f, -.4f));
        var capCenter = new Vector3(1.5f, 1, 1.5f);
        var clip = Vector4.Transform(new Vector4(capCenter, 1), camera.ViewProjection);
        var (eye, direction) = camera.Ray(new(450 * (1 + clip.X / clip.W), 280 * (1 - clip.Y / clip.W)));
        Require(clip.Z > 0 && clip.Z < clip.W && mesh.Pick(eye, direction) is { } hit
            && Vector3.Distance(hit.Position, capCenter) < .0001f,
            "The perspective mouse ray missed a projected face after panning.");

        var cave = new SceneBlockGrid(new()
        {
            Columns = 3, Rows = 3, SectionDepth = 3, CellPixels = 16, ProceduralLighting = true, LightDepth = 3,
            Layers = new() { [0] = "rock", [1] = "rock", [2] = "rock" }, Palette = [new("stone", null, true)],
            Positions = [10, 12, 16], Materials = [0, 0, 0]
        });
        var floor = new SceneBlockGrid.Cell(1, 2, 1);
        var roof = new SceneBlockGrid.Cell(1, 0, 1);
        var solids = new HashSet<SceneBlockGrid.Cell> { floor, roof, new(0, 1, 1) };
        var caveSpace = MinecraftChunkSpace.For(cave, default);
        var daylight = new MinecraftBlockLighting(cave, caveSpace, solids);
        var shadow = daylight.Light(floor, Vector3.UnitY, 0, new Vector3(0, 1, 0));
        var open = daylight.Light(floor, Vector3.UnitY, 0, new Vector3(1, 1, 0));
        Require(shadow.X < open.X && open.X < daylight.Light(roof, Vector3.UnitY, 0).X,
            "The wall and roof must shade the floor, with stronger occlusion in the corner.");
        cave.SetLight(new(1, 1, 1), 15);
        var lit = new MinecraftBlockLighting(cave, caveSpace, solids).Light(floor, Vector3.UnitY, 0);
        Require(lit.X > open.X && lit.X > lit.Z, "A light point in air must warm the surface below it.");

        var plants = new SceneBlockGrid(new()
        {
            Columns = 2, Rows = 1, SectionDepth = 1, CellPixels = 16, Layers = new() { [0] = "plants" },
            Palette = [new("minecraft:short_grass", null, false), new("minecraft:pink_petals", null, false)],
            Positions = [0, 1], Materials = [0, 1]
        });
        using var ground = new MinecraftBlockMesh(plants, MinecraftChunkSpace.For(plants, default), _ => null, null);
        ground.Build();
        Require(ground.Pick(new(.25f, .5f, 2), -Vector3.UnitZ) is { Position.Z: > .74f and < .76f }
            && ground.Pick(new(.25f, .5f, -1), Vector3.UnitZ) is { Position.Z: > .24f and < .26f }
            && ground.Pick(new(1.5f, 2, .5f), -Vector3.UnitY) is { Position.Y: > 0 and < .01f },
            "Grass must be crossed and petals must be flush with the ground.");
    }
}
