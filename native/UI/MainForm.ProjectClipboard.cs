namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private VectorProject? _stageClipboardProject;
    private bool _stageClipboardWasLastCopied;

    private bool HasForeignStageClipboard => _stageClipboardWasLastCopied
        && _stageClipboardProject is not null && !ReferenceEquals(_stageClipboardProject, _project);

    private void ClearStageClipboard()
    {
        _clipboardObjects.Clear();
        _clipboardDrawingObjectInstances.Clear();
        _stageClipboardProject = null;
        _stageClipboardWasLastCopied = false;
    }

    private bool PasteFromProjectClipboard(VectorProject source, PointF offset, bool preserveOverlap)
    {
        if (_clipboardObjects.Count > 0) EnsureSceneDrawingSurface();
        var scene = IsSceneCompositionContext() ? ActiveScene() : null;
        var drawing = scene is null ? ActiveDrawingObject() : null;
        var target = scene?.DrawingScene ?? _scene;
        var layer = scene is null ? target.ActiveLayer : Array.IndexOf(target.LayerIds, scene.ActiveLayerId);
        var acceptsArtwork = _clipboardObjects.Count == 0 || IsEditableDrawingContext();
        if (!acceptsArtwork || scene is null && drawing is null || _timeline.Context is SceneBlockChunkTimeline
            || layer < 0 || target.GetLayerKind(layer) != DrawingLayerKind.Drawing
            || !target.IsLayerEffectivelyVisible(layer) || target.IsLayerEffectivelyLocked(layer))
        {
            ShowProjectFileError("The copied content could not be pasted.",
                new InvalidOperationException(UiLocalization.T(!acceptsArtwork
                    ? "Switch to the 2D front view to paste drawing artwork."
                    : "Select a visible, unlocked content layer to paste.")));
            return false;
        }

        // File metadata is needed for rolling back a symbol import. Artwork alone only adds resources.
        VectorProject.LibraryHistoryState? previousLibrary = null;
        var addedImages = new List<string>();
        var addedSvgs = new List<string>();
        var wasDirty = _projectDirty;
        var pasted = false;
        Exception? failure = null;
        try
        {
            ClipboardDrawingObjectInstance[] instances = [];
            if (_clipboardDrawingObjectInstances.Count > 0)
            {
                var ids = _clipboardDrawingObjectInstances.Select(item => item.DrawingObjectId)
                    .Distinct(StringComparer.Ordinal).ToArray();
                var package = DrawingObjectSymbolPackageService.CreatePackage(source, ids);
                previousLibrary = _project.CaptureLibraryHistory();
                DrawingObjectSymbolPackageService.Import(_project, package, out var symbols);
                instances = _clipboardDrawingObjectInstances.Select(item =>
                    item with { DrawingObjectId = symbols[item.DrawingObjectId].Id }).ToArray();
            }

            var assetIds = ImportClipboardAssets(source, addedImages, addedSvgs);
            pasted = PasteStageClipboard(_clipboardObjects, instances, offset, preserveOverlap, layer, assetIds);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            failure = error;
        }
        finally
        {
            if (!pasted)
            {
                if (previousLibrary is not null) _project.RestoreLibraryHistory(previousLibrary);
                else
                {
                    foreach (var id in addedImages) _project.TryRemoveImageAsset(id, out _);
                    foreach (var id in addedSvgs) _project.TryRemoveExternalSvgAsset(id, out _);
                }
                SetProjectDirty(wasDirty);
            }
        }

        if (failure is not null) ShowProjectFileError("The copied content could not be pasted.", failure);
        if (pasted && (previousLibrary is not null || addedImages.Count > 0 || addedSvgs.Count > 0))
            RefreshDrawingObjectAssetPresentation();
        return pasted;
    }

    private Dictionary<string, string> ImportClipboardAssets(VectorProject source,
        List<string> addedImages, List<string> addedSvgs)
    {
        var imageIds = new HashSet<string>(StringComparer.Ordinal);
        var svgIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in _clipboardObjects)
        {
            if (item.BitmapData is { } bitmap) imageIds.Add(bitmap.ImageAssetId);
            if (item.Geometry is { } geometry && geometry.TryGetImportedSvgAssetId(item.GeometryIndex, out var svgId))
                svgIds.Add(svgId);
        }

        var assetIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in imageIds)
        {
            var original = source.FindImageAsset(id)
                ?? throw new InvalidDataException(UiLocalization.T("A copied object references a missing image library resource."));
            var asset = _project.FindEquivalentImageAsset(original.Sha256, original.PixelWidth, original.PixelHeight,
                original.NaturalPixelsPerUnit, original.ImportSettings);
            if (asset is null)
            {
                if (!_project.TryAddImageAssetFromSource(original.Name, original.SourcePath, original.Sha256,
                    original.PixelWidth, original.PixelHeight, original.NaturalPixelsPerUnit, original.ImportSettings,
                    out asset) || asset is null)
                    throw new InvalidDataException(string.Format(UiLocalization.T("Could not import the copied image: {0}"), original.Name));
                asset.OriginalSourcePath = "";
                addedImages.Add(asset.Id);
            }
            assetIds.Add(id, asset.Id);
        }

        foreach (var id in svgIds)
        {
            var original = source.FindExternalSvgAsset(id)
                ?? throw new InvalidDataException(UiLocalization.T("A copied object references a missing SVG library resource."));
            var asset = _project.ExternalSvgAssets.FirstOrDefault(candidate =>
                string.Equals(candidate.LastKnownSha256, original.LastKnownSha256, StringComparison.OrdinalIgnoreCase));
            if (asset is null)
            {
                if (!_project.TryAddExternalSvgAsset(original.Name, original.SourcePath, "", original.LastKnownSha256,
                    out asset) || asset is null)
                    throw new InvalidDataException(string.Format(UiLocalization.T("Could not import the copied SVG: {0}"), original.Name));
                asset.OriginalSourcePath = "";
                addedSvgs.Add(asset.Id);
            }
            assetIds.Add(id, asset.Id);
        }
        return assetIds;
    }
}
