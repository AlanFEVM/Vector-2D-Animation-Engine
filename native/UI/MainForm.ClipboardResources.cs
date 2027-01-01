namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private const int MaximumClipboardResourceCount = 32;
    private static readonly string[] ClipboardImageFormats =
    [
        "PNG", "image/png", "image/x-png", "JPEG", "JFIF", "JPG", "image/jpeg",
        "GIF", "image/gif", "TIFF", DataFormats.Tiff, "image/tiff", "image/x-tiff",
        "BMP", "image/bmp", "image/x-ms-bmp"
    ];

    internal static Bitmap? ReadClipboardImage(IDataObject? clipboard)
    {
        if (clipboard is null) return null;
        Exception? failure = null;
        foreach (var format in ClipboardImageFormats)
        {
            try
            {
                if (!clipboard.GetDataPresent(format, autoConvert: false)) continue;
                var payload = clipboard.GetData(format, autoConvert: false);
                if (payload is Image image) return CloneClipboardImage(image);
                if (payload is byte[] bytes)
                {
                    using var source = new MemoryStream(bytes, writable: false);
                    return DecodeClipboardImage(source);
                }
                if (payload is Stream stream) return DecodeClipboardImage(stream);
                throw new InvalidDataException(UiLocalization.T("The clipboard image format is unsupported or invalid."));
            }
            catch (Exception exception) when (IsClipboardImageReadFailure(exception))
            {
                failure ??= exception;
            }
        }
        try
        {
            if (clipboard.GetData(DataFormats.Bitmap) is Image bitmap) return CloneClipboardImage(bitmap);
        }
        catch (Exception exception) when (IsClipboardImageReadFailure(exception))
        {
            failure ??= exception;
        }
        if (failure is not null)
            throw new InvalidDataException(failure.Message, failure);
        return null;
    }

    private static bool IsClipboardImageReadFailure(Exception exception) => exception is
        ArgumentException or IOException or InvalidDataException or NotSupportedException
        or UnauthorizedAccessException or InvalidOperationException or OutOfMemoryException
        or System.Runtime.InteropServices.ExternalException;

    private static Bitmap DecodeClipboardImage(Stream source)
    {
        var position = source.CanSeek ? source.Position : 0;
        try
        {
            if (source.CanSeek)
            {
                if (source.Length < 1 || source.Length > BitmapImageFormats.MaximumSourceBytes)
                    throw new InvalidDataException(UiLocalization.T("The image is missing, empty, or exceeds the image file size limit."));
                source.Position = 0;
            }
            using var encoded = new MemoryStream();
            var buffer = new byte[64 * 1024];
            int count;
            while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (encoded.Length > BitmapImageFormats.MaximumSourceBytes - count)
                    throw new InvalidDataException(UiLocalization.T("The image is missing, empty, or exceeds the image file size limit."));
                encoded.Write(buffer, 0, count);
            }
            if (encoded.Length == 0)
                throw new InvalidDataException(UiLocalization.T("The image has no positive pixel size."));
            encoded.Position = 0;
            using var decoded = Image.FromStream(encoded, useEmbeddedColorManagement: true, validateImageData: false);
            var format = decoded.RawFormat.Guid;
            if (format != System.Drawing.Imaging.ImageFormat.Png.Guid
                && format != System.Drawing.Imaging.ImageFormat.Jpeg.Guid
                && format != System.Drawing.Imaging.ImageFormat.Gif.Guid
                && format != System.Drawing.Imaging.ImageFormat.Tiff.Guid
                && format != System.Drawing.Imaging.ImageFormat.Bmp.Guid)
                throw new InvalidDataException(UiLocalization.T("The clipboard image format is unsupported or invalid."));
            return CloneClipboardImage(decoded);
        }
        finally
        {
            if (source.CanSeek) source.Position = position;
        }
    }

    // Animate 2024 publishes an editable ZIP/XFL selection alongside its bitmap preview.
    private const string AnimatePictureFormat = "Flash 11 Picture";

    private bool PasteClipboardResource(IDataObject? clipboard, bool inPlace)
    {
        if (clipboard?.GetDataPresent(AnimatePictureFormat, autoConvert: false) == true)
        {
            PasteAnimatePicture(clipboard, inPlace);
            return true;
        }
        return !inPlace && (TryPasteClipboardFiles(clipboard) || PasteClipboardImage(clipboard));
    }

    internal static FlashDocumentImportResult ReadAnimatePicture(IDataObject clipboard)
    {
        var payload = clipboard.GetData(AnimatePictureFormat, autoConvert: false);
        using var bytes = payload is byte[] data ? new MemoryStream(data, writable: false) : null;
        var stream = bytes ?? payload as MemoryStream;
        if (stream is not { CanRead: true, CanSeek: true } || stream.Length < 4)
            throw new InvalidDataException(UiLocalization.T("Invalid Animate clipboard data."));
        if (stream.Length > BitmapImageFormats.MaximumSourceBytes)
            throw new InvalidDataException(UiLocalization.T("Clipboard resources exceed the supported size limit."));

        var position = stream.Position;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".fla");
        ProjectTemporaryResources.RejectReparsePath(path);
        var created = false;
        try
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Position = 0;
                stream.CopyTo(file);
            }
            // Never route clipboard bytes to a legacy converter or a directory-based XFL import.
            if (!FlashDocumentImporter.IsZipContainer(path))
                throw new InvalidDataException(UiLocalization.T("Invalid Animate clipboard data."));
            return FlashDocumentImporter.Load(path, editableGeometry: true);
        }
        finally
        {
            stream.Position = position;
            if (created) DeleteClipboardStagingFile(path);
        }
    }

    private void PasteAnimatePicture(IDataObject clipboard, bool inPlace)
    {
        FlashDocumentImportResult? imported = null;
        var previousCursor = Cursor;
        try
        {
            if (IsShotDirectorContext() || IsSceneMaskEditing() || _timeline.Context is SceneBlockChunkTimeline)
                throw new InvalidOperationException(UiLocalization.T("Select a visible, unlocked content layer to paste."));
            if (IsSceneCompositionContext() && !IsSceneDrawingAvailable())
                throw new InvalidOperationException(UiLocalization.T("Switch to the 2D front view to paste drawing artwork."));

            Cursor = Cursors.WaitCursor;
            imported = ReadAnimatePicture(clipboard);
            var project = imported.Project;
            if (project.Scenes.Count != 1 || imported.FrameCount != 1
                || project.Scenes[0].Layers.Any(layer => layer.Kind != SceneLayerKind.Content))
                throw new InvalidDataException(UiLocalization.T("Copy a selection on the Animate stage. For timelines, import the FLA file."));
            var scene = project.Scenes[0];
            var source = scene.DrawingScene;
            if (source.ObjectCount == 0 && scene.Instances.Count == 0)
                throw new InvalidDataException(UiLocalization.T("Invalid Animate clipboard data."));

            var transfer = source.ObjectCount == 0 && scene.Instances.Count == 1
                ? project.DrawingObjects.FirstOrDefault(item => item.Id == scene.Instances[0].DrawingObjectId
                    && IsAnimateTimelineTransfer(item.Name)) : null;
            // Split layers are preserved by the wrapper below. Surface other conversion notes.
            var notes = imported.Diagnostics.Where(d => d.Code != "scene-layers-materialized")
                .GroupBy(d => d.Code).Take(5).Select(group => UiLocalization.T(group.First().Message)).ToList();
            if (notes.Count != 0)
            {
                if (transfer is not null)
                {
                    var first = transfer.Timeline.Tracks.SelectMany(track => track.Keyframes)
                        .Where(key => key.HasContent).Select(key => key.Frame).DefaultIfEmpty(0).Min();
                    if (first > 0) notes.Add(string.Format(
                        UiLocalization.T("The first nonblank keyframe will be at frame {0}."), _frame + first + 1));
                }
                if (ModernMessageDialog.Show(this, string.Join("\r\n", notes) + "\r\n\r\n" +
                    UiLocalization.T("Some Animate features may differ. Paste anyway?"),
                    "Adobe Animate", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }

            if (transfer is not null)
            {
                PasteAnimateTimeline(project, transfer, AnimatePasteOffset(imported, inPlace: true));
                return;
            }

            var offset = AnimatePasteOffset(imported, inPlace);
            if (source.LayerCount == 1 && source.LayerOpacity[0] == 1 && !source.GetLayerSymbolFilters(0).HasEnabled)
            {
                CaptureStageClipboard(source, Enumerable.Range(0, source.ObjectCount).ToArray(), scene.Instances, scene);
            }
            else
            {
                // A single destination layer cannot interleave artwork and instances. Keep
                // the importer's split layers and their effects together inside a symbol.
                var wrapper = project.AddDrawingObject(UiLocalization.T("Animate Selection"));
                wrapper.Scene.RestoreSnapshot(source.CreateSnapshot());
                wrapper.RestoreInstanceSnapshot(scene.Instances);
                CaptureStageClipboard(source, [], [new DrawingObjectInstanceDefinition
                {
                    Name = wrapper.Name, DrawingObjectId = wrapper.Id, PlaybackFps = imported.Fps, ScaleZ = 0
                }], scene);
            }
            PasteFromProjectClipboard(project, offset, preserveOverlap: true);
        }
        catch (Exception error) when (IsClipboardImageReadFailure(error) || error is OverflowException or FormatException)
        {
            AppLog.Error("Unable to paste Animate artwork.", error);
            ShowProjectFileError("The Animate selection could not be pasted as editable artwork.", error);
        }
        finally
        {
            Cursor = previousCursor;
            ClearStageClipboard();
            if (imported is not null)
            {
                FlashDocumentImporter.DeleteTemporaryImages(imported.TemporaryFiles);
                ProjectTemporaryResources.DiscardUnopenedImport(imported.Project.Id);
            }
        }
    }

    private PointF AnimatePasteOffset(FlashDocumentImportResult imported, bool inPlace)
    {
        // Strict XFL import keeps the top-left origin. V2D uses the stage center.
        var origin = new PointF(VectorUnits.FromPixels(imported.Width / 2), VectorUnits.FromPixels(imported.Height / 2));
        if (inPlace) return new(-origin.X, -origin.Y);

        var preview = new VectorScene();
        SceneCompositionBuilder.Build(preview, imported.Project.Scenes[0], imported.Project.DrawingObjects, 0, imported.Fps);
        RectangleF? bounds = null;
        for (var index = 0; index < preview.ObjectCount; index++)
        {
            if (!preview.IsObjectActive(index, 0)) continue;
            var rect = preview.GetObjectWorldBounds(index);
            bounds = bounds is { } previous ? RectangleF.Union(previous, rect) : rect;
        }
        if (bounds is { } area) origin = new(area.Left + area.Width / 2, area.Top + area.Height / 2);
        var view = _stage.VisibleWorldBounds();
        return new(view.Left + view.Width / 2 - origin.X, view.Top + view.Height / 2 - origin.Y);
    }

    private bool TryPasteClipboardFiles(IDataObject? clipboard)
    {
        if (clipboard?.GetDataPresent(DataFormats.FileDrop, autoConvert: false) != true) return false;
        if (clipboard.GetData(DataFormats.FileDrop, autoConvert: false) is not string[] files || files.Length == 0)
            throw new InvalidDataException(UiLocalization.T("The image could not be imported."));
        if (files.Length > MaximumClipboardResourceCount)
            throw new InvalidDataException(string.Format(UiLocalization.T("Paste up to {0} resource files at a time."), MaximumClipboardResourceCount));
        var paths = files.Select(path => Path.GetFullPath(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        long sourceBytes = 0;
        foreach (var path in paths)
        {
            var extension = Path.GetExtension(path);
            var svg = string.Equals(extension, ".svg", StringComparison.OrdinalIgnoreCase);
            if (!svg && !BitmapImageFormats.IsSupportedExtension(extension))
                throw new InvalidDataException($"{UiLocalization.T("The image could not be imported.")} {Path.GetFileName(path)}\r\n{string.Join(", ", BitmapImageFormats.Extensions)}, .svg");
            ProjectTemporaryResources.RejectReparsePath(path);
            var file = new FileInfo(path);
            if (!file.Exists) throw new FileNotFoundException(UiLocalization.T("The image is missing."), path);
            var limit = svg ? ImportedSvgRasterizer.MaxImportSourceBytes : BitmapImageFormats.MaximumSourceBytes;
            if (file.Length < 1 || file.Length > limit)
                throw new InvalidDataException($"{Path.GetFileName(path)}: {UiLocalization.T("The image is missing, empty, or exceeds the image file size limit.")}");
            sourceBytes += file.Length;
            if (sourceBytes > BitmapImageFormats.MaximumSourceBytes)
                throw new InvalidDataException(UiLocalization.T("Clipboard resources exceed the supported size limit."));
        }
        if (!EnsureImagePlacementAllowed()) return true;
        foreach (var path in paths)
        {
            if (!CanPlaceImage()) break;
            if (string.Equals(Path.GetExtension(path), ".svg", StringComparison.OrdinalIgnoreCase))
            {
                ImportSvgFile(path, center: null);
                continue;
            }
            if (!PasteClipboardImageFile(path)) break;
        }
        return true;
    }

    private bool PasteClipboardImageFile(string path)
    {
        var prepared = PrepareImageImport(path);
        var existing = _project.ImageAssets.FirstOrDefault(candidate =>
            string.Equals(candidate.Sha256, prepared.Sha256, StringComparison.OrdinalIgnoreCase)
            && ResolveImageAssetPath(candidate) is not null);
        if (existing is not null) return PlaceImageAsset(existing.Id);
        var asset = RegisterImageAsset(prepared.Probe, BitmapImageImportSettings.Default,
            prepared.Sha256, deferRefresh: true);
        if (asset is null) return false;
        var placed = false;
        try
        {
            placed = PlaceImageAsset(asset.Id);
            return placed;
        }
        finally
        {
            if (!placed) _project.TryRemoveImageAsset(asset.Id, out _);
            _libraryVaultPanel.RefreshProjectObjects();
        }
    }

    private static void DeleteClipboardStagingFile(string path)
    {
        try
        {
            ProjectTemporaryResources.RejectReparsePath(path);
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidDataException or ArgumentException or NotSupportedException)
        {
            AppLog.Warn($"Unable to clean up clipboard staging file: {exception.Message}");
        }
    }
}
