namespace VectorAnimationEngine;

internal sealed record CharacterLayer(string Id, string Name, int Frame, InstanceFrameState State,
    RectangleF? Bounds = null, int Order = 0, SpatialOpticalMaterial? Material = null)
{
    internal PointF Shift { get; init; }
    internal float Center => Bounds is { } b ? b.Left + b.Width / 2 : 0;
}

internal sealed record CharacterStack(DrawingObjectDefinition Symbol, CharacterLayer[] Layers);

// One review row represents one output frame. The rows and their layer arrays
// are independent of any previous intake, so Cancel can simply discard them.
internal sealed class CharacterIntake
{
    internal sealed class Pose(string name, CharacterAssetKind kind, string part, CharacterFrame source, CharacterLayer[] layers)
    {
        internal string Name = name;
        internal CharacterAssetKind Kind = kind;
        internal string Part = part;
        internal int? Angle = source.Angle;
        internal string? CustomLabel;
        internal string Label => CustomLabel?.Trim() ?? (Angle == Source.Angle
            ? Source.Label : Angle is int degrees ? $"{degrees}°" : Layers[^1].Name);
        internal CharacterLayer[] Layers = layers;
        internal readonly CharacterFrame Source = source with { Stack = null };

        internal CharacterFrame Compose()
        {
            var frame = Source with { Label = Label, Angle = Angle };
            if (Layers is [ { Bounds: null } single ] && single.Shift == PointF.Empty)
                return frame with { SymbolId = single.Id, Frame = single.Frame };
            if (Layers.Length > ushort.MaxValue) throw TooMany();

            // Strip the sheet position once, retaining the relative placement,
            // transform, tint, filters and held child frame of every layer.
            var anchor = Layers.Where(l => l.Bounds.HasValue)
                .MaxBy(l => l.Bounds!.Value.Width * l.Bounds.Value.Height);
            var origin = anchor?.Bounds is { } b ? new PointF(anchor.Center, b.Top + b.Height / 2) : PointF.Empty;
            var symbol = new DrawingObjectDefinition { Name = Layers[^1].Name };
            symbol.Scene.CreateEmpty(Layers.Length, 1);
            using var batch = symbol.Timeline.BeginBatchUpdate();
            var children = new DrawingObjectInstanceDefinition[Layers.Length];
            for (var i = 0; i < Layers.Length; i++)
            {
                var layer = Layers[i];
                var id = symbol.Scene.LayerIds[i];
                symbol.Scene.LayerNames[i] = layer.Name;
                var child = new DrawingObjectInstanceDefinition
                {
                    Name = layer.Name, DrawingObjectId = layer.Id, SceneLayerId = id,
                    OpticalMaterialOverride = layer.Material
                };
                var state = layer.State with
                {
                    X = layer.State.X + layer.Shift.X - (layer.Bounds.HasValue ? origin.X : 0),
                    Y = layer.State.Y + layer.Shift.Y - (layer.Bounds.HasValue ? origin.Y : 0),
                    PlaybackMode = DrawingObjectPlaybackMode.HoldFrame, HoldFrame = layer.Frame
                };
                if (!child.SetStateAtFrame(0, state))
                    throw new InvalidDataException(PluginUi.Text("Invalid layer transform.", "图层变换无效。"));
                children[i] = child;
                symbol.Timeline.InsertKeyframe(symbol.Timeline.FindTrackByTargetId(id)!.Id, 0);
            }
            symbol.RestoreInstanceSnapshot(children);
            return frame with { SymbolId = symbol.Id, Frame = 0, Stack = new(symbol, Layers.ToArray()) };
        }
    }

    internal readonly List<Pose> Rows = [];
    private readonly VectorProject _project;
    private readonly Dictionary<string, DrawingObjectDefinition> _symbols;
    private static readonly InstanceFrameState Identity = new DrawingObjectInstanceDefinition().EvaluateState(0);

    internal CharacterIntake(VectorProject project, CharacterProfile[] existing)
    {
        _project = project;
        _symbols = project.DrawingObjects.ToDictionary(s => s.Id, StringComparer.Ordinal);
        AddProfiles(existing, preserveNames: true);
    }

