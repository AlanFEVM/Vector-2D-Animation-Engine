﻿﻿﻿﻿namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private readonly ImageInspectorPanel _imageInspector = new() { Visible = false };
    private uint? _internalClipboardSequence;
    private readonly Dictionary<string, string> _imageContentHashes = new(StringComparer.OrdinalIgnoreCase);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private bool TryPasteClipboardImage()
    {
        if (ContainsFocusedEditor(this)) return false;
        var sequence = GetClipboardSequenceNumber();
        if (sequence != 0 && _internalClipboardSequence == sequence) return false;
        _internalClipboardSequence = null;
        _clipboardObjects.Clear();
        _clipboardDrawingObjectInstances.Clear();
        _timelineClipboard = null;
        if (_playing || HasActiveCanvasPointerInteraction() || _materialEditSession is not null) return true;
        try
        {
            var clipboard = Clipboard.GetDataObject();
            return TryPasteClipboardFiles(clipboard) || PasteClipboardImage(clipboard);
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.ExternalException
            or ArgumentException or IOException or InvalidDataException or OutOfMemoryException
            or NotSupportedException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Error("Unable to paste clipboard resource.", exception);
            ShowImageAssetError("The image could not be pasted.", exception.Message);
            return true;
        }
    }

    private bool PasteClipboardImage(IDataObject? clipboard)
    {
        if (_playing || HasActiveCanvasPointerInteraction() || _materialEditSession is not null) return true;
        using var image = ReadClipboardImage(clipboard);
        if (image is null) return false;
        if (!EnsureImagePlacementAllowed()) return true;
        if (!BitmapImageFormats.TryValidateDecodedBudget(image.Width, image.Height, out var error))
        {
            ShowImageAssetError("The image could not be pasted.", error);
            return true;
        }

        var contentHash = ClipboardImageContentHash(image);
        if (_imageContentHashes.Count >= VectorProject.MaxImageAssetCount) _imageContentHashes.Clear();
        foreach (var candidate in _project.ImageAssets)
        {
            if (candidate.PixelWidth != image.Width || candidate.PixelHeight != image.Height) continue;
            var path = ResolveImageAssetPath(candidate);
            if (path is null) continue;
            try
            {
                // Key the cache by actual file content, so replacing/relinking an asset
                // cannot reuse a stale identity. Compare source pixels before import settings.
                var fileHash = BitmapImageRasterizer.ComputeSha256(path);
                if (!_imageContentHashes.TryGetValue(fileHash, out var candidateHash))
                {
                    using var decoded = Image.FromFile(path);
                    using var bitmap = CloneClipboardImage(decoded);
                    candidateHash = ClipboardImageContentHash(bitmap);
                    _imageContentHashes[fileHash] = candidateHash;
                }
                if (candidateHash != contentHash) continue;
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.ExternalException
                or ArgumentException or IOException or InvalidDataException or OutOfMemoryException)
            {
                AppLog.Warn($"Unable to compare image asset for clipboard reuse: {candidate.Name}: {exception.Message}");
                continue;
            }
            PlaceImageAsset(candidate.Id);
            return true;
        }

        var directory = ProjectTemporaryResources.Ensure(_project.Id);
        var sourcePath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".png");
        ImageAssetDefinition? asset = null;
        var placed = false;
        try
        {
            image.Save(sourcePath, System.Drawing.Imaging.ImageFormat.Png);
            var settings = BitmapImageImportSettings.Default with { PixelsPerUnit = 96 };
            var sourceHash = BitmapImageRasterizer.ComputeSha256(sourcePath);
            if (!_project.TryAddImageAssetFromSource(UiLocalization.T("Clipboard Image"), sourcePath,
                    sourceHash, image.Width, image.Height, 96,
                    settings, out asset) || asset is null)
            {
                ShowImageAssetError("The image could not be pasted.",
                    UiLocalization.T("The image metadata is invalid or the library is full."));
                return true;
            }
            placed = PlaceImageAsset(asset.Id);
            if (placed)
            {
                _imageContentHashes[sourceHash] = contentHash;
                _libraryVaultPanel.RefreshProjectObjects();
            }
            return true;
        }
        finally
        {
            try
            {
                if (!placed && asset is not null)
                {
                    _project.TryRemoveImageAsset(asset.Id, out _);
                    _libraryVaultPanel.RefreshProjectObjects();
                }
            }
            finally
            {
                DeleteClipboardStagingFile(sourcePath);
            }
        }
    }

    private static string ClipboardImageContentHash(Bitmap image)
    {
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256);
        hash.AppendData(BitConverter.GetBytes(image.Width));
        hash.AppendData(BitConverter.GetBytes(image.Height));
        var pixels = image.LockBits(new Rectangle(0, 0, image.Width, image.Height),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[checked(image.Width * 4)];
            for (var y = 0; y < image.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(pixels.Scan0, y * pixels.Stride), row, 0, row.Length);
                hash.AppendData(row);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally { image.UnlockBits(pixels); }
    }

    private static Bitmap CloneClipboardImage(Image image)
    {
        if (!BitmapImageFormats.TryValidateDecodedBudget(image.Width, image.Height, out var error))
            throw new InvalidDataException(error);
        return new Bitmap(image);
    }

    private void UpdateImageInspector(int[] selection)
    {
        var asset = selection.Length == 1 && !_stage.IsBlockChunkSelectionMember(selection[0])
            && _scene.TryGetBitmapObjectData(selection[0], out var bitmap)
            ? FindImageAsset(bitmap.ImageAssetId) : null;
        _imageInspector.Visible = asset is not null;
        if (asset is null)
        {
            _imageInspector.SetState(null);
            _objectInspector.SetImagePreview(false, null, BitmapSampling.Linear);
            return;
        }
        var preview = _inspectorCategory == InspectorCategory.None ? ResolveBitmapImageRaster(asset.Id) : null;
        _objectInspector.SetImagePreview(true, preview, ResolveBitmapImageSampling(asset.Id));
        var settings = asset.ImportSettings;
        var decoded = settings.ResolveStoredPixelSize(asset.PixelSize);
        var crop = settings.ResolveCropPixelBounds(asset.PixelWidth, asset.PixelHeight);
        var isCropped = settings.CropX != 0 || settings.CropY != 0
            || settings.CropWidth != 1 || settings.CropHeight != 1;
        _imageInspector.SetState(new(asset.Id, asset.Name)
        {
            SourcePath = asset.SourcePath,
            SourceResolution = $"{asset.PixelWidth} × {asset.PixelHeight} px",
            DisplayMode = UiLocalization.T(settings.FilterMode == ImageFilterMode.Point ? "Pixel art" : "Smooth"),
            FilterMode = settings.FilterMode,
            CanEdit = !_playing,
            PixelsPerUnit = settings.PixelsPerUnit.ToString(),
            MaximumResolution = $"{settings.MaxSize} px",
            DecodedResolution = $"{decoded.Width:0} × {decoded.Height:0} px",
            KeepTransparency = UiLocalization.T(settings.AlphaSource == ImageAlphaSource.FromInput ? "Yes" : "No"),
            Crop = isCropped ? $"{UiLocalization.T("Yes")} · {crop.X}, {crop.Y} · {crop.Width} × {crop.Height} px"
                : UiLocalization.T("No"),
            FlipHorizontal = UiLocalization.T(settings.FlipHorizontal ? "Yes" : "No"),
            FlipVertical = UiLocalization.T(settings.FlipVertical ? "Yes" : "No")
        });
    }

    private void ImportImageAsset()
    {
        if (!EnsureImagePlacementAllowed()) return;
        using var dialog = CreateImageAssetDialog("Import Image");
        dialog.Multiselect = true;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ImportImageAssetsFromFiles(dialog.FileNames);
    }

    /// <summary>
    /// Imports image files dropped onto the asset library. The library shows the import
    /// settings dialog only for the first file and reuses that configuration for the rest,
    /// so dragging a folder of sprites is one gesture instead of one dialog per file.
    /// Files the project already references by the same source path are skipped.
    /// </summary>
    private void ImportImageAssetsFromFiles(IReadOnlyList<string> fileNames, PointF? dropPosition = null)
    {
        if (fileNames.Count == 0) return;
        if (!EnsureImagePlacementAllowed()) return;
        var existingAssets = dropPosition.HasValue
            ? fileNames.Select(FindDroppedImageFileAsset).OfType<ImageAssetDefinition>().Select(asset => asset.Id).ToArray()
            : Array.Empty<string>();
        using var progress = new ImageImportProgressDialog(fileNames.Count);
        ImageImportBatchResult? result = null;
        progress.Shown += async (_, _) =>
        {
            try
            {
                result = await ImportImageAssetsBatchAsync(fileNames,
                    entries =>
                    {
                        var first = entries[0];
                        using var settings = new ImageImportSettingsDialog(
                            UiLocalization.T("Image Import Settings"), first.Name,
                            first.PixelWidth, first.PixelHeight, first.NaturalPixelsPerUnit,
                            BitmapImageImportSettings.Default,
                            first.Path, batchCount: entries.Count, batchFiles: entries);
                        return settings.ShowDialog(progress) == DialogResult.OK
                            ? new ImageBatchImportSelection(settings.SharedSettings, settings.RemainingBatchFiles,
                                settings.AutomaticDisplay, settings.BatchSettings)
                            : null;
                    }, progress.Report, () => progress.CancellationRequested);
            }
            catch (Exception exception)
            {
                AppLog.Error("Unable to finish image batch import.", exception);
                ShowImageAssetError("The image could not be imported.", exception.Message);
            }
            finally
            {
                progress.Complete();
            }
        };
        progress.ShowDialog(this);
        if (result is null) return;
        var autoPlaced = dropPosition.HasValue
            ? !result.Cancelled && PlaceLibraryAssets(new(_project.Id, [],
                existingAssets.Concat(result.ImportedAssetIds).Distinct(StringComparer.Ordinal).ToArray(), []), dropPosition)
            : CompleteImageBatchPlacement(result.ImportedAssetIds, result.PlacementCandidateCount);
        var summary = string.Format(
            UiLocalization.T("Imported: {0}\nSkipped: {1}\nFailed: {2}\nNot processed: {3}"),
            result.Imported, result.Skipped, result.Failed,
            fileNames.Count - result.Imported - result.Skipped - result.Failed);
        if (result.Cancelled) summary = UiLocalization.T("Image import cancelled.") + "\n\n" + summary;
        if (result.Imported > 0 && !autoPlaced && !dropPosition.HasValue)
            summary += "\n\n" + string.Format(UiLocalization.T(
                "Images were added to the library only (auto-place limit: {0}). Select assets in the library and drag them onto the stage to place them."),
                _applicationSettings.ImageImportAutoPlaceLimit);
        if (result.Errors.Count > 0) summary += "\n\n" + string.Join("\n", result.Errors);
        ModernMessageDialog.Show(this, summary, UiLocalization.T("Images"), MessageBoxButtons.OK,
            result.Failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        AppLog.Info($"Image batch import: {result.Imported} imported, {result.Skipped} skipped, "
            + $"{result.Failed} failed, cancelled={result.Cancelled}.");
    }

    private sealed record ImageImportBatchResult(
        int Imported, int Skipped, int Failed, bool Cancelled, IReadOnlyList<string> Errors,
        IReadOnlyList<string> ImportedAssetIds, int PlacementCandidateCount);

    private async Task<ImageImportBatchResult> ImportImageAssetsBatchAsync(
        IReadOnlyList<string> fileNames,
        Func<IReadOnlyList<ImageBatchFile>, ImageBatchImportSelection?> chooseSettings,
        Action<int, int, string> report,
        Func<bool> cancellationRequested)
    {
        var imported = 0;
        var skipped = 0;
        var failed = 0;
        var cancelled = false;
        var errors = new List<string>();
        var importedAssetIds = new List<string>();
        var placementCandidateCount = 0;
        var existingPaths = new HashSet<string>(_project.ImageAssets.SelectMany(asset => new[] { asset.OriginalSourcePath, asset.SourcePath }),
            StringComparer.OrdinalIgnoreCase);
        var prepared = new Dictionary<string, (ImageFileProbe Probe, string Sha256, ImageFilterMode SuggestedFilter)>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<string>();
        _libraryVaultPanel.BeginProjectObjectUpdate();
        try
        {
            // Probe every file before the settings dialog opens so the batch preview can
            // switch between images and let the user remove files before importing.
            for (var index = 0; index < fileNames.Count; index++)
            {
                if (cancellationRequested()) { cancelled = true; break; }
                var fileName = fileNames[index];
                report(index, fileNames.Count, fileName);
                try
                {
                    var fullPath = Path.GetFullPath(fileName);
                    if (existingPaths.Contains(fullPath) || prepared.ContainsKey(fullPath))
                    {
                        // Same file twice in one batch: already imported or already pending.
                        skipped++;
                    }
                    else
                    {
                        prepared[fullPath] = await Task.Run(() => PrepareImageImport(fullPath));
                        pending.Add(fullPath);
                    }
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException
                    or NotSupportedException or UnauthorizedAccessException
                    or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
                {
                    failed++;
                    var detail = $"{fileName}: {exception.Message}";
                    if (errors.Count < 5) errors.Add(detail);
                    AppLog.Warn($"Image batch import failed: {detail}");
                }
                report(index + 1, fileNames.Count, fileName);
                await Task.Yield();
            }
            if (!cancelled && fileNames.Count > 0)
            {
                report(fileNames.Count, fileNames.Count, fileNames[^1]);
                await Task.Yield();
            }

            BitmapImageImportSettings? sharedSettings = null;
            IReadOnlyDictionary<string, BitmapImageImportSettings>? perFileSettings = null;
            var automaticDisplay = false;
            List<string> remaining = pending;
            if (!cancelled && pending.Count > 0)
            {
                if (cancellationRequested())
                {
                    cancelled = true;
                }
                else
                {
                    var entries = pending.Select(fullPath =>
                    {
                        var probe = prepared[fullPath].Probe;
                        return new ImageBatchFile(fullPath, Path.GetFileName(fullPath),
                            probe.PixelWidth, probe.PixelHeight, probe.NaturalPixelsPerUnit, prepared[fullPath].SuggestedFilter);
                    }).ToList();
                    var chosen = chooseSettings(entries);
                    if (chosen is null)
                    {
                        cancelled = true;
                    }
                    else
                    {
                        sharedSettings = chosen.Settings;
                        perFileSettings = chosen.PerFileSettings;
                        automaticDisplay = chosen.AutomaticDisplay;
                        var remainingSet = new HashSet<string>(chosen.RemainingFiles, StringComparer.OrdinalIgnoreCase);
                        remaining = pending.Where(remainingSet.Contains).ToList();
                        placementCandidateCount = remaining.Count;
                        skipped += pending.Count - remaining.Count;
                    }
                }
            }

            if (!cancelled && sharedSettings is not null)
            {
                for (var index = 0; index < remaining.Count; index++)
                {
                    if (cancellationRequested()) { cancelled = true; break; }
                    var fullPath = remaining[index];
                    report(index, remaining.Count, fullPath);
                    try
                    {
                        if (!CanPlaceImage()) throw new InvalidOperationException(
                            UiLocalization.T("The image metadata is invalid or the library is full."));
                        var settings = perFileSettings is not null && perFileSettings.TryGetValue(fullPath, out var fileSettings)
                            ? fileSettings : sharedSettings.Value;
                        if (automaticDisplay) settings = settings with { FilterMode = prepared[fullPath].SuggestedFilter };
                        var asset = RegisterImageAsset(prepared[fullPath].Probe, settings,
                            prepared[fullPath].Sha256, deferRefresh: true, showError: detail =>
                                throw new InvalidDataException(detail));
                        if (asset is not null)
                        {
                            existingPaths.Add(fullPath);
                            importedAssetIds.Add(asset.Id);
                            imported++;
                        }
                    }
                    catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException
                        or NotSupportedException or UnauthorizedAccessException
                        or System.Runtime.InteropServices.ExternalException or OutOfMemoryException
                        or InvalidOperationException)
                    {
                        failed++;
                        var detail = $"{fullPath}: {exception.Message}";
                        if (errors.Count < 5) errors.Add(detail);
                        AppLog.Warn($"Image batch import failed: {detail}");
                    }
                    report(index + 1, remaining.Count, fullPath);
                    await Task.Yield();
                }
                if (!cancelled && remaining.Count > 0)
                {
                    report(remaining.Count, remaining.Count, remaining[^1]);
                    await Task.Yield();
                }
            }
        }
        finally
        {
            _libraryVaultPanel.EndProjectObjectUpdate();
        }
        return new ImageImportBatchResult(imported, skipped, failed, cancelled, errors, importedAssetIds, placementCandidateCount);
    }

    private static (ImageFileProbe Probe, string Sha256, ImageFilterMode SuggestedFilter) PrepareImageImport(string fullPath)
    {
        if (!BitmapImageRasterizer.TryProbe(fullPath, out var width, out var height,
                out var pixelsPerUnit, out var error)) throw new InvalidDataException(error);
        return (new ImageFileProbe(fullPath, width, height, pixelsPerUnit),
            BitmapImageRasterizer.ComputeSha256(fullPath), ImageDisplayDetector.Detect(fullPath));
    }

    /// <summary>
    /// Imports a dragged image file and places it at the drop point. An already-imported
    /// file is reused instead of creating a duplicate library entry, so dragging the same
    /// image twice keeps one asset and simply adds another placement.
    /// </summary>
    private void PlaceDroppedImageFile(
        string fileName,
        ImageAssetDefinition? knownAsset,
        PointF center)
    {
        if (!EnsureImagePlacementAllowed()) return;
        var asset = knownAsset ?? ImportImageAssetFromPath(fileName, showSettingsDialog: true);
        if (asset is null) return;
        PlaceImageAsset(asset.Id, center);
    }

    private void ImportImageAssetFromPath(string fileName) =>
        _ = ImportImageAssetFromPath(fileName, showSettingsDialog: true);

    private ImageAssetDefinition? ImportImageAssetFromPath(string fileName, bool showSettingsDialog)
    {
        if (!CanPlaceImage()) return null;
        if (!TryProbeImageFile(fileName, out var probe)) return null;

        var settings = BitmapImageImportSettings.Default;
        if (showSettingsDialog)
        {
            // Import settings are chosen before the asset is registered, so a cancelled or
            // invalid configuration never leaves a half-created library entry behind.
            using var settingsDialog = new ImageImportSettingsDialog(
                UiLocalization.T("Image Import Settings"),
                Path.GetFileName(probe.FullPath),
                probe.PixelWidth,
                probe.PixelHeight,
                probe.NaturalPixelsPerUnit,
                BitmapImageImportSettings.Default, probe.FullPath);
            if (settingsDialog.ShowDialog(this) != DialogResult.OK) return null;
            settings = settingsDialog.Settings;
        }

        return RegisterImageAsset(probe, settings);
    }

    private readonly record struct ImageFileProbe(
        string FullPath,
        int PixelWidth,
        int PixelHeight,
        float NaturalPixelsPerUnit);

    private bool TryProbeImageFile(string fileName, out ImageFileProbe probe)
    {
        probe = default;
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(fileName);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            ShowImageAssetError("The image could not be imported.", exception.Message);
            return false;
        }

        if (!BitmapImageRasterizer.TryProbe(
                fullPath,
                out var pixelWidth,
                out var pixelHeight,
                out var naturalPixelsPerUnit,
                out var error))
        {
            ShowImageAssetError("The image could not be imported.", error);
            return false;
        }

        probe = new ImageFileProbe(fullPath, pixelWidth, pixelHeight, naturalPixelsPerUnit);
        return true;
    }

    private ImageAssetDefinition? RegisterImageAsset(
        ImageFileProbe probe,
        BitmapImageImportSettings settings,
        string? preparedSha256 = null,
        bool deferRefresh = false,
        Action<string>? showError = null)
    {
        showError ??= detail => ShowImageAssetError("The image could not be imported.", detail);
        var decodedSize = settings.ResolveStoredPixelSize(new SizeF(probe.PixelWidth, probe.PixelHeight));
        if (!BitmapImageFormats.TryValidateDecodedBudget(
                Math.Max(1, (int)decodedSize.Width),
                Math.Max(1, (int)decodedSize.Height),
                out var error))
        {
            showError(error);
            return null;
        }

        string sha256;
        try
        {
            sha256 = preparedSha256 ?? BitmapImageRasterizer.ComputeSha256(probe.FullPath);
        }
        catch (Exception exception)
        {
            showError(exception.Message);
            return null;
        }

        if (!_project.TryAddImageAssetFromSource(
                ImageAssetDisplayName(probe.FullPath),
                probe.FullPath,
                sha256,
                probe.PixelWidth,
                probe.PixelHeight,
                probe.NaturalPixelsPerUnit,
                settings,
                out var asset)
            || asset is null)
        {
            showError(UiLocalization.T("The image metadata is invalid or the library is full."));
            return null;
        }

        if (!deferRefresh) _libraryVaultPanel.RefreshProjectObjects();
        AppLog.Info(
            $"Imported image asset: {asset.Name} ({asset.PixelWidth}x{asset.PixelHeight}) from {probe.FullPath}");
        return asset;
    }

    private bool PlaceImageAsset(string assetId, PointF? center = null)
    {
        var asset = FindImageAsset(assetId);
        if (asset is null)
        {
            ShowImageAssetError("The image is missing.", assetId);
            return false;
        }
        if (!EnsureImagePlacementAllowed()) return false;

        var path = ResolveImageAssetPath(asset);
        if (path is null)
        {
            ShowImageAssetError("The image is missing.", asset.ProjectRelativePath);
            return false;
        }

        Cursor = Cursors.WaitCursor;
        VectorSceneSnapshot? snapshot = null;
        try
        {
            // Decode before mutating so an unreadable file cannot leave a bitmap object
            // pointing at pixels the renderers can never resolve.
            var raster = BitmapImageRasterizer.Decode(path, asset.ImportSettings);
            if (!CanPlaceImage()) return false;

            var viewport = _stage.VisibleWorldBounds();
            var placement = center ?? new PointF(
                viewport.Left + viewport.Width * 0.5f,
                viewport.Top + viewport.Height * 0.5f);
            var data = new BitmapObjectData
            {
                ImageAssetId = asset.Id,
                // The stored decode can be smaller than the source under MaxSize or the
                // power-of-two rule, so the quad follows the decoded aspect ratio.
                PlacedSize = ScalePlacedSizeForDecode(asset.ResolvePlacedSize(), asset, raster)
            };
            if (!data.IsValid)
            {
                ShowImageAssetError("The image could not be placed.", "The placement metadata is invalid.");
                return false;
            }

            snapshot = CreateCanvasMutationSnapshot(affectedLayers: [_scene.ActiveLayer]);
            var objectIndex = _scene.AddBitmapObject(_scene.ActiveLayer, placement, data);
            if (objectIndex < 0)
            {
                RestoreCanvasMutationSnapshot(snapshot);
                ShowImageAssetError("The image could not be placed.", "The active layer rejected the object.");
                return false;
            }

            PushUndoSnapshot(snapshot);
            SetSelection(objectIndex);
            _hierarchyPanel.RefreshScene();
            UpdateInspector();
            _stage.Invalidate();
            if (IsSceneMaskEditing()) RebuildDrawingObjectUnderlay();
            AppLog.Info($"Placed image asset: {asset.Name} at {placement.X:0.##},{placement.Y:0.##}");
            return true;
        }
        catch (Exception exception)
        {
            if (snapshot is not null) RestoreCanvasMutationSnapshot(snapshot);
            AppLog.Error($"Unable to place image: {asset.Name}", exception);
            ShowImageAssetError("The image could not be placed.", exception.Message);
            return false;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private bool CanFitBitmapToCanvas(int objectIndex)
    {
        if ((uint)objectIndex >= _scene.ObjectCount
            || _scene.ShapeKind[objectIndex] != ShapeKind.Bitmap
            || !_scene.TryGetBitmapObjectData(objectIndex, out _)) return false;
        var canvasWidth = _stage.CanvasWorldWidth;
        var canvasHeight = _stage.CanvasWorldHeight;
        return canvasWidth > 0 && canvasHeight > 0
            && (_scene.Width[objectIndex] > canvasWidth || _scene.Height[objectIndex] > canvasHeight);
    }

    private void FitSelectedBitmapsToCanvas()
    {
        if (_playing || HasActiveCanvasPointerInteraction() || IsShotDirectorContext()) return;
        var targets = SelectedActiveDrawingObjectIndices()
            .Where(index => CanFitBitmapToCanvas(index))
            .ToArray();
        if (targets.Length == 0) return;

        var canvasWidth = _stage.CanvasWorldWidth;
        var canvasHeight = _stage.CanvasWorldHeight;
        if (canvasWidth <= 0 || canvasHeight <= 0) return;

        var snapshot = CreateCanvasMutationSnapshot(targets);
        var changed = false;
        foreach (var objectIndex in targets)
        {
            var scale = Math.Min(canvasWidth / Math.Max(1f, _scene.Width[objectIndex]),
                canvasHeight / Math.Max(1f, _scene.Height[objectIndex]));
            if (!float.IsFinite(scale) || scale >= 1f) continue;
            var width = Math.Max(1f, VectorUnits.Quantize(_scene.Width[objectIndex] * scale));
            var height = Math.Max(1f, VectorUnits.Quantize(_scene.Height[objectIndex] * scale));
            if (width >= _scene.Width[objectIndex] && height >= _scene.Height[objectIndex]) continue;
            _scene.Width[objectIndex] = width;
            _scene.Height[objectIndex] = height;
            if (_scene.TryGetBitmapObjectData(objectIndex, out var data))
            {
                _scene.TryUpdateBitmapObject(objectIndex, data.WithPlacedSize(new SizeF(width, height)));
            }
            changed = true;
        }

        if (!changed) return;
        PushUndoSnapshot(snapshot);
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
        AppLog.Info($"Fit {targets.Length} bitmap placement(s) to the canvas.");
    }

    /// <summary>
    /// Keeps placement independent of decode density while preserving legacy aspect changes.
    /// </summary>
    private static SizeF ScalePlacedSizeForDecode(
        SizeF placedSize,
        ImageAssetDefinition asset,
        BitmapImageRaster raster)
    {
        if (asset.PixelWidth <= 0 || asset.PixelHeight <= 0) return placedSize;
        var crop = asset.ImportSettings.ResolveCropPixelBounds(asset.PixelWidth, asset.PixelHeight);
        var scale = Math.Min(
            raster.PixelWidth / (float)crop.Width,
            raster.PixelHeight / (float)crop.Height);
        if (scale <= 0 || !float.IsFinite(scale)) return placedSize;
        // Resolution limits affect pixel density, not the object's size. Preserve only
        // legacy aspect changes caused by independent power-of-two axis rounding.
        return new SizeF(
            Math.Max(1, VectorUnits.Quantize(placedSize.Width * raster.PixelWidth / crop.Width / scale)),
            Math.Max(1, VectorUnits.Quantize(placedSize.Height * raster.PixelHeight / crop.Height / scale)));
    }

    private void EditImageAssetImportSettings(string assetId)
    {
        var asset = FindImageAsset(assetId);
        if (asset is null) return;

        using var dialog = new ImageImportSettingsDialog(
            UiLocalization.T("Image Import Settings"),
            asset.Name,
            asset.PixelWidth,
            asset.PixelHeight,
            asset.NaturalPixelsPerUnit,
            asset.ImportSettings, ResolveImageAssetPath(asset), isEditing: true);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ApplyImageAssetImportSettings(asset, dialog.Settings);
    }

    private void SetInspectorImageDisplayMode(string assetId, ImageFilterMode mode)
    {
        var asset = FindImageAsset(assetId);
        if (asset is null || _playing || !Enum.IsDefined(mode)) return;
        ApplyImageAssetImportSettings(asset, asset.ImportSettings with { FilterMode = mode });
    }

    private void ApplyImageAssetImportSettings(ImageAssetDefinition asset, BitmapImageImportSettings settings)
    {
        if (settings == asset.ImportSettings) return;

        var storedPixelSize = settings.ResolveStoredPixelSize(new SizeF(asset.PixelWidth, asset.PixelHeight));
        var storedWidth = Math.Max(1, (int)storedPixelSize.Width);
        var storedHeight = Math.Max(1, (int)storedPixelSize.Height);
        if (!BitmapImageFormats.TryValidateDecodedBudget(storedWidth, storedHeight, out var error))
        {
            ShowImageAssetError("The import settings could not be applied.", error);
            return;
        }

        // Capture the previous state so a placement failure can roll the asset back;
        // otherwise the library would advertise settings the canvas does not reflect.
        var previousSettings = asset.ImportSettings;
        var assetUndo = CaptureSharedAssetUndo(asset.Id);
        var previousWidth = asset.PixelWidth;
        var previousHeight = asset.PixelHeight;
        if (!_project.TryApplyImageImportSettings(
                asset.Id,
                settings,
                previousWidth,
                previousHeight,
                asset.Sha256))
        {
            ShowImageAssetError(
                "The import settings could not be applied.",
                "The settings are invalid or the decoded size exceeds the supported budget.");
            return;
        }

        var refreshed = FindImageAsset(asset.Id)!;
        if (!ApplyImageImportSettingsToPlacements(refreshed, previousSettings))
        {
            _project.TryApplyImageImportSettings(
                asset.Id,
                previousSettings,
                previousWidth,
                previousHeight,
                asset.Sha256);
            BitmapImageRasterizer.ClearCache();
            _libraryVaultPanel.RefreshProjectObjects();
            ShowImageAssetError(
                "The import settings could not be applied.",
                "A placed instance could not be resized to the new settings.");
            return;
        }

        BitmapImageRasterizer.ClearCache();
        _libraryVaultPanel.RefreshProjectObjects();
        _hierarchyPanel.RefreshScene();
        UpdateInspector();
        _stage.Invalidate();
        MarkProjectDirty();
        AppLog.Info(
            $"Applied image import settings: {asset.Name} ({settings.FilterMode}, {settings.PixelsPerUnit:0.##} PPU)");
        PushSharedAssetUndo(assetUndo);
    }

    /// <summary>
    /// Preserves each object's custom scale while applying density and crop-size changes.
    /// Returns false when any scene rejects the update so the caller can roll back.
    /// </summary>
    private bool ApplyImageImportSettingsToPlacements(ImageAssetDefinition asset, BitmapImageImportSettings previousSettings)
    {
        var scale = asset.ImportSettings.PixelsPerUnit / (float)previousSettings.PixelsPerUnit;
        var oldCrop = previousSettings.ResolveCropPixelBounds(asset.PixelWidth, asset.PixelHeight);
        var newCrop = asset.ImportSettings.ResolveCropPixelBounds(asset.PixelWidth, asset.PixelHeight);
        var scaleX = scale * newCrop.Width / oldCrop.Width;
        var scaleY = scale * newCrop.Height / oldCrop.Height;
        if (Math.Abs(scaleX - 1f) < 0.00001f && Math.Abs(scaleY - 1f) < 0.00001f) return true;
        var applied = new List<(VectorScene Scene, VectorSceneSnapshot Snapshot)>();
        var visited = new HashSet<VectorScene>(ReferenceEqualityComparer.Instance);
        foreach (var scene in EnumerateProjectScenes())
        {
            if (!visited.Add(scene)) continue;
            var objects = scene.FindBitmapObjectsUsingImageAsset(asset.Id);
            if (objects.Length == 0) continue;
            applied.Add((scene, scene.CreateSnapshot()));
            foreach (var objectIndex in objects)
            {
                if (!scene.TryGetBitmapObjectData(objectIndex, out var existing)) continue;
                var placedSize = new SizeF(
                    Math.Max(1, VectorUnits.Quantize(scene.Width[objectIndex] * scaleX)),
                    Math.Max(1, VectorUnits.Quantize(scene.Height[objectIndex] * scaleY)));
                if (!scene.TryUpdateBitmapObject(objectIndex, existing.WithPlacedSize(placedSize)))
                {
                    foreach (var change in applied)
                    {
                        change.Scene.RestoreSnapshot(change.Snapshot);
                    }
                    return false;
                }
            }
        }

        return true;
    }

    private void RelinkImageAsset(string assetId)
    {
        var asset = FindImageAsset(assetId);
        if (asset is null) return;
        using var dialog = CreateImageAssetDialog("Replace Source...");
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        UpdateImageAssetFromPath(asset, dialog.FileName);
    }

    private void DeleteImageAsset(string assetId) => DeleteSharedAsset(assetId, svg: false);

    /// <summary>
    /// Every scene a bitmap object can live in: each symbol's drawing scene plus each
    /// scene definition's own editable scene and its per-layer mask scenes. Bitmap
    /// placements are removed from all of them so delete cannot leave a dangling reference
    /// in a mask or in a symbol that is not currently open.
    /// </summary>
    private IEnumerable<VectorScene> EnumerateProjectScenes()
    {
        foreach (var (_, scene) in _project.EnumerateAssetScenes()) yield return scene;
    }

    private void RemoveBitmapPlacementsEverywhere(string assetId)
    {
        var visited = new HashSet<VectorScene>(ReferenceEqualityComparer.Instance);
        foreach (var scene in EnumerateProjectScenes())
        {
            if (!visited.Add(scene)) continue;
            // The predicate reports whether an asset still exists, so the deleted asset must
            // answer false; every other asset keeps its placements.
            scene.RemoveBitmapObjectsWithoutImageAsset(id =>
                !string.Equals(id, assetId, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Image placement shares the SVG import rules: an editable drawing surface with a
    /// drawing-kind active layer. Placing onto a mask layer would silently produce a
    /// bitmap the mask path cannot clip with.
    /// </summary>
    /// <summary>
    /// Explains why an image cannot be placed right now. Placement depends on the active
    /// workspace, whether drawing tools are busy, the current selection and the layer kind,
    /// so each unmet requirement reports its own actionable message instead of failing
    /// silently from a bare guard clause.
    /// </summary>
    private string? ImagePlacementBlockedReason()
    {
        if (!IsDrawingWorkspaceContext && !IsSceneMaskEditing() && !IsSceneDrawingAvailable())
        {
            return UiLocalization.T("Open an unlocked drawing layer in Basic Drawing or the 2D Front scene before placing an image.");
        }
        if (DrawingToolsBlocked())
        {
            return UiLocalization.T("Finish the current drawing operation before placing an image.");
        }
        if (!IsSceneMaskEditing() && !IsSceneDrawingAvailable() && ActiveDrawingObject() is null)
        {
            return UiLocalization.T("Select an object on the stage first.");
        }
        var source = IsSceneDrawingAvailable() ? ActiveScene()!.DrawingScene : _scene;
        var layer = source.ActiveLayer;
        if ((uint)layer >= source.LayerCount || source.GetLayerKind(layer) != DrawingLayerKind.Drawing)
        {
            return UiLocalization.T("Open an unlocked drawing layer in Basic Drawing or the 2D Front scene before placing an image.");
        }
        return null;
    }

    private bool CanPlaceImage() => ImagePlacementBlockedReason() is null;

    private bool EnsureImagePlacementAllowed()
    {
        EnsureSceneDrawingSurface();
        if (ImagePlacementBlockedReason() is not { } reason) return true;
        ModernMessageDialog.Show(
            this,
            reason,
            UiLocalization.T("Images"),
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
        return false;
    }

    private ImageAssetDefinition? FindImageAsset(string assetId) => FindImageAsset(assetId, _stage);

    private ImageAssetDefinition? FindImageAsset(string assetId, StageControl stage)
    {
        // Source, opacity and sampling are queried several times per object. Build
        // the ID index once per paint instead of rescanning the whole library.
        // The stage clears it after paint so replace/delete/undo/rebind stay live.
        if (stage.PaintBitmapAssets is not { } assets)
            return _project.ImageAssets.FirstOrDefault(asset =>
                string.Equals(asset.Id, assetId, StringComparison.Ordinal));
        if (assets.Count == 0)
            foreach (var asset in _project.ImageAssets) assets[asset.Id] = asset;
        return assets.GetValueOrDefault(assetId);
    }

    /// <summary>
    /// Resolves an image asset id to decoded pixels for the stage renderers. The renderers
    /// only ever see the scene, so asset lookup, file resolution and decoding stay in the
    /// project layer. The rasterizer caches by content hash, so repeated frames are cheap.
    /// </summary>
    private BitmapImageRaster? ResolveBitmapImageRaster(string imageAssetId) =>
        ResolveBitmapImageRasterForStage(imageAssetId, _stage);

    private BitmapImageRaster? ResolveBitmapImageRasterForStage(string imageAssetId, StageControl stage)
    {
        var asset = FindImageAsset(imageAssetId, stage);
        if (asset is null) return null;
        var path = ResolveImageAssetPath(asset, stage, out var source);
        if (path is null) return null;
        try
        {
            return BitmapImageRasterizer.Decode(source ?? new FileInfo(path), asset.ImportSettings, asset);
        }
        catch (Exception exception) when (exception is InvalidDataException or OutOfMemoryException or ArgumentException)
        {
            AppLog.Error($"Unable to decode image asset for rendering: {asset.Name}", exception);
            return null;
        }
    }

    /// <summary>
    /// Gives a stage the asset lookup it needs to paint bitmap objects. Without it the
    /// renderers resolve nothing and skip every bitmap without a sound, which reads as an
    /// empty canvas instead of a failure.
    /// </summary>
    private BitmapSampling ResolveBitmapImageSampling(string imageAssetId) =>
        FindImageAsset(imageAssetId)?.ImportSettings.FilterMode == ImageFilterMode.Point
            ? BitmapSampling.Point
            : BitmapSampling.Linear;

    private void BindStageBitmapImageResolvers(StageControl stage)
    {
        stage.BitmapImageResolver = imageAssetId => ResolveBitmapImageRasterForStage(imageAssetId, stage);
        stage.BitmapImageKeyResolver = imageAssetId =>
        {
            var asset = FindImageAsset(imageAssetId, stage);
            if (asset is null) return null;
            var path = ResolveImageAssetPath(asset, stage, out var source);
            return path is not null && BitmapImageRasterizer.TryGetSourceKey(source ?? new FileInfo(path),
                asset.ImportSettings, out var key, asset) ? key : null;
        };
        stage.BitmapImageOpacityProvider = (imageAssetId, key) =>
            BitmapImageRasterizer.IsKnownOpaqueSource(key, FindImageAsset(imageAssetId, stage));
        stage.BitmapImageSamplingProvider = imageAssetId =>
            FindImageAsset(imageAssetId, stage)?.ImportSettings.FilterMode == ImageFilterMode.Point
                ? BitmapSampling.Point : BitmapSampling.Linear;
    }

    /// <summary>
    /// Resolves the file to decode. The managed copy inside the project is authoritative
    /// once the project has been saved, matching the loader; the original import path is
    /// only a fallback for a project that has never been saved.
    /// </summary>
    private string? ResolveImageAssetPath(ImageAssetDefinition asset) => ResolveImageAssetPath(asset, null, out _);

    private string? ResolveImageAssetPath(ImageAssetDefinition asset, StageControl? stage, out FileInfo? source)
    {
        var validatedPaths = stage?.PaintBitmapValidatedPaths;
        source = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(asset.SourcePath))
            {
                var file = new FileInfo(asset.SourcePath);
                if (!string.IsNullOrWhiteSpace(asset.ProjectRelativePath)
                    && stage?.PaintBitmapDirectoryFiles is { } directories)
                {
                    var directory = file.DirectoryName!;
                    ProjectTemporaryResources.RejectReparsePath(directory, validatedPaths);
                    if (!directories.TryGetValue(directory, out var entries))
                    {
                        // FindFirst/NextFile supplies size, timestamps and attributes
                        // for the whole managed asset folder in one enumeration.
                        // Keep this snapshot only for the current paint; cap unusual
                        // folders and retain individual lookups on any I/O failure.
                        entries = new(StringComparer.OrdinalIgnoreCase);
                        try
                        {
                            foreach (var entry in new DirectoryInfo(directory).EnumerateFiles("*", new EnumerationOptions
                                { AttributesToSkip = 0, IgnoreInaccessible = false }))
                            {
                                if (entries.Count >= 4096) { entries = null; break; }
                                entries[entry.Name] = entry;
                            }
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { entries = null; }
                        directories[directory] = entries;
                    }
                    if (entries is not null && entries.TryGetValue(file.Name, out var enumerated)) file = enumerated;
                }
                if (file.Exists)
                {
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("Resource paths cannot contain filesystem reparse points.");
                    ProjectTemporaryResources.RejectReparsePath(file.DirectoryName!, validatedPaths);
                    source = file;
                    return file.FullName;
                }
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { }
        if (!string.IsNullOrWhiteSpace(_projectManifestPath)
            && !string.IsNullOrWhiteSpace(asset.ProjectRelativePath))
        {
            try
            {
                var projectRoot = Path.GetDirectoryName(Path.GetFullPath(_projectManifestPath))!;
                var candidate = Path.GetFullPath(Path.Combine(
                    projectRoot,
                    asset.ProjectRelativePath.Replace('/', Path.DirectorySeparatorChar)));
                var rootPrefix = Path.TrimEndingDirectorySeparator(projectRoot) + Path.DirectorySeparatorChar;
                if (candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                AppLog.Error($"Invalid project-relative image path: {asset.ProjectRelativePath}", exception);
            }
        }

        return File.Exists(asset.SourcePath) ? asset.SourcePath : null;
    }

    private bool TryResolveDroppedImageAsset(
        IDataObject? data,
        out ImageAssetDefinition asset,
        out string path)
    {
        asset = null!;
        path = "";
        if (data?.GetData(typeof(ImageAssetDragData)) is not ImageAssetDragData reference
            || !string.Equals(reference.ProjectId, _project.Id, StringComparison.Ordinal))
        {
            return false;
        }

        var resolved = FindImageAsset(reference.AssetId);
        if (resolved is null) return false;
        var resolvedPath = ResolveImageAssetPath(resolved);
        if (resolvedPath is null) return false;
        asset = resolved;
        path = resolvedPath;
        return true;
    }

    /// <summary>
    /// Recognizes an image file dragged in from the shell. The file is not imported during
    /// hover: <paramref name="asset"/> stays null and the first import happens on drop, so a
    /// drag across the stage never creates library entries the user did not ask for.
    /// </summary>
    private bool TryResolveDroppedImageFile(
        IDataObject? data,
        out string fileName,
        out ImageAssetDefinition? asset)
    {
        fileName = "";
        asset = null;
        if (data?.GetDataPresent(DataFormats.FileDrop) != true
            || data.GetData(DataFormats.FileDrop) is not string[] files
            || files.Length != 1
            || string.IsNullOrWhiteSpace(files[0])
            || !BitmapImageFormats.IsSupportedExtension(Path.GetExtension(files[0]))
            || !File.Exists(files[0]))
        {
            return false;
        }

        fileName = files[0];
        asset = FindDroppedImageFileAsset(fileName);
        return true;
    }

    private ImageAssetDefinition? FindDroppedImageFileAsset(string fileName) =>
        _project.ImageAssets.FirstOrDefault(candidate =>
            string.Equals(candidate.OriginalSourcePath, fileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(candidate.SourcePath, fileName, StringComparison.OrdinalIgnoreCase));

    private static bool TryResolveDroppedImageFiles(IDataObject? data, out string[] files)
    {
        files = [];
        if (data?.GetDataPresent(DataFormats.FileDrop) != true
            || data.GetData(DataFormats.FileDrop) is not string[] paths
            || paths.Length < 2
            || !paths.All(path => !string.IsNullOrWhiteSpace(path)
                && BitmapImageFormats.IsSupportedExtension(Path.GetExtension(path)) && File.Exists(path)))
            return false;
        files = paths;
        return true;
    }

    /// <summary>
    /// Builds the throwaway scene the stage shows while an image file hovers over it. The
    /// quad uses the same decode-aware size a real placement would take, so the preview
    /// aspect ratio matches the committed object.
    /// </summary>
    private VectorScene? BuildImageDropPreviewScene(ImageAssetDefinition asset, string path)
    {
        try
        {
            var raster = BitmapImageRasterizer.Decode(path, asset.ImportSettings);
            var data = new BitmapObjectData
            {
                ImageAssetId = asset.Id,
                PlacedSize = ScalePlacedSizeForDecode(asset.ResolvePlacedSize(), asset, raster)
            };
            if (!data.IsValid) return null;
            var preview = new VectorScene();
            preview.CreateEmpty(1, 1);
            preview.AddBitmapObject(0, PointF.Empty, data);
            return preview.ObjectCount > 0 ? preview : null;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Unable to build image drop preview: {asset.Name}", exception);
            return null;
        }
    }

    private static string ImageAssetDisplayName(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrWhiteSpace(name)) name = "Image";
        return name.Length > VectorProject.MaxImageAssetNameLength
            ? name[..VectorProject.MaxImageAssetNameLength]
            : name;
    }

    private static OpenFileDialog CreateImageAssetDialog(string title) => new()
    {
        Title = UiLocalization.T(title),
        Filter = BitmapImageFormats.BuildDialogFilter(),
        CheckFileExists = true,
        Multiselect = false
    };

    private void ShowImageAssetError(string message, string detail)
    {
        ModernMessageDialog.Show(
            this,
            $"{UiLocalization.T(message)}\r\n\r\n{UiLocalization.TranslateKnownText(detail)}",
            UiLocalization.T("Images"),
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }
}
