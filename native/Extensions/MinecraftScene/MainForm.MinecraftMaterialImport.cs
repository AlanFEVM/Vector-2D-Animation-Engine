namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private sealed record BlockImport(SceneBlockGrid Grid, MinecraftCatalogTexture Texture,
        BlockGridMaterial Material, ImageAssetDefinition? Added, string? Source, int Index);

    private BlockImport? ImportMinecraftMaterial(SceneBlockGrid grid, MinecraftCatalogTexture texture)
    {
        try
        {
            if (grid.Palette.Count >= SceneBlockGrid.MaxMaterials) throw new InvalidDataException();
            var material = texture.Import(_project, out var added);
            var import = new BlockImport(grid, texture, material, added, added?.SourcePath, grid.Palette.Count);
            grid.AppendMaterial(material);
            _minecraftFrameGrid = null;
            return import;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            ReportMinecraftDepthEdit(string.Format(UiLocalization.T("Could not import block texture: {0}"), texture.Name));
            return null;
        }
    }

    private void RefreshMinecraftImport(BlockImport import, bool applied)
    {
        _minecraftFrameGrid = null;
        if (ActiveScene()?.BlockGrid == import.Grid)
        {
            _minecraftBlockMaterial = applied ? import.Index : import.Texture.Index;
            RefreshMinecraftMaterialOrder(import.Grid, _minecraftBlockMaterial);
            _nativeBlockPalette?.Select(_minecraftBlockMaterial);
            RefreshNativeExtensionInspector();
        }
        if (import.Added is not null) _libraryVaultPanel.RefreshProjectObjects();
    }

    private void RollbackMinecraftImport(BlockImport import)
    {
        import.Grid.UndoAppendMaterial(import.Material);
        if (_minecraftChunkEditor?.Grid == import.Grid && _minecraftClipboard?.Blocks.Any(edit => edit.Material == import.Index) == true)
            _minecraftClipboard = null;
        if (import.Added is { } asset) _project.TryRemoveImageAsset(asset.Id, out _);
        RefreshMinecraftImport(import, false);
    }

    private void PushMinecraftHistory(BlockImport? import, Action undo, Action redo)
    {
        if (import is null)
        {
            PushPanelHistory(new(_project, undo, redo));
            return;
        }
        PushPanelHistory(new(_project, () =>
        {
            undo();
            RollbackMinecraftImport(import);
        }, () =>
        {
            // Redo uses the project-owned copy, even if the extension has since changed.
            if (import.Added is { } asset)
            {
                if (!_project.TryAddImageAsset(asset.Id, asset.Name, import.Source, asset.ProjectRelativePath,
                    asset.Sha256, asset.PixelWidth, asset.PixelHeight, asset.NaturalPixelsPerUnit,
                    asset.ImportSettings, out var restored) || restored is null)
                    throw new InvalidOperationException(string.Format(UiLocalization.T("Could not import block texture: {0}"), import.Texture.Name));
                restored.OriginalSourcePath = asset.OriginalSourcePath;
            }
            import.Grid.AppendMaterial(import.Material);
            redo();
            RefreshMinecraftImport(import, true);
        }));
        RefreshMinecraftImport(import, true);
    }
}
