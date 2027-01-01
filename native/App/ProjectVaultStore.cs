using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace VectorAnimationEngine;

internal sealed record ProjectLoadProgress(string Stage, int Completed = 0, int Total = 0, string Item = "",
    string Operation = "", string RelativePath = "");

internal sealed record ProjectSaveProgress(string Stage, int Completed = 0, int Total = 0, string Item = "");

internal static class ProjectVaultStore
{
    internal const string ProjectExtension = ".v2dProject";

    private const int MinimumReadableManifestFormatVersion = 1;
    private const int ManifestFormatVersion = 8;
    /// <summary>
    /// Format 5 added the managed image asset library (.Vault/Images).
    /// </summary>
    private const int FirstManifestFormatVersionWithImageAssets = 5;

    /// <summary>
    /// The format version this build writes. Exposed so regressions assert against the
    /// current value instead of a hardcoded number that every format bump invalidates.
    /// </summary>
    internal const int CurrentManifestFormatVersion = ManifestFormatVersion;

    private const int TimelineFormatVersion = 1;
    // Older readers must reject audio scenes instead of silently discarding their sources on save.
    private const int AudioTimelineFormatVersion = 2;
    private const int PostTimelineFormatVersion = 3;
    private const int MediaTimelineFormatVersion = 4;
    private const string VaultDirectoryName = ".Vault";
    private const string VaultImageDirectoryName = "Images";
    private const string TimelineDirectoryName = ".TimeLine";
    private const string DrawingTimelineDirectoryName = "Drawings";
    private const string SceneTimelineDirectoryName = "Scenes";
    private const string LegacyTimelineFileExtension = ".json";
    private const string CompressedTimelineFileExtension = ".json.br";
    private const string SaveJournalFileName = ".v2d-save-journal.json";
    private const int SaveJournalVersion = 1;
    private const string GeneratorSoftware = "Vector 2D Animation Engine";
    private const long MaxManifestBytes = 64L * 1024 * 1024;
    private const long MaxTimelineBytes = 128L * 1024 * 1024;
    private const long MaxSvgAssetBytes = 128L * 1024 * 1024;
    private const long MaxImageAssetBytes = BitmapImageFormats.MaximumSourceBytes;
    private const int MaxAssetFolders = 100_000;
    private const int MaxAssetTags = VectorProject.MaxAssetTagCount;
    private const int MaxExternalSvgAssets = VectorProject.MaxExternalSvgAssetCount;
    private const int MaxImageAssets = VectorProject.MaxImageAssetCount;
    private const int MaxDrawingObjects = 100_000;
    private const int MaxScenes = 100_000;
    private const int MaxSceneMaskLayers = ushort.MaxValue;
    private const int MaxSceneMaskObjects = 1_000_000;
    private const int MaxSceneShots = SceneDefinition.MaximumShots;
    private const int MaxTimelineTabGroupNameLength = 80;
    private const long MaxProjectBytes = 8L * 1024 * 1024 * 1024;
    private const long MaxSaveJournalBytes = 16L * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        IncludeFields = true,
        MaxDepth = 256,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly JsonSerializerOptions TimelineJsonOptions = new(JsonOptions)
    {
        WriteIndented = false
    };

    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    internal static string SafeProjectFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var normalized = new string(name.Trim().Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(normalized) ? "Untitled Project" : normalized;
    }

    internal static string Save(VectorProject project, string manifestPath) => Save(project, manifestPath, null);

