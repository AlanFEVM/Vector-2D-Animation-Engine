namespace VectorAnimationEngine;

internal sealed record BlockGridMaterial(string Name, string? AssetId, bool Occludes)
{
    // Name selects the 2D texture. Different block states may share that texture.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BlockId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BlockProperties { get; init; }
    public int LightEmission { get; init; }
    public int LightFilter { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? BiomeTintArgb { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool BiomeTintGrassSide { get; init; }

    internal static bool IsValidBlockId(string id) => id.Length is > 0 and <= 160
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ':' or '.');

    internal const int MaxProperties = 32;
    internal const int MaxPropertyText = 2048;

    internal static bool IsPropertyToken(ReadOnlySpan<char> token)
    {
        if (token.Length is < 1 or > 160) return false;
        foreach (var c in token)
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or ':' or '.' or '+')) return false;
        return true;
    }

    internal bool HasValidBlockState()
    {
        if (BlockId is null) return BlockProperties is null;
        if (!IsValidBlockId(BlockId)) return false;
        if (BlockProperties is null) return true;
        if (BlockProperties.Length is < 1 or > MaxPropertyText) return false;
        var properties = BlockProperties.AsSpan();
        Span<Range> parts = stackalloc Range[MaxProperties + 1];
        var count = properties.Split(parts, ',');
        if (count > MaxProperties) return false;
        ReadOnlySpan<char> previous = default;
        foreach (var part in parts[..count])
        {
            var pair = properties[part];
            var separator = pair.IndexOf('=');
            if (separator <= 0 || !IsPropertyToken(pair[..separator]) || !IsPropertyToken(pair[(separator + 1)..])
                || pair[..separator].SequenceCompareTo(previous) <= 0) return false;
            previous = pair[..separator];
        }
        return true;
    }

    internal static bool IsTreeTrunk(string name) => name.StartsWith("minecraft:", StringComparison.Ordinal)
        && (name.EndsWith("_log", StringComparison.Ordinal) || name.EndsWith("_wood", StringComparison.Ordinal)
            || name.EndsWith("_stem", StringComparison.Ordinal) || name.EndsWith("_hyphae", StringComparison.Ordinal)
            || name is "minecraft:bamboo_block" or "minecraft:stripped_bamboo_block");
    internal static bool IsFoliage(string name) => name.StartsWith("minecraft:", StringComparison.Ordinal)
        && name.EndsWith("_leaves", StringComparison.Ordinal);
    internal static bool IsFlatGroundCover(string name) => name is
        "minecraft:pink_petals" or "pink_petals" or "minecraft:leaf_litter" or "leaf_litter"
        or "minecraft:wildflowers" or "wildflowers";
    internal static byte LeafTextureVariant(string name, bool occludes, SceneBlockGrid.Cell cell)
    {
        if (occludes || !IsFoliage(name)) return 0;
        var (x, y, depth) = cell;
        // Two offsets per projected cell retain gaps in dense foliage. Vary their positions
        // and separation across the grid so adjacent cells do not share the same cutout shape.
        var seed = unchecked((uint)x * 0x9E3779B9u ^ (uint)y * 0x85EBCA6Bu);
        seed = unchecked((seed ^ (seed >> 16)) * 0x7FEB352Du);
        seed ^= seed >> 15;
        var offset = seed >> 28;
        var differenceX = 1 + seed % 3;
        var differenceY = 1 + (seed >> 8) % 3;
        if ((depth & 1) != 0) offset ^= differenceX | (differenceY << 2);
        return (byte)(BitmapObjectData.FirstLeafTextureOffset + offset);
    }
    public override string ToString() => Name;
}

internal sealed record SceneBlockCel(long[] Positions, int[] Materials, Dictionary<long, bool> CutFaces);