    private void AddProfiles(CharacterProfile[] profiles, bool preserveNames = false)
    {
        foreach (var profile in profiles)
        foreach (var part in profile.Parts)
        foreach (var frame in part.Frames)
        {
            var layers = frame.Stack?.Layers.ToArray() ??
                [new CharacterLayer(frame.SymbolId, _symbols[frame.SymbolId].Name, frame.Frame, Identity)];
            Rows.Add(new(profile.Name, profile.Category, part.Name, frame, layers)
            {
                CustomLabel = preserveNames && frame.Label != $"{frame.Angle}°" ? frame.Label : null
            });
        }
    }

    internal void AddSymbols(string[] ids, CharacterAssetKind? category)
    {
        var profiles = CharacterCatalog.Recognize(_project, ids, review: true);
        AddProfiles(category is { } kind ? profiles.Select(p => p with { Category = kind }).ToArray() : profiles);
        CheckSize();
    }

    internal void AddStage(CharacterLayer[] selection, CharacterAssetKind? category)
    {
        if (selection.Length == 0) return;
        if (selection.Length > CharacterCatalog.MaxFrames) throw TooMany();
        // Sort by visible geometry, not symbol registration points or the order
        // in which items were clicked. Only suggest a stack for strong overlap.
        var groups = new List<List<CharacterLayer>>();
        foreach (var layer in selection.OrderBy(l => l.Center))
        {
            if (groups.Count == 0 || !Overlaps(groups[^1], layer)) groups.Add([]);
            groups[^1].Add(layer);
        }
        var folders = _project.AssetFolders.ToDictionary(f => f.Id);
        var batch = new List<Pose>();
        foreach (var group in groups)
        {
            var layers = group.OrderBy(l => l.Order).ToArray();
            var main = layers.MaxBy(l => l.Bounds!.Value.Width * l.Bounds.Value.Height)!;
            var symbol = _symbols[main.Id];
            var folder = folders.GetValueOrDefault(symbol.AssetFolderId);
            var parent = folder == null ? null : folders.GetValueOrDefault(folder.ParentFolderId);
            var (name, part, suffix, angle) = CharacterCatalog.Identify(main.Name, folder?.Name, parent?.Name);
            var kind = CharacterCatalog.IdentifyCategory(main.Name, folder?.Name, parent?.Name, ref name, ref part);
            batch.Add(new(name, category ?? kind, part, new(main.Id, main.Frame, suffix, angle), layers));
        }
        // Unnamed sheet poses often have unrelated Flash-generated names.
        // Keep a single strip unless the artwork gives explicit directions.
        foreach (var sequence in batch.GroupBy(p => (p.Kind, p.Name, p.Part)))
        {
            var rows = sequence.ToArray();
            if (sequence.Key.Kind != CharacterAssetKind.Character || rows.Length is < 2 or > 9 ||
                rows.Any(p => p.Angle != null) || sequence.Key.Part.ToLowerInvariant() is
                    "hands" or "hand" or "手" or "手部" or "手势" or "foot" or "feet" or "脚" or "脚部"
                    or "boot" or "boots" or "鞋" or "鞋靴") continue;
            Arrange(rows, fullCircle: rows.Length is 4 or 8);
        }
        Rows.AddRange(batch);
        CheckSize();

        static bool Overlaps(List<CharacterLayer> group, CharacterLayer layer)
        {
            var a = group[0].Bounds!.Value;
            var b = layer.Bounds!.Value;
            var intersection = RectangleF.Intersect(a, b);
            var area = Math.Min(a.Width * a.Height, b.Width * b.Height);
            return area > 0 && intersection.Width * intersection.Height >= area * .55f;
        }
    }

    internal static void Arrange(IReadOnlyList<Pose> poses, bool fullCircle)
    {
        for (var i = 0; i < poses.Count; i++)
        {
            var angle = poses.Count == 1 ? 0 : fullCircle
                ? (int)Math.Round(360d * i / poses.Count) : (int)Math.Round(180d * i / (poses.Count - 1)) - 90;
            poses[i].Angle = angle > 180 ? angle - 360 : angle;
        }
    }

