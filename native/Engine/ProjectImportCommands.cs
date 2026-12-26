namespace VectorAnimationEngine;

internal sealed record ImportFolder(string Id, string Name);
internal sealed record ImportImage(string Id, string SourcePath, int PixelWidth, int PixelHeight,
    BitmapImageImportSettings ImportSettings);

// Only native drawing data crosses this boundary. The reader owns the source
// archive and its diagnostics. The session owns an unpublished project.
internal interface IProjectImportCommands
{
    string ProjectId { get; }
    IReadOnlyList<DrawingObjectDefinition> Symbols { get; }
    ImportFolder? AddFolder(string name, string parent);
    DrawingObjectDefinition AddSymbol(string name, string folderId = "");
    ImportImage? AddImage(string name, string file, int width, int height, float density,
        BitmapImageImportSettings settings, string folderId);
    ImportImage? FindImage(string id);
    bool HasFont(string family);
    SymbolFilters MapEffects(SymbolFilters filters);
    void SetLayerEffects(VectorScene scene, int layer, SymbolFilters filters);
    void SetPlacements(DrawingObjectDefinition symbol, IReadOnlyList<DrawingObjectInstanceDefinition> placements);
    void AppendSvg(VectorScene drawing, string source, PointF center, SizeF size, bool editable);
    void AppendPath(VectorScene drawing, ImportedSvgBreakResult path, PointF center, SizeF size);
    void AddScene(string name, SceneLayerSnapshot layers, IReadOnlyList<DrawingObjectInstanceDefinition> placements,
        AnimationTimelineSnapshot timeline, SceneCanvasSettings? canvas);
    VectorProject Complete(string name, decimal fps, int frames);
}

internal sealed partial class VectorProject
{
    internal sealed class ImportSession : IProjectImportCommands
    {
        private VectorProject? _pending = CreateEmpty();
        private VectorProject Project => _pending ?? throw new InvalidOperationException("Import already completed.");
        private readonly List<DrawingObjectDefinition> _symbols = [];
        private readonly HashSet<string> _symbolIds = new(StringComparer.Ordinal);
        private int _sceneCount;
        private HashSet<string>? _fonts;
        public string ProjectId { get; }
        public IReadOnlyList<DrawingObjectDefinition> Symbols { get; }

        public ImportSession()
        {
            ProjectId = Project.Id;
            Symbols = _symbols.AsReadOnly();
        }

        public ImportFolder? AddFolder(string name, string parent) =>
            Project.TryAddAssetFolder(name, parent, out var folder) && folder is not null
                ? new(folder.Id, folder.Name) : null;

        public DrawingObjectDefinition AddSymbol(string name, string folderId = "")
        {
            var project = Project;
            if (folderId.Length > 0 && project.FindAssetFolder(folderId) is null)
                throw new InvalidDataException("Unknown symbol folder.");
            var symbol = DrawingObjectDefinition.CreateForImport(name);
            symbol.AssetFolderId = folderId;
            _symbols.Add(symbol);
            _symbolIds.Add(symbol.Id);
            return symbol;
        }

        public ImportImage? AddImage(string name, string file, int width, int height, float density,
            BitmapImageImportSettings settings, string folderId)
        {
            if (!Project.TryAddImageAssetFromSource(name, file, BitmapImageRasterizer.ComputeSha256(file),
                width, height, density, settings, out var image) || image is null
                || !Project.TryMoveLibraryAssetToFolder(image.Id, folderId)) return null;
            return Describe(image);
        }

        private static ImportImage Describe(ImageAssetDefinition image) =>
            new(image.Id, image.SourcePath, image.PixelWidth, image.PixelHeight, image.ImportSettings);

        public ImportImage? FindImage(string id) => Project.FindImageAsset(id) is { } image ? Describe(image) : null;

        public SymbolFilters MapEffects(SymbolFilters filters) => filters.IsValid
            ? filters.ToEditableEffects() : throw new InvalidDataException("Invalid imported effects.");

        public void SetLayerEffects(VectorScene scene, int layer, SymbolFilters filters)
        {
            _ = Project;
            scene.SetLayerSymbolFilters(layer, MapEffects(filters));
        }

        public bool HasFont(string family)
        {
            if (_fonts is null)
            {
                using var installed = new System.Drawing.Text.InstalledFontCollection();
                _fonts = new(StringComparer.OrdinalIgnoreCase);
                foreach (var font in installed.Families)
                    using (font) _fonts.Add(font.Name);
            }
            return _fonts.Contains(family);
        }

        public void SetPlacements(DrawingObjectDefinition symbol, IReadOnlyList<DrawingObjectInstanceDefinition> placements)
        {
            _ = Project;
            // Never retain the reader's temporary layer lookup in a live document.
            symbol.Scene.ConfigureExternalLayerKeyframeContent((id, _) => symbol.InstancesInLayer(id).Count != 0);
            if (placements.Count > 0) symbol.RestoreInstanceSnapshot(placements);
        }

        public void AppendPath(VectorScene drawing, ImportedSvgBreakResult path, PointF center, SizeF size)
        {
            _ = Project;
            drawing.AppendGeneratedPath(path, center, size);
        }