internal sealed class SceneBlockGridSnapshot
{
    public int Columns { get; init; }
    public int Rows { get; init; }
    public int CellPixels { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SectionDepth { get; init; }
    public string SectionFront { get; init; } = "maxZ";
    public Dictionary<int, string> Layers { get; init; } = [];
    public BlockGridMaterial[] Palette { get; init; } = [];
    public string[] Shadows { get; init; } = [];
    public bool ProceduralLighting { get; init; }
    public int LightDepth { get; init; }
    public SceneBlockLightQuality LightQuality { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool NightVision { get; init; }
    public Dictionary<long, int> LightPoints { get; init; } = [];
    public long[] Positions { get; init; } = [];
    public int[] Materials { get; init; } = [];
    // Per-chunk depth slices the editor has hidden or locked. Each key is a chunk index and a
    // depth inside that chunk, so one 16-deep chunk can hide its own Z slice without touching
    // the same depth in a neighbouring chunk.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long[] HiddenDepths { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long[] LockedDepths { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long[]? CrossSection { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int[]? Horizon { get; init; }
    public int HorizonVersion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<long, bool>? CutFaceOverrides { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, PointF>? LayerOffsets { get; init; }
}

internal sealed class SceneBlockGrid
{
    internal const int CurrentHorizonVersion = 1;
    private readonly Dictionary<int, SortedList<int, int>> _columns = [];
    private int[] _materialCounts;
    internal const int MaxMaterials = 32768;
    private readonly Dictionary<long, int> _lights;
    private readonly HashSet<long> _hiddenDepths;
    private readonly HashSet<long> _lockedDepths;
    private readonly HashSet<long> _crossSection;
    private readonly Dictionary<long, bool> _cutFaceOverrides = [];
    private readonly Dictionary<string, PointF> _layerOffsets = new(StringComparer.Ordinal);
    private (VectorScene Drawing, long Geometry, long Content, int Assets)? _checkedArtwork;
    private bool _artworkMatches;
    private readonly int[]? _horizon;
    private int _horizonVersion;
    private SceneBlockLightVolume? _lighting;
    private readonly int _area;
    internal readonly record struct Cell(int X, int Y, int Depth);

    internal SceneBlockGrid(SceneBlockGridSnapshot snapshot)
    {
        if (snapshot.CellPixels is < 1 or > 512 || snapshot.Columns < 1 || snapshot.Rows < 1
            || (long)snapshot.Columns * snapshot.CellPixels > 32768 || (long)snapshot.Rows * snapshot.CellPixels > 32768
            || snapshot.SectionDepth is < 0 or > SceneBlockChunk.MaxSectionDepth
            || snapshot.SectionFront is not ("minX" or "maxX" or "minZ" or "maxZ")
            || snapshot.Layers is not { Count: > 0 and <= SceneBlockChunk.MaxSectionDepth }
            || snapshot.Layers.Any(pair => pair.Key is < 0 or > 64_000_000 || !ValidId(pair.Value))
            || !ValidLayers(snapshot)
            || snapshot.Palette is not { Length: > 0 and <= MaxMaterials }
            || snapshot.Palette.Any(item => item is null || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 256
                || !item.HasValidBlockState()
                || item.LightEmission is < 0 or > 15 || item.LightFilter is < 0 or > 7
                || (item.BiomeTintArgb is { } tint ? (uint)tint >> 24 != 0xff : item.BiomeTintGrassSide)
                || item.AssetId is not null && !ValidId(item.AssetId))
            || snapshot.Shadows is not { Length: 0 or 3 } || snapshot.Shadows.Any(id => !ValidId(id))
            || snapshot.ProceduralLighting && snapshot.Shadows.Length != 0
            || snapshot.LightDepth < 0 || (snapshot.LightDepth > 0 && (!snapshot.ProceduralLighting
                || !SceneBlockLightVolume.CanFit(snapshot.Columns, snapshot.Rows, snapshot.LightDepth)
                || snapshot.Layers.Keys.Any(depth => depth >= snapshot.LightDepth)))
            || snapshot.LightPoints is not { Count: <= 16_384 }
            || snapshot.LightQuality is not (SceneBlockLightQuality.Low or SceneBlockLightQuality.Medium
                or SceneBlockLightQuality.High or SceneBlockLightQuality.HighDetailed)
            || (snapshot.LightDepth == 0 && (snapshot.NightVision || snapshot.LightPoints.Count != 0))
            || snapshot.Positions is not { Length: <= 1_000_000 } || snapshot.Materials is null
            || snapshot.Positions.Length != snapshot.Materials.Length
            || snapshot.CrossSection is { Length: > 1_000_000 }
            || snapshot.CrossSection?.Any(key => key < 0 || key / ((long)snapshot.Columns * snapshot.Rows) != 0) == true
            || snapshot.HorizonVersion is < 0 or > CurrentHorizonVersion
            || snapshot.Horizon is { } horizon && ((horizon.Length != snapshot.Columns
                    && horizon.Length != (long)snapshot.Columns * snapshot.Rows)
                || horizon.Any(row => row < -1 || row > snapshot.Rows))
            || !ValidDepthKeys(snapshot.HiddenDepths, snapshot) || !ValidDepthKeys(snapshot.LockedDepths, snapshot))
            throw new InvalidDataException("Invalid scene block grid.");

        Columns = snapshot.Columns;
        Rows = snapshot.Rows;
        CellPixels = snapshot.CellPixels;
        SectionDepth = snapshot.SectionDepth;
        SectionFront = snapshot.SectionFront;
        Layers = new Dictionary<int, string>(snapshot.Layers);
        if (snapshot.LayerOffsets is { } offsets)
        {
            var layerIds = Layers.Values.ToHashSet(StringComparer.Ordinal);
            if (offsets.Count > layerIds.Count || offsets.Any(pair => !layerIds.Contains(pair.Key)
                || !float.IsFinite(pair.Value.X) || !float.IsFinite(pair.Value.Y)))
                throw new InvalidDataException("Invalid scene block layer offsets.");
            foreach (var (layerId, offset) in offsets)
                if (!offset.IsEmpty) _layerOffsets.Add(layerId, offset);
        }
        Palette = Array.AsReadOnly((BlockGridMaterial[])snapshot.Palette.Clone());
        _materialCounts = new int[Palette.Count];
        Shadows = Array.AsReadOnly((string[])snapshot.Shadows.Clone());
        ProceduralLighting = snapshot.ProceduralLighting;
        LightDepth = snapshot.LightDepth;
        LightQuality = snapshot.LightQuality;
        NightVision = snapshot.NightVision;
        _area = Columns * Rows;
        if (snapshot.LightPoints.Any(pair => pair.Key < 0 || pair.Key / _area >= LightDepth
            || !Layers.ContainsKey((int)(pair.Key / _area)) || pair.Value is < 1 or > 15))
            throw new InvalidDataException("Invalid scene block light point.");
        _lights = new(snapshot.LightPoints);
        _hiddenDepths = new(snapshot.HiddenDepths);
        _lockedDepths = new(snapshot.LockedDepths);
        _crossSection = snapshot.CrossSection is { } recorded ? new(recorded) : [];
        _horizon = NormalizeHorizon(snapshot);
        _horizonVersion = snapshot.HorizonVersion;
        var legacyFront = snapshot.CrossSection is null;
        for (var i = 0; i < snapshot.Positions.Length; i++)
        {
            var position = snapshot.Positions[i];
            if (position < 0 || position / _area > int.MaxValue || !Layers.ContainsKey((int)(position / _area))
                || (uint)snapshot.Materials[i] >= Palette.Count || (i > 0 && snapshot.Positions[i - 1] >= position))
                throw new InvalidDataException("Invalid scene block grid position or material.");
            if (legacyFront && position < _area) _crossSection.Add(position);
            var column = (int)(position % _area);
            Set(new(column % Columns, column / Columns, (int)(position / _area)), snapshot.Materials[i]);
        }
        if (snapshot.CutFaceOverrides is { } overrides)
        {
            if (overrides.Count > Count || overrides.Any(pair => pair.Key < 0 || pair.Key >= _area
                || SectionDepth == 0 || LightDepth == 0 || Get(Decode(pair.Key)) < 0))
                throw new InvalidDataException("Invalid scene block cut-face overrides.");
            foreach (var (key, value) in overrides) _cutFaceOverrides.Add(key, value);
        }
        EnsureTreeHorizons();

        static bool ValidId(string? value) => value is { Length: > 0 and <= 128 } && !value.Contains('\0');

        static bool ValidDepthKeys(long[]? keys, SceneBlockGridSnapshot data)
        {
            if (keys is not { Length: <= 16_384 }) return false;
            if (data.SectionDepth == 0) return keys.Length == 0;
            var limit = (long)SceneBlockChunk.CountFor(data.Columns) * SceneBlockChunk.CountFor(data.Rows)
                * SceneBlockChunk.CountFor(data.SectionDepth) * SceneBlockChunk.CellCount;
            for (var index = 0; index < keys.Length; index++)
            {
                if (keys[index] < 0 || keys[index] >= limit) return false;
                if (index > 0 && keys[index - 1] >= keys[index]) return false;
            }
            return true;
        }

        static bool ValidLayers(SceneBlockGridSnapshot data)
        {
            if (data.SectionDepth == 0) return data.Layers.Count <= 128
                && data.Layers.Values.Distinct(StringComparer.Ordinal).Count() == data.Layers.Count;
            if (data.Layers.Count != data.SectionDepth
                || (data.LightDepth != 0 && data.LightDepth != data.SectionDepth)
                || (long)SceneBlockChunk.CountFor(data.Columns) * SceneBlockChunk.CountFor(data.Rows)
                    * SceneBlockChunk.CountFor(data.SectionDepth) > SceneBlockChunk.MaxChunks) return false;
            // A 16-deep slab shares one scene layer, which keeps the outer timeline at one row
            // per slab. Grids that give every depth its own layer stay loadable, but a layer
            // never spans two slabs and a slab never mixes shared and per-depth layers.
            var slabs = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var start = 0; start < data.SectionDepth; start += SceneBlockChunk.CellCount)
            {
                var end = Math.Min(start + SceneBlockChunk.CellCount, data.SectionDepth);
                var ids = new HashSet<string>(StringComparer.Ordinal);
                var shared = true;
                for (var depth = start; depth < end; depth++)
                {
                    if (!data.Layers.TryGetValue(depth, out var id)) return false;
                    ids.Add(id);
                    shared &= string.Equals(id, data.Layers[start], StringComparison.Ordinal);
                }
                if (!shared && ids.Count != end - start) return false;
                foreach (var id in ids)
                {
                    if (slabs.TryGetValue(id, out var owner))
                    {
                        if (owner != start) return false;
                    }
                    else slabs.Add(id, start);
                }
            }
            return true;
        }
    }

    /// <summary>
    /// Current payloads store one horizon row per column. Older payloads stored one entry per cell
    /// (row * Columns + x) written at the cell's own position, so each column collapses to its
    /// topmost recorded row.
    /// </summary>
    private static int[]? NormalizeHorizon(SceneBlockGridSnapshot snapshot)
    {
        if (snapshot.Horizon is not { } saved) return null;
        if (saved.Length == snapshot.Columns) return (int[])saved.Clone();
        var horizon = new int[snapshot.Columns];
        Array.Fill(horizon, -1);
        for (var x = 0; x < snapshot.Columns; x++)
            for (var y = 0; y < snapshot.Rows; y++)
            {
                var value = saved[y * snapshot.Columns + x];
                if (value < 0 || horizon[x] >= 0 && horizon[x] <= value) continue;
                horizon[x] = value;
            }
        return horizon;
    }

    internal int Columns { get; }
    internal int Rows { get; }
    internal int CellPixels { get; }
    internal int SectionDepth { get; }
    internal string SectionFront { get; }
    internal int Count { get; private set; }
    internal float CellSize => VectorUnits.FromPixels(CellPixels);
    internal IReadOnlyDictionary<int, string> Layers { get; }
    internal IReadOnlyList<BlockGridMaterial> Palette { get; private set; }

    // Existing indices are persisted in cells and keyframes. Only extend or undo the tail.
    internal void AppendMaterial(BlockGridMaterial material)
    {
        if (Palette.Count >= MaxMaterials) throw new InvalidOperationException("Block palette is full.");
        Palette = Array.AsReadOnly(Palette.Append(material).ToArray());
        Array.Resize(ref _materialCounts, Palette.Count);
    }

    internal void UndoAppendMaterial(BlockGridMaterial material)
    {
        if (Palette[^1] != material || UsesMaterial(Palette.Count - 1))
            throw new InvalidOperationException("Block material is still in use.");
        Palette = Array.AsReadOnly(Palette.Take(Palette.Count - 1).ToArray());
        Array.Resize(ref _materialCounts, Palette.Count);
    }

    internal bool UsesMaterial(int index) => _materialCounts[index] > 0;
    internal IReadOnlyList<string> Shadows { get; }
    internal bool ProceduralLighting { get; }
    internal int LightDepth { get; }
    internal SceneBlockLightQuality LightQuality { get; }
    internal bool NightVision { get; }
    internal bool LightingProjectionCurrent { get; set; }
    internal int LightPointCount => _lights.Count;
    internal int GetLight(Cell cell) => _lights.GetValueOrDefault(Encode(cell));

    internal bool Contains(int x, int y) => (uint)x < Columns && (uint)y < Rows;
    internal long Encode(Cell cell) => (long)cell.Depth * _area + cell.Y * Columns + cell.X;
    internal Cell Decode(long key)
    {
        var position = (int)(key % _area);
        return new(position % Columns, position / Columns, (int)(key / _area));
    }
    internal PointF Center(Cell cell) => new((cell.X + .5f - Columns * .5f) * CellSize,
        (cell.Y + .5f - Rows * .5f) * CellSize);

    internal PointF LayerOffset(string layerId) => _layerOffsets.GetValueOrDefault(layerId);
    internal PointF LayerOffset(int depth) => Layers.TryGetValue(depth, out var layerId) ? LayerOffset(layerId) : PointF.Empty;
    internal bool HasLayerOffsets => _layerOffsets.Count != 0;
    internal long PlacementRevision { get; private set; }
    internal long SurfaceRevision { get; private set; }

    internal static SizeF FaceSize(float cellSize, bool flatGroundCover) =>
        new(cellSize, flatGroundCover ? VectorUnits.Quantize(cellSize * (1.52f / 16f)) : cellSize);

    internal static PointF FaceCenter(PointF cellCenter, float cellSize, float faceHeight)
    {
        if (faceHeight != cellSize)
        {
            // Keep the strip at the bottom of its cell, with a slight overlap onto the face below.
            cellCenter.Y += (cellSize - faceHeight) * .5f + cellSize * (.16f / 16f);
        }
        return cellCenter;
    }

    private bool MatchesFaceSize(SizeF size, bool flatGroundCover) => size == FaceSize(CellSize, flatGroundCover)
        // Older projects used a full cell for ground cover.
        || flatGroundCover && size == FaceSize(CellSize, false);

    internal PointF ArtworkCenter(Cell cell, float? faceHeight = null)
    {
        var center = FaceCenter(Center(cell), CellSize, faceHeight ?? CellSize);
        var offset = LayerOffset(cell.Depth);
        return new(VectorUnits.Quantize(center.X) + offset.X, VectorUnits.Quantize(center.Y) + offset.Y);
    }

    internal bool MatchesArtworkFace(VectorScene drawing, int index, Cell cell, SizeF size, bool flatGroundCover)
    {
        if (!MatchesFaceSize(size, flatGroundCover) || drawing.Angle[index] != 0
            || drawing.Width[index] != size.Width || drawing.Height[index] != size.Height) return false;
        var center = ArtworkCenter(cell, size.Height);
        return drawing.X[index] == VectorUnits.Quantize(center.X) && drawing.Y[index] == VectorUnits.Quantize(center.Y);
    }

    internal bool TrySynchronizeArtworkOffsets(VectorScene drawing, VectorProject project)
    {
        var key = (drawing, drawing.GeometryRevision, drawing.ActiveContentRevision, project.ImageAssets.Count);
        if (_checkedArtwork == key) return _artworkMatches;
        _artworkMatches = ReadArtworkOffsets(drawing, project);
        _checkedArtwork = key;
        return _artworkMatches;
    }

    private bool ReadArtworkOffsets(VectorScene drawing, VectorProject project)
    {
        var assets = project.ImageAssets.Select(asset => asset.Id).ToHashSet(StringComparer.Ordinal);
        var layers = Layers.Values.Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, id => Array.IndexOf(drawing.LayerIds, id), StringComparer.Ordinal);
        if (layers.Values.Any(index => index < 0 || drawing.GetLayerKind(index) != DrawingLayerKind.Drawing)) return false;

        var expected = new Dictionary<long, string>();
        foreach (var column in _columns.Keys)
        {
            foreach (var (cell, material) in Column(column % Columns, column / Columns, visibleOnly: true))
            {
                var key = Encode(cell);
                if (Palette[material].AssetId is { } asset && assets.Contains(asset)) expected.Add(key, asset);
                if (Shadow(cell, material) is { } shadow && assets.Contains(shadow)) expected.Add(~key, shadow);
            }
        }

        var offsets = new Dictionary<string, PointF>(StringComparer.Ordinal);
        for (var index = 0; index < drawing.ObjectCount; index++)
        {
            if (drawing.ObjectKeyframeFrame[index] != 0 || !drawing.TryGetBitmapObjectData(index, out var bitmap)
                || bitmap.BlockGridKey is not { } key) continue;
            if (!expected.Remove(key, out var asset) || bitmap.ImageAssetId != asset) return false;
            var cell = Decode(key < 0 ? ~key : key);
            var size = bitmap.PlacedSize;
            var flatGroundCover = key >= 0 && BlockGridMaterial.IsFlatGroundCover(Palette[Get(cell)].Name);
            var center = FaceCenter(Center(cell), CellSize, size.Height);
            var layerId = Layers[cell.Depth];
            if (drawing.ObjectLayer[index] != layers[layerId]
                || drawing.Angle[index] != 0 || drawing.Width[index] != size.Width || drawing.Height[index] != size.Height
                || !MatchesFaceSize(size, flatGroundCover)
                || bitmap.VisibleContours is not null || bitmap.IsBrokenApart || drawing.TryGetObjectDistortionsView(index, out _))
                return false;
            var offset = new PointF(drawing.X[index] - VectorUnits.Quantize(center.X),
                drawing.Y[index] - VectorUnits.Quantize(center.Y));
            if (offsets.TryGetValue(layerId, out var previous)
                && (Math.Abs(offset.X - previous.X) > 0.01f || Math.Abs(offset.Y - previous.Y) > 0.01f))
                return false;
            offsets.TryAdd(layerId, offset);
        }

        if (expected.Count != 0) return false;
        // Blank layers keep their last known placement so new blocks can be stamped there later.
        foreach (var (layerId, offset) in offsets)
        {
            if (offset == LayerOffset(layerId)) continue;
            if (offset.IsEmpty) _layerOffsets.Remove(layerId);
            else _layerOffsets[layerId] = offset;
            PlacementRevision++;
        }
        return true;
    }

    internal IEnumerable<(Cell Cell, int Material)> Column(int x, int y, bool visibleOnly, int? chunkDepth = null)
    {
        if (!Contains(x, y) || !_columns.TryGetValue(y * Columns + x, out var list)) yield break;
        var blocked = -1;
        foreach (var (depth, material) in list)
        {
            var slab = SectionDepth > 0 ? SceneBlockChunk.Bucket(depth) : 0;
            if (chunkDepth.HasValue && slab != chunkDepth.Value) continue;
            if (IsDepthHidden(x, y, depth)) continue;
            if (visibleOnly && blocked == slab) continue;
            yield return (new(x, y, depth), material);
            if (visibleOnly && Palette[material].Occludes)
            {
                if (SectionDepth == 0 || chunkDepth.HasValue) yield break;
                blocked = slab;
            }
        }
    }

    /// <summary>
    /// Every stored cell, including blocks that a nearer slab hides from the view and cells whose
    /// depth is hidden. Callers filter by layer and by <see cref="IsDepthHidden(Cell)"/>.
    /// </summary>
    internal IEnumerable<(Cell Cell, int Material)> Cells()
    {
        foreach (var (column, entries) in _columns)
            foreach (var (depth, material) in entries)
                yield return (new Cell(column % Columns, column / Columns, depth), material);
    }

    internal SceneBlockCel CaptureCel(string layerId)
    {
        var cells = Cells().Where(item => Layers[item.Cell.Depth] == layerId)
            .Select(item => (Key: Encode(item.Cell), item.Material)).OrderBy(item => item.Key).ToArray();
        return new(cells.Select(item => item.Key).ToArray(), cells.Select(item => item.Material).ToArray(),
            cells.Where(item => _cutFaceOverrides.ContainsKey(item.Key))
                .ToDictionary(item => item.Key, item => _cutFaceOverrides[item.Key]));
    }

    internal SceneBlockGrid GridAtFrame(AnimationTimeline timeline, int frame)
    {
        var layers = ResolveCellOverrides(timeline, frame);
        if (layers.Count == 0) return this;

        var result = new SceneBlockGrid(Capture());
        foreach (var (cell, _) in Cells())
            if (layers.ContainsKey(Layers[cell.Depth])) result.Set(cell, -1);
        foreach (var (id, cel) in layers)
        {
            if (cel is null) continue;
            result.ValidateCel(id, cel);
            for (var index = 0; index < cel.Positions.Length; index++)
            {
                var key = cel.Positions[index];
                var cell = Decode(key);
                result.Set(cell, cel.Materials[index]);
                if (cel.CutFaces.TryGetValue(key, out var cut)) result.SetCutFaceOverride(cell, cut);
            }
        }
        return result;
    }

    internal IEnumerable<(Cell Cell, int Material)> VisibleCellsAtFrame(AnimationTimeline timeline, int frame)
    {
        var layers = ResolveCellOverrides(timeline, frame);
        foreach (var (cell, material) in Cells())
            if (!layers.ContainsKey(Layers[cell.Depth]) && !IsDepthHidden(cell)) yield return (cell, material);
        foreach (var cel in layers.Values)
        {
            if (cel is null) continue;
            for (var index = 0; index < cel.Positions.Length; index++)
            {
                var cell = Decode(cel.Positions[index]);
                if (!IsDepthHidden(cell)) yield return (cell, cel.Materials[index]);
            }
        }
    }

    private Dictionary<string, SceneBlockCel?> ResolveCellOverrides(AnimationTimeline timeline, int frame)
    {
        var layers = new Dictionary<string, SceneBlockCel?>(StringComparer.Ordinal);
        foreach (var id in Layers.Values.Distinct(StringComparer.Ordinal))
        {
            var track = timeline.FindTrackByTargetId(id);
            if (track is null) continue;
            var exposure = track.EvaluateExposure(frame);
            if (track.KeyframeAt(exposure.SourceKeyframeFrame)?.BlockCel is { } cel) layers.Add(id, cel);
            else if (frame > 0 && !exposure.HasContent) layers.Add(id, null);
        }
        return layers;
    }

    internal void ValidateCel(string layerId, SceneBlockCel cel)
    {
        if (cel.Positions is null || cel.Materials is null || cel.CutFaces is null
            || cel.Positions.Length != cel.Materials.Length || cel.Positions.Length > 1_000_000
            || !Layers.Values.Contains(layerId, StringComparer.Ordinal))
            throw new InvalidDataException("Invalid block keyframe data.");
        var previous = -1L;
        for (var index = 0; index < cel.Positions.Length; index++)
        {
            var key = cel.Positions[index];
            if (key <= previous || key / _area > int.MaxValue
                || !Layers.TryGetValue(Decode(key).Depth, out var owner) || owner != layerId
                || (uint)cel.Materials[index] >= Palette.Count)
                throw new InvalidDataException("Invalid block keyframe cell.");
            previous = key;
        }
        if (cel.CutFaces.Keys.Any(key => Array.BinarySearch(cel.Positions, key) < 0
                || !SupportsSectionDrawing(Decode(key).Depth)))
            throw new InvalidDataException("Invalid block keyframe cut face.");
    }

    private int ChunkColumns => SceneBlockChunk.CountFor(Columns);
    private int ChunkRows => SceneBlockChunk.CountFor(Rows);

    /// <summary>
    /// Identifies one depth slice inside one 16-deep chunk. Hiding or locking is per chunk, so a
    /// chunk can open up its own Z slice without changing the same depth in its neighbours.
    /// </summary>
    internal long DepthKey(SceneBlockChunk chunk, int depth) =>
        (((long)chunk.Z * ChunkRows + chunk.Y) * ChunkColumns + chunk.X) * SceneBlockChunk.CellCount
        + Math.Clamp(depth % SceneBlockChunk.CellCount, 0, SceneBlockChunk.CellCount - 1);

    internal bool IsDepthHidden(SceneBlockChunk chunk, int depth) =>
        SectionDepth > 0 && _hiddenDepths.Contains(DepthKey(chunk, depth));

    internal bool IsDepthLocked(SceneBlockChunk chunk, int depth) =>
        SectionDepth > 0 && _lockedDepths.Contains(DepthKey(chunk, depth));

    internal bool SetDepthHidden(SceneBlockChunk chunk, int depth, bool hidden) =>
        SectionDepth > 0 && SetDepthKey(_hiddenDepths, DepthKey(chunk, depth), hidden) && InvalidateLighting();

    internal bool SetDepthLocked(SceneBlockChunk chunk, int depth, bool locked) =>
        SectionDepth > 0 && SetDepthKey(_lockedDepths, DepthKey(chunk, depth), locked);

    /// <summary>
    /// Hiding a depth removes its blocks from the lighting volume as well, so the slice really
    /// counts as air: light reaches the blocks behind it and neighbouring chunks re-light.
    /// </summary>
    private bool InvalidateLighting()
    {
        SurfaceRevision++;
        _lighting = null;
        return true;
    }

    private bool IsDepthHidden(int x, int y, int depth) =>
        _hiddenDepths.Count != 0 && IsDepthHidden(SceneBlockChunk.FromCell(x, y, depth), depth);

    internal bool IsDepthHidden(Cell cell) => IsDepthHidden(cell.X, cell.Y, cell.Depth);

    /// <summary>True when any depth of the chunk is hidden, i.e. the chunk has a hole to fill.</summary>
    internal bool HasHiddenDepth(SceneBlockChunk chunk)
    {
        if (_hiddenDepths.Count == 0) return false;
        for (var depth = 0; depth < SceneBlockChunk.CellCount; depth++)
            if (IsDepthHidden(chunk, depth)) return true;
        return false;
    }

    /// <summary>A hidden cell still holds its block, but it must not block or filter light.</summary>
    internal bool IsLightOpaque(Cell cell) => !IsDepthHidden(cell) && IsOpaque(cell);

    private static bool SetDepthKey(HashSet<long> keys, long key, bool present) =>
        present ? keys.Add(key) : keys.Remove(key);

    internal int Get(Cell cell) => Contains(cell.X, cell.Y)
        && _columns.TryGetValue(cell.Y * Columns + cell.X, out var list)
        && list.TryGetValue(cell.Depth, out var material) ? material : -1;

    internal bool IsOpaque(Cell cell) => Get(cell) is var index && index >= 0 && Palette[index].Occludes;

    internal bool SupportsSectionDrawing(int depth) => depth == 0 && SectionDepth > 0 && LightDepth > 0;

    internal bool? CutFaceOverride(Cell cell) => SupportsSectionDrawing(cell.Depth)
        && _cutFaceOverrides.TryGetValue(Encode(cell), out var cutFace) ? cutFace : null;

    internal bool IsCrossSectionCell(Cell cell) => CutFaceOverride(cell) ?? IsCrossSectionCell(cell, _horizon);

    internal void SetCutFaceOverride(Cell cell, bool? cutFace)
    {
        if (!SupportsSectionDrawing(cell.Depth)) return;
        if (cutFace is { } value && Get(cell) >= 0) _cutFaceOverrides[Encode(cell)] = value;
        else _cutFaceOverrides.Remove(Encode(cell));
    }

    internal static bool IsCrossSectionCell(Cell cell, int[]? horizon) => cell.Depth == 0
        && (horizon is null || horizon[cell.X] >= 0 && cell.Y >= horizon[cell.X]);

    internal void EnsureTreeHorizons()
    {
        if (_horizonVersion == CurrentHorizonVersion) return;
        if (_horizon is not null)
            for (var column = 0; column < Columns; column++)
            {
                var row = _horizon[column];
                var material = Get(new(column, row, 0));
                if (row < 0 || material < 0 || !BlockGridMaterial.IsTreeTrunk(Palette[material].Name)) continue;
                var terrain = -1;
                for (var candidate = row + 1; candidate < Rows; candidate++)
                {
                    var index = Get(new(column, candidate, 0));
                    if (index < 0 || !Palette[index].Occludes || BlockGridMaterial.IsTreeTrunk(Palette[index].Name)) continue;
                    terrain = candidate;
                    break;
                }
                _horizon[column] = terrain;
            }
        _horizonVersion = CurrentHorizonVersion;
        _lighting = null;
        LightingProjectionCurrent = false;
    }

    /// <summary>First row of the terrain body in a column, or -1 when the column has no terrain.</summary>
    internal int Horizon(int x, int y) => _horizon is null || !Contains(x, y) ? -1 : _horizon[x];

    internal bool HasHorizon => _horizon is not null;

    /// <summary>Copy of the per-column horizon rows, used by the panel to show the range.</summary>
    internal int[]? HorizonRows() => _horizon is null ? null : (int[])_horizon.Clone();

    internal SceneBlockLightVolume Lighting(bool rebuild = false)
    {
        if (!rebuild && _lighting is not null) return _lighting;
        var volume = new SceneBlockLightVolume(Columns, Rows, LightDepth, LightQuality, NightVision, _horizon);
        foreach (var (column, entries) in _columns)
            foreach (var (depth, material) in entries)
            {
                var cell = new Cell(column % Columns, column / Columns, depth);
                if (IsDepthHidden(cell)) continue;
                var info = Palette[material];
                volume.Set(cell, info.Occludes, info.LightFilter, info.LightEmission, GetLight(cell),
                    BlockGridMaterial.IsFoliage(info.Name));
            }
        foreach (var (position, level) in _lights)
        {
            var column = (int)(position % _area);
            var cell = new Cell(column % Columns, column / Columns, (int)(position / _area));
            if (Get(cell) < 0) volume.Set(cell, false, 0, 0, level);
        }
        volume.Build();
        return _lighting = volume;
    }

    internal void SetLight(Cell cell, int level)
    {
        if (level == 0) _lights.Remove(Encode(cell));
        else _lights[Encode(cell)] = level;
        RefreshLight(cell);
    }

    private void RefreshLight(Cell cell)
    {
        if (_lighting is null) return;
        var index = IsDepthHidden(cell) ? -1 : Get(cell);
        var material = index >= 0 ? Palette[index] : null;
        _lighting.Relight(cell, material?.Occludes ?? false, material?.LightFilter ?? 0,
            material?.LightEmission ?? 0, GetLight(cell), material is not null && BlockGridMaterial.IsFoliage(material.Name));
    }

    internal void Set(Cell cell, int material)
    {
        var key = cell.Y * Columns + cell.X;
        if (!_columns.TryGetValue(key, out var list))
        {
            if (material < 0) return;
            _columns.Add(key, list = []);
        }
        if (list.TryGetValue(cell.Depth, out var previous)) _materialCounts[previous]--;
        else if (material >= 0) Count++;
        if (material < 0)
        {
            if (list.Remove(cell.Depth)) Count--;
            SetCutFaceOverride(cell, null);
            if (list.Count == 0) _columns.Remove(key);
        }
        else
        {
            _materialCounts[material]++;
            list[cell.Depth] = material;
        }
        SurfaceRevision++;
        RefreshLight(cell);
    }

    // Legacy saved grids still use their already-imported contact shadow assets.
    internal string? Shadow(Cell cell, int material)
    {
        if (Shadows.Count == 0 || !Palette[material].Occludes || cell.Depth == 0) return null;
        var covered = 0;
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                var other = Get(new(cell.X + dx, cell.Y + dy, cell.Depth - 1));
                if (other >= 0 && !IsDepthHidden(new(cell.X + dx, cell.Y + dy, cell.Depth - 1))
                    && Palette[other].Occludes) covered++;
            }
        return covered == 0 ? null : Shadows[Math.Min(2, (covered - 1) / 2)];
    }