    internal static void ArrangeRange(IReadOnlyList<Pose> poses, int start, int end)
    {
        var span = end - start;
        // A whole turn ends at the starting direction. Avoid a duplicate last pose.
        var steps = Math.Abs(span) == 360 ? poses.Count : poses.Count - 1;
        if (Math.Abs(span) > 360 || steps > Math.Abs(span))
            throw new InvalidDataException(PluginUi.Text(
                "Use a range of at most 360° with at least one degree per step.",
                "起止角度相差不能超过 360°，相邻两帧至少需要 1°。"));
        for (var i = 0; i < poses.Count; i++)
        {
            var angle = start + (int)Math.Round((double)span * i / Math.Max(1, steps));
            poses[i].Angle = angle > 180 ? angle - 360 : angle < -180 ? angle + 360 : angle;
        }
    }

    internal void Stack(int[] indices)
    {
        var first = Rows[indices[0]];
        var layers = indices.SelectMany(i => Rows[i].Layers).ToArray();
        if (layers.Length > ushort.MaxValue) throw TooMany();
        if (layers.All(l => l.Bounds.HasValue)) layers = layers.OrderBy(l => l.Order).ToArray();
        first.Layers = layers;
        for (var i = indices.Length - 1; i > 0; i--) Rows.RemoveAt(indices[i]);
    }

    internal void Split(int index)
    {
        var row = Rows[index];
        Rows.RemoveAt(index);
        Rows.InsertRange(index, row.Layers.Select(layer => new Pose(row.Name, row.Kind, row.Part,
            new(layer.Id, layer.Frame, layer.Name, null), [layer])));
    }

    private void CheckSize()
    {
        if (Rows.Sum(row => (long)row.Layers.Length) > CharacterCatalog.MaxFrames) throw TooMany();
    }

    private static InvalidDataException TooMany() => new(PluginUi.Text(
        "Too many frames or layers. Import smaller batches.", "帧或图层过多，请分批导入。"));

    internal CharacterProfile[] Confirm(string? characterName = null, CharacterProfile? appendTo = null)
    {
        CheckSize();
        static bool Valid(string value) => value.Length is > 0 and <= DrawingObjectSymbolPackage.MaxSymbolNameLength
            && !value.Any(char.IsControl);
        if (appendTo != null)
        {
            characterName = appendTo.Name;
            var existing = appendTo.Parts.SelectMany(p => p.Frames).Sum(f => (long)(f.Stack?.Layers.Length ?? 1));
            if (existing + Rows.Sum(row => (long)row.Layers.Length) > CharacterCatalog.MaxFrames) throw TooMany();
        }
        var result = new List<CharacterProfile>();
        foreach (var category in Rows.GroupBy(p => characterName == null ? p.Kind : CharacterAssetKind.Character))
        foreach (var group in category.GroupBy(p => (characterName ?? p.Name).Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var parts = appendTo?.Parts.ToList() ?? new List<CharacterPart>();
            var existingParts = parts.Select((p, index) => (p.Name, index))
                .ToDictionary(item => item.Name, item => item.index, StringComparer.OrdinalIgnoreCase);
            foreach (var part in group.GroupBy(p => p.Part.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                if (!Valid(group.Key) || !Valid(part.Key))
                    throw new InvalidDataException(PluginUi.Text("Enter a name and a part for every pose.", "请为每个姿势填写素材名和部件名。"));
                if (part.Any(row => !Valid(row.Label)))
                    throw new InvalidDataException(PluginUi.Text("Enter a valid name for every frame.", "请为每一帧填写有效的帧名。"));
                var frames = part.Select(row => row.Compose()).ToArray();
                if (!existingParts.TryGetValue(part.Key, out var index)) parts.Add(new(part.Key, frames));
                else parts[index] = parts[index] with { Frames = [.. parts[index].Frames, .. frames] };
            }
            if (parts.Count > DrawingObjectSymbolPackage.MaxSymbolCount) throw TooMany();
            var profile = new CharacterProfile(appendTo?.Id ?? Guid.NewGuid().ToString("N"), group.Key, parts.ToArray()) { Category = category.Key };
            result.Add(CharacterRigBuilder.CaptureOffsets(_project, profile));
        }
        return result.ToArray();
    }
}