    internal static string Save(VectorProject project, string manifestPath, IProgress<ProjectSaveProgress>? progress)
    {
        progress?.Report(new("Preparing project"));
        ArgumentNullException.ThrowIfNull(project);
        var fullManifestPath = NormalizeManifestPath(manifestPath);
        var projectRoot = Path.GetDirectoryName(fullManifestPath)!;
        Directory.CreateDirectory(projectRoot);
        RejectReparsePoint(projectRoot);
        RecoverInterruptedSave(projectRoot, fullManifestPath);

        var snapshot = project.CreateRestartSnapshot();
        ValidateRestartSnapshot(snapshot, projectRoot);
        EnsureDedicatedProjectRoot(projectRoot, fullManifestPath, snapshot.Id);
        ValidateManagedTargetShapes(projectRoot, fullManifestPath);

        var operationId = Guid.NewGuid().ToString("N");
        var stagingRoot = Path.Combine(projectRoot, $".v2d-save-{operationId}.staging");
        var backupRoot = Path.Combine(projectRoot, $".v2d-save-{operationId}.backup");
        var retainRecoveryFiles = false;
        try
        {
            var stagingVault = Path.Combine(stagingRoot, VaultDirectoryName);
            var stagingDrawingTimelines = Path.Combine(
                stagingRoot,
                TimelineDirectoryName,
                DrawingTimelineDirectoryName);
            var stagingSceneTimelines = Path.Combine(
                stagingRoot,
                TimelineDirectoryName,
                SceneTimelineDirectoryName);
            Directory.CreateDirectory(stagingVault);
            Directory.CreateDirectory(stagingDrawingTimelines);
            Directory.CreateDirectory(stagingSceneTimelines);

            var namedPaths = BuildNamedDrawingPaths(snapshot.DrawingObjects.Select(d => (d.Id, d.Name, d.AssetFolderId)),
                snapshot.AssetFolders.Select(f => (f.Id, f.Name, f.ParentFolderId)),
                relative => Directory.CreateDirectory(Path.Combine(stagingRoot, relative)));
            foreach (var relative in namedPaths.Values) Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(stagingRoot, relative))!);
            // Snapshot objects are independent and immutable during staging.
            // Bound concurrency to two so compression and SVG preview trees
            // cannot multiply peak memory with the machine's core count.
            var drawingEntries = new DrawingManifestEntry[snapshot.DrawingObjects.Length];
            var progressGate = new object();
            var completedFiles = 0;
            var totalFiles = snapshot.DrawingObjects.Length + snapshot.Scenes.Length
                + snapshot.ImageAssets.Length + snapshot.ExternalSvgAssets.Length;
            void FileCompleted(string name)
            {
                lock (progressGate)
                    progress?.Report(new("Generating project files", ++completedFiles, totalFiles, name));
            }
            progress?.Report(new("Generating project files", 0, totalFiles));
            try
            {
                Parallel.For(0, snapshot.DrawingObjects.Length,
                    new ParallelOptions { MaxDegreeOfParallelism = Math.Min(2, Environment.ProcessorCount) }, drawingIndex =>
                {
                    var drawing = snapshot.DrawingObjects[drawingIndex];
                    var svgRelativePath = namedPaths[drawing.Id];
                    var timelineRelativePath = DrawingTimelineRelativePath(drawing.Id, ManifestFormatVersion);
                    var svgPath = ResolveExpectedRelativePath(stagingRoot, svgRelativePath, svgRelativePath);
                    var timelinePath = ResolveExpectedRelativePath(stagingRoot, timelineRelativePath, timelineRelativePath);

                    DrawingObjectSvgCodec.Write(svgPath, drawing.Id, drawing.Scene);
                    FlushFileToDisk(svgPath);
                    WriteCompressedJson(timelinePath, DrawingTimelineDocument.From(drawing));
                    ValidateMaximumFileSize(svgPath, MaxSvgAssetBytes, "drawing SVG");
                    ValidateMaximumFileSize(timelinePath, MaxTimelineBytes, "drawing timeline");
                    drawingEntries[drawingIndex] = new DrawingManifestEntry
                    {
                        Id = drawing.Id,
                        Name = drawing.Name,
                        Kind = drawing.Kind,
                        Detail = drawing.Detail,
                        AssetFolderId = drawing.AssetFolderId,
                        AssetTagIds = drawing.AssetTagIds,
                        AnchorX = drawing.AnchorX,
                        AnchorY = drawing.AnchorY,
                        SnapPoints = drawing.SnapPoints,
                        CreatedAt = drawing.CreatedAt,
                        SvgPath = svgRelativePath,
                        SvgSha256 = ComputeSha256(svgPath),
                        TimelinePath = timelineRelativePath,
                        TimelineSha256 = ComputeSha256(timelinePath)
                    };
                    FileCompleted(drawing.Name);
                });
            }
            catch (AggregateException exception)
            {
                // All workers have stopped before staging cleanup. Preserve
                // the existing storage exception contract for callers.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(
                    exception.Flatten().InnerExceptions[0]).Throw();
                throw;
            }

            var sceneEntries = new List<SceneManifestEntry>(snapshot.Scenes.Length);
            foreach (var scene in snapshot.Scenes)
            {
                var timelineRelativePath = SceneTimelineRelativePath(scene.Id, ManifestFormatVersion);
                var timelinePath = ResolveExpectedRelativePath(stagingRoot, timelineRelativePath, timelineRelativePath);
                WriteCompressedJson(timelinePath, SceneTimelineDocument.From(scene, stagingRoot));
                ValidateMaximumFileSize(timelinePath, MaxTimelineBytes, "scene timeline");
                sceneEntries.Add(new SceneManifestEntry
                {
                    Id = scene.Id,
                    Name = scene.Name,
                    Detail = scene.Detail,
                    Dimension = scene.Dimension,
                    Camera = scene.Camera,
                    CreatedAt = scene.CreatedAt,
                    TimelinePath = timelineRelativePath,
                    TimelineSha256 = ComputeSha256(timelinePath)
                });
                FileCompleted(scene.Name);
            }

            var stagingImages = Path.Combine(stagingVault, VaultImageDirectoryName);
            if (snapshot.ImageAssets.Length > 0) Directory.CreateDirectory(stagingImages);
            var imageEntries = new List<ImageAssetDescriptor>(snapshot.ImageAssets.Length);
            foreach (var imageAsset in snapshot.ImageAssets)
            {
                // The source file may have been moved or replaced since import. A save must
                // not silently drop the asset, so a missing source fails the whole save and
                // leaves the previous project intact rather than writing a broken reference.
                if (!File.Exists(imageAsset.SourcePath))
                {
                    throw new InvalidDataException(
                        $"Image asset '{imageAsset.Name}' is missing its source file.");
                }

                var imageRelativePath = imageAsset.ProjectRelativePath;
                var imagePath = ResolveExpectedRelativePath(stagingRoot, imageRelativePath, imageRelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(imagePath)!);
                ProjectTemporaryResources.RejectReparsePath(imageAsset.SourcePath);
                ValidateMaximumFileSize(imageAsset.SourcePath, MaxImageAssetBytes, "image asset");
                File.Copy(imageAsset.SourcePath, imagePath, overwrite: true);
                FlushFileToDisk(imagePath);
                ValidateMaximumFileSize(imagePath, MaxImageAssetBytes, "image asset");
                var sha256 = ComputeSha256(imagePath);
                if (!string.Equals(sha256, imageAsset.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"Image asset '{imageAsset.Name}' changed on disk since it was imported.");
                }

                imageEntries.Add(new ImageAssetDescriptor
                {
                    AssetFolderId = imageAsset.AssetFolderId,
                    AssetTagIds = imageAsset.AssetTagIds,
                    Id = imageAsset.Id,
                    Name = imageAsset.Name,
                    SourcePath = imageAsset.SourcePath,
                    OriginalSourcePath = imageAsset.OriginalSourcePath,
                    ProjectRelativePath = imageRelativePath,
                    Sha256 = sha256,
                    PixelWidth = imageAsset.PixelWidth,
                    PixelHeight = imageAsset.PixelHeight,
                    NaturalPixelsPerUnit = imageAsset.NaturalPixelsPerUnit,
                    ImportSettings = imageAsset.ImportSettings,
                    CreatedAt = imageAsset.CreatedAt
                });
                FileCompleted(imageAsset.Name);
            }

            var svgEntries = new List<ExternalSvgAssetDescriptor>();
            foreach (var asset in snapshot.ExternalSvgAssets)
            {
                ProjectTemporaryResources.RejectReparsePath(asset.SourcePath);
                ValidateMaximumFileSize(asset.SourcePath, MaxSvgAssetBytes, "SVG asset");
                var relative = $".Vault/ExternalSvg/{asset.Id}.svg";
                var destination = ResolveExpectedRelativePath(stagingRoot, relative, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(asset.SourcePath, destination);
                FlushFileToDisk(destination);
                var hash = ComputeSha256(destination);
                if (asset.ProjectRelativePath.StartsWith(".Vault/ExternalSvg/", StringComparison.Ordinal)
                    && !string.Equals(hash, asset.LastKnownSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"SVG asset '{asset.Name}' changed on disk.");
                svgEntries.Add(new ExternalSvgAssetDescriptor
                {
                    AssetFolderId = asset.AssetFolderId, AssetTagIds = asset.AssetTagIds,
                    Id = asset.Id, Name = asset.Name, SourcePath = asset.SourcePath,
                    OriginalSourcePath = asset.OriginalSourcePath,
                    ProjectRelativePath = relative, LastKnownSha256 = hash, CreatedAt = asset.CreatedAt
                });
                FileCompleted(asset.Name);
            }

            var manifest = new ProjectManifest
            {
                FormatVersion = ManifestFormatVersion,
                Generator = new GeneratorDescriptor
                {
                    Software = GeneratorSoftware,
                    Version = typeof(ProjectVaultStore).Assembly.GetName().Version?.ToString() ?? "0.0.0.0",
                    SavedUtc = DateTimeOffset.UtcNow
                },
                Project = new ProjectDescriptor
                {
                    Id = snapshot.Id,
                    Name = snapshot.Name,
                    PlaybackFps = snapshot.PlaybackFps,
                    LoopPlayback = snapshot.LoopPlayback,
                    PlaybackStartFrame = snapshot.PlaybackStartFrame,
                    PlaybackEndFrame = snapshot.PlaybackEndFrame
                },
                AssetTags = snapshot.AssetTags.Select(AssetTagDescriptor.From).ToArray(),
                AssetFolders = snapshot.AssetFolders.Select(AssetFolderDescriptor.From).ToArray(),
                ExternalSvgAssets = svgEntries.ToArray(),
                ImageAssets = imageEntries.ToArray(),
                DrawingObjects = drawingEntries.ToArray(),
                Scenes = sceneEntries.ToArray()
            };
            ValidateManifest(manifest, projectRoot);

            var stagingManifest = Path.Combine(stagingRoot, Path.GetFileName(fullManifestPath));
            WriteJson(stagingManifest, manifest);
            ValidateMaximumFileSize(stagingManifest, MaxManifestBytes, "project manifest");
            progress?.Report(new("Validating generated project"));
            _ = LoadValidatedProject(stagingManifest);
            progress?.Report(new("Committing project"));
            CommitManagedFiles(stagingRoot, backupRoot, projectRoot, fullManifestPath, snapshot.Id);
            foreach (var asset in project.ImageAssets)
                asset.SourcePath = Path.Combine(projectRoot, asset.ProjectRelativePath.Replace('/', Path.DirectorySeparatorChar));
            foreach (var asset in project.ExternalSvgAssets)
            {
                var entry = svgEntries.Single(item => item.Id == asset.Id);
                asset.ProjectRelativePath = entry.ProjectRelativePath;
                asset.LastKnownSha256 = entry.LastKnownSha256;
                asset.SourcePath = Path.Combine(projectRoot, entry.ProjectRelativePath.Replace('/', Path.DirectorySeparatorChar));
            }
            progress?.Report(new("Project generation complete", 1, 1));
            return fullManifestPath;
        }
        catch (ProjectSaveRecoveryException)
        {
            retainRecoveryFiles = true;
            throw;
        }
        finally
        {
            if (!retainRecoveryFiles)
            {
                DeleteDirectoryBestEffort(stagingRoot);
                DeleteDirectoryBestEffort(backupRoot);
            }
        }
    }

    internal static VectorProject Load(string manifestPath) => Load(manifestPath, null);

    internal static VectorProject Load(string manifestPath, IProgress<ProjectLoadProgress>? progress)
    {
        progress?.Report(new("Checking project recovery"));
        var fullManifestPath = NormalizeManifestPath(manifestPath);
        var projectRoot = Path.GetDirectoryName(fullManifestPath)!;
        if (Directory.Exists(projectRoot))
        {
            RejectReparsePoint(projectRoot);
            RecoverInterruptedSave(projectRoot, fullManifestPath);
        }
        return LoadValidatedProject(fullManifestPath, progress);
    }

    private static VectorProject LoadValidatedProject(string fullManifestPath, IProgress<ProjectLoadProgress>? progress = null)
    {
        var projectRoot = Path.GetDirectoryName(fullManifestPath)!;
        if (!File.Exists(fullManifestPath))
        {
            throw new FileNotFoundException("The project manifest does not exist.", fullManifestPath);
        }

        RejectReparsePoint(projectRoot);
        RejectReparsePoint(fullManifestPath);
        progress?.Report(new("Reading project manifest", Item: Path.GetFileName(fullManifestPath)));
        var manifest = ReadJson<ProjectManifest>(fullManifestPath, MaxManifestBytes);
        ValidateManifest(manifest, projectRoot);
        var projectBytes = new FileInfo(fullManifestPath).Length;
        var decodedTimelineBytesTotal = 0L;

        var drawingIdsForValidation = manifest.DrawingObjects.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var drawings = new DrawingObjectRestartSnapshot[manifest.DrawingObjects.Length];
        progress?.Report(new("Loading project symbols", 0, drawings.Length));
        for (var index = 0; index < manifest.DrawingObjects.Length; index++)
        {
            var entry = manifest.DrawingObjects[index];
            var expectedSvgPath = ExpectedDrawingSvgPath(manifest, entry);
            var expectedTimelinePath = DrawingTimelineRelativePath(entry.Id, manifest.FormatVersion);
            var svgPath = ResolveExpectedRelativePath(projectRoot, entry.SvgPath, expectedSvgPath);
            var timelinePath = ResolveExpectedRelativePath(projectRoot, entry.TimelinePath, expectedTimelinePath);
            progress?.Report(new("Loading project symbols", index, drawings.Length, entry.Name,
                "Verifying file checksums", entry.SvgPath));
            projectBytes = AddProjectBytes(
                projectBytes,
                ValidateFile(svgPath, entry.SvgSha256, MaxSvgAssetBytes, "drawing SVG"));
            projectBytes = AddProjectBytes(
                projectBytes,
                ValidateFile(timelinePath, entry.TimelineSha256, MaxTimelineBytes, "drawing timeline"));

            progress?.Report(new("Loading project symbols", index, drawings.Length, entry.Name,
                "Decoding drawing data", entry.SvgPath));
            var sceneSnapshot = DrawingObjectSvgCodec.Read(svgPath, entry.Id);
            progress?.Report(new("Loading project symbols", index, drawings.Length, entry.Name,
                "Reading timeline data", entry.TimelinePath));
            var timeline = ReadTimeline<DrawingTimelineDocument>(
                timelinePath,
                manifest.FormatVersion,
                out var timelineDecodedBytes);
            decodedTimelineBytesTotal = AddDecodedTimelineBytes(decodedTimelineBytesTotal, timelineDecodedBytes);
            ValidateDrawingTimeline(timeline, sceneSnapshot, entry.Id, drawingIdsForValidation);
            drawings[index] = new DrawingObjectRestartSnapshot
            {
                Id = entry.Id,
                Name = entry.Name,
                Kind = entry.Kind,
                Detail = entry.Detail,
                AssetFolderId = entry.AssetFolderId,
                AssetTagIds = entry.AssetTagIds,
                AnchorX = entry.AnchorX,
                AnchorY = entry.AnchorY,
                SnapPoints = entry.SnapPoints,
                CreatedAt = entry.CreatedAt,
                Scene = CopyWithTimeline(sceneSnapshot, timeline.Timeline),
                Instances = timeline.Instances
            };
            progress?.Report(new("Loading project symbols", index + 1, drawings.Length, entry.Name));
        }

        var imageAssets = new ImageAssetRestartSnapshot[manifest.ImageAssets.Length];
        progress?.Report(new("Loading project images", 0, imageAssets.Length));
        for (var index = 0; index < manifest.ImageAssets.Length; index++)
        {
            var entry = manifest.ImageAssets[index];
            // The managed file is the canonical .Vault/Images/<id> path plus a supported
            // image extension, matching what ValidateImageAssets accepts.
            var expectedImagePath = ImageAssetRelativePath(entry.Id)
                + Path.GetExtension(entry.ProjectRelativePath);
            var imagePath = ResolveExpectedRelativePath(projectRoot, entry.ProjectRelativePath, expectedImagePath);
            progress?.Report(new("Loading project images", index, imageAssets.Length, entry.Name,
                "Verifying file checksums", entry.ProjectRelativePath));
            projectBytes = AddProjectBytes(
                projectBytes,
                ValidateFile(imagePath, entry.Sha256, MaxImageAssetBytes, "image asset"));

            // The managed copy is authoritative for rendering: once imported, the project
            // must keep working even when the original file is moved or deleted. SourcePath
            // is retained only as a diagnostic breadcrumb and a Relink target.
            imageAssets[index] = new ImageAssetRestartSnapshot
            {
                AssetFolderId = entry.AssetFolderId, AssetTagIds = entry.AssetTagIds,
                Id = entry.Id,
                Name = entry.Name,
                SourcePath = imagePath,
                OriginalSourcePath = entry.OriginalSourcePath,
                ProjectRelativePath = entry.ProjectRelativePath,
                Sha256 = entry.Sha256,
                PixelWidth = entry.PixelWidth,
                PixelHeight = entry.PixelHeight,
                NaturalPixelsPerUnit = entry.NaturalPixelsPerUnit,
                ImportSettings = entry.ImportSettings,
                CreatedAt = entry.CreatedAt
            };
            progress?.Report(new("Loading project images", index + 1, imageAssets.Length, entry.Name));
        }

        var scenes = new SceneRestartSnapshot[manifest.Scenes.Length];
        progress?.Report(new("Loading project scenes", 0, scenes.Length));
        for (var index = 0; index < manifest.Scenes.Length; index++)
        {
            var entry = manifest.Scenes[index];
            var expectedTimelinePath = SceneTimelineRelativePath(entry.Id, manifest.FormatVersion);
            var timelinePath = ResolveExpectedRelativePath(projectRoot, entry.TimelinePath, expectedTimelinePath);
            progress?.Report(new("Loading project scenes", index, scenes.Length, entry.Name,
                "Verifying file checksums", entry.TimelinePath));
            projectBytes = AddProjectBytes(
                projectBytes,
                ValidateFile(timelinePath, entry.TimelineSha256, MaxTimelineBytes, "scene timeline"));
            progress?.Report(new("Loading project scenes", index, scenes.Length, entry.Name,
                "Reading timeline data", entry.TimelinePath));
            var timeline = ReadTimeline<SceneTimelineDocument>(
                timelinePath,
                manifest.FormatVersion,
                out var timelineDecodedBytes);
            decodedTimelineBytesTotal = AddDecodedTimelineBytes(decodedTimelineBytesTotal, timelineDecodedBytes);
            ValidateSceneTimeline(timeline, entry.Id, manifest.DrawingObjects, manifest.ImageAssets);
            scenes[index] = new SceneRestartSnapshot
            {
                EditList = timeline.EditList.Validate(),
                Dubbing = ReadDubbing(projectRoot, timeline, ref projectBytes),
                Id = entry.Id,
                Name = entry.Name,
                Detail = entry.Detail,
                Dimension = entry.Dimension,
                Camera = entry.Camera,
                Canvas = timeline.Canvas,
                BlockGrid = timeline.BlockGrid,
                RulerGuides = RulerGuideValidation.Copy(timeline.RulerGuides),
                CanvasWelcomeDismissed = timeline.CanvasWelcomeDismissed,
                Lights = timeline.Lights,
                CreatedAt = entry.CreatedAt,
                Layers = timeline.Layers,
                Instances = timeline.Instances,
                Timeline = timeline.Timeline,
                Shots = timeline.Shots,
                OnionSkinEnabled = timeline.OnionSkinEnabled,
                OnionSkinPreviousFrames = timeline.OnionSkinPreviousFrames,
                OnionSkinNextFrames = timeline.OnionSkinNextFrames
            };
            progress?.Report(new("Loading project scenes", index + 1, scenes.Length, entry.Name));
        }

        progress?.Report(new("Loading project scenes", scenes.Length, scenes.Length));
        progress?.Report(new("Validating project references"));
        var externalSvgAssets = manifest.ExternalSvgAssets.Select(item => item.ToSnapshot()).ToArray();
        if (manifest.FormatVersion >= 6)
        {
            for (var index = 0; index < externalSvgAssets.Length; index++)
            {
                var entry = manifest.ExternalSvgAssets[index];
                var expected = $".Vault/ExternalSvg/{entry.Id}.svg";
                var path = ResolveExpectedRelativePath(projectRoot, entry.ProjectRelativePath, expected);
                progress?.Report(new("Validating project references", index, externalSvgAssets.Length, entry.Name,
                    "Verifying file checksums", entry.ProjectRelativePath));
                projectBytes = AddProjectBytes(projectBytes,
                    ValidateFile(path, entry.LastKnownSha256, MaxSvgAssetBytes, "SVG asset"));
                externalSvgAssets[index] = new ExternalSvgAssetRestartSnapshot
                {
                    AssetFolderId = entry.AssetFolderId, AssetTagIds = entry.AssetTagIds,
                    Id = entry.Id, Name = entry.Name, SourcePath = path,
                    OriginalSourcePath = entry.OriginalSourcePath,
                    ProjectRelativePath = expected, LastKnownSha256 = entry.LastKnownSha256,
                    CreatedAt = entry.CreatedAt
                };
            }
        }

        var snapshot = new ProjectRestartSnapshot
        {
            Id = manifest.Project.Id,
            Name = manifest.Project.Name,
            PlaybackFps = manifest.Project.PlaybackFps,
            LoopPlayback = manifest.Project.LoopPlayback,
            PlaybackStartFrame = manifest.Project.PlaybackStartFrame,
            PlaybackEndFrame = manifest.Project.PlaybackEndFrame,
            AssetTags = manifest.AssetTags.Select(item => item.ToSnapshot()).ToArray(),
            AssetFolders = manifest.AssetFolders.Select(item => item.ToSnapshot()).ToArray(),
            ExternalSvgAssets = externalSvgAssets,
            ImageAssets = imageAssets,
            DrawingObjects = drawings,
            Scenes = scenes
        };
        if (manifest.FormatVersion < 7
            && (drawings.Any(drawing => drawing.Scene.ImportedSvgAssetIds.Count > 0)
                || scenes.Any(scene =>
                    scene.Layers.DrawingScene is { } drawing && drawing.ImportedSvgAssetIds is { Count: > 0 }
                    || scene.Layers.Layers.Any(layer =>
                        layer.MaskScene is { } mask && mask.ImportedSvgAssetIds.Count > 0))))
            throw new InvalidDataException("Older project formats cannot contain shared SVG references.");
        ValidateRestartSnapshot(snapshot, projectRoot);
        progress?.Report(new("Restoring project document", Item: manifest.Project.Name));
        var project = VectorProject.RestoreRestartSnapshot(snapshot);
        progress?.Report(new("Project loaded", 1, 1));
        return project;
    }

    internal static (string StagingRoot, string BackupRoot, string JournalPath) GetSaveRecoveryPathsForRegression(
        string manifestPath,
        string operationId)
    {
        var fullManifestPath = NormalizeManifestPath(manifestPath);
        if (!IsCanonicalOperationId(operationId))
        {
            throw new ArgumentException("A canonical N-format operation ID is required.", nameof(operationId));
        }
        var projectRoot = Path.GetDirectoryName(fullManifestPath)!;
        return (
            Path.Combine(projectRoot, $".v2d-save-{operationId}.staging"),
            Path.Combine(projectRoot, $".v2d-save-{operationId}.backup"),
            Path.Combine(projectRoot, SaveJournalFileName));
    }

    internal static void WriteSaveJournalForRegression(
        string manifestPath,
        string operationId,
        string projectId,
        bool hadManagedProject,
        bool installed)
    {
        var fullManifestPath = NormalizeManifestPath(manifestPath);
        var projectRoot = Path.GetDirectoryName(fullManifestPath)!;
        RejectReparsePoint(projectRoot);
        var journal = new SaveJournal
        {
            Version = SaveJournalVersion,
            OperationId = operationId,
            ManifestFileName = Path.GetFileName(fullManifestPath),
            ProjectId = projectId,
            HadManagedProject = hadManagedProject,
            State = installed ? SaveJournalState.Installed : SaveJournalState.Prepared
        };
        ValidateSaveJournal(journal, fullManifestPath);
        WriteSaveJournal(projectRoot, journal);
    }

    private static string NormalizeManifestPath(string manifestPath)
    {
        if (string.IsNullOrWhiteSpace(manifestPath))
        {
            throw new ArgumentException("A project manifest path is required.", nameof(manifestPath));
        }

        var fullPath = Path.GetFullPath(manifestPath);
        if (!string.Equals(Path.GetExtension(fullPath), ProjectExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Project manifests must use the {ProjectExtension} extension.", nameof(manifestPath));
        }
        return fullPath;
    }

    private static void EnsureDedicatedProjectRoot(string projectRoot, string manifestPath, string projectId)
    {
        var existingManifests = Directory.EnumerateFiles(projectRoot, "*", SearchOption.TopDirectoryOnly)
            .Where(path => string.Equals(
                Path.GetExtension(path),
                ProjectExtension,
                StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath)
            .ToArray();
        foreach (var existingManifest in existingManifests)
        {
            if (!string.Equals(existingManifest, manifestPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "The selected directory already contains a different Vector 2D project manifest.");
            }
        }

        if (!File.Exists(manifestPath))
        {
            if (Directory.Exists(Path.Combine(projectRoot, VaultDirectoryName))
                || Directory.Exists(Path.Combine(projectRoot, TimelineDirectoryName)))
            {
                throw new InvalidOperationException(
                    "The selected directory contains unmanaged .Vault or .TimeLine data. Choose a new project directory.");
            }
            return;
        }

        RejectReparsePoint(manifestPath);
        var existing = ReadJson<ProjectManifest>(manifestPath, MaxManifestBytes);
        ValidateManifest(existing, projectRoot);
        if (!string.Equals(existing.Project.Id, projectId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The selected project manifest belongs to a different project. Choose a new project directory.");
        }
    }

    private static void ValidateManagedTargetShapes(string projectRoot, string manifestPath)
    {
        foreach (var directory in new[]
                 {
                     Path.Combine(projectRoot, VaultDirectoryName),
                     Path.Combine(projectRoot, TimelineDirectoryName)
                 })
        {
            if (File.Exists(directory))
            {
                throw new IOException($"A file blocks the managed project directory '{Path.GetFileName(directory)}'.");
            }
            RejectReparsePoint(directory);
        }
        if (Directory.Exists(manifestPath))
        {
            throw new IOException("A directory blocks the project manifest path.");
        }
        RejectReparsePoint(manifestPath);
    }

    private static void CommitManagedFiles(
        string stagingRoot,
        string backupRoot,
        string projectRoot,
        string manifestPath,
        string projectId)
    {
        var stagingVault = Path.Combine(stagingRoot, VaultDirectoryName);
        var stagingTimeline = Path.Combine(stagingRoot, TimelineDirectoryName);
        var stagingManifest = Path.Combine(stagingRoot, Path.GetFileName(manifestPath));
        var destinationVault = Path.Combine(projectRoot, VaultDirectoryName);
        var destinationTimeline = Path.Combine(projectRoot, TimelineDirectoryName);
        var backupVault = Path.Combine(backupRoot, VaultDirectoryName);
        var backupTimeline = Path.Combine(backupRoot, TimelineDirectoryName);
        var backupManifest = Path.Combine(backupRoot, Path.GetFileName(manifestPath));

        var operationId = Path.GetFileName(stagingRoot)
            .Replace(".v2d-save-", "", StringComparison.Ordinal)
            .Replace(".staging", "", StringComparison.Ordinal);
        if (!IsCanonicalOperationId(operationId))
        {
            throw new InvalidOperationException("The project save operation identifier is invalid.");
        }

        var hadManagedProject = File.Exists(manifestPath);
        if (hadManagedProject != Directory.Exists(destinationVault)
            || hadManagedProject != Directory.Exists(destinationTimeline))
        {
            throw new InvalidOperationException("The managed project files are incomplete before save commit.");
        }

        Directory.CreateDirectory(backupRoot);
        var journal = new SaveJournal
        {
            Version = SaveJournalVersion,
            OperationId = operationId,
            ManifestFileName = Path.GetFileName(manifestPath),
            ProjectId = projectId,
            HadManagedProject = hadManagedProject,
            State = SaveJournalState.Prepared
        };
        WriteSaveJournal(projectRoot, journal);
        try
        {
            if (Directory.Exists(destinationVault)) Directory.Move(destinationVault, backupVault);
            if (Directory.Exists(destinationTimeline)) Directory.Move(destinationTimeline, backupTimeline);
            if (File.Exists(manifestPath)) File.Move(manifestPath, backupManifest);

            Directory.Move(stagingVault, destinationVault);
            Directory.Move(stagingTimeline, destinationTimeline);
            File.Move(stagingManifest, manifestPath);
            WriteSaveJournal(projectRoot, journal with { State = SaveJournalState.Installed });
            DeleteDirectoryBestEffort(stagingRoot);
            DeleteDirectoryBestEffort(backupRoot);
            if (!Directory.Exists(stagingRoot) && !Directory.Exists(backupRoot))
            {
                try
                {
                    DeleteSaveJournal(projectRoot);
                }
                catch
                {
                    // Installed data is complete. The next Save/Load entry retries journal cleanup.
                }
            }
        }
        catch (Exception commitException)
        {
            try
            {
                RecoverInterruptedSave(projectRoot, manifestPath);
            }
            catch (Exception rollbackException)
            {
                throw new ProjectSaveRecoveryException(
                    $"The project save failed and the previous managed files could not be fully restored. "
                    + $"Recovery files were retained at '{stagingRoot}' and '{backupRoot}'.",
                    new AggregateException(commitException, rollbackException));
            }
            throw;
        }
    }

    private static void RecoverInterruptedSave(string projectRoot, string manifestPath)
    {
        var journalPath = Path.Combine(projectRoot, SaveJournalFileName);
        if (!File.Exists(journalPath)) return;

        RejectReparsePoint(journalPath);
        var journal = ReadJson<SaveJournal>(journalPath, MaxSaveJournalBytes);
        ValidateSaveJournal(journal, manifestPath);
        AppLog.Warn($"Recovering interrupted project save in {journal.State} state.");

        var stagingRoot = Path.Combine(projectRoot, $".v2d-save-{journal.OperationId}.staging");
        var backupRoot = Path.Combine(projectRoot, $".v2d-save-{journal.OperationId}.backup");
        var destinationVault = Path.Combine(projectRoot, VaultDirectoryName);
        var destinationTimeline = Path.Combine(projectRoot, TimelineDirectoryName);
        var backupVault = Path.Combine(backupRoot, VaultDirectoryName);
        var backupTimeline = Path.Combine(backupRoot, TimelineDirectoryName);
        var backupManifest = Path.Combine(backupRoot, journal.ManifestFileName);
        var stagingManifest = Path.Combine(stagingRoot, journal.ManifestFileName);

        RejectReparsePoint(stagingRoot);
        RejectReparsePoint(backupRoot);
        ValidateManagedTargetShapes(projectRoot, manifestPath);
        if (journal.State == SaveJournalState.Prepared)
        {
            ValidateJournalProjectOwnership(
                journal,
                File.Exists(backupManifest)
                    ? backupManifest
                    : File.Exists(manifestPath)
                        ? manifestPath
                        : stagingManifest);
        }

        if (journal.State == SaveJournalState.Prepared)
        {
            if (journal.HadManagedProject)
            {
                RestoreDirectoryFromBackup(backupVault, destinationVault);
                RestoreDirectoryFromBackup(backupTimeline, destinationTimeline);
                RestoreFileFromBackup(backupManifest, manifestPath);
                if (!Directory.Exists(destinationVault)
                    || !Directory.Exists(destinationTimeline)
                    || !File.Exists(manifestPath))
                {
                    throw new IOException("The interrupted project save could not restore the previous managed files.");
                }
                _ = LoadValidatedProject(manifestPath);
            }
            else
            {
                DeleteFileStrict(manifestPath);
                DeleteDirectoryStrict(destinationTimeline);
                DeleteDirectoryStrict(destinationVault);
            }
            AppLog.Info("Rolled back the prepared project save to its previous managed file set.");
        }
        else
        {
            try
            {
                if (!Directory.Exists(destinationVault)
                    || !Directory.Exists(destinationTimeline)
                    || !File.Exists(manifestPath))
                {
                    throw new IOException("The installed project save journal does not have a complete managed file set.");
                }
                ValidateJournalProjectOwnership(journal, manifestPath);
                _ = LoadValidatedProject(manifestPath);
                AppLog.Info("Preserved the complete installed project save while cleaning recovery files.");
            }
            catch (Exception installedException) when (journal.HadManagedProject)
            {
                try
                {
                    ValidateJournalProjectOwnership(journal, backupManifest);
                    _ = LoadValidatedProject(backupManifest);
                    RestoreDirectoryFromBackup(backupVault, destinationVault);
                    RestoreDirectoryFromBackup(backupTimeline, destinationTimeline);
                    RestoreFileFromBackup(backupManifest, manifestPath);
                    _ = LoadValidatedProject(manifestPath);
                    AppLog.Warn("Rolled back an incomplete installed project save to its validated backup.");
                }
                catch (Exception backupException)
                {
                    throw new ProjectSaveRecoveryException(
                        "The installed project save and its previous backup both failed validation.",
                        new AggregateException(installedException, backupException));
                }
            }
        }

        DeleteDirectoryStrict(stagingRoot);
        DeleteDirectoryStrict(backupRoot);
        DeleteSaveJournal(projectRoot);
        AppLog.Info("Completed interrupted project save recovery cleanup.");
    }

    private static void ValidateSaveJournal(SaveJournal journal, string manifestPath)
    {
        ArgumentNullException.ThrowIfNull(journal);
        var manifestFileName = Path.GetFileName(manifestPath);
        if (journal.Version != SaveJournalVersion
            || !IsCanonicalOperationId(journal.OperationId)
            || !IsSafeStableId(journal.ProjectId)
            || string.IsNullOrWhiteSpace(journal.ManifestFileName)
            || !string.Equals(journal.ManifestFileName, manifestFileName, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFileName(journal.ManifestFileName), journal.ManifestFileName, StringComparison.Ordinal)
            || journal.State is not SaveJournalState.Prepared and not SaveJournalState.Installed)
        {
            throw new InvalidDataException("The interrupted project save journal is invalid.");
        }
    }

    private static void ValidateJournalProjectOwnership(SaveJournal journal, string candidateManifestPath)
    {
        if (!File.Exists(candidateManifestPath))
        {
            throw new IOException("The interrupted project save has no manifest available for ownership validation.");
        }
        RejectReparsePoint(candidateManifestPath);
        var manifest = ReadJson<ProjectManifest>(candidateManifestPath, MaxManifestBytes);
        if (manifest.Project is null
            || !string.Equals(manifest.Project.Id, journal.ProjectId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The interrupted project save journal belongs to a different project.");
        }
    }

    private static bool IsCanonicalOperationId(string value)
    {
        return Guid.TryParseExact(value, "N", out var operationId)
            && string.Equals(operationId.ToString("N"), value, StringComparison.Ordinal);
    }

    private static void WriteSaveJournal(string projectRoot, SaveJournal journal)
    {
        var journalPath = Path.Combine(projectRoot, SaveJournalFileName);
        var temporaryPath = journalPath + ".tmp";
        RejectReparsePoint(journalPath);
        RejectReparsePoint(temporaryPath);
        var bytes = Utf8WithoutBom.GetBytes(JsonSerializer.Serialize(journal, JsonOptions));
        if (bytes.LongLength > MaxSaveJournalBytes)
        {
            throw new InvalidDataException("The project save journal exceeds its supported size.");
        }

        using (var stream = new FileStream(
                   temporaryPath,
                   FileMode.Create,
                   FileAccess.Write,
                   FileShare.None,
                   bufferSize: 4096,
                   FileOptions.WriteThrough))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporaryPath, journalPath, overwrite: true);
    }

    private static void DeleteSaveJournal(string projectRoot)
    {
        DeleteFileStrict(Path.Combine(projectRoot, SaveJournalFileName + ".tmp"));
        DeleteFileStrict(Path.Combine(projectRoot, SaveJournalFileName));
    }

    private static void RestoreDirectoryFromBackup(string backupPath, string destinationPath)
    {
        RejectReparsePoint(backupPath);
        RejectReparsePoint(destinationPath);
        if (!Directory.Exists(backupPath)) return;
        DeleteDirectoryStrict(destinationPath);
        Directory.Move(backupPath, destinationPath);
    }

    private static void RestoreFileFromBackup(string backupPath, string destinationPath)
    {
        RejectReparsePoint(backupPath);
        RejectReparsePoint(destinationPath);
        if (!File.Exists(backupPath)) return;
        DeleteFileStrict(destinationPath);
        File.Move(backupPath, destinationPath);
    }

    private static void DeleteDirectoryStrict(string path)
    {
        if (!Directory.Exists(path)) return;
        RejectReparsePoint(path);
        Directory.Delete(path, recursive: true);
    }

    private static void DeleteFileStrict(string path)
    {
        if (!File.Exists(path)) return;
        RejectReparsePoint(path);
        File.Delete(path);
    }

    private static void ValidateManifest(ProjectManifest manifest, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.FormatVersion is < MinimumReadableManifestFormatVersion or > ManifestFormatVersion)
        {
            throw new InvalidDataException(
                manifest.FormatVersion > ManifestFormatVersion
                    ? $"Project format {manifest.FormatVersion} is newer than the supported format {ManifestFormatVersion}."
                    : $"Project format {manifest.FormatVersion} is not supported.");
        }
        if (manifest.Generator is null
            || string.IsNullOrWhiteSpace(manifest.Generator.Software)
            || string.IsNullOrWhiteSpace(manifest.Generator.Version)
            || manifest.Generator.SavedUtc == default
            || manifest.Generator.SavedUtc.Offset != TimeSpan.Zero
            || manifest.Project is null
            || string.IsNullOrWhiteSpace(manifest.Project.Id)
            || string.IsNullOrWhiteSpace(manifest.Project.Name))
        {
            throw new InvalidDataException("The project manifest metadata is incomplete.");
        }
        if (manifest.DrawingObjects is null || manifest.DrawingObjects.Length == 0
            || manifest.Scenes is null || manifest.Scenes.Length == 0
            || manifest.AssetFolders is null
            || manifest.AssetTags is null
            || manifest.ExternalSvgAssets is null
            || manifest.ImageAssets is null)
        {
            throw new InvalidDataException("The project manifest has no valid project roots.");
        }
        if (manifest.AssetFolders.Length > MaxAssetFolders
            || manifest.AssetTags.Length > MaxAssetTags
            || manifest.ExternalSvgAssets.Length > MaxExternalSvgAssets
            || manifest.ImageAssets.Length > MaxImageAssets
            || manifest.DrawingObjects.Length > MaxDrawingObjects
            || manifest.Scenes.Length > MaxScenes)
        {
            throw new InvalidDataException("The project manifest exceeds the supported root count.");
        }
        if (manifest.Project.PlaybackFps is < 1m or > 120m
            || manifest.Project.PlaybackStartFrame < 0
            || manifest.Project.PlaybackEndFrame < manifest.Project.PlaybackStartFrame)
        {
            throw new InvalidDataException("The project playback settings are invalid.");
        }

        ValidateUniqueIds(manifest.AssetFolders.Select(item => item?.Id), "asset folder");
        ValidateUniqueIds(manifest.AssetTags.Select(item => item?.Id), "asset tag");
        ValidateUniqueIds(manifest.ExternalSvgAssets.Select(item => item?.Id), "external SVG asset");
        ValidateUniqueIds(manifest.ImageAssets.Select(item => item?.Id), "image asset");
        ValidateUniqueIds(manifest.DrawingObjects.Select(item => item?.Id), "symbol");
        ValidateUniqueIds(manifest.Scenes.Select(item => item?.Id), "scene");
        ValidateAssetFolders(manifest.AssetFolders);
        ValidateAssetTags(manifest.AssetTags);
        if (manifest.FormatVersion == MinimumReadableManifestFormatVersion
            && manifest.ExternalSvgAssets.Length > 0)
        {
            throw new InvalidDataException("Project format 1 cannot contain external SVG asset links.");
        }
        if (manifest.FormatVersion < FirstManifestFormatVersionWithImageAssets
            && manifest.ImageAssets.Length > 0)
        {
            throw new InvalidDataException("Older project formats cannot contain image assets.");
        }
        ValidateExternalSvgAssets(manifest.ExternalSvgAssets, projectRoot);
        ValidateImageAssets(manifest.ImageAssets);

        var folderIds = manifest.AssetFolders.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var assetTagIds = manifest.AssetTags.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var asset in manifest.ImageAssets) ValidateLibraryMetadata(asset.AssetFolderId, asset.AssetTagIds, folderIds, assetTagIds);
        foreach (var asset in manifest.ExternalSvgAssets) ValidateLibraryMetadata(asset.AssetFolderId, asset.AssetTagIds, folderIds, assetTagIds);
        var externalSvgAssetIds = manifest.ExternalSvgAssets.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        if (externalSvgAssetIds.Overlaps(manifest.DrawingObjects.Select(item => item.Id)))
        {
            throw new InvalidDataException("An external SVG asset ID collides with a symbol ID.");
        }
        var imageAssetIds = manifest.ImageAssets.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        if (imageAssetIds.Overlaps(manifest.DrawingObjects.Select(item => item.Id))
            || imageAssetIds.Overlaps(externalSvgAssetIds))
        {
            throw new InvalidDataException("An image asset ID collides with another asset ID.");
        }
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var drawing in manifest.DrawingObjects)
        {
            if (drawing is null || !IsSafeStableId(drawing.Id) || string.IsNullOrWhiteSpace(drawing.Name)
                || drawing.Kind is null || drawing.Detail is null || drawing.AssetFolderId is null
                || drawing.AssetTagIds is null
                || drawing.AssetTagIds.Distinct(StringComparer.Ordinal).Count() != drawing.AssetTagIds.Length
                || drawing.AssetTagIds.Any(tagId => !assetTagIds.Contains(tagId)))
            {
                throw new InvalidDataException("A symbol descriptor is invalid.");
            }
            if (drawing.AssetFolderId.Length > 0 && !folderIds.Contains(drawing.AssetFolderId))
            {
                throw new InvalidDataException($"Symbol '{drawing.Id}' references a missing asset folder.");
            }
            if (!float.IsFinite(drawing.AnchorX) || !float.IsFinite(drawing.AnchorY))
            {
                throw new InvalidDataException($"Symbol '{drawing.Id}' has an invalid anchor.");
            }
            ValidateSnapPoints(drawing.SnapPoints, drawing.Id);
            if (manifest.FormatVersion < 3 && drawing.SnapPoints.Length > 0)
            {
                throw new InvalidDataException("Project formats before version 3 cannot contain symbol snap points.");
            }
            ValidateManifestFile(projectRoot, drawing.SvgPath, ExpectedDrawingSvgPath(manifest, drawing), drawing.SvgSha256, paths);
            ValidateManifestFile(
                projectRoot,
                drawing.TimelinePath,
                DrawingTimelineRelativePath(drawing.Id, manifest.FormatVersion),
                drawing.TimelineSha256,
                paths);
        }
        foreach (var scene in manifest.Scenes)
        {
            if (scene is null || !IsSafeStableId(scene.Id) || string.IsNullOrWhiteSpace(scene.Name) || scene.Detail is null
                || scene.Camera is null || !Enum.IsDefined(scene.Dimension) || !IsValidCamera(scene.Camera))
            {
                throw new InvalidDataException("A scene descriptor is invalid.");
            }
            ValidateManifestFile(
                projectRoot,
                scene.TimelinePath,
                SceneTimelineRelativePath(scene.Id, manifest.FormatVersion),
                scene.TimelineSha256,
                paths);
        }
    }

    private static void ValidateManifestFile(
        string projectRoot,
        string relativePath,
        string expectedPath,
        string checksum,
        ISet<string> paths)
    {
        var resolved = ResolveExpectedRelativePath(projectRoot, relativePath, expectedPath);
        if (!paths.Add(resolved)) throw new InvalidDataException("The project manifest contains duplicate file references.");
        if (!IsSha256(checksum)) throw new InvalidDataException($"The checksum for '{relativePath}' is invalid.");
    }

    private static void ValidateLibraryMetadata(string folderId, string[] tagIds, ISet<string> folderIds, ISet<string> validTagIds)
    {
        if (folderId is null || folderId.Length > 0 && !folderIds.Contains(folderId)
            || tagIds is null || tagIds.Length > MaxAssetTags
            || tagIds.Distinct(StringComparer.Ordinal).Count() != tagIds.Length
            || tagIds.Any(id => id is null || !validTagIds.Contains(id)))
            throw new InvalidDataException("Invalid library asset folder or tag reference.");
    }

    private static void ValidateAssetFolders(IReadOnlyList<AssetFolderDescriptor> folders)
    {
        var byId = folders.ToDictionary(item => item.Id, StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            if (!IsSafeStableId(folder.Id) || string.IsNullOrWhiteSpace(folder.Name) || folder.ParentFolderId is null)
            {
                throw new InvalidDataException("An asset-folder descriptor is invalid.");
            }
            if (folder.ParentFolderId.Length > 0 && !byId.ContainsKey(folder.ParentFolderId))
            {
                throw new InvalidDataException($"Asset folder '{folder.Id}' references a missing parent.");
            }
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var current = folder;
            while (current.ParentFolderId.Length > 0)
            {
                if (!visited.Add(current.Id)) throw new InvalidDataException("The asset-folder hierarchy contains a cycle.");
                current = byId[current.ParentFolderId];
            }
        }
    }

    private static void ValidateAssetTags(IReadOnlyList<AssetTagDescriptor> tags)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            if (tag is null
                || !IsSafeStableId(tag.Id)
                || string.IsNullOrWhiteSpace(tag.Name)
                || tag.Name.Length > VectorProject.MaxAssetTagNameLength
                || !names.Add(tag.Name.Trim())
                || Color.FromArgb(tag.ColorArgb).A != 255)
            {
                throw new InvalidDataException("An asset-tag descriptor is invalid.");
            }
        }
    }

    private static void ValidateRestartSnapshotImageAssets(
        IReadOnlyList<ImageAssetRestartSnapshot> assets,
        string projectRoot)
    {
        foreach (var asset in assets)
        {
            ValidateImageOriginalSourcePath(asset?.OriginalSourcePath);
            if (asset is null
                || !IsSafeStableId(asset.Id)
                || string.IsNullOrWhiteSpace(asset.Name)
                || asset.Name.Length > VectorProject.MaxImageAssetNameLength
                || !IsSha256(asset.Sha256)
                || asset.PixelWidth <= 0
                || asset.PixelHeight <= 0
                || asset.PixelWidth > BitmapImageFormats.MaximumPixelDimension
                || asset.PixelHeight > BitmapImageFormats.MaximumPixelDimension
                || (long)asset.PixelWidth * asset.PixelHeight > BitmapImageFormats.MaximumDecodedPixels
                || !float.IsFinite(asset.NaturalPixelsPerUnit)
                || asset.NaturalPixelsPerUnit < BitmapImageImportSettings.MinimumPixelsPerUnit
                || asset.NaturalPixelsPerUnit > BitmapImageImportSettings.MaximumPixelsPerUnit
                || !asset.ImportSettings.IsValid
                || string.IsNullOrWhiteSpace(asset.SourcePath)
                || asset.SourcePath.Length > VectorProject.MaxImageAssetPathLength
                || asset.SourcePath.IndexOf('\0') >= 0)
            {
                throw new InvalidDataException("An image asset snapshot is invalid.");
            }

            var expectedRelativePath = ImageAssetRelativePath(asset.Id);
            var actualExtension = Path.GetExtension(asset.ProjectRelativePath);
            if (!string.Equals(
                    Path.ChangeExtension(asset.ProjectRelativePath, null),
                    expectedRelativePath,
                    StringComparison.Ordinal)
                || !BitmapImageFormats.IsSupportedExtension(actualExtension))
            {
                throw new InvalidDataException(
                    $"Image asset '{asset.Id}' does not use its canonical managed path.");
            }

            // A save writes the managed copy from SourcePath, so an unusable source is
            // rejected before the staging directory is built rather than halfway through
            // the commit.
            _ = ResolveExpectedRelativePath(
                projectRoot,
                asset.ProjectRelativePath,
                expectedRelativePath + actualExtension);
            if (!BitmapImageFormats.IsSupportedExtension(Path.GetExtension(asset.SourcePath)))
            {
                throw new InvalidDataException(
                    $"Image asset '{asset.Id}' has an unsupported source file format.");
            }
        }
    }

    private static void ValidateExternalSvgAssets(
        IReadOnlyList<ExternalSvgAssetDescriptor> assets,
        string projectRoot)
    {
        foreach (var asset in assets)
        {
            if (asset is null)
            {
                throw new InvalidDataException("An external SVG asset descriptor is invalid.");
            }
            ValidateExternalSvgAsset(
                asset.Id,
                asset.Name,
                asset.SourcePath,
                asset.ProjectRelativePath,
                asset.LastKnownSha256,
                projectRoot);
            ValidateExternalSvgOriginalSourcePath(asset.OriginalSourcePath);
        }
    }

    private static void ValidateExternalSvgAssets(
        IReadOnlyList<ExternalSvgAssetRestartSnapshot> assets,
        string projectRoot)
    {
        foreach (var asset in assets)
        {
            if (asset is null)
            {
                throw new InvalidDataException("An external SVG asset snapshot is invalid.");
            }
            ValidateExternalSvgAsset(
                asset.Id,
                asset.Name,
                asset.SourcePath,
                asset.ProjectRelativePath,
                asset.LastKnownSha256,
                projectRoot);
            ValidateExternalSvgOriginalSourcePath(asset.OriginalSourcePath);
        }
    }

    private static void ValidateImageAssets(IReadOnlyList<ImageAssetDescriptor> assets)
    {
        foreach (var asset in assets)
        {
            ValidateImageOriginalSourcePath(asset?.OriginalSourcePath);
            if (asset is null
                || !IsSafeStableId(asset.Id)
                || string.IsNullOrWhiteSpace(asset.Name)
                || asset.Name.Length > VectorProject.MaxImageAssetNameLength
                || !IsSha256(asset.Sha256)
                || asset.PixelWidth <= 0
                || asset.PixelHeight <= 0
                || asset.PixelWidth > BitmapImageFormats.MaximumPixelDimension
                || asset.PixelHeight > BitmapImageFormats.MaximumPixelDimension
                || (long)asset.PixelWidth * asset.PixelHeight > BitmapImageFormats.MaximumDecodedPixels
                || !float.IsFinite(asset.NaturalPixelsPerUnit)
                || asset.NaturalPixelsPerUnit < BitmapImageImportSettings.MinimumPixelsPerUnit
                || asset.NaturalPixelsPerUnit > BitmapImageImportSettings.MaximumPixelsPerUnit
                || !asset.ImportSettings.IsValid)
            {
                throw new InvalidDataException("An image asset descriptor is invalid.");
            }

            // The managed path is owned by the store: it must be the canonical
            // .Vault/Images/<id> location plus a supported image extension, so a manifest
            // cannot redirect managed writes elsewhere.
            var expectedRelativePath = ImageAssetRelativePath(asset.Id);
            var actualExtension = Path.GetExtension(asset.ProjectRelativePath);
            if (!string.Equals(
                    Path.ChangeExtension(asset.ProjectRelativePath, null),
                    expectedRelativePath,
                    StringComparison.Ordinal)
                || !BitmapImageFormats.IsSupportedExtension(actualExtension))
            {
                throw new InvalidDataException(
                    $"Image asset '{asset.Id}' does not use its canonical managed path.");
            }

            if (string.IsNullOrWhiteSpace(asset.SourcePath)
                || asset.SourcePath.Length > VectorProject.MaxImageAssetPathLength
                || asset.SourcePath.IndexOf('\0') >= 0)
            {
                throw new InvalidDataException($"Image asset '{asset.Id}' has an invalid source path.");
            }
        }
    }

    private static void ValidateExternalSvgAsset(
        string id,
        string name,
        string sourcePath,
        string projectRelativePath,
        string lastKnownSha256,
        string projectRoot)
    {
        if (!IsSafeStableId(id)
            || string.IsNullOrWhiteSpace(name)
            || name.Length > VectorProject.MaxExternalSvgAssetNameLength
            || string.IsNullOrWhiteSpace(sourcePath)
            || sourcePath.Length > VectorProject.MaxExternalSvgAssetPathLength
            || sourcePath.IndexOf('\0') >= 0
            || !Path.IsPathFullyQualified(sourcePath)
            || projectRelativePath is null
            || projectRelativePath.Length > VectorProject.MaxExternalSvgAssetPathLength
            || lastKnownSha256 is null
            || lastKnownSha256.Length > 0 && !IsSha256(lastKnownSha256))
        {
            throw new InvalidDataException("An external SVG asset descriptor is invalid.");
        }

        string canonicalSourcePath;
        try
        {
            canonicalSourcePath = Path.GetFullPath(sourcePath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException("An external SVG asset source path is invalid.", exception);
        }
        if (!string.Equals(canonicalSourcePath, sourcePath, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetExtension(canonicalSourcePath), ".svg", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("An external SVG asset source path is not canonical.");
        }

        ValidateExternalSvgRelativePath(projectRoot, projectRelativePath);
    }

    private static void ValidateExternalSvgRelativePath(string projectRoot, string relativePath)
    {
        if (relativePath.Length == 0) return;
        if (!VectorProject.TryNormalizeExternalSvgRelativePath(relativePath, out var normalized)
            || !string.Equals(normalized, relativePath, StringComparison.Ordinal))
        {
            throw new InvalidDataException("An external SVG project-relative path is invalid.");
        }

        var fullRoot = Path.GetFullPath(projectRoot);
        var nativeRelativePath = normalized.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, nativeRelativePath));
        var rootPrefix = Path.TrimEndingDirectorySeparator(fullRoot) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("An external SVG project-relative path escapes the project directory.");
        }
    }

    private static void ValidateRestartSnapshot(ProjectRestartSnapshot snapshot, string projectRoot)
    {
        if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.Id) || string.IsNullOrWhiteSpace(snapshot.Name)
            || snapshot.AssetFolders is null || snapshot.AssetTags is null || snapshot.ExternalSvgAssets is null
            || snapshot.ImageAssets is null
            || snapshot.DrawingObjects is null || snapshot.DrawingObjects.Length == 0
            || snapshot.Scenes is null || snapshot.Scenes.Length == 0)
        {
            throw new InvalidDataException("The project snapshot is incomplete.");
        }
        if (snapshot.AssetFolders.Length > MaxAssetFolders
            || snapshot.AssetTags.Length > MaxAssetTags
            || snapshot.ExternalSvgAssets.Length > MaxExternalSvgAssets
            || snapshot.ImageAssets.Length > MaxImageAssets
            || snapshot.DrawingObjects.Length > MaxDrawingObjects
            || snapshot.Scenes.Length > MaxScenes)
        {
            throw new InvalidDataException("The project snapshot exceeds the supported root count.");
        }
        if (snapshot.PlaybackFps is < 1m or > 120m
            || snapshot.PlaybackStartFrame < 0
            || snapshot.PlaybackEndFrame < snapshot.PlaybackStartFrame)
        {
            throw new InvalidDataException("The project snapshot playback settings are invalid.");
        }
        ValidateUniqueIds(snapshot.AssetFolders.Select(item => item?.Id), "asset folder");
        ValidateUniqueIds(snapshot.AssetTags.Select(item => item?.Id), "asset tag");
        ValidateUniqueIds(snapshot.ExternalSvgAssets.Select(item => item?.Id), "external SVG asset");
        ValidateUniqueIds(snapshot.ImageAssets.Select(item => item?.Id), "image asset");
        ValidateUniqueIds(snapshot.DrawingObjects.Select(item => item?.Id), "symbol");
        ValidateUniqueIds(snapshot.Scenes.Select(item => item?.Id), "scene");

        ValidateAssetTags(snapshot.AssetTags.Select(AssetTagDescriptor.From).ToArray());
        ValidateExternalSvgAssets(snapshot.ExternalSvgAssets, projectRoot);
        ValidateRestartSnapshotImageAssets(snapshot.ImageAssets, projectRoot);
        var assetTagIds = snapshot.AssetTags.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        ValidateAssetFolders(snapshot.AssetFolders.Select(AssetFolderDescriptor.From).ToArray());
        var folderIds = snapshot.AssetFolders.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var asset in snapshot.ImageAssets) ValidateLibraryMetadata(asset.AssetFolderId, asset.AssetTagIds, folderIds, assetTagIds);
        foreach (var asset in snapshot.ExternalSvgAssets) ValidateLibraryMetadata(asset.AssetFolderId, asset.AssetTagIds, folderIds, assetTagIds);
        var drawingIds = snapshot.DrawingObjects.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var svgAssetIds = snapshot.ExternalSvgAssets.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var imageAssetIds = snapshot.ImageAssets.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        if (drawingIds.Overlaps(snapshot.ExternalSvgAssets.Select(item => item.Id))
            || drawingIds.Overlaps(snapshot.ImageAssets.Select(item => item.Id))
            || svgAssetIds.Overlaps(imageAssetIds))
        {
            throw new InvalidDataException("An asset ID collides with a symbol ID.");
        }
        var graph = snapshot.DrawingObjects.ToDictionary(
            item => item.Id,
            item => item.Instances.Select(instance => instance.DrawingObjectId).ToArray(),
            StringComparer.Ordinal);
        foreach (var drawing in snapshot.DrawingObjects)
        {
            if (!IsSafeStableId(drawing.Id)
                || drawing.Scene is null
                || drawing.Instances is null
                || drawing.SnapPoints is null
                || drawing.AssetTagIds is null
                || drawing.AssetTagIds.Distinct(StringComparer.Ordinal).Count() != drawing.AssetTagIds.Length
                || drawing.AssetTagIds.Any(tagId => !assetTagIds.Contains(tagId)))
            {
                throw new InvalidDataException("A symbol snapshot is invalid.");
            }
            ValidateSnapPoints(drawing.SnapPoints, drawing.Id);
            ValidateImportedSvgAssetReferences(drawing.Scene, svgAssetIds);
            ValidateInstances(drawing.Instances, drawingIds, $"symbol '{drawing.Id}'");
        }
        foreach (var scene in snapshot.Scenes)
        {
            if (!IsSafeStableId(scene.Id) || scene.Layers is null || scene.Timeline is null || scene.Instances is null)
            {
                throw new InvalidDataException("A scene snapshot is invalid.");
            }
            scene.EditList.Validate();
            DubbingTimeline.Validate(scene.Dubbing);
            ValidateInstances(scene.Instances, drawingIds, $"scene '{scene.Id}'");
            ValidateSceneCanvas(scene.Canvas, imageAssetIds, scene.Id);
            var (layerIds, contentLayerIds) = ValidateSceneLayerSnapshot(scene.Layers, scene.Id, imageAssetIds);
            foreach (var layer in scene.Layers.Layers)
                if (layer.MaskScene is { } mask) ValidateImportedSvgAssetReferences(mask, svgAssetIds);
            var lightIds = ValidateSceneLights(scene.Lights, layerIds, scene.Instances, scene.Id);
            ValidateInstanceLayerReferences(scene.Instances, contentLayerIds, scene.Id);
            ValidateSceneLayerInstanceAssignments(scene.Layers, scene.Instances, scene.Id);
            var shotIds = ValidateSceneShots(scene.Shots, scene.Id);
            ValidateTimeline(scene.Timeline, layerIds.Concat(lightIds).Concat(shotIds));
            ValidateSceneLightTimeline(scene.Timeline, scene.Lights, scene.Id);
            ValidateSceneShotTimeline(scene.Timeline, scene.Shots, scene.Id);
        }
        ValidateAcyclicDrawingGraph(graph);
        ValidateSceneDrawingSnapshots(snapshot);
    }

    internal static void ValidateSceneDrawingSnapshots(ProjectRestartSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Scenes is null)
        {
            throw new InvalidDataException("The project snapshot is missing scenes.");
        }
        if (!snapshot.Scenes.Any(scene => scene?.Layers?.DrawingScene is not null)) return;

        var svgAssetIds = (snapshot.ExternalSvgAssets ?? [])
            .Select(asset => asset.Id).ToHashSet(StringComparer.Ordinal);
        var imageAssetIds = (snapshot.ImageAssets ?? [])
            .Select(asset => asset.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var scene in snapshot.Scenes)
        {
            if (scene?.Layers?.DrawingScene is not { } drawing) continue;
            if (scene.Timeline is null || scene.Instances is null)
            {
                throw new InvalidDataException($"Scene '{scene.Id}' has incomplete drawing metadata.");
            }

            if (scene.Layers.SnapPoints is null)
                throw new InvalidDataException($"Scene '{scene.Id}' is missing snap points.");
            ValidateSnapPoints(scene.Layers.SnapPoints.Select(point => new DrawingObjectSnapPointRestartSnapshot
            {
                Id = point.Id, X = point.X, Y = point.Y, Z = point.Z
            }).ToArray(), scene.Id);
            var (layerIds, contentLayerIds) = ValidateSceneLayerSnapshot(scene.Layers, scene.Id, imageAssetIds);
            var lightIds = ValidateSceneLights(scene.Lights, layerIds, scene.Instances, scene.Id);
            var shotIds = ValidateSceneShots(scene.Shots, scene.Id);
            var timelineTargetIds = layerIds.Concat(lightIds).Concat(shotIds).ToArray();
            ValidateTimeline(scene.Timeline, timelineTargetIds);
            ValidateSceneGeometrySnapshot(drawing, scene.Id, "direct drawing", timelineTargetIds);
            var drawingLayerIds = contentLayerIds.ToHashSet(StringComparer.Ordinal);
            if (!drawing.LayerIds.SequenceEqual(layerIds, StringComparer.Ordinal)
                || !string.Equals(drawing.LayerIds[drawing.ActiveLayer], scene.Layers.ActiveLayerId, StringComparison.Ordinal)
                || scene.Layers.Layers.Where((layer, index) => drawing.LayerKinds[index] != layer.Kind.ToDrawingLayerKind()
                    || drawing.LayerParentIds[index] != layer.ParentLayerId).Any()
                || drawing.ObjectLayer.Any(layer => !drawingLayerIds.Contains(drawing.LayerIds[layer])))
            {
                throw new InvalidDataException($"Scene '{scene.Id}' has invalid drawing-layer ownership.");
            }
            if (!string.Equals(
                JsonSerializer.Serialize(drawing.Timeline, TimelineJsonOptions),
                JsonSerializer.Serialize(scene.Timeline, TimelineJsonOptions),
                StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Scene '{scene.Id}' has mismatched drawing and scene timelines.");
            }

            ValidateImportedSvgAssetReferences(drawing, svgAssetIds);
            foreach (var (index, source) in drawing.ImportedSvgSources)
            {
                if (drawing.ShapeKind[index] != ShapeKind.ImportedSvg || string.IsNullOrWhiteSpace(source))
                {
                    throw new InvalidDataException($"Scene '{scene.Id}' has invalid drawing SVG payload.");
                }
            }
            foreach (var (index, name) in drawing.ImportedSvgNames)
            {
                if (drawing.ShapeKind[index] != ShapeKind.ImportedSvg
                    || string.IsNullOrWhiteSpace(name) || name.Length > 80)
                {
                    throw new InvalidDataException($"Scene '{scene.Id}' has invalid drawing SVG name metadata.");
                }
            }
            foreach (var (index, bitmap) in drawing.BitmapObjects)
            {
                if (drawing.ShapeKind[index] != ShapeKind.Bitmap || !bitmap.IsValid
                    || !IsSafeStableId(bitmap.ImageAssetId)
                    || !imageAssetIds.Contains(bitmap.ImageAssetId))
                {
                    throw new InvalidDataException($"Scene '{scene.Id}' references an invalid drawing image asset.");
                }
            }
            for (var index = 0; index < drawing.ObjectCount; index++)
            {
                if (drawing.ShapeKind[index] == ShapeKind.ImportedSvg && !drawing.ImportedSvgSources.ContainsKey(index)
                    || drawing.ShapeKind[index] == ShapeKind.Bitmap && !drawing.BitmapObjects.ContainsKey(index))
                {
                    throw new InvalidDataException($"Scene '{scene.Id}' is missing drawing asset payload.");
                }
            }
        }
    }

    private static void ValidateImportedSvgAssetReferences(
        VectorSceneSnapshot snapshot, IReadOnlySet<string> assetIds)
    {
        if (snapshot.ImportedSvgAssetIds is null || snapshot.ImportedSvgSources is null || snapshot.ShapeKind is null)
            throw new InvalidDataException("The SVG asset reference metadata is missing.");
        foreach (var (index, assetId) in snapshot.ImportedSvgAssetIds)
        {
            if ((uint)index >= snapshot.ObjectCount || index >= snapshot.ShapeKind.Length
                || snapshot.ShapeKind[index] != ShapeKind.ImportedSvg
                || !IsSafeStableId(assetId) || !assetIds.Contains(assetId)
                || !snapshot.ImportedSvgSources.TryGetValue(index, out var source)
                || string.IsNullOrWhiteSpace(source))
                throw new InvalidDataException("An SVG object references an invalid or missing library resource.");
        }
    }

    private static void ValidateImageOriginalSourcePath(string? path)
    {
        if (path is null || path.Length > VectorProject.MaxImageAssetPathLength || path.IndexOf('\0') >= 0
            || path.Length > 0 && (!Path.IsPathFullyQualified(path)
                || !BitmapImageFormats.IsSupportedExtension(Path.GetExtension(path))))
            throw new InvalidDataException("An image resource update source path is invalid.");
    }

    private static void ValidateExternalSvgOriginalSourcePath(string? path)
    {
        if (path is null || path.Length > VectorProject.MaxExternalSvgAssetPathLength || path.IndexOf('\0') >= 0
            || path.Length > 0 && (!Path.IsPathFullyQualified(path)
                || !string.Equals(Path.GetExtension(path), ".svg", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("An SVG resource update source path is invalid.");
    }

    private static void ValidateSnapPoints(
        IReadOnlyList<DrawingObjectSnapPointRestartSnapshot> snapPoints,
        string drawingObjectId)
    {
        if (snapPoints is null
            || snapPoints.Count > VectorProject.MaximumSnapPointsPerDrawingObject
            || snapPoints.Any(point => point is null)
            || snapPoints.Select(point => point.Id).Distinct(StringComparer.Ordinal).Count() != snapPoints.Count)
        {
            throw new InvalidDataException($"Symbol '{drawingObjectId}' has invalid snap points.");
        }

        foreach (var point in snapPoints)
        {
            if (!IsSafeStableId(point.Id)
                || !float.IsFinite(point.X)
                || !float.IsFinite(point.Y)
                || !float.IsFinite(point.Z)
                || Math.Abs(point.X) > VectorProject.MaximumSnapPointCoordinate
                || Math.Abs(point.Y) > VectorProject.MaximumSnapPointCoordinate
                || Math.Abs(point.Z) > VectorProject.MaximumSnapPointCoordinate)
            {
                throw new InvalidDataException($"Symbol '{drawingObjectId}' has an invalid snap point.");
            }
        }
    }

    private static void ValidateDrawingTimeline(
        DrawingTimelineDocument document,
        VectorSceneSnapshot scene,
        string expectedDrawingId,
        ISet<string> drawingIds)
    {
        if (document is null || document.FormatVersion != TimelineFormatVersion
            || !string.Equals(document.DrawingObjectId, expectedDrawingId, StringComparison.Ordinal)
            || document.Layers is null || document.Timeline is null || document.Instances is null
            || document.ObjectLayer is null || document.ObjectKeyframeFrame is null)
        {
            throw new InvalidDataException($"The timeline for symbol '{expectedDrawingId}' is invalid.");
        }
        ValidateUniqueIds(document.Layers.Select(item => item?.Id), "drawing layer");
        if (document.Layers.Any(item => item is null))
        {
            throw new InvalidDataException($"Symbol '{expectedDrawingId}' has an invalid layer descriptor.");
        }
        if (document.Layers.Any(item => !Enum.IsDefined(item.BlendMode)))
        {
            throw new InvalidDataException($"Symbol '{expectedDrawingId}' has an invalid layer blend mode.");
        }
        if (scene.LayerCount != document.Layers.Length
            || scene.ObjectCount != document.ObjectLayer.Length
            || scene.ObjectCount != document.ObjectKeyframeFrame.Length
            || scene.ActiveLayer != document.ActiveLayer
            || (scene.OnionSkinEnabled ?? scene.LayerOnionSkin.Any(enabled => enabled))
                != (document.OnionSkinEnabled ?? document.Layers.Any(layer => layer.OnionSkin))
            || scene.OnionSkinPreviousFrames != document.OnionSkinPreviousFrames
            || scene.OnionSkinNextFrames != document.OnionSkinNextFrames)
        {
            throw new InvalidDataException($"Symbol '{expectedDrawingId}' has mismatched SVG and timeline state.");
        }

        for (var index = 0; index < document.Layers.Length; index++)
        {
            if (!document.Layers[index].Matches(scene, index))
            {
                throw new InvalidDataException($"Symbol '{expectedDrawingId}' has mismatched layer metadata.");
            }
        }
        if (!scene.ObjectLayer.SequenceEqual(document.ObjectLayer)
            || !scene.ObjectKeyframeFrame.SequenceEqual(document.ObjectKeyframeFrame))
        {
            throw new InvalidDataException($"Symbol '{expectedDrawingId}' has mismatched cel ownership.");
        }

        ValidateInstances(document.Instances, drawingIds, $"symbol '{expectedDrawingId}'");
        var layerIds = document.Layers.Select(item => item.Id).ToArray();
        ValidateTimeline(document.Timeline, layerIds);
        ValidateInstanceLayerReferences(document.Instances, layerIds, expectedDrawingId);
        ValidateCelOwnership(document, expectedDrawingId);
    }

    private static void ValidateSceneTimeline(
        SceneTimelineDocument document,
        string expectedSceneId,
        IReadOnlyList<DrawingManifestEntry> drawings,
        IReadOnlyList<ImageAssetDescriptor> imageAssets)
    {
        if (document is null || document.AudioTracks.IsDefault || document.AudioSources is null
            || document.EditList is null || document.FormatVersion != (document.AudioSources.Any(s => s?.InLibrary == true)
                ? MediaTimelineFormatVersion : document.EditList != PostEdit.Original
                ? PostTimelineFormatVersion : document.AudioTracks.Length == 0 ? TimelineFormatVersion : AudioTimelineFormatVersion)
            || document.AudioTracks.Length > DubbingTimeline.MaxTracks || document.AudioSources.Length > DubbingTimeline.MaxClips
            || !string.Equals(document.SceneId, expectedSceneId, StringComparison.Ordinal)
            || document.Layers is null || document.Layers.Layers is null
            || document.Layers.InstanceLayerIds is null || document.Timeline is null || document.Instances is null
            || document.Shots is null)
        {
            throw new InvalidDataException($"The timeline for scene '{expectedSceneId}' is invalid.");
        }
        var imageIds = imageAssets.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var (layerIds, contentLayerIds) = ValidateSceneLayerSnapshot(document.Layers, expectedSceneId, imageIds);
        ValidateSceneCanvas(document.Canvas, imageIds, expectedSceneId);
        var drawingIds = drawings.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        ValidateInstances(document.Instances, drawingIds, $"scene '{expectedSceneId}'");
        var lightIds = ValidateSceneLights(document.Lights, layerIds, document.Instances, expectedSceneId);
        ValidateInstanceLayerReferences(document.Instances, contentLayerIds, expectedSceneId);
        ValidateSceneLayerInstanceAssignments(document.Layers, document.Instances, expectedSceneId);
        var shotIds = ValidateSceneShots(document.Shots, expectedSceneId);
        ValidateTimeline(document.Timeline, layerIds.Concat(lightIds).Concat(shotIds));
        ValidateSceneLightTimeline(document.Timeline, document.Lights, expectedSceneId);
        ValidateSceneShotTimeline(document.Timeline, document.Shots, expectedSceneId);
    }

    private static void ValidateSceneCanvas(
        SceneCanvasSettings? settings,
        ISet<string> imageAssetIds,
        string sceneId)
    {
        if (settings is { IsValid: false }
            || (settings is { ImageAssetId.Length: > 0 }
                && !imageAssetIds.Contains(settings.ImageAssetId)))
        {
            throw new InvalidDataException($"Scene '{sceneId}' has invalid canvas settings or a missing image asset.");
        }
    }

    private static string[] ValidateSceneShots(
        IReadOnlyList<SceneShotSnapshot>? shots,
        string sceneId)
    {
        if (shots is null || shots.Count > MaxSceneShots)
        {
            throw new InvalidDataException($"Scene '{sceneId}' has invalid shot metadata.");
        }
        if (shots.Count == 0) return [];

        ValidateUniqueIds(shots.Select(item => item?.Id), "scene shot");
        foreach (var shot in shots)
        {
            if (shot is null
                || !IsSafeStableId(shot.Id)
                || string.IsNullOrWhiteSpace(shot.Name)
                || shot.Name.Length > SceneShotDefinition.MaximumNameLength
                || (shot.Detail?.Length ?? 0) > SceneShotDefinition.MaximumDetailLength
                || shot.StateKeyframes is null
                || !shot.Settings.IsValid
                || shot.PlaybackFps is < SceneShotDefinition.MinimumPlaybackFps or > SceneShotDefinition.MaximumPlaybackFps
                || !shot.MicroMotion.IsValid
                || shot.FramingAlignmentLayerId is { Length: > 0 } alignmentLayerId && !IsSafeStableId(alignmentLayerId)
                || shot.DurationFrames < SceneShotDefinition.MinimumDurationFrames
                || shot.DurationFrames > SceneShotDefinition.MaximumDurationFrames)
            {
                throw new InvalidDataException($"Scene '{sceneId}' has an invalid shot.");
            }

            var previousFrame = 0;
            foreach (var keyframe in shot.StateKeyframes)
            {
                if (keyframe.Frame <= previousFrame
                    || keyframe.Frame < 1
                    || !keyframe.Settings.IsValid)
                {
                    throw new InvalidDataException(
                        $"Scene '{sceneId}' has an invalid shot framing keyframe.");
                }

                previousFrame = keyframe.Frame;
            }
        }

        return shots.Select(shot => shot.Id).ToArray();
    }

    /// <summary>A shot framing column must start at frame zero, use Classic spans and own every state keyframe.</summary>
    private static void ValidateSceneShotTimeline(
        AnimationTimelineSnapshot timeline,
        IReadOnlyList<SceneShotSnapshot>? shots,
        string sceneId)
    {
        if (shots is null || shots.Count == 0) return;
        var tracks = timeline.Tracks.ToDictionary(track => track.TargetId, StringComparer.Ordinal);
        foreach (var shot in shots)
        {
            var stateKeyframes = shot.StateKeyframes ?? [];
            if (!tracks.TryGetValue(shot.Id, out var track))
            {
                if (stateKeyframes.Length > 0)
                {
                    throw new InvalidDataException(
                        $"Scene '{sceneId}' has shot framing animation without a timeline track.");
                }

                continue;
            }

            if (track.Keyframes.Length == 0
                || track.Keyframes[0].Frame != 0
                || (track.Tweens ?? []).Any(tween => tween.Kind != TimelineTweenKind.Classic))
            {
                throw new InvalidDataException($"Scene '{sceneId}' has an invalid shot timeline track.");
            }

            var populatedFrames = track.Keyframes
                .Where(keyframe => keyframe.Kind == TimelineKeyframeKind.Populated)
                .Select(keyframe => keyframe.Frame)
                .ToHashSet();
            if (stateKeyframes.Any(keyframe =>
                    keyframe.Frame >= track.Duration
                    || !populatedFrames.Contains(keyframe.Frame)))
            {
                throw new InvalidDataException(
                    $"Scene '{sceneId}' has a shot framing keyframe without a populated timeline keyframe.");
            }
        }
    }

    private static (string[] LayerIds, string[] ContentLayerIds) ValidateSceneLayerSnapshot(
        SceneLayerSnapshot snapshot,
        string sceneId,
        IReadOnlySet<string> imageIds)
    {
        if (snapshot.Layers is null || snapshot.Layers.Length == 0 || snapshot.InstanceLayerIds is null)
        {
            throw new InvalidDataException($"Scene '{sceneId}' has incomplete layer metadata.");
        }

        McParticleEffect.ValidateSnapshot(snapshot, imageIds);
        var layers = snapshot.Layers;
        ValidateUniqueIds(layers.Select(item => item?.Id), "scene layer");
        if (layers.Any(layer => layer is null
                || !IsSafeStableId(layer.Id)
                || layer.Name is null
                || layer.ParentLayerId is null
                || layer.MaskLayerId is null
                || !float.IsFinite(layer.ParallaxDepth)
                || Math.Abs(layer.ParallaxDepth) > SceneShotSettings.MaximumPosition
                || !Enum.IsDefined(layer.Kind)
                || !Enum.IsDefined(layer.BlendMode)))
        {
            throw new InvalidDataException($"Scene '{sceneId}' has invalid layer metadata.");
        }

        var layerIds = layers.Select(layer => layer.Id).ToArray();
        if (!layerIds.Contains(snapshot.ActiveLayerId, StringComparer.Ordinal))
        {
            throw new InvalidDataException($"Scene '{sceneId}' has an invalid active layer.");
        }

        var masks = layers
            .Where(layer => layer.Kind == SceneLayerKind.Mask)
            .ToDictionary(layer => layer.Id, StringComparer.Ordinal);
        var claimedMasks = new HashSet<string>(StringComparer.Ordinal);
        var precedingFolders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in layers)
        {
            if (layer.ParentLayerId.Length > 0 && !precedingFolders.Contains(layer.ParentLayerId))
                throw new InvalidDataException($"Scene '{sceneId}' has an invalid parent on layer '{layer.Id}'.");
            if (layer.Kind == SceneLayerKind.Folder)
            {
                if (layer.MaskLayerId.Length > 0 || layer.MaskScene is not null)
                    throw new InvalidDataException($"Scene '{sceneId}' has mask data on folder '{layer.Id}'.");
                precedingFolders.Add(layer.Id);
                continue;
            }
            if (layer.Kind == SceneLayerKind.Mask)
            {
                if (!string.IsNullOrWhiteSpace(layer.MaskLayerId) || layer.MaskScene is null)
                {
                    throw new InvalidDataException($"Scene '{sceneId}' has an invalid mask layer '{layer.Id}'.");
                }
                ValidateSceneGeometrySnapshot(layer.MaskScene, sceneId, $"mask '{layer.Id}'");
                continue;
            }

            if (layer.MaskScene is not null)
            {
                throw new InvalidDataException($"Scene '{sceneId}' has mask geometry on content layer '{layer.Id}'.");
            }
            if (string.IsNullOrWhiteSpace(layer.MaskLayerId)) continue;
            if (!masks.TryGetValue(layer.MaskLayerId, out var mask) || mask.ParentLayerId != layer.ParentLayerId
                || !claimedMasks.Add(layer.MaskLayerId))
            {
                throw new InvalidDataException($"Scene '{sceneId}' has an invalid or multiply claimed mask link.");
            }
        }

        var contentLayerIds = layers
            .Where(layer => layer.Kind == SceneLayerKind.Content)
            .Select(layer => layer.Id)
            .ToArray();
        if (contentLayerIds.Length == 0)
        {
            throw new InvalidDataException($"Scene '{sceneId}' has no content layer.");
        }
        return (layerIds, contentLayerIds);
    }

    private static void ValidateSceneLayerInstanceAssignments(
        SceneLayerSnapshot snapshot,
        IReadOnlyList<InstanceRestartSnapshot> instances,
        string sceneId)
    {
        if (snapshot.InstanceLayerIds.Count != instances.Count
            || instances.Any(instance =>
                !string.Equals(
                    snapshot.InstanceLayerIds.GetValueOrDefault(instance.Id),
                    instance.SceneLayerId,
                    StringComparison.Ordinal)))
        {
            throw new InvalidDataException($"Scene '{sceneId}' has mismatched instance-layer metadata.");
        }
    }

    private static void ValidateSceneGeometrySnapshot(
        VectorSceneSnapshot snapshot,
        string sceneId,
        string geometryLabel,
        IEnumerable<string>? timelineTargetIds = null)
    {
        if (snapshot.LayerCount <= 0
            || snapshot.LayerCount > MaxSceneMaskLayers
            || snapshot.ObjectCount < 0
            || snapshot.ObjectCount > MaxSceneMaskObjects
            || snapshot.VirtualAtomCount < 0
            || snapshot.NextObjectOrder < 0
            || (uint)snapshot.ActiveLayer >= snapshot.LayerCount
            || !float.IsFinite(snapshot.MaxHalfExtent)
            || snapshot.MaxHalfExtent < 0
            || snapshot.Timeline is null)
        {
            throw new InvalidDataException($"Scene '{sceneId}' {geometryLabel} has invalid scene state.");
        }

        ValidateSceneGeometryArray(snapshot.LayerIds, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerIds));
        ValidateSceneGeometryArray(snapshot.LayerNames, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerNames));
        ValidateSceneGeometryArray(snapshot.LayerKinds, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerKinds));
        ValidateSceneGeometryArray(snapshot.LayerParentIds, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerParentIds));
        ValidateSceneGeometryArray(snapshot.LayerMaskIds, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerMaskIds));
        ValidateSceneGeometryArray(snapshot.LayerLocked, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerLocked));
        ValidateSceneGeometryArray(snapshot.LayerVisible, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerVisible));
        ValidateSceneGeometryArray(snapshot.LayerOpacity, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerOpacity));
        ValidateSceneGeometryArray(snapshot.LayerBlendModes, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerBlendModes));
        ValidateSceneGeometryArray(snapshot.LayerColorArgb, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerColorArgb));
        ValidateSceneGeometryArray(snapshot.LayerOutline, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerOutline));
        ValidateSceneGeometryArray(snapshot.LayerOnionSkin, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerOnionSkin));
        ValidateSceneGeometryArray(snapshot.LayerStart, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerStart));
        ValidateSceneGeometryArray(snapshot.LayerEnd, snapshot.LayerCount, sceneId, geometryLabel, nameof(snapshot.LayerEnd));

        var layerIds = snapshot.LayerIds.ToHashSet(StringComparer.Ordinal);
        if (snapshot.LayerIds.Any(id => !IsSafeStableId(id))
            || layerIds.Count != snapshot.LayerCount
            || snapshot.LayerNames.Any(name => name is null)
            || snapshot.LayerParentIds.Any(parentId => parentId is null)
            || snapshot.LayerMaskIds.Any(linkedMaskId => linkedMaskId is null)
            || snapshot.LayerKinds.Any(kind => !Enum.IsDefined(kind))
            || snapshot.LayerBlendModes.Any(mode => !Enum.IsDefined(mode))
            || snapshot.LayerOpacity.Any(opacity => !float.IsFinite(opacity) || opacity is < 0f or > 1f)
            || snapshot.LayerStart.Any(start => start < 0)
            || snapshot.LayerEnd.Select((end, index) => end < -1 || end >= 0 && end < snapshot.LayerStart[index]).Any(invalid => invalid))
        {
            throw new InvalidDataException($"Scene '{sceneId}' {geometryLabel} has invalid layer metadata.");
        }

        var claimedDrawingMasks = new HashSet<string>(StringComparer.Ordinal);
        for (var layer = 0; layer < snapshot.LayerCount; layer++)
        {
            var parentId = snapshot.LayerParentIds[layer];
            if (!string.IsNullOrWhiteSpace(parentId))
            {
                var parent = Array.IndexOf(snapshot.LayerIds, parentId);
                if (parent < 0 || snapshot.LayerKinds[parent] != DrawingLayerKind.Folder || parent == layer)
                {
                    throw new InvalidDataException($"Scene '{sceneId}' {geometryLabel} has an invalid layer parent.");
                }
            }

            var linkedMaskId = snapshot.LayerMaskIds[layer];
            if (string.IsNullOrWhiteSpace(linkedMaskId)) continue;
            var linkedMask = Array.IndexOf(snapshot.LayerIds, linkedMaskId);
            if (snapshot.LayerKinds[layer] != DrawingLayerKind.Drawing
                || linkedMask < 0
                || snapshot.LayerKinds[linkedMask] != DrawingLayerKind.Mask
                || !claimedDrawingMasks.Add(linkedMaskId))
            {
                throw new InvalidDataException($"Scene '{sceneId}' {geometryLabel} has an invalid drawing-layer mask link.");
            }
        }

        ValidateSceneGeometryObjectArrays(snapshot, sceneId, geometryLabel);
        for (var index = 0; index < snapshot.ObjectCount; index++)
        {
            if (snapshot.ObjectLayer[index] >= snapshot.LayerCount
                || snapshot.ObjectKeyframeFrame[index] < 0
                || !double.IsFinite(snapshot.ObjectSubOrder[index])
                || !float.IsFinite(snapshot.X[index])
                || !float.IsFinite(snapshot.Y[index])
                || !float.IsFinite(snapshot.Width[index])
                || !float.IsFinite(snapshot.Height[index])
                || !float.IsFinite(snapshot.Angle[index])
                || !float.IsFinite(snapshot.Stroke[index])
                || snapshot.Width[index] < 0
                || snapshot.Height[index] < 0
                || snapshot.Stroke[index] < 0
                || !float.IsFinite(snapshot.CurveControlX[index])
                || !float.IsFinite(snapshot.CurveControlY[index])
                || !float.IsFinite(snapshot.CurveControl2X[index])
                || !float.IsFinite(snapshot.CurveControl2Y[index])
                || !Enum.IsDefined(snapshot.LineEndpointStyles[index])
                || !Enum.IsDefined(snapshot.LineEndEndpointStyles[index])
                || !Enum.IsDefined(snapshot.ShapeKind[index])
                || !Enum.IsDefined(snapshot.GradientKinds[index])
                || !float.IsFinite(snapshot.GradientStartX[index])
                || !float.IsFinite(snapshot.GradientStartY[index])
                || !float.IsFinite(snapshot.GradientEndX[index])
                || !float.IsFinite(snapshot.GradientEndY[index]))
            {
                throw new InvalidDataException($"Scene '{sceneId}' {geometryLabel} has invalid object metadata.");
            }
        }

        if (SceneGeometryDictionaryInvalid(snapshot.GradientStops, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.GradientPathLocalPoints, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.ShapeGradientMappingLocalContours, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.PathLocalContours, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.PathBezierLocalContours, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.FreehandLocalPoints, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.FreehandBezierLocalNodes, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.MixingStrokeLocalSamples, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.MixingStrokeLocalRegions, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.ImportedSvgSources, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.ImportedSvgNames, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.ImportedSvgAssetIds, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.BitmapObjects, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.TextObjects, snapshot.ObjectCount)
            || SceneGeometryDictionaryInvalid(snapshot.ObjectDistortions, snapshot.ObjectCount)
            || snapshot.ObjectDistortions.Any(item => item.Value.Any(distortion => !distortion.IsValid)))
        {
            throw new InvalidDataException($"Scene '{sceneId}' {geometryLabel} has invalid sparse object data.");
        }

        ValidateTimeline(snapshot.Timeline, timelineTargetIds ?? snapshot.LayerIds);
        var tracksByLayer = snapshot.Timeline.Tracks.ToDictionary(track => track.TargetId, StringComparer.Ordinal);
        for (var objectIndex = 0; objectIndex < snapshot.ObjectCount; objectIndex++)
        {
            var layerId = snapshot.LayerIds[snapshot.ObjectLayer[objectIndex]];
            var frame = snapshot.ObjectKeyframeFrame[objectIndex];
            if (!tracksByLayer[layerId].Keyframes.Any(keyframe =>
                    keyframe.Frame == frame && keyframe.Kind == TimelineKeyframeKind.Populated))
            {
                throw new InvalidDataException($"Scene '{sceneId}' {geometryLabel} has invalid Cel ownership.");
            }
        }
    }

    private static void ValidateSceneGeometryObjectArrays(
        VectorSceneSnapshot snapshot,
        string sceneId,
        string geometryLabel)
    {
        var count = snapshot.ObjectCount;
        ValidateSceneGeometryArray(snapshot.ObjectLayer, count, sceneId, geometryLabel, nameof(snapshot.ObjectLayer));
        ValidateSceneGeometryArray(snapshot.ObjectKeyframeFrame, count, sceneId, geometryLabel, nameof(snapshot.ObjectKeyframeFrame));
        ValidateSceneGeometryArray(snapshot.ObjectOrder, count, sceneId, geometryLabel, nameof(snapshot.ObjectOrder));
        ValidateSceneGeometryArray(snapshot.ObjectSubOrder, count, sceneId, geometryLabel, nameof(snapshot.ObjectSubOrder));
        ValidateSceneGeometryArray(snapshot.X, count, sceneId, geometryLabel, nameof(snapshot.X));
        ValidateSceneGeometryArray(snapshot.Y, count, sceneId, geometryLabel, nameof(snapshot.Y));
        ValidateSceneGeometryArray(snapshot.Width, count, sceneId, geometryLabel, nameof(snapshot.Width));
        ValidateSceneGeometryArray(snapshot.Height, count, sceneId, geometryLabel, nameof(snapshot.Height));
        ValidateSceneGeometryArray(snapshot.Angle, count, sceneId, geometryLabel, nameof(snapshot.Angle));
        ValidateSceneGeometryArray(snapshot.Stroke, count, sceneId, geometryLabel, nameof(snapshot.Stroke));
        ValidateSceneGeometryArray(snapshot.CurveControlX, count, sceneId, geometryLabel, nameof(snapshot.CurveControlX));
        ValidateSceneGeometryArray(snapshot.CurveControlY, count, sceneId, geometryLabel, nameof(snapshot.CurveControlY));
        ValidateSceneGeometryArray(snapshot.CurveControl2X, count, sceneId, geometryLabel, nameof(snapshot.CurveControl2X));
        ValidateSceneGeometryArray(snapshot.CurveControl2Y, count, sceneId, geometryLabel, nameof(snapshot.CurveControl2Y));
        ValidateSceneGeometryArray(snapshot.LineEndpointStyles, count, sceneId, geometryLabel, nameof(snapshot.LineEndpointStyles));
        ValidateSceneGeometryArray(snapshot.LineEndEndpointStyles, count, sceneId, geometryLabel, nameof(snapshot.LineEndEndpointStyles));
        ValidateSceneGeometryArray(snapshot.ShapeKind, count, sceneId, geometryLabel, nameof(snapshot.ShapeKind));
        ValidateSceneGeometryArray(snapshot.ShapeVertexCounts, count, sceneId, geometryLabel, nameof(snapshot.ShapeVertexCounts));
        ValidateSceneGeometryArray(snapshot.AtomCount, count, sceneId, geometryLabel, nameof(snapshot.AtomCount));
        ValidateSceneGeometryArray(snapshot.Argb, count, sceneId, geometryLabel, nameof(snapshot.Argb));
        ValidateSceneGeometryArray(snapshot.StrokeArgb, count, sceneId, geometryLabel, nameof(snapshot.StrokeArgb));
        ValidateSceneGeometryArray(snapshot.FillAutoMergeProtected, count, sceneId, geometryLabel, nameof(snapshot.FillAutoMergeProtected));
        ValidateSceneGeometryArray(snapshot.LinearGradientEnabled, count, sceneId, geometryLabel, nameof(snapshot.LinearGradientEnabled));
        ValidateSceneGeometryArray(snapshot.GradientKinds, count, sceneId, geometryLabel, nameof(snapshot.GradientKinds));
        ValidateSceneGeometryArray(snapshot.GradientStartArgb, count, sceneId, geometryLabel, nameof(snapshot.GradientStartArgb));
        ValidateSceneGeometryArray(snapshot.GradientEndArgb, count, sceneId, geometryLabel, nameof(snapshot.GradientEndArgb));
        ValidateSceneGeometryArray(snapshot.GradientStartX, count, sceneId, geometryLabel, nameof(snapshot.GradientStartX));
        ValidateSceneGeometryArray(snapshot.GradientStartY, count, sceneId, geometryLabel, nameof(snapshot.GradientStartY));
        ValidateSceneGeometryArray(snapshot.GradientEndX, count, sceneId, geometryLabel, nameof(snapshot.GradientEndX));
        ValidateSceneGeometryArray(snapshot.GradientEndY, count, sceneId, geometryLabel, nameof(snapshot.GradientEndY));
    }

    private static void ValidateSceneGeometryArray<T>(
        T[]? values,
        int expectedCount,
        string sceneId,
        string geometryLabel,
        string name)
    {
        if (values is null || values.Length != expectedCount)
        {
            throw new InvalidDataException(
                $"Scene '{sceneId}' {geometryLabel} has an invalid {name} array.");
        }
    }

    private static bool SceneGeometryDictionaryInvalid<T>(
        IReadOnlyDictionary<int, T>? values,
        int objectCount)
    {
        return values is null || values.Any(item => (uint)item.Key >= objectCount || item.Value is null);
    }

    private static void ValidateInstances(
        IReadOnlyList<InstanceRestartSnapshot> instances,
        ISet<string> drawingIds,
        string owner)
    {
        ValidateUniqueIds(instances.Select(item => item?.Id), $"instance in {owner}");
        foreach (var instance in instances)
        {
            if (instance is null || !drawingIds.Contains(instance.DrawingObjectId) || string.IsNullOrWhiteSpace(instance.SceneLayerId)
                || instance.Name is null
                || !IsValidState(instance.Visible, instance.X, instance.Y, instance.Z, instance.RotationX, instance.RotationY,
                    instance.RotationZ, instance.SkewX, instance.SkewY, instance.ScaleX, instance.ScaleY, instance.ScaleZ,
                    instance.RotationPivot, instance.ScalePivot,
                    instance.Alpha, instance.TintArgb,
                    instance.PlaybackFps, instance.PlaybackMode, instance.HoldFrame)
                || !IsValidDistortion(instance.Distortion)
                || !instance.Filters.IsValid
                || !Enum.IsDefined(instance.BlendMode)
                || instance.OpticalMaterialOverride is { IsValid: false })
            {
                throw new InvalidDataException($"An instance in {owner} is invalid.");
            }
            var frames = new HashSet<int>();
            foreach (var keyframe in instance.StateKeyframes ?? [])
            {
                var state = keyframe.State;
                if (keyframe.Frame < 0 || !frames.Add(keyframe.Frame)
                    || !IsValidState(state.Visible, state.X, state.Y, state.Z, state.RotationX, state.RotationY,
                        state.RotationZ, state.SkewX, state.SkewY, state.ScaleX, state.ScaleY, state.ScaleZ,
                        state.RotationPivot, state.ScalePivot,
                        state.Alpha, state.TintArgb,
                        state.PlaybackFps, state.PlaybackMode, state.HoldFrame)
                    || !IsValidDistortion(state.Distortion)
                    || !state.Filters.IsValid
                    || !Enum.IsDefined(state.BlendMode))
                {
                    throw new InvalidDataException($"An instance state keyframe in {owner} is invalid.");
                }
            }
            frames.Clear();
            foreach (var keyframe in instance.PositionKeyframes ?? [])
            {
                if (keyframe.Frame < 0 || !frames.Add(keyframe.Frame)
                    || !float.IsFinite(keyframe.X) || !float.IsFinite(keyframe.Y))
                {
                    throw new InvalidDataException($"A legacy instance position keyframe in {owner} is invalid.");
                }
            }
        }
    }

    private static string[] ValidateSceneLights(
        IReadOnlyList<SceneLightRestartSnapshot>? lights,
        IReadOnlyCollection<string> layerIds,
        IReadOnlyList<InstanceRestartSnapshot> instances,
        string sceneId)
    {
        // Null is the explicit compatibility marker for timeline/restart data written before scene lighting.
        if (lights is null) return [];
        if (lights.Count > SceneDefinition.MaximumLights)
        {
            throw new InvalidDataException($"Scene '{sceneId}' has too many lights.");
        }

        ValidateUniqueIds(lights.Select(light => light?.Id), $"light in scene '{sceneId}'");
        var reservedIds = layerIds
            .Concat(instances.Select(instance => instance.Id))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var light in lights)
        {
            if (light is null)
            {
                throw new InvalidDataException($"Scene '{sceneId}' has an invalid light.");
            }
            var settings = new SceneLightSettings(
                light.Enabled,
                light.ColorArgb,
                light.Intensity,
                light.Range,
                light.Position,
                light.RotationDegrees,
                light.AreaSize,
                light.CastsShadows,
                light.ShadowStrength,
                light.ShadowSoftness);
            if (!IsSafeStableId(light.Id)
                || reservedIds.Contains(light.Id)
                || string.IsNullOrWhiteSpace(light.Name)
                || light.Name.Length > SceneLightDefinition.MaximumNameLength
                || !Enum.IsDefined(light.Kind)
                || !settings.IsValid(light.Kind))
            {
                throw new InvalidDataException($"Scene '{sceneId}' has an invalid light.");
            }

            var previousFrame = 0;
            foreach (var keyframe in light.StateKeyframes ?? [])
            {
                if (keyframe.Frame <= previousFrame || !keyframe.Settings.IsValid(light.Kind))
                {
                    throw new InvalidDataException(
                        $"Scene '{sceneId}' has an invalid light state keyframe.");
                }
                previousFrame = keyframe.Frame;
            }
        }

        return lights.Select(light => light.Id).ToArray();
    }

    private static void ValidateSceneLightTimeline(
        AnimationTimelineSnapshot timeline,
        IReadOnlyList<SceneLightRestartSnapshot>? lights,
        string sceneId)
    {
        if (lights is null) return;
        var tracks = timeline.Tracks.ToDictionary(track => track.TargetId, StringComparer.Ordinal);
        foreach (var light in lights)
        {
            var stateKeyframes = light.StateKeyframes ?? [];
            if (!tracks.TryGetValue(light.Id, out var track))
            {
                if (stateKeyframes.Length > 0)
                {
                    throw new InvalidDataException(
                        $"Scene '{sceneId}' has light animation without a timeline track.");
                }
                continue;
            }

            if ((track.Tweens ?? []).Any(tween => tween.Kind != TimelineTweenKind.Classic))
            {
                throw new InvalidDataException($"Scene '{sceneId}' has an invalid light timeline track.");
            }

            var populatedFrames = track.Keyframes
                .Where(keyframe => keyframe.Kind == TimelineKeyframeKind.Populated)
                .Select(keyframe => keyframe.Frame)
                .ToHashSet();
            if (stateKeyframes.Any(keyframe =>
                    keyframe.Frame >= track.Duration
                    || !populatedFrames.Contains(keyframe.Frame)))
            {
                throw new InvalidDataException(
                    $"Scene '{sceneId}' has a light state keyframe without a populated timeline keyframe.");
            }
        }
    }

    private static void ValidateInstanceLayerReferences(
        IReadOnlyList<InstanceRestartSnapshot> instances,
        IReadOnlyCollection<string> layerIds,
        string ownerId)
    {
        var validLayers = layerIds.ToHashSet(StringComparer.Ordinal);
        if (instances.Any(instance => !validLayers.Contains(instance.SceneLayerId)))
        {
            throw new InvalidDataException($"Container '{ownerId}' has an instance assigned to a missing layer.");
        }
        var instanceIds = instances.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        if (instanceIds.Overlaps(validLayers))
        {
            throw new InvalidDataException($"Container '{ownerId}' has colliding layer and instance IDs.");
        }
    }

    private static void ValidateTimeline(
        AnimationTimelineSnapshot timeline,
        IEnumerable<string> targetIds)
    {
        if (timeline.Tracks is null) throw new InvalidDataException("Timeline tracks are missing.");
        AnimationTimeline.ValidateMotionParents(timeline);
        var tabGroupIds = ValidateTimelineTabGroups(timeline);
        var requiredTargets = targetIds.ToHashSet(StringComparer.Ordinal);
        ValidateUniqueIds(timeline.Tracks.Select(item => item?.Id), "timeline track");
        var actualTargets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var track in timeline.Tracks)
        {
            var tabGroupId = string.IsNullOrWhiteSpace(track?.TabGroupId)
                ? AnimationTimeline.DefaultTabGroupId
                : track.TabGroupId;
            if (track is null || string.IsNullOrWhiteSpace(track.TargetId) || !actualTargets.Add(track.TargetId)
                || track.Duration < 1 || track.Keyframes is null || track.Keyframes.Length == 0
                || track.Keyframes[0].Frame != 0
                || !tabGroupIds.Contains(tabGroupId))
            {
                throw new InvalidDataException("A timeline track is invalid.");
            }
            var previousFrame = -1;
            foreach (var keyframe in track.Keyframes)
            {
                if (keyframe.Frame <= previousFrame || keyframe.Frame < 0 || keyframe.Frame >= track.Duration
                    || !Enum.IsDefined(keyframe.Kind))
                {
                    throw new InvalidDataException("A timeline keyframe is invalid.");
                }
                previousFrame = keyframe.Frame;
            }

            var populatedFrames = track.Keyframes
                .Where(keyframe => keyframe.HasContent)
                .Select(keyframe => keyframe.Frame)
                .ToHashSet();
            var previousTweenEnd = -1;
            foreach (var tween in track.Tweens ?? [])
            {
                if (!tween.IsValid
                    || tween.EndFrame >= track.Duration
                    || !populatedFrames.Contains(tween.StartFrame)
                    || !populatedFrames.Contains(tween.EndFrame)
                    || tween.StartFrame < previousTweenEnd)
                {
                    throw new InvalidDataException("A timeline tween is invalid.");
                }

                previousTweenEnd = tween.EndFrame;
            }
        }
        if (!requiredTargets.SetEquals(actualTargets))
        {
            throw new InvalidDataException("Timeline targets do not match their owning definitions.");
        }
    }

    private static HashSet<string> ValidateTimelineTabGroups(AnimationTimelineSnapshot timeline)
    {
        var groupIds = new HashSet<string>(StringComparer.Ordinal)
        {
            AnimationTimeline.DefaultTabGroupId,
            AnimationTimeline.TerrainTabGroupId
        };
        var declaredGroupIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in timeline.TabGroups ?? [])
        {
            if (group is null
                || string.IsNullOrWhiteSpace(group.Id)
                || string.Equals(group.Id, AnimationTimeline.AllTabGroupId, StringComparison.Ordinal)
                || !IsSafeStableId(group.Id)
                || string.IsNullOrWhiteSpace(group.Name)
                || group.Name.Length > MaxTimelineTabGroupNameLength
                || !declaredGroupIds.Add(group.Id))
            {
                throw new InvalidDataException("Timeline tab-group metadata is invalid.");
            }

            if (string.Equals(group.Id, AnimationTimeline.DefaultTabGroupId, StringComparison.Ordinal)
                || string.Equals(group.Id, AnimationTimeline.TerrainTabGroupId, StringComparison.Ordinal))
            {
                continue;
            }

            groupIds.Add(group.Id);
        }

        var activeGroupId = string.IsNullOrWhiteSpace(timeline.ActiveTabGroupId)
            ? AnimationTimeline.DefaultTabGroupId
            : timeline.ActiveTabGroupId;
        if (!string.Equals(activeGroupId, AnimationTimeline.AllTabGroupId, StringComparison.Ordinal)
            && !groupIds.Contains(activeGroupId))
        {
            throw new InvalidDataException("Timeline active tab-group metadata is invalid.");
        }

        return groupIds;
    }

    private static void ValidateCelOwnership(DrawingTimelineDocument document, string drawingObjectId)
    {
        var tracks = document.Timeline.Tracks.ToDictionary(track => track.TargetId, StringComparer.Ordinal);
        for (var objectIndex = 0; objectIndex < document.ObjectKeyframeFrame.Length; objectIndex++)
        {
            var layerIndex = document.ObjectLayer[objectIndex];
            if (layerIndex >= document.Layers.Length)
            {
                throw new InvalidDataException($"Symbol '{drawingObjectId}' has an invalid object layer.");
            }
            var frame = document.ObjectKeyframeFrame[objectIndex];
            var track = tracks[document.Layers[layerIndex].Id];
            if (!track.Keyframes.Any(keyframe =>
                    keyframe.Frame == frame && keyframe.Kind == TimelineKeyframeKind.Populated))
            {
                throw new InvalidDataException(
                    $"Symbol '{drawingObjectId}' has an object whose Cel is not owned by a populated keyframe.");
            }
        }
    }

    private static void ValidateAcyclicDrawingGraph(IReadOnlyDictionary<string, string[]> graph)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in graph.Keys)
        {
            Visit(id);
        }
        return;

        void Visit(string id)
        {
            if (visited.Contains(id)) return;
            if (!active.Add(id)) throw new InvalidDataException("The symbol graph contains a cycle.");
            foreach (var childId in graph[id]) Visit(childId);
            active.Remove(id);
            visited.Add(id);
        }
    }

    private static bool IsValidState(
        bool visible,
        float x,
        float y,
        float z,
        float rotationX,
        float rotationY,
        float rotationZ,
        float skewX,
        float skewY,
        float scaleX,
        float scaleY,
        float scaleZ,
        Vector3 rotationPivot,
        Vector3 scalePivot,
        float alpha,
        int tintArgb,
        decimal playbackFps,
        DrawingObjectPlaybackMode playbackMode,
        int holdFrame)
    {
        _ = visible;
        return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z)
            && float.IsFinite(rotationX) && float.IsFinite(rotationY) && float.IsFinite(rotationZ)
            && float.IsFinite(skewX) && float.IsFinite(skewY)
            && float.IsFinite(scaleX) && float.IsFinite(scaleY) && float.IsFinite(scaleZ)
            && Finite(rotationPivot) && Finite(scalePivot)
            && float.IsFinite(alpha) && alpha is >= 0f and <= 1f
            && (uint)tintArgb >> 24 == 0xff
            && playbackFps is >= 1m and <= 120m && Enum.IsDefined(playbackMode) && holdFrame >= 0;
    }

    private static bool IsValidDistortion(DistortWarp? distortion) =>
        !distortion.HasValue || distortion.Value.IsValid;

    private static bool Finite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool IsValidCamera(SceneCameraDefinition camera)
    {
        return !string.IsNullOrWhiteSpace(camera.Name) && Enum.IsDefined(camera.Projection)
            && float.IsFinite(camera.X) && float.IsFinite(camera.Y) && float.IsFinite(camera.Z)
            && float.IsFinite(camera.Depth) && float.IsFinite(camera.OrthographicSize)
            && float.IsFinite(camera.FieldOfViewDegrees);
    }

    private static void ValidateUniqueIds(IEnumerable<string?> ids, string kind)
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id) || !unique.Add(id))
            {
                throw new InvalidDataException($"The project contains a blank or duplicate {kind} ID.");
            }
        }
    }

    private static bool IsSafeStableId(string id)
    {
        return !string.IsNullOrWhiteSpace(id)
            && id is not "." and not ".."
            && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && !id.Contains(Path.DirectorySeparatorChar)
            && !id.Contains(Path.AltDirectorySeparatorChar);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ProjectManifest, Dictionary<string, string>> NamedDrawingPaths = new();
    private static string ExpectedDrawingSvgPath(ProjectManifest manifest, DrawingManifestEntry drawing)
        => manifest.FormatVersion < 8 ? DrawingSvgRelativePath(drawing.Id)
            : NamedDrawingPaths.GetValue(manifest, m => BuildNamedDrawingPaths(
                m.DrawingObjects.Select(d => (d.Id, d.Name, d.AssetFolderId)),
                m.AssetFolders.Select(f => (f.Id, f.Name, f.ParentFolderId))))[drawing.Id];

    private static Dictionary<string, string> BuildNamedDrawingPaths(
        IEnumerable<(string Id, string Name, string Folder)> drawings,
        IEnumerable<(string Id, string Name, string Parent)> folders, Action<string>? createFolder = null)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".Vault/Images", ".Vault/ExternalSvg" };
        var pending = folders.ToDictionary(f => f.Id);
        var directories = new Dictionary<string, string> { [""] = VaultDirectoryName };
        while (pending.Count > 0)
        {
            var ready = pending.Values.Where(f => directories.ContainsKey(f.Parent)).ToArray();
            if (ready.Length == 0) throw new InvalidDataException("Invalid asset folder hierarchy.");
            foreach (var folder in ready)
            {
                directories.Add(folder.Id, Allocate(directories[folder.Parent], folder.Name, folder.Id, ""));
                createFolder?.Invoke(directories[folder.Id]);
                pending.Remove(folder.Id);
            }
        }
        var result = new Dictionary<string, string>();
        foreach (var drawing in drawings)
            result.Add(drawing.Id, Allocate(directories[drawing.Folder], drawing.Name, drawing.Id, ".svg"));
        return result;

        string Allocate(string parent, string name, string id, string extension)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var safe = new string(name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
            if (safe.Length > 80) safe = safe[..80];
            if (safe.Length == 0) safe = "Untitled";
            var stem = safe.Split('.')[0].ToUpperInvariant();
            if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(stem)) safe = "_" + safe;
            var path = parent + "/" + safe + extension;
            if (!used.Add(path))
            {
                path = parent + "/" + safe + "_" + id + extension;
                while (!used.Add(path)) path = parent + "/_" + Path.GetFileName(path);
            }
            return path;
        }
    }

    private static string DrawingSvgRelativePath(string id) => $"{VaultDirectoryName}/{id}.svg";

    private static string DrawingTimelineRelativePath(string id, int manifestFormatVersion) =>
        $"{TimelineDirectoryName}/{DrawingTimelineDirectoryName}/{id}{TimelineFileExtension(manifestFormatVersion)}";

    private static string SceneTimelineRelativePath(string id, int manifestFormatVersion) =>
        $"{TimelineDirectoryName}/{SceneTimelineDirectoryName}/{id}{TimelineFileExtension(manifestFormatVersion)}";

    /// <summary>
    /// The managed path for an image asset: the asset id plus the extension of its stored
    /// format. Validators compare against this exact form, so the manifest cannot redirect
    /// a managed file outside the image directory.
    /// </summary>
    private static string ImageAssetRelativePath(string id) =>
        $"{VaultDirectoryName}/{VaultImageDirectoryName}/{id}";

    private static string TimelineFileExtension(int manifestFormatVersion) =>
        manifestFormatVersion >= 5
            ? CompressedTimelineFileExtension
            : LegacyTimelineFileExtension;

    private static string ResolveExpectedRelativePath(string root, string relativePath, string expectedPath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new InvalidDataException("A project file path must be relative to the manifest directory.");
        }
        var segments = relativePath.Split(new[] { '/', '\\' }, StringSplitOptions.None);
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".."))
        {
            throw new InvalidDataException("A project file path contains traversal or empty segments.");
        }
        var normalized = string.Join(Path.DirectorySeparatorChar, segments);
        var expected = expectedPath.Replace('/', Path.DirectorySeparatorChar);
        if (!string.Equals(normalized, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Project file '{relativePath}' does not use its stable-ID path.");
        }

        var fullRoot = Path.GetFullPath(root);
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, normalized));
        var rootPrefix = Path.TrimEndingDirectorySeparator(fullRoot) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("A project file path escapes the manifest directory.");
        }
        RejectManagedPathReparsePoints(fullRoot, fullPath);
        return fullPath;
    }

    private static void RejectManagedPathReparsePoints(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        var current = root;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            RejectReparsePoint(current);
        }
    }

    private static void RejectReparsePoint(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("Project manifests and managed assets cannot use filesystem reparse points.");
        }
    }

    private static long ValidateFile(
        string path,
        string expectedChecksum,
        long maximumBytes,
        string kind)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("A project asset is missing.", path);
        ValidateMaximumFileSize(path, maximumBytes, kind);
        var actual = ComputeSha256(path);
        if (!string.Equals(actual, expectedChecksum, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The checksum for project asset '{Path.GetFileName(path)}' does not match.");
        }
        return new FileInfo(path).Length;
    }

    private static long AddProjectBytes(long currentBytes, long fileBytes)
    {
        if (fileBytes < 0 || currentBytes > MaxProjectBytes - fileBytes)
        {
            throw new InvalidDataException("The project exceeds the supported aggregate file size limit.");
        }
        return currentBytes + fileBytes;
    }

    private static long AddDecodedTimelineBytes(long currentBytes, int decodedBytes)
    {
        if (decodedBytes < 0 || currentBytes > MaxProjectBytes - decodedBytes)
        {
            throw new InvalidDataException("The project's decoded timeline data exceeds the supported aggregate size limit.");
        }
        return currentBytes + decodedBytes;
    }

    private static void ValidateMaximumFileSize(string path, long maximumBytes, string kind)
    {
        var length = new FileInfo(path).Length;
        if (length > maximumBytes)
        {
            throw new InvalidDataException($"The {kind} exceeds the supported per-file size limit.");
        }
    }

    private static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static bool IsSha256(string value)
    {
        return value is { Length: 64 } && value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');
    }

    private static void WriteJson<T>(string path, T value)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var bytes = Utf8WithoutBom.GetBytes(JsonSerializer.Serialize(value, JsonOptions));
        WriteDurableBytes(path, bytes);
    }

    private static void WriteCompressedJson<T>(string path, T value)
    {
        byte[] decoded;
        try
        {
            decoded = JsonSerializer.SerializeToUtf8Bytes(value, TimelineJsonOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"Project timeline '{Path.GetFileName(path)}' could not be serialized.",
                exception);
        }

        if (decoded.LongLength > MaxTimelineBytes)
        {
            throw new InvalidDataException("The decoded project timeline exceeds the supported per-file size limit.");
        }

        var compressed = ProjectPayloadCompression.Compress(decoded);
        WriteDurableBytes(path, compressed);
    }

    private static void WriteDurableBytes(string path, ReadOnlySpan<byte> bytes)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        using var stream = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.None);
        // The staging file is not published until this explicit disk flush
        // completes. WriteThrough would additionally synchronize each write,
        // then repeat that barrier here for every small timeline/manifest.
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static void FlushFileToDisk(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 1,
            FileOptions.WriteThrough);
        stream.Flush(flushToDisk: true);
    }

    private static T ReadJson<T>(string path, long maximumBytes) where T : class
    {
        try
        {
            ValidateMaximumFileSize(path, maximumBytes, "project JSON file");
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8), JsonOptions)
                ?? throw new InvalidDataException($"Project file '{Path.GetFileName(path)}' is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Project file '{Path.GetFileName(path)}' contains invalid JSON.", exception);
        }
    }

    private static T ReadTimeline<T>(
        string path,
        int manifestFormatVersion,
        out int decodedBytes)
        where T : class
    {
        if (manifestFormatVersion < 5)
        {
            var legacyLength = new FileInfo(path).Length;
            if (legacyLength > int.MaxValue)
            {
                throw new InvalidDataException("The project timeline exceeds the supported decoded size limit.");
            }
            decodedBytes = (int)legacyLength;
            return ReadJson<T>(path, MaxTimelineBytes);
        }

        ValidateMaximumFileSize(path, MaxTimelineBytes, "compressed project timeline");
        var compressed = File.ReadAllBytes(path);
        var decoded = ProjectPayloadCompression.Decompress(compressed, checked((int)MaxTimelineBytes));
        if (decoded.LongLength > MaxTimelineBytes)
        {
            throw new InvalidDataException("The decoded project timeline exceeds the supported per-file size limit.");
        }

        decodedBytes = decoded.Length;
        try
        {
            return JsonSerializer.Deserialize<T>(decoded, JsonOptions)
                ?? throw new InvalidDataException($"Project file '{Path.GetFileName(path)}' is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Project file '{Path.GetFileName(path)}' contains invalid JSON.", exception);
        }
    }

    private static void DeleteDirectoryBestEffort(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // A later save uses a unique directory and can proceed independently.
        }
    }

    private static VectorSceneSnapshot CopyWithTimeline(
        VectorSceneSnapshot source,
        AnimationTimelineSnapshot timeline)
    {
        return new VectorSceneSnapshot
        {
            LayerCount = source.LayerCount,
            RulerGuides = RulerGuideValidation.Copy(source.RulerGuides),
            ObjectCount = source.ObjectCount,
            VirtualAtomCount = source.VirtualAtomCount,
            NextObjectOrder = source.NextObjectOrder,
            ActiveLayer = source.ActiveLayer,
            MaxHalfExtent = source.MaxHalfExtent,
            LayerIds = source.LayerIds,
            LayerNames = source.LayerNames,
            LayerKinds = source.LayerKinds,
            LayerParentIds = source.LayerParentIds,
            LayerMaskIds = source.LayerMaskIds,
            LayerLocked = source.LayerLocked,
            LayerVisible = source.LayerVisible,
            LayerOpacity = source.LayerOpacity,
            LayerBlendModes = source.LayerBlendModes,
            LayerSymbolFilters = source.LayerSymbolFilters,
            LayerColorArgb = source.LayerColorArgb,
            LayerOutline = source.LayerOutline,
            OnionSkinEnabled = source.OnionSkinEnabled,
            LayerOnionSkin = source.LayerOnionSkin,
            OnionSkinPreviousFrames = source.OnionSkinPreviousFrames,
            OnionSkinNextFrames = source.OnionSkinNextFrames,
            LayerStart = source.LayerStart,
            LayerEnd = source.LayerEnd,
            ObjectLayer = source.ObjectLayer,
            ObjectKeyframeFrame = source.ObjectKeyframeFrame,
            ObjectOrder = source.ObjectOrder,
            ObjectSubOrder = source.ObjectSubOrder,
            X = source.X,
            Y = source.Y,
            Width = source.Width,
            Height = source.Height,
            Angle = source.Angle,
            Stroke = source.Stroke,
            CurveControlX = source.CurveControlX,
            CurveControlY = source.CurveControlY,
            CurveControl2X = source.CurveControl2X,
            CurveControl2Y = source.CurveControl2Y,
            LineEndpointStyles = source.LineEndpointStyles,
            LineEndEndpointStyles = source.LineEndEndpointStyles,
            ShapeKind = source.ShapeKind,
            ShapeVertexCounts = source.ShapeVertexCounts,
            AtomCount = source.AtomCount,
            Argb = source.Argb,
            StrokeArgb = source.StrokeArgb,
            ObjectImportedComponent = source.ObjectImportedComponent,
            FillAutoMergeProtected = source.FillAutoMergeProtected,
            FillBoundaryLinkDetached = source.FillBoundaryLinkDetached,
            QuadraticLineEditing = source.QuadraticLineEditing,
            LinearGradientEnabled = source.LinearGradientEnabled,
            GradientKinds = source.GradientKinds,
            GradientStartArgb = source.GradientStartArgb,
            GradientEndArgb = source.GradientEndArgb,
            GradientStartX = source.GradientStartX,
            GradientStartY = source.GradientStartY,
            GradientEndX = source.GradientEndX,
            GradientEndY = source.GradientEndY,
            GradientStops = source.GradientStops,
            GradientPathLocalPoints = source.GradientPathLocalPoints,
            ShapeGradientMappingLocalContours = source.ShapeGradientMappingLocalContours,
            Timeline = timeline,
            PathLocalContours = source.PathLocalContours,
            SvgStrokeStyles = source.SvgStrokeStyles,
            PathBezierLocalContours = source.PathBezierLocalContours,
            PathOpenFlags = source.PathOpenFlags,
            HiddenBoundaryStrokeParts = source.HiddenBoundaryStrokeParts,
            FreehandLocalPoints = source.FreehandLocalPoints,
            FreehandBezierLocalNodes = source.FreehandBezierLocalNodes,
            MixingStrokeLocalSamples = source.MixingStrokeLocalSamples,
            MixingStrokeLocalRegions = source.MixingStrokeLocalRegions,
            ImportedSvgSources = source.ImportedSvgSources,
            ImportedSvgNames = source.ImportedSvgNames,
            ImportedSvgAssetIds = source.ImportedSvgAssetIds.ToDictionary(item => item.Key, item => item.Value),
            BitmapObjects = source.BitmapObjects,
            TextObjects = source.TextObjects,
            ObjectDistortions = source.ObjectDistortions
        };
    }

    private sealed class ProjectManifest
    {
        public int FormatVersion { get; init; }
        public GeneratorDescriptor Generator { get; init; } = new();
        public ProjectDescriptor Project { get; init; } = new();
        public AssetTagDescriptor[] AssetTags { get; init; } = [];
        public AssetFolderDescriptor[] AssetFolders { get; init; } = [];
        public ExternalSvgAssetDescriptor[] ExternalSvgAssets { get; init; } = [];
        public ImageAssetDescriptor[] ImageAssets { get; init; } = [];
        public DrawingManifestEntry[] DrawingObjects { get; init; } = [];
        public SceneManifestEntry[] Scenes { get; init; } = [];
    }

    private sealed class GeneratorDescriptor
    {
        public string Software { get; init; } = "";
        public string Version { get; init; } = "";
        public DateTimeOffset SavedUtc { get; init; }
    }

    private sealed class ProjectDescriptor
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public decimal PlaybackFps { get; init; } = 30m;
        public bool LoopPlayback { get; init; } = true;
        public int PlaybackStartFrame { get; init; }
        public int PlaybackEndFrame { get; init; } = 239;
    }

    private enum SaveJournalState
    {
        Prepared,
        Installed
    }

    private sealed record SaveJournal
    {
        public int Version { get; init; }
        public string OperationId { get; init; } = "";
        public string ManifestFileName { get; init; } = "";
        public string ProjectId { get; init; } = "";
        public bool HadManagedProject { get; init; }
        public SaveJournalState State { get; init; }
    }

    private sealed class ProjectSaveRecoveryException : IOException
    {
        public ProjectSaveRecoveryException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    private sealed class AssetFolderDescriptor
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "Folder";
        public string ParentFolderId { get; init; } = "";
        public DateTime CreatedAt { get; init; }

        public static AssetFolderDescriptor From(ProjectAssetFolderRestartSnapshot snapshot) => new()
        {
            Id = snapshot.Id,
            Name = snapshot.Name,
            ParentFolderId = snapshot.ParentFolderId,
            CreatedAt = snapshot.CreatedAt
        };

        public ProjectAssetFolderRestartSnapshot ToSnapshot() => new()
        {
            Id = Id,
            Name = Name,
            ParentFolderId = ParentFolderId,
            CreatedAt = CreatedAt
        };
    }

    private sealed class AssetTagDescriptor
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "Tag";
        public int ColorArgb { get; init; } = Color.FromArgb(66, 165, 245).ToArgb();

        public static AssetTagDescriptor From(ProjectAssetTagRestartSnapshot snapshot) => new()
        {
            Id = snapshot.Id,
            Name = snapshot.Name,
            ColorArgb = snapshot.ColorArgb
        };

        public ProjectAssetTagRestartSnapshot ToSnapshot() => new()
        {
            Id = Id,
            Name = Name,
            ColorArgb = ColorArgb
        };
    }

    private sealed class ExternalSvgAssetDescriptor
    {
        public string AssetFolderId { get; init; } = "";
        public string[] AssetTagIds { get; init; } = [];
        public string Id { get; init; } = "";
        public string Name { get; init; } = "SVG";
        public string SourcePath { get; init; } = "";
        public string OriginalSourcePath { get; init; } = "";
        public string ProjectRelativePath { get; init; } = "";
        public string LastKnownSha256 { get; init; } = "";
        public DateTime CreatedAt { get; init; }

        public static ExternalSvgAssetDescriptor From(ExternalSvgAssetRestartSnapshot snapshot) => new()
        {
            AssetFolderId = snapshot.AssetFolderId, AssetTagIds = snapshot.AssetTagIds,
            Id = snapshot.Id,
            Name = snapshot.Name,
            SourcePath = snapshot.SourcePath,
            OriginalSourcePath = snapshot.OriginalSourcePath,
            ProjectRelativePath = snapshot.ProjectRelativePath,
            LastKnownSha256 = snapshot.LastKnownSha256,
            CreatedAt = snapshot.CreatedAt
        };

        public ExternalSvgAssetRestartSnapshot ToSnapshot() => new()
        {
            AssetFolderId = AssetFolderId, AssetTagIds = AssetTagIds,
            Id = Id,
            Name = Name,
            SourcePath = SourcePath,
            OriginalSourcePath = OriginalSourcePath,
            ProjectRelativePath = ProjectRelativePath,
            LastKnownSha256 = LastKnownSha256,
            CreatedAt = CreatedAt
        };
    }

    private sealed class ImageAssetDescriptor
    {
        public string AssetFolderId { get; init; } = "";
        public string[] AssetTagIds { get; init; } = [];
        public string Id { get; init; } = "";
        public string Name { get; init; } = "Image";
        public string SourcePath { get; init; } = "";
        public string OriginalSourcePath { get; init; } = "";
        public string ProjectRelativePath { get; init; } = "";
        public string Sha256 { get; init; } = "";
        public int PixelWidth { get; init; }
        public int PixelHeight { get; init; }
        public float NaturalPixelsPerUnit { get; init; } = 96f;
        public BitmapImageImportSettings ImportSettings { get; init; }
        public DateTime CreatedAt { get; init; }
    }

    private sealed class DrawingManifestEntry
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "Symbol";
        public string Kind { get; init; } = "Symbol";
        public string Detail { get; init; } = "";
        public string AssetFolderId { get; init; } = "";
        public string[] AssetTagIds { get; init; } = [];
        public float AnchorX { get; init; }
        public float AnchorY { get; init; }
        public DrawingObjectSnapPointRestartSnapshot[] SnapPoints { get; init; } = [];
        public DateTime CreatedAt { get; init; }
        public string SvgPath { get; init; } = "";
        public string SvgSha256 { get; init; } = "";
        public string TimelinePath { get; init; } = "";
        public string TimelineSha256 { get; init; } = "";
    }

    private sealed class SceneManifestEntry
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "Scene";
        public string Detail { get; init; } = "";
        public SceneDimension Dimension { get; init; }
        public SceneCameraDefinition Camera { get; init; } = new();
        public DateTime CreatedAt { get; init; }
        public string TimelinePath { get; init; } = "";
        public string TimelineSha256 { get; init; } = "";
    }

    private sealed class DrawingTimelineDocument
    {
        public int FormatVersion { get; init; }
        public string DrawingObjectId { get; init; } = "";
        public DrawingLayerDescriptor[] Layers { get; init; } = [];
        public int ActiveLayer { get; init; }
        public bool? OnionSkinEnabled { get; init; }
        public int? OnionSkinPreviousFrames { get; init; }
        public int? OnionSkinNextFrames { get; init; }
        public ushort[] ObjectLayer { get; init; } = [];
        public int[] ObjectKeyframeFrame { get; init; } = [];
        public AnimationTimelineSnapshot Timeline { get; init; } = new();
        public InstanceRestartSnapshot[] Instances { get; init; } = [];

        public static DrawingTimelineDocument From(DrawingObjectRestartSnapshot drawing) => new()
        {
            FormatVersion = ProjectVaultStore.TimelineFormatVersion,
            DrawingObjectId = drawing.Id,
            Layers = Enumerable.Range(0, drawing.Scene.LayerCount)
                .Select(index => DrawingLayerDescriptor.From(drawing.Scene, index))
                .ToArray(),
            ActiveLayer = drawing.Scene.ActiveLayer,
            OnionSkinEnabled = drawing.Scene.OnionSkinEnabled,
            OnionSkinPreviousFrames = drawing.Scene.OnionSkinPreviousFrames,
            OnionSkinNextFrames = drawing.Scene.OnionSkinNextFrames,
            ObjectLayer = drawing.Scene.ObjectLayer,
            ObjectKeyframeFrame = drawing.Scene.ObjectKeyframeFrame,
            Timeline = drawing.Scene.Timeline ?? new AnimationTimelineSnapshot(),
            Instances = drawing.Instances
        };
    }

    private sealed class DrawingLayerDescriptor
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public DrawingLayerKind Kind { get; init; }
        public string ParentLayerId { get; init; } = "";
        public string MaskLayerId { get; init; } = "";
        public bool Locked { get; init; }
        public bool Visible { get; init; }
        public float Opacity { get; init; }
        public LayerBlendMode BlendMode { get; init; } = LayerBlendMode.Normal;
        public int ColorArgb { get; init; }
        public bool Outline { get; init; }
        public bool OnionSkin { get; init; }
        public int StartFrame { get; init; }
        public int EndFrame { get; init; }

        public static DrawingLayerDescriptor From(VectorSceneSnapshot scene, int index) => new()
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
            Outline = scene.LayerOutline[index],
            OnionSkin = scene.LayerOnionSkin[index],
            StartFrame = scene.LayerStart[index],
            EndFrame = scene.LayerEnd[index]
        };

        public bool Matches(VectorSceneSnapshot scene, int index)
        {
            return string.Equals(Id, scene.LayerIds[index], StringComparison.Ordinal)
                && string.Equals(Name, scene.LayerNames[index], StringComparison.Ordinal)
                && Kind == scene.LayerKinds[index]
                && string.Equals(ParentLayerId, scene.LayerParentIds[index], StringComparison.Ordinal)
                && string.Equals(MaskLayerId, scene.LayerMaskIds[index], StringComparison.Ordinal)
                && Locked == scene.LayerLocked[index]
                && Visible == scene.LayerVisible[index]
                && Opacity.Equals(scene.LayerOpacity[index])
                && BlendMode == (index < scene.LayerBlendModes.Length
                    ? scene.LayerBlendModes[index]
                    : LayerBlendMode.Normal)
                && ColorArgb == scene.LayerColorArgb[index]
                && Outline == (index < scene.LayerOutline.Length && scene.LayerOutline[index])
                && OnionSkin == scene.LayerOnionSkin[index]
                && StartFrame == scene.LayerStart[index]
                && EndFrame == scene.LayerEnd[index];
        }
    }

    private sealed record AudioSourceEntry(Guid Id, string Name, string Sha256, bool InLibrary = false);

    private static string AudioSourcePath(string root, string sceneId, Guid id)
    {
        var path = $"{VaultDirectoryName}/Audio/{sceneId}/{id:N}.pcm";
        return ResolveExpectedRelativePath(root, path, path);
    }

    private static DubbingTimeline ReadDubbing(string root, SceneTimelineDocument document, ref long projectBytes)
    {
        var sources = ImmutableArray.CreateBuilder<DubbingSource>(document.AudioSources.Length);
        var seen = new HashSet<Guid>();
        long total = 0;
        foreach (var entry in document.AudioSources)
        {
            if (entry is null || entry.Id == Guid.Empty || !seen.Add(entry.Id))
                throw new InvalidDataException("Invalid project audio source ID.");
            var path = AudioSourcePath(root, document.SceneId, entry.Id);
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is < 2 or > DubbingTimeline.MaxSourceBytes || file.Length % 2 != 0 ||
                (total += file.Length) > DubbingTimeline.MaxTotalBytes)
                throw new InvalidDataException("Invalid project audio source size.");
            projectBytes = AddProjectBytes(projectBytes, file.Length);
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Audio checksum mismatch for {entry.Id:N}.");
            sources.Add(new(entry.Id, entry.Name, bytes, entry.InLibrary));
        }
        return DubbingTimeline.Validate(new(document.AudioTracks, sources.MoveToImmutable()));
    }

    private sealed class SceneTimelineDocument
    {
        public PostEdit EditList { get; init; } = PostEdit.Original;
        public ImmutableArray<DubbingTrack> AudioTracks { get; init; } = [];
        public AudioSourceEntry[] AudioSources { get; init; } = [];
        public SceneBlockGridSnapshot? BlockGrid { get; init; }
        public RulerGuide[] RulerGuides { get; init; } = [];
        public int FormatVersion { get; init; }
        public string SceneId { get; init; } = "";
        public SceneCanvasSettings? Canvas { get; init; }
        public bool CanvasWelcomeDismissed { get; init; }
        public SceneLayerSnapshot Layers { get; init; } = new();
        public AnimationTimelineSnapshot Timeline { get; init; } = new();
        public InstanceRestartSnapshot[] Instances { get; init; } = [];
        public SceneLightRestartSnapshot[]? Lights { get; init; }
        public SceneShotSnapshot[] Shots { get; init; } = [];
        public bool OnionSkinEnabled { get; init; }
        public int OnionSkinPreviousFrames { get; init; } = VectorScene.DefaultOnionSkinPreviousFrames;
        public int OnionSkinNextFrames { get; init; } = VectorScene.DefaultOnionSkinNextFrames;

        public static SceneTimelineDocument From(SceneRestartSnapshot scene, string stagingRoot) => new()
        {
            EditList = scene.EditList,
            FormatVersion = scene.Dubbing.Sources.Any(s => s.InLibrary) ? MediaTimelineFormatVersion
                : scene.EditList != PostEdit.Original ? PostTimelineFormatVersion
                : scene.Dubbing.Tracks.IsEmpty ? TimelineFormatVersion : AudioTimelineFormatVersion,
            AudioTracks = scene.Dubbing.Tracks,
            AudioSources = scene.Dubbing.Sources.Select(source =>
            {
                var path = AudioSourcePath(stagingRoot, scene.Id, source.Id);
                WriteDurableBytes(path, source.Pcm.Span);
                return new AudioSourceEntry(source.Id, source.Name, ComputeSha256(path), source.InLibrary);
            }).ToArray(),
            SceneId = scene.Id,
            Canvas = scene.Canvas,
            BlockGrid = scene.BlockGrid,
            RulerGuides = RulerGuideValidation.Copy(scene.RulerGuides),
            CanvasWelcomeDismissed = scene.CanvasWelcomeDismissed,
            Layers = scene.Layers,
            Timeline = scene.Timeline,
            Instances = scene.Instances,
            Lights = scene.Lights,
            Shots = scene.Shots ?? [],
            OnionSkinEnabled = scene.OnionSkinEnabled,
            OnionSkinPreviousFrames = scene.OnionSkinPreviousFrames,
            OnionSkinNextFrames = scene.OnionSkinNextFrames
        };
    }
}
