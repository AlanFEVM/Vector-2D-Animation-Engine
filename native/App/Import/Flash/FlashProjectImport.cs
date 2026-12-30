namespace VectorAnimationEngine;

/// <summary>Source routing for the editor and its interaction probe. Batch validation uses FlashDocumentImporter.Load.</summary>
internal static class FlashProjectImport
{
    internal static FlashDocumentImportResult Load(string sourcePath, IProgress<FlashParseProgress>? progress = null,
        bool animationOnly = false)
    {
        var extension = Path.GetExtension(sourcePath);
        if (extension.Equals(".fla", StringComparison.OrdinalIgnoreCase))
        {
            FlashLegacyConversionBridge.ValidateOutputIfPresent(sourcePath);
            return FlashDocumentImporter.LoadQ0Fla(sourcePath, progress);
        }
        if (!extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
            return FlashDocumentImporter.LoadDirect(sourcePath, animationOnly, progress);

        FlashVisualConversionBridge.ValidateOutputIfPresent(sourcePath);
        var bundle = AnimationBundleImporter.Load(sourcePath);
        return new(bundle.Project, bundle.Name, bundle.Fps, bundle.FrameCount,
            bundle.Width / VectorUnits.UnitsPerPixel, bundle.Height / VectorUnits.UnitsPerPixel,
            [new FlashImportDiagnostic("visual-animation-baked", bundle.Name,
                UiLocalization.T("Visual frames are imported as whole SVG objects. Original library structure, editable tweens, audio, and scripts are not retained."))]);
    }

    internal static string SaveNewProject(FlashDocumentImportResult imported, string directory)
    {
        directory = ValidateDestination(directory);
        var name = ProjectVaultStore.SafeProjectFileName(imported.Name).TrimEnd('.', ' ');
        return ProjectVaultStore.Save(imported.Project, Path.Combine(directory, name + ProjectVaultStore.ProjectExtension));
    }

    internal static string ValidateDestination(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory))
            throw new InvalidDataException(UiLocalization.T("Choose an empty folder for the new V2D project."));
        directory = Path.GetFullPath(directory);
        FlashBridgeFiles.EnsureSafePath(directory, "The V2D project folder cannot cross a reparse point.");
        if (File.Exists(directory) || (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any()))
            throw new InvalidDataException(UiLocalization.T("Choose an empty folder for the new V2D project."));
        return directory;
    }
}