    internal SceneBlockGridSnapshot Capture()
    {
        var positions = new long[Count];
        var materials = new int[Count];
        var index = 0;
        foreach (var (column, entries) in _columns)
            foreach (var (depth, material) in entries)
            {
                positions[index] = (long)depth * _area + column;
                materials[index++] = material;
            }
        Array.Sort(positions, materials);
        return new()
        {
            Columns = Columns, Rows = Rows, CellPixels = CellPixels, SectionDepth = SectionDepth, SectionFront = SectionFront,
            Layers = new(Layers),
            Palette = Palette.ToArray(), Shadows = Shadows.ToArray(), ProceduralLighting = ProceduralLighting,
            LightDepth = LightDepth, LightQuality = LightQuality, NightVision = NightVision, LightPoints = new(_lights),
            Positions = positions, Materials = materials,
            HiddenDepths = _hiddenDepths.Order().ToArray(), LockedDepths = _lockedDepths.Order().ToArray(),
            CrossSection = _crossSection.Order().ToArray(),
            CutFaceOverrides = _cutFaceOverrides.Count == 0 ? null : new(_cutFaceOverrides),
            LayerOffsets = _layerOffsets.Count == 0 ? null : new(_layerOffsets),
            Horizon = _horizon is null ? null : (int[])_horizon.Clone(), HorizonVersion = _horizonVersion
        };
    }
}
