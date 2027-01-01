using System.Security.Cryptography;
using System.Text;

namespace VectorAnimationEngine;

/// <summary>
/// Bridges the live project model to the <c>.V2DSymbol</c> interchange package.
///
/// Export walks the symbol containment graph from a root symbol and captures the
/// complete dependency closure, so nested symbols and their timelines survive
/// independently of the source project.
///
/// Import is transactional at the project level: the package is fully validated and
/// remapped in a scratch model first, and only then merged into the live project.
/// Imported symbols always receive fresh identifiers, so importing the same file
/// twice produces two independent copies instead of silently rebinding existing
/// instances. Library metadata is merged by identity of meaning rather than by file
/// id: folders are rebuilt by path and tags are matched by name (adopting the file's
/// colour only when the tag is new), which avoids clobbering existing library state.
/// </summary>
internal static class DrawingObjectSymbolPackageService
{
    /// <summary>
    /// Captures <paramref name="drawingObjectId"/> and every symbol it nests.
    /// </summary>
    /// <exception cref="InvalidOperationException">The symbol does not belong to the project.</exception>
    internal static DrawingObjectSymbolPackage CreatePackage(
        VectorProject project,
        string drawingObjectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(drawingObjectId);
        return CreatePackage(project, [drawingObjectId]);
    }

