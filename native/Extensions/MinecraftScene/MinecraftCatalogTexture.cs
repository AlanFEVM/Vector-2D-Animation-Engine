namespace VectorAnimationEngine;

// Catalog selections live outside the range of persisted grid indices until a stroke lands.
internal sealed record MinecraftCatalogTexture(int Index, string Name, string FilePath)
{
    private static readonly Lazy<MinecraftCatalogTexture[]> Catalog = new(Load);
    private readonly (int Emission, int Filter, string Suffix) _lighting = MinecraftLightMaterials.Read(Name, default);
    internal int Emission => _lighting.Emission;
    internal static IReadOnlyList<MinecraftCatalogTexture> All => Catalog.Value;

    internal static MinecraftCatalogTexture? Find(int index)
    {
        if (index < SceneBlockGrid.MaxMaterials) return null;
        var slot = index - SceneBlockGrid.MaxMaterials;
        return slot < All.Count ? All[slot] : null;
    }

    private static MinecraftCatalogTexture[] Load()
    {
        var folder = MinecraftSectionImport.DefaultTextureDirectory(AppContext.BaseDirectory);
        if (folder.Length == 0) return [];
        try
        {
            return Directory.EnumerateFiles(folder, "*.png")
                // The pack also contains thousands of internal light and occlusion masks.
                .Where(path => !Path.GetFileName(path).StartsWith('_')
                    && Path.GetFileNameWithoutExtension(path).Length is > 0 and <= 246)
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select((path, slot) => new MinecraftCatalogTexture(SceneBlockGrid.MaxMaterials + slot,
                    "minecraft:" + Path.GetFileNameWithoutExtension(path), path)).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static Rectangle FirstFrame(Image image) => new(0, 0, image.Width,
        image.Height % image.Width == 0 ? image.Width : image.Height);

    internal BlockGridMaterial Import(VectorProject project, out ImageAssetDefinition? added)
    {
        var opaque = !BlockGridMaterial.IsFlatGroundCover(Name);
        var texture = MinecraftSectionImport.ReadBlockTexture(FilePath, image =>
        {
            using var pixels = new Bitmap(image);
            var frame = FirstFrame(image);
            for (var y = 0; opaque && y < frame.Height; y++)
            for (var x = 0; x < frame.Width; x++)
                if (pixels.GetPixel(x, y).A < 255)
                {
                    opaque = false;
                    break;
                }
        });
        var names = project.ImageAssets.Select(asset => asset.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var asset = MinecraftSectionImport.ImportBlockTexture(project, texture, [Name], names, true, out var created);
        added = created ? asset : null;
        return new(Name, asset.Id, opaque) { LightEmission = Emission, LightFilter = _lighting.Filter };
    }
}