        public void AppendSvg(VectorScene drawing, string source, PointF center, SizeF size, bool editable)
        {
            _ = Project;
            if (editable) drawing.AppendImportedSvgPath(source, center, size);
            else drawing.AddImportedSvgObject(0, center, size, source, "Shape");
        }

        public void AddScene(string name, SceneLayerSnapshot layers, IReadOnlyList<DrawingObjectInstanceDefinition> placements,
            AnimationTimelineSnapshot timeline, SceneCanvasSettings? canvas)
        {
            var rows = layers.Layers.ToDictionary(row => row.Id, StringComparer.Ordinal);
            if (!rows.ContainsKey(layers.ActiveLayerId) || timeline.Tracks.Any(track => !rows.ContainsKey(track.TargetId))
                || placements.Any(item => rows.GetValueOrDefault(item.SceneLayerId)?.Kind != SceneLayerKind.Content))
                throw new InvalidDataException("Invalid imported scene layer or timeline target.");

            var project = Project;
            var scene = _sceneCount++ == 0 ? project.Scenes[0] : project.AddScene(name);
            scene.Name = name;
            scene.RestoreLayerSnapshot(layers);
            // Restore the authoritative exposures once, after every placement
            // is present. Ordinary editor insertion would synthesize frame zero.
            scene.RestoreProjectInstances(project, _symbolIds, placements.Select(item => item.Clone()).ToArray());
            scene.Timeline.RestoreSnapshot(timeline);
            scene.SynchronizeTimelineTracks();
            if (canvas is not null && scene.Canvas != canvas && !project.TrySetSceneCanvas(scene.Id, canvas))
                throw new InvalidDataException("Invalid imported scene canvas.");
        }

        public VectorProject Complete(string name, decimal fps, int frames) => Finish(name, fps, frames, false);

        // Only for a private reader that relinquishes every draft after SetPlacements
        // has detached the reader callbacks. Public commands must still isolate drafts.
        internal VectorProject CompleteOwned(string name, decimal fps, int frames) => Finish(name, fps, frames, true);

        private VectorProject Finish(string name, decimal fps, int frames, bool transfer)
        {
            var project = Project;
            if (_sceneCount == 0) throw new InvalidDataException("An imported project needs a scene.");
            // Resolve forward references without repeatedly walking the graph
            // for every occurrence of a shared symbol. Topological removal also
            // rejects cycles without recursion on untrusted nesting depths.
            var incoming = _symbols.ToDictionary(symbol => symbol.Id, _ => 0, StringComparer.Ordinal);
            var definitions = _symbols.ToDictionary(symbol => symbol.Id, StringComparer.Ordinal);
            foreach (var symbol in _symbols)
            {
                var layers = symbol.Scene.LayerIds.ToHashSet(StringComparer.Ordinal);
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in symbol.Instances)
                {
                    if (!incoming.ContainsKey(item.DrawingObjectId) || string.IsNullOrWhiteSpace(item.Id)
                        || !ids.Add(item.Id) || layers.Contains(item.Id) || !layers.Contains(item.SceneLayerId))
                        throw new InvalidDataException("Invalid imported symbol instance.");
                    incoming[item.DrawingObjectId]++;
                }
            }
            var ready = new Queue<DrawingObjectDefinition>(_symbols.Where(symbol => incoming[symbol.Id] == 0));
            var visited = 0;
            while (ready.TryDequeue(out var symbol))
            {
                visited++;
                foreach (var item in symbol.Instances)
                    if (--incoming[item.DrawingObjectId] == 0) ready.Enqueue(definitions[item.DrawingObjectId]);
            }
            if (visited != _symbols.Count) throw new InvalidDataException("Recursive imported symbol reference.");
            if (_symbols.Count > 0)
            {
                project._drawingObjects.Clear();
                project._drawingObjects.AddRange(transfer ? _symbols : _symbols.Select(CopySymbol));
            }
            project.Name = name;
            project.TrySetPlaybackSettings(fps, true, 0, frames - 1);
            _pending = null;
            _symbols.Clear();
            return project;
        }

        // Snapshot once per definition, never per placement. In particular,
        // no reader-owned scene, lookup callback or instance survives publication.
        private static DrawingObjectDefinition CopySymbol(DrawingObjectDefinition draft)
        {
            var owned = new DrawingObjectDefinition
            {
                Id = draft.Id, Name = draft.Name, Kind = draft.Kind, Detail = draft.Detail,
                AssetFolderId = draft.AssetFolderId, CreatedAt = draft.CreatedAt
            };
            owned.SetAnchor(draft.Anchor);
            owned.ReplaceAssetTagIds(draft.AssetTagIds);
            owned.RestoreSnapPointSnapshot(draft.CreateSnapPointSnapshot());
            var snapshot = draft.Scene.CreateSnapshot();
            owned.Scene.RestoreSnapshot(snapshot);
            if (draft.Instances.Count != 0)
            {
                owned.RestoreInstanceSnapshot(draft.Instances);
                owned.Timeline.RestoreSnapshot(snapshot.Timeline!);
            }
            return owned;
        }
    }
}