    internal static DrawingObjectSymbolPackage CreatePackage(
        VectorProject project,
        IReadOnlyList<string> drawingObjectIds)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(drawingObjectIds);
        if (drawingObjectIds.Count == 0) throw new ArgumentException("The package needs at least one symbol.", nameof(drawingObjectIds));
        var roots = drawingObjectIds.Select(id => FindDrawingObject(project, id)
            ?? throw new InvalidOperationException("The symbol is not available in the current project.")).ToArray();
        return CaptureRoots(project, roots);
    }

    // Character intake may supply detached roots. All of their children must
    // still belong to the source project, just like ordinary Vault references.
    internal static DrawingObjectSymbolPackage CaptureRoots(VectorProject project, DrawingObjectDefinition[] roots)
    {
        if (roots.Length == 0) throw new InvalidDataException("No symbols to capture.");
        var root = roots[0];
        var closure = CollectClosure(project, roots);
        var svgAssets = CaptureSvgAssets(project, closure);
        var imageAssets = CaptureImageAssets(project, closure);
        var tagNames = project.AssetTags.ToDictionary(
            tag => tag.Id,
            tag => tag.Name,
            StringComparer.Ordinal);
        var folderPaths = BuildFolderPathLookup(project);

        // Only tags referenced by enclosed symbols or their resources travel with the file.
        var referencedTags = new Dictionary<string, ProjectAssetTag>(StringComparer.Ordinal);
        foreach (var symbol in closure)
        {
            foreach (var tagId in symbol.AssetTagIds)
            {
                if (!tagNames.TryGetValue(tagId, out var name) || string.IsNullOrWhiteSpace(name)) continue;
                var existing = project.AssetTags.FirstOrDefault(tag =>
                    string.Equals(tag.Id, tagId, StringComparison.Ordinal));
                if (existing is not null) referencedTags[tagId] = existing;
            }
        }
        foreach (var name in imageAssets.SelectMany(asset => asset.TagNames).Concat(svgAssets.SelectMany(asset => asset.TagNames)))
        {
            var tag = project.AssetTags.FirstOrDefault(tag => string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase));
            if (tag is not null) referencedTags[tag.Id] = tag;
        }

        var includedTagIds = referencedTags.Keys.ToHashSet(StringComparer.Ordinal);
        var symbols = closure.Select(symbol => CreateSymbolEntry(symbol, folderPaths, tagNames, includedTagIds))
            .ToArray();
        var folders = symbols
            .Where(symbol => symbol.FolderPath.Length > 0)
            .Select(symbol => symbol.FolderPath)
            .Concat(imageAssets.Select(asset => asset.FolderPath)).Concat(svgAssets.Select(asset => asset.FolderPath))
            .Where(path => path.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new DrawingObjectSymbolPackage.FolderPackageEntry { Path = path })
            .ToArray();

        return new DrawingObjectSymbolPackage
        {
            FormatVersion = DrawingObjectSymbolPackage.CurrentFormatVersion,
            RootSymbolName = root.Name,
            RootSymbolId = root.Id,
            Symbols = symbols,
            ExternalSvgAssets = svgAssets,
            ImageAssets = imageAssets,
            Folders = folders,
            Tags = referencedTags.Values
                .OrderBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase)
                .Select(tag => new DrawingObjectSymbolPackage.TagPackageEntry
                {
                    Name = tag.Name,
                    ColorArgb = tag.ColorArgb
                })
                .ToArray()
        };
    }

    /// <summary>
    /// Writes <paramref name="drawingObjectId"/> and its nested closure to a package file.
    /// </summary>
    internal static void Export(VectorProject project, string drawingObjectId, string path)
    {
        CreatePackage(project, drawingObjectId).Write(path);
    }

    /// <summary>
    /// Merges a validated package into the live project and returns the new root symbol.
    ///
    /// The whole merge is planned first and applied under a single project change
    /// notification. If any step fails, every symbol added by this call is removed
    /// again so the project is left exactly as it was.
    /// </summary>
    /// <exception cref="InvalidDataException">The package is structurally invalid.</exception>
    internal static DrawingObjectDefinition Import(VectorProject project, DrawingObjectSymbolPackage package)
        => Import(project, package, out _);

    internal static DrawingObjectDefinition Import(VectorProject project, DrawingObjectSymbolPackage package,
        out IReadOnlyDictionary<string, DrawingObjectDefinition> importedDefinitions)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(package);
        package.Validate();

        // Validate and plan everything before touching the project, so the metadata
        // merges below are the first mutations and cannot be orphaned by a later
        // planning failure.
        var ordered = OrderByDependency(package);
        var nameMap = ResolveUniqueNames(project, ordered);
        var geometry = new Dictionary<string, VectorSceneSnapshot>(StringComparer.Ordinal);
        foreach (var symbol in ordered)
        {
            geometry[symbol.Id] = DecodeGeometry(symbol);
        }
        ValidateSvgAssetReferences(package, geometry.Values);
        ValidateImageAssetReferences(package, geometry.Values);

        // Library metadata is merged next because symbols are placed into folders as
        // they are created. Both merges are additive and idempotent: re-importing the
        // same package reuses the folders and tags it created the first time.
        var originalFolderIds = project.AssetFolders.Select(folder => folder.Id).ToHashSet(StringComparer.Ordinal);
        var originalTags = project.AssetTags.Select(tag => new ProjectAssetTagData(tag.Id, tag.Name, tag.ColorArgb)).ToArray();
        var imported = new Dictionary<string, DrawingObjectDefinition>(StringComparer.Ordinal);
        var importedSvgAssets = new Dictionary<string, string>(StringComparer.Ordinal);
        var importedImageAssets = new Dictionary<string, string>(StringComparer.Ordinal);
        var addedImages = new List<string>();
        try
        {
            var folderIds = MergeFolders(project, package);
            var tagIds = MergeTags(project, package);
            foreach (var asset in package.ExternalSvgAssets)
            {
                var importedId = ImportSvgAsset(project, asset);
                importedSvgAssets.Add(asset.Id, importedId);
                ApplyResourceMetadata(project, importedId, asset.FolderPath, asset.TagNames, folderIds, tagIds);
            }
            foreach (var asset in package.ImageAssets)
            {
                var existing = project.FindEquivalentImageAsset(asset.Sha256, asset.PixelWidth, asset.PixelHeight,
                    asset.NaturalPixelsPerUnit, asset.ImportSettings);
                if (existing is not null)
                {
                    importedImageAssets.Add(asset.Id, existing.Id);
                    continue;
                }
                var importedId = ImportImageAsset(project, asset);
                addedImages.Add(importedId);
                importedImageAssets.Add(asset.Id, importedId);
                ApplyResourceMetadata(project, importedId, asset.FolderPath, asset.TagNames, folderIds, tagIds);
            }
            foreach (var snapshot in geometry.Values)
            {
                foreach (var index in snapshot.ImportedSvgAssetIds.Keys.ToArray())
                    snapshot.ImportedSvgAssetIds[index] = importedSvgAssets[snapshot.ImportedSvgAssetIds[index]];
                foreach (var index in snapshot.BitmapObjects.Keys.ToArray())
                {
                    var source = snapshot.BitmapObjects[index];
                    snapshot.BitmapObjects[index] = source.AsIndependentArtwork(importedImageAssets[source.ImageAssetId]);
                }
            }
            foreach (var symbol in ordered)
            {
                // AddDrawingObject always mints a fresh identifier, which is exactly the
                // isolation this import needs: packaged ids never enter the project.
                imported[symbol.Id] = AddSymbol(project, symbol, geometry[symbol.Id], nameMap, folderIds, tagIds);
            }

            if (!imported.TryGetValue(package.RootSymbolId, out var root))
            {
                throw new InvalidDataException("The symbol package root could not be materialized.");
            }

            // Instances are attached only after every symbol exists, because a nested
            // instance must reference a symbol that is already registered.
            foreach (var symbol in ordered)
            {
                AttachInstances(project, imported[symbol.Id], symbol, imported);
            }

            foreach (var drawingObject in imported.Values) drawingObject.SynchronizeTimelineTracks();
            importedDefinitions = imported;
            return root;
        }
        catch
        {
            // Remove this import's additions, including metadata created before a
            // resource failed. Existing folders and tag assignments stay intact.
            foreach (var drawingObject in imported.Values) RemoveUnconditionally(project, drawingObject.Id);
            foreach (var assetId in importedSvgAssets.Values) project.TryRemoveExternalSvgAsset(assetId, out _);
            foreach (var assetId in addedImages) project.TryRemoveImageAsset(assetId, out _);
            foreach (var folderId in project.AssetFolders.Where(folder => !originalFolderIds.Contains(folder.Id)).Select(folder => folder.Id).ToArray())
                project.TryRemoveAssetFolder(folderId);
            var anchor = project.DrawingObjects[0];
            project.TryApplyAssetTagEdit(anchor.Id, originalTags, anchor.AssetTagIds);
            throw;
        }
    }

    private static void ApplyResourceMetadata(VectorProject project, string assetId, string folderPath,
        IEnumerable<string> tagNames, IReadOnlyDictionary<string, string> folderIds, IReadOnlyDictionary<string, string> tagIds)
    {
        var folderId = folderPath.Length == 0 ? "" : folderIds[folderPath];
        if (!project.TryMoveLibraryAssetToFolder(assetId, folderId)
            || !project.TrySetLibraryAssetTags(assetId, tagNames.Select(name => tagIds[name])))
            throw new InvalidDataException("The imported library resource metadata could not be applied.");
    }

    private static DrawingObjectSymbolPackage.ImagePackageEntry[] CaptureImageAssets(
        VectorProject project, IEnumerable<DrawingObjectDefinition> symbols)
    {
        var ids = symbols.SelectMany(symbol => symbol.Scene.CreateSnapshot().BitmapObjects.Values)
            .Select(bitmap => bitmap.ImageAssetId).Distinct(StringComparer.Ordinal);
        var images = new List<DrawingObjectSymbolPackage.ImagePackageEntry>();
        var folderPaths = BuildFolderPathLookup(project);
        long totalBytes = 0;
        foreach (var id in ids)
        {
            var asset = project.FindImageAsset(id)
                ?? throw new InvalidOperationException("A symbol references a missing image library resource.");
            ProjectTemporaryResources.RejectReparsePath(asset.SourcePath);
            byte[] bytes;
            using (var stream = new FileStream(asset.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                totalBytes += stream.Length;
                if (stream.Length is <= 0 or > BitmapImageFormats.MaximumSourceBytes
                    || totalBytes > DrawingObjectSymbolPackage.MaxDecodedBytes / 4 * 3)
                    throw new InvalidDataException("The symbol package image resources exceed the supported size limit.");
                bytes = new byte[checked((int)stream.Length)];
                stream.ReadExactly(bytes);
            }
            var checksum = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (!string.Equals(checksum, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("An image resource changed since it was imported.");
            images.Add(new DrawingObjectSymbolPackage.ImagePackageEntry
            {
                FolderPath = folderPaths.GetValueOrDefault(asset.AssetFolderId, ""),
                TagNames = project.AssetTags.Where(tag => asset.AssetTagIds.Contains(tag.Id)).Select(tag => tag.Name).ToArray(),
                Id = id, Name = asset.Name, Extension = Path.GetExtension(asset.SourcePath).ToLowerInvariant(),
                Sha256 = checksum, Data = bytes, PixelWidth = asset.PixelWidth, PixelHeight = asset.PixelHeight,
                NaturalPixelsPerUnit = asset.NaturalPixelsPerUnit, ImportSettings = asset.ImportSettings
            });
        }
        return images.ToArray();
    }

    private static void ValidateImageAssetReferences(
        DrawingObjectSymbolPackage package, IEnumerable<VectorSceneSnapshot> snapshots)
    {
        var ids = package.ImageAssets.Select(asset => asset.Id).ToHashSet(StringComparer.Ordinal);
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var snapshot in snapshots)
            foreach (var bitmap in snapshot.BitmapObjects.Values)
            {
                if (!ids.Contains(bitmap.ImageAssetId))
                    throw new InvalidDataException("The symbol package is missing a referenced image. Export it again from the source project.");
                referenced.Add(bitmap.ImageAssetId);
            }
        if (referenced.Count != ids.Count)
            throw new InvalidDataException("The symbol package contains unreferenced image resources.");
    }

    private static string ImportImageAsset(VectorProject project, DrawingObjectSymbolPackage.ImagePackageEntry entry)
    {
        var path = Path.Combine(Path.GetTempPath(), $"v2d-symbol-image-{Guid.NewGuid():N}{entry.Extension.ToLowerInvariant()}");
        try
        {
            // The project API copies these verified bytes into its owned resource storage.
            // Deleting this interchange file cannot invalidate the imported asset.
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(entry.Data);
            if (!project.TryAddImageAssetFromSource(entry.Name, path, entry.Sha256, entry.PixelWidth,
                    entry.PixelHeight, entry.NaturalPixelsPerUnit, entry.ImportSettings, out var asset) || asset is null)
                throw new InvalidDataException("The symbol package image resource could not be imported.");
            asset.OriginalSourcePath = "";
            return asset.Id;
        }
        finally
        {
            TryDelete(path, null);
        }
    }

    private static DrawingObjectSymbolPackage.ExternalSvgPackageEntry[] CaptureSvgAssets(
        VectorProject project, IEnumerable<DrawingObjectDefinition> symbols)
    {
        var assets = new Dictionary<string, DrawingObjectSymbolPackage.ExternalSvgPackageEntry>(StringComparer.Ordinal);
        var folderPaths = BuildFolderPathLookup(project);
        foreach (var symbol in symbols)
        {
            var snapshot = symbol.Scene.CreateSnapshot();
            foreach (var (index, id) in snapshot.ImportedSvgAssetIds)
            {
                var asset = project.FindExternalSvgAsset(id)
                    ?? throw new InvalidOperationException("A symbol references a missing SVG library resource.");
                if (!snapshot.ImportedSvgSources.TryGetValue(index, out var source) || string.IsNullOrWhiteSpace(source))
                    throw new InvalidOperationException("A shared SVG object has no source payload.");
                source = VectorScene.ResolveImportedSvgAssetSource(source);
                if (assets.TryGetValue(id, out var existing))
                {
                    if (!string.Equals(existing.Source, source, StringComparison.Ordinal))
                        throw new InvalidOperationException("Shared SVG instances contain inconsistent resource payloads.");
                    continue;
                }
                assets.Add(id, new DrawingObjectSymbolPackage.ExternalSvgPackageEntry
                {
                    FolderPath = folderPaths.GetValueOrDefault(asset.AssetFolderId, ""),
                    TagNames = project.AssetTags.Where(tag => asset.AssetTagIds.Contains(tag.Id)).Select(tag => tag.Name).ToArray(),
                    Id = id, Name = asset.Name, Source = source
                });
            }
        }
        return assets.Values.ToArray();
    }

    private static void ValidateSvgAssetReferences(
        DrawingObjectSymbolPackage package, IEnumerable<VectorSceneSnapshot> snapshots)
    {
        var assets = package.ExternalSvgAssets.ToDictionary(asset => asset.Id, StringComparer.Ordinal);
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var snapshot in snapshots)
        {
            if (snapshot.ImportedSvgAssetIds is null)
                throw new InvalidDataException("The symbol package SVG reference metadata is missing.");
            foreach (var (index, id) in snapshot.ImportedSvgAssetIds)
            {
                if (package.FormatVersion < 2 || (uint)index >= snapshot.ObjectCount
                    || index >= snapshot.ShapeKind.Length || snapshot.ShapeKind[index] != ShapeKind.ImportedSvg
                    || !assets.TryGetValue(id, out var asset)
                    || !snapshot.ImportedSvgSources.TryGetValue(index, out var source)
                    || !string.Equals(VectorScene.ResolveImportedSvgAssetSource(source),
                        VectorScene.ResolveImportedSvgAssetSource(asset.Source), StringComparison.Ordinal))
                    throw new InvalidDataException("The symbol package contains an invalid SVG resource reference.");
                referenced.Add(id);
            }
        }
        if (referenced.Count != assets.Count)
            throw new InvalidDataException("The symbol package contains unreferenced SVG resources.");
    }

    private static string ImportSvgAsset(
        VectorProject project, DrawingObjectSymbolPackage.ExternalSvgPackageEntry entry)
    {
        var path = Path.Combine(Path.GetTempPath(), $"v2d-symbol-svg-{Guid.NewGuid():N}.svg");
        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(entry.Source);
            File.WriteAllBytes(path, bytes);
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (!project.TryAddExternalSvgAsset(entry.Name, path, "", hash, out var asset) || asset is null)
                throw new InvalidDataException("The symbol package SVG resource could not be imported.");
            // The temporary interchange file is not an external update source.
            asset.OriginalSourcePath = "";
            return asset.Id;
        }
        finally
        {
            TryDelete(path, null);
        }
    }

    /// <summary>
    /// Returns the root symbol plus every symbol reachable through nested instances,
    /// ordered so dependencies precede the symbols that reference them.
    /// </summary>
    private static List<DrawingObjectDefinition> CollectClosure(
        VectorProject project,
        IReadOnlyList<DrawingObjectDefinition> roots)
    {
        var ordered = new List<DrawingObjectDefinition>();
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void Visit(DrawingObjectDefinition symbol)
        {
            if (!visited.Add(symbol.Id)) return;
            foreach (var instance in symbol.Instances)
            {
                var child = FindDrawingObject(project, instance.DrawingObjectId);
                // A dangling reference cannot be packaged; skip it rather than write a
                // file that would fail its own validation on read.
                if (child is not null) Visit(child);
            }

            // Post-order guarantees dependencies land before their dependents.
            ordered.Add(symbol);
        }

        foreach (var root in roots) Visit(root);
        return ordered;
    }

    private static DrawingObjectSymbolPackage.SymbolPackageEntry CreateSymbolEntry(
        DrawingObjectDefinition symbol,
        IReadOnlyDictionary<string, string> folderPaths,
        IReadOnlyDictionary<string, string> tagNames,
        IReadOnlySet<string> includedTagIds)
    {
        var snapshot = symbol.Scene.CreateSnapshot();
        var svgPath = Path.Combine(
            Path.GetTempPath(),
            "Vector2DAnimationEngine",
            "symbol-package",
            $"{Guid.NewGuid():N}.svg");
        try
        {
            DrawingObjectSvgCodec.Write(svgPath, symbol.Id, snapshot);
            var svg = File.ReadAllText(svgPath);

            return new DrawingObjectSymbolPackage.SymbolPackageEntry
            {
                Id = symbol.Id,
                Name = symbol.Name,
                Kind = symbol.Kind,
                Detail = symbol.Detail,
                AnchorX = symbol.Anchor.X,
                AnchorY = symbol.Anchor.Y,
                TagNames = symbol.AssetTagIds
                    .Where(includedTagIds.Contains)
                    .Select(tagId => tagNames.GetValueOrDefault(tagId, ""))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                FolderPath = folderPaths.GetValueOrDefault(symbol.AssetFolderId, ""),
                Geometry = new DrawingObjectSymbolPackage.GeometrySnapshot
                {
                    Svg = DrawingObjectSymbolPackage.EncodePayload(svg),
                    Layers = Enumerable.Range(0, snapshot.LayerCount)
                        .Select(index => CreateLayerEntry(snapshot, index))
                        .ToArray(),
                    ActiveLayer = snapshot.ActiveLayer,
                    OnionSkinEnabled = snapshot.OnionSkinEnabled,
                    OnionSkinPreviousFrames = snapshot.OnionSkinPreviousFrames,
                    OnionSkinNextFrames = snapshot.OnionSkinNextFrames,
                    ObjectLayer = snapshot.ObjectLayer.ToArray(),
                    ObjectKeyframeFrame = snapshot.ObjectKeyframeFrame.ToArray()
                },
                Timeline = symbol.Timeline.CreateSnapshot(),
                Instances = symbol.Instances.Select(CreateInstanceEntry).ToArray()
            };
        }
        finally
        {
            TryDelete(svgPath, Path.GetDirectoryName(svgPath));
        }
    }

    private static DrawingObjectSymbolPackage.DrawingLayerEntry CreateLayerEntry(
        VectorSceneSnapshot scene,
        int index)
    {
        return new DrawingObjectSymbolPackage.DrawingLayerEntry
        {
            Id = scene.LayerIds[index],
            Name = scene.LayerNames[index],
            Kind = scene.LayerKinds[index],
            ParentLayerId = scene.LayerParentIds[index],
            MaskLayerId = scene.LayerMaskIds[index],
            Locked = scene.LayerLocked[index],
            Visible = scene.LayerVisible[index],
            Opacity = scene.LayerOpacity[index],
            BlendMode = index < scene.LayerBlendModes.Length
                ? scene.LayerBlendModes[index]
                : LayerBlendMode.Normal,
            ColorArgb = scene.LayerColorArgb[index],
            Outline = index < scene.LayerOutline.Length && scene.LayerOutline[index],
            OnionSkin = scene.LayerOnionSkin[index],
            StartFrame = scene.LayerStart[index],
            EndFrame = scene.LayerEnd[index]
        };
    }

    private static DrawingObjectSymbolPackage.InstancePackageEntry CreateInstanceEntry(
        DrawingObjectInstanceDefinition instance)
    {
        return new DrawingObjectSymbolPackage.InstancePackageEntry
        {
            Id = instance.Id,
            DrawingObjectId = instance.DrawingObjectId,
            SceneLayerId = instance.SceneLayerId,
            Name = instance.Name,
            Visible = instance.Visible,
            X = instance.X,
            Y = instance.Y,
            Z = instance.Z,
            RotationX = instance.RotationX,
            RotationY = instance.RotationY,
            RotationZ = instance.RotationZ,
            SkewX = instance.SkewX,
            SkewY = instance.SkewY,
            ScaleX = instance.ScaleX,
            ScaleY = instance.ScaleY,
            ScaleZ = instance.ScaleZ,
            RotationPivot = instance.RotationPivot,
            ScalePivot = instance.ScalePivot,
            Distortion = instance.Distortion?.DeepClone(),
            Alpha = instance.Alpha,
            TintArgb = instance.TintArgb,
            Filters = instance.Filters,
            BlendMode = instance.BlendMode,
            OpticalMaterialOverride = instance.OpticalMaterialOverride,
            PlaybackFps = instance.PlaybackFps,
            PlaybackMode = instance.PlaybackMode,
            HoldFrame = instance.HoldFrame,
            StateKeyframes = instance.StateKeyframes.ToArray()
        };
    }

    /// <summary>
    /// Materializes one packaged symbol as a new project symbol with a fresh id,
    /// restoring geometry, layer metadata, timeline and tag assignments.
    /// </summary>
    private static DrawingObjectDefinition AddSymbol(
        VectorProject project,
        DrawingObjectSymbolPackage.SymbolPackageEntry symbol,
        VectorSceneSnapshot geometry,
        IReadOnlyDictionary<string, string> nameMap,
        IReadOnlyDictionary<string, string> folderIds,
        IReadOnlyDictionary<string, string> tagIds)
    {
        var target = project.AddDrawingObject(nameMap[symbol.Id]);
        target.Kind = symbol.Kind;
        target.Detail = symbol.Detail;
        if (float.IsFinite(symbol.AnchorX) && float.IsFinite(symbol.AnchorY))
        {
            target.SetAnchor(new PointF(
                Math.Clamp(symbol.AnchorX, -5_000_000, 5_000_000),
                Math.Clamp(symbol.AnchorY, -5_000_000, 5_000_000)));
        }

        target.Scene.RestoreSnapshot(geometry);
        target.ReplaceAssetTagIds(symbol.TagNames
            .Select(name => tagIds.GetValueOrDefault(name, ""))
            .Where(id => id.Length > 0));

        // Folders are transferred through the project API so path validation stays
        // in one place.
        if (symbol.FolderPath.Length > 0 && folderIds.TryGetValue(symbol.FolderPath, out var folderId))
        {
            project.TryMoveDrawingObjectToAssetFolder(target.Id, folderId);
        }

        // The packaged timeline targets the layer ids that the SVG payload reproduces
        // verbatim, so no target translation is required.
        target.Timeline.RestoreSnapshot(CloneTimeline(symbol.Timeline));
        target.SynchronizeTimelineTracks();
        return target;
    }

    /// <summary>
    /// Rebuilds a scene snapshot from the packaged SVG plus its timeline sidecar,
    /// mirroring how the managed project format splits the two.
    /// </summary>
    private static VectorSceneSnapshot DecodeGeometry(DrawingObjectSymbolPackage.SymbolPackageEntry symbol)
    {
        var svg = DrawingObjectSymbolPackage.DecodePayload(symbol.Geometry.Svg);
        var scratchPath = Path.Combine(
            Path.GetTempPath(),
            "Vector2DAnimationEngine",
            "symbol-package",
            $"{Guid.NewGuid():N}.svg");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(scratchPath)!);
            File.WriteAllText(scratchPath, svg);
            var sceneSnapshot = DrawingObjectSvgCodec.Read(scratchPath, symbol.Id);
            ValidateGeometryMatchesTimeline(symbol, sceneSnapshot);
            return sceneSnapshot;
        }
        finally
        {
            TryDelete(scratchPath, Path.GetDirectoryName(scratchPath));
        }
    }

    /// <summary>
    /// Confirms the SVG payload and the timeline sidecar describe the same document.
    /// A mismatch means the package was assembled incorrectly or tampered with.
    /// </summary>
    private static void ValidateGeometryMatchesTimeline(
        DrawingObjectSymbolPackage.SymbolPackageEntry symbol,
        VectorSceneSnapshot scene)
    {
        var geometry = symbol.Geometry;
        if (geometry.Layers.Length != scene.LayerCount
            || geometry.ObjectLayer.Length != scene.ObjectCount
            || geometry.ObjectKeyframeFrame.Length != scene.ObjectCount
            || !geometry.ObjectLayer.SequenceEqual(scene.ObjectLayer)
            || !geometry.ObjectKeyframeFrame.SequenceEqual(scene.ObjectKeyframeFrame))
        {
            throw new InvalidDataException(
                $"Symbol '{symbol.Name}' has mismatched geometry and timeline metadata.");
        }

        for (var index = 0; index < geometry.Layers.Length; index++)
        {
            var layer = geometry.Layers[index];
            if (layer is null
                || !string.Equals(layer.Id, scene.LayerIds[index], StringComparison.Ordinal)
                || layer.Kind != scene.LayerKinds[index]
                || layer.BlendMode != (index < scene.LayerBlendModes.Length
                    ? scene.LayerBlendModes[index]
                    : LayerBlendMode.Normal))
            {
                throw new InvalidDataException(
                    $"Symbol '{symbol.Name}' has mismatched layer metadata.");
            }
        }
    }

    /// <summary>
    /// Attaches the packaged nested instances to an imported container, remapping
    /// both the child symbol reference and the timeline target ids.
    /// </summary>
    private static void AttachInstances(
        VectorProject project,
        DrawingObjectDefinition container,
        DrawingObjectSymbolPackage.SymbolPackageEntry symbol,
        IReadOnlyDictionary<string, DrawingObjectDefinition> imported)
    {
        if (symbol.Instances.Length == 0) return;

        foreach (var instance in symbol.Instances)
        {
            if (!imported.TryGetValue(instance.DrawingObjectId, out var child)) continue;
            if (!project.CanContainDrawingObject(container.Id, child.Id)) continue;

            var target = new DrawingObjectInstanceDefinition
            {
                DrawingObjectId = child.Id,
                SceneLayerId = instance.SceneLayerId,
                Name = instance.Name,
                Visible = instance.Visible,
                X = instance.X,
                Y = instance.Y,
                Z = instance.Z,
                RotationX = instance.RotationX,
                RotationY = instance.RotationY,
                RotationZ = instance.RotationZ,
                SkewX = instance.SkewX,
                SkewY = instance.SkewY,
                ScaleX = instance.ScaleX,
                ScaleY = instance.ScaleY,
                ScaleZ = instance.ScaleZ,
                RotationPivot = instance.RotationPivot,
                ScalePivot = instance.ScalePivot,
                Distortion = instance.Distortion?.DeepClone(),
                Alpha = instance.Alpha,
                TintArgb = instance.TintArgb,
                Filters = instance.Filters,
                BlendMode = instance.BlendMode,
                OpticalMaterialOverride = instance.OpticalMaterialOverride,
                PlaybackFps = instance.PlaybackFps,
                PlaybackMode = instance.PlaybackMode,
                HoldFrame = instance.HoldFrame
            };
            target.RestoreStateKeyframes(instance.StateKeyframes);
            container.AddInstance(project, target);
        }
    }

    /// <summary>
    /// Orders packaged symbols so every symbol appears after the symbols it nests.
    /// </summary>
    private static List<DrawingObjectSymbolPackage.SymbolPackageEntry> OrderByDependency(
        DrawingObjectSymbolPackage package)
    {
        var byId = package.Symbols.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var ordered = new List<DrawingObjectSymbolPackage.SymbolPackageEntry>(package.Symbols.Length);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void Visit(DrawingObjectSymbolPackage.SymbolPackageEntry symbol)
        {
            if (!visited.Add(symbol.Id)) return;
            foreach (var instance in symbol.Instances)
            {
                if (byId.TryGetValue(instance.DrawingObjectId, out var child)) Visit(child);
            }

            ordered.Add(symbol);
        }

        // Visit the root first so its closure is contiguous, then any extras.
        Visit(byId[package.RootSymbolId]);
        foreach (var symbol in package.Symbols) Visit(symbol);
        return ordered;
    }

    /// <summary>
    /// Assigns each imported symbol a name that does not collide with the existing
    /// project, keeping the packaged name when it is still free.
    /// </summary>
    private static Dictionary<string, string> ResolveUniqueNames(
        VectorProject project,
        IReadOnlyList<DrawingObjectSymbolPackage.SymbolPackageEntry> ordered)
    {
        var taken = project.DrawingObjects
            .Select(item => item.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var symbol in ordered)
        {
            var baseName = string.IsNullOrWhiteSpace(symbol.Name) ? "Symbol" : symbol.Name.Trim();
            var candidate = baseName;
            for (var suffix = 2; !taken.Add(candidate); suffix++)
            {
                candidate = $"{baseName} {suffix}";
            }

            result[symbol.Id] = candidate;
        }

        return result;
    }

    /// <summary>
    /// Rebuilds the packaged folder chain in the project, reusing folders that already
    /// exist at the same path so repeated imports do not multiply folders.
    /// </summary>
    private static Dictionary<string, string> MergeFolders(
        VectorProject project,
        DrawingObjectSymbolPackage package)
    {
        // Path -> folder id. Keyed by path (not by folder id), because the packaged
        // metadata identifies folders by path and re-import must reuse the folder that
        // already occupies each path rather than creating a parallel copy.
        var byPath = BuildFolderPathToIdLookup(project);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in package.Folders)
        {
            var path = folder.Path;
            while (path.Length > 0)
            {
                paths.Add(path);
                var separator = path.LastIndexOf('/');
                path = separator < 0 ? "" : path[..separator];
            }
        }
        var pending = paths.ToList();
        while (pending.Count > 0)
        {
            var progressed = false;
            for (var index = pending.Count - 1; index >= 0; index--)
            {
                var path = pending[index];
                if (byPath.ContainsKey(path))
                {
                    pending.RemoveAt(index);
                    progressed = true;
                    continue;
                }

                var separator = path.LastIndexOf('/');
                var parentPath = separator < 0 ? "" : path[..separator];
                var name = separator < 0 ? path : path[(separator + 1)..];
                // Create parents first so the chain is never orphaned.
                var parentId = parentPath.Length == 0 ? "" : byPath.GetValueOrDefault(parentPath, null!);
                if (parentId is null) continue;

                if (!project.TryAddAssetFolder(name, parentId, out var folder) || folder is null)
                {
                    // Treat an unexpected failure as a hard error so import stays atomic.
                    throw new InvalidDataException($"The library folder '{path}' could not be created.");
                }

                byPath[path] = folder.Id;
                pending.RemoveAt(index);
                progressed = true;
            }

            if (!progressed)
            {
                throw new InvalidDataException("The symbol package declares a folder path with no valid parent.");
            }
        }

        return byPath;
    }

    /// <summary>
    /// Merges packaged tag definitions by name. Existing tags keep their project id
    /// and colour; only genuinely new tags are created using the packaged colour.
    ///
    /// The project exposes tag definitions only through a validated whole-list edit,
    /// so the merged list is applied through that entry point against an anchor
    /// symbol whose own assignments are preserved verbatim. Other symbols' existing
    /// assignments are retained by the project API.
    /// </summary>
    private static Dictionary<string, string> MergeTags(
        VectorProject project,
        DrawingObjectSymbolPackage package)
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in project.AssetTags) byName[tag.Name] = tag.Id;
        if (package.Tags.Length == 0) return byName;
        if (project.AssetTags.Count + package.Tags.Count(tag => !byName.ContainsKey(tag.Name)) > VectorProject.MaxAssetTagCount)
            throw new InvalidDataException("The packaged asset tags would exceed the project tag limit.");

        var definitions = project.AssetTags
            .Select(tag => new ProjectAssetTagData(tag.Id, tag.Name, tag.ColorArgb))
            .ToList();
        var added = false;
        foreach (var tag in package.Tags)
        {
            if (byName.ContainsKey(tag.Name)) continue;
            if (definitions.Count >= VectorProject.MaxAssetTagCount) break;
            definitions.Add(new ProjectAssetTagData(Guid.NewGuid().ToString("N"), tag.Name, tag.ColorArgb));
            added = true;
        }

        if (!added) return byName;

        var anchor = project.DrawingObjects[0];
        if (!project.TryApplyAssetTagEdit(anchor.Id, definitions, anchor.AssetTagIds))
        {
            throw new InvalidDataException("The packaged asset tags could not be merged.");
        }

        byName.Clear();
        foreach (var tag in project.AssetTags) byName[tag.Name] = tag.Id;
        return byName;
    }

    private static AnimationTimelineSnapshot CloneTimeline(AnimationTimelineSnapshot timeline)
    {
        return new AnimationTimelineSnapshot
        {
            MotionParents = timeline.MotionParents.ToArray(),
            Tracks = timeline.Tracks.Select(track => new AnimationTimelineTrackSnapshot
            {
                Id = track.Id,
                TargetId = track.TargetId,
                TabGroupId = track.TabGroupId,
                IsCollisionTerrain = track.IsCollisionTerrain,
                Duration = track.Duration,
                Keyframes = track.Keyframes.ToArray(),
                Tweens = track.Tweens.ToArray(),
                InterruptedTweens = track.InterruptedTweens.ToArray()
            }).ToArray(),
            TabGroups = timeline.TabGroups.ToArray(),
            ActiveTabGroupId = timeline.ActiveTabGroupId,
            TabGroupOrderingEnabled = timeline.TabGroupOrderingEnabled
        };
    }

    private static DrawingObjectDefinition? FindDrawingObject(VectorProject project, string id)
    {
        DrawingObjectDefinition? result = null;
        foreach (var drawingObject in project.DrawingObjects)
        {
            if (!string.Equals(drawingObject.Id, id, StringComparison.Ordinal)) continue;
            if (result is not null) return null;
            result = drawingObject;
        }

        return result;
    }

    /// <summary>
    /// Builds a lookup from library folder path to folder id, the inverse of
    /// <see cref="BuildFolderPathLookup"/>. The library root is represented by the
    /// empty path and is intentionally absent.
    /// </summary>
    private static Dictionary<string, string> BuildFolderPathToIdLookup(VectorProject project)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, path) in BuildFolderPathLookup(project))
        {
            // A malformed or ambiguous chain must not silently alias two folders onto
            // one path; the first writer wins and later collisions are dropped.
            result.TryAdd(path, id);
        }

        return result;
    }

    /// <summary>
    /// Builds a lookup from library folder id to its slash-separated path.
    /// </summary>
    private static Dictionary<string, string> BuildFolderPathLookup(VectorProject project)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var parents = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in project.AssetFolders)
        {
            names[folder.Id] = folder.Name;
            parents[folder.Id] = folder.ParentFolderId;
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in project.AssetFolders)
        {
            var segments = new List<string>();
            var current = folder.Id;
            for (var hop = 0; hop < project.AssetFolders.Count; hop++)
            {
                if (!names.TryGetValue(current, out var name)) break;
                segments.Insert(0, name);
                if (!parents.TryGetValue(current, out var parent) || string.IsNullOrWhiteSpace(parent)) break;
                current = parent;
            }

            result[folder.Id] = DrawingObjectSymbolPackage.BuildFolderPath(segments);
        }

        return result;
    }

    private static void RemoveUnconditionally(VectorProject project, string drawingObjectId)
    {
        // Rollback must succeed even when the failure happened mid-merge, so removal is
        // attempted but never allowed to mask the original exception.
        try
        {
            project.TryRemoveDrawingObject(drawingObjectId, out _);
        }
        catch
        {
            // Ignored: the original failure is the actionable error.
        }
    }

    private static void TryDelete(string path, string? directory)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            if (!string.IsNullOrEmpty(directory)
                && Directory.Exists(directory)
                && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch
        {
            // Scratch cleanup is best effort and must not fail an export or import.
        }
    }
}
