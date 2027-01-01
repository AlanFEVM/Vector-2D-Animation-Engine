namespace VectorAnimationEngine;

// A rig is an ordinary symbol. Its layer keys and held child frames remain
// editable and playable even when the character library is unavailable.
internal static class CharacterRigBuilder
{
    // Priority when a profile contains several directional parts.
    private enum Role { Torso, Body, Head, Waist, Hat, Other }

    private static Role PartRole(CharacterPart part) => part.Name.Trim().ToLowerInvariant() switch
    {
        "躯体组" or "躯体" or "torso" or "body group" => Role.Torso,
        "身体" or "body" => Role.Body,
        "头部" or "头" or "head" => Role.Head,
        "腰部" or "腰" or "waist" => Role.Waist,
        "帽子" or "帽" or "hat" => Role.Hat,
        _ => Role.Other
    };

    internal static int PrimaryPart(CharacterProfile profile)
    {
        if (profile.Parts.Length == 0) throw InvalidPart();
        return Enumerable.Range(0, profile.Parts.Length)
            .Where(i => profile.Parts[i].Frames.Any(frame => frame.Angle.HasValue))
            .OrderBy(i => PartRole(profile.Parts[i]))
            .FirstOrDefault();
    }

    // The FLA reference sheet lays out heads, hats and torsos in separate
    // rows. Register them using composed artwork, including any nested parts.
    // Store these offsets with the profile so later imports need no source scene.
    internal static CharacterProfile CaptureOffsets(VectorProject project, CharacterProfile profile)
    {
        var primary = PrimaryPart(profile);
        var layers = Layers(profile, primary);
        if (layers.Length == 1) return profile;

        var symbols = profile.Definitions(project);
        var definitions = symbols.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var parts = profile.Parts.ToArray();
        var bounds = new Dictionary<(string, int), RectangleF>();
        var preview = new VectorScene();
        foreach (var index in layers)
            parts[index] = parts[index] with { Frames = parts[index].Frames.ToArray() };

        var main = parts[primary];
        foreach (var root in main.Frames)
        {
            if (root.Angle is not { } direction) continue;
            var body = Bounds(root);
            if (body.IsEmpty) continue;
            var head = PartRole(main) == Role.Head ? body : RectangleF.Empty;
            foreach (var index in layers.Reverse())
            {
                if (index == primary) continue;
                var part = parts[index];
                var slot = Array.FindIndex(part.Frames, candidate => candidate.Angle == direction);
                if (slot < 0) continue;
                var child = part.Frames[slot];
                var rect = Bounds(child);
                if (rect.IsEmpty) continue;
                // A small overlap hides the neck seam and seats the brim on the forehead.
                var role = PartRole(part);
                var reference = role == Role.Hat ? head : body;
                if (reference.IsEmpty) continue;
                var top = role switch
                {
                    Role.Head => body.Top - rect.Height * 0.88f,
                    Role.Hat => head.Top - rect.Height * 0.4f,
                    Role.Waist => body.Bottom - rect.Height * 0.85f,
                    _ => rect.Top
                };
                var offset = child.Offset ?? new PointF(reference.Left + (reference.Width - rect.Width) / 2 - rect.Left, top - rect.Top);
                part.Frames[slot] = child with { Offset = offset };
                if (role == Role.Head)
                {
                    rect.Offset(offset);
                    head = rect;
                }
            }
        }
        return profile with { Parts = parts };

        RectangleF Bounds(CharacterFrame frame)
        {
            var key = (frame.SymbolId, frame.Frame);
            if (bounds.TryGetValue(key, out var result)) return result;
            if (!definitions.TryGetValue(frame.SymbolId, out var symbol)) throw InvalidPart();
            SceneCompositionBuilder.BuildDrawingObjectPreview(preview, symbol, symbols,
                PointF.Empty, frame.Frame, opacity: 1, parentFps: project.PlaybackFps);
            for (var i = 0; i < preview.ObjectCount; i++)
            {
                if (!preview.IsObjectActive(i, frame.Frame)) continue;
                var rect = preview.GetObjectWorldBounds(i);
                result = result.IsEmpty ? rect : RectangleF.Union(result, rect);
            }
            return bounds[key] = result;
        }
    }

    // Native layers are front to back. Never double the body and waist already
    // nested inside a torso, or infer hand/boot directions from ordinal numbers.
    private static int[] Layers(CharacterProfile profile, int primary)
    {
        var main = profile.Parts[primary];
        var role = PartRole(main);
        if (role is not (Role.Torso or Role.Body or Role.Head)) return [primary];
        var directions = main.Frames.Select(frame => frame.Angle).OfType<int>().ToHashSet();
        var head = role == Role.Head ? primary : Find(Role.Head);
        var hat = head < 0 ? -1 : Find(Role.Hat);
        var waist = role == Role.Body ? Find(Role.Waist) : -1;
        return new[] { hat, head, waist, primary }.Where(i => i >= 0).Distinct().ToArray();

        int Find(Role target) => Array.FindIndex(profile.Parts, part =>
            PartRole(part) == target && part.Frames.Any(frame => frame.Angle is int angle && directions.Contains(angle)));
    }

    internal static DrawingObjectDefinition Build(VectorProject project, CharacterProfile profile, int partIndex)
    {
        var symbol = CreateDraft(project, profile, partIndex);
        // Publish only the validated graph. The project rechecks references at
        // insertion and emits one change without exposing a half-built symbol.
        if (!project.TryRestoreHistoryDrawingObject(symbol, project.DrawingObjects.Count)) throw InvalidPart();
        return symbol;
    }

    internal static DrawingObjectDefinition CreateDraft(VectorProject project, CharacterProfile profile, int partIndex)
    {
        if (partIndex < -1 || partIndex >= profile.Parts.Length) throw InvalidPart();
        var primary = partIndex < 0 ? PrimaryPart(profile) : partIndex;
        var main = profile.Parts[primary];
        if (main.Frames.Length == 0) throw InvalidPart();
        int[] layers = partIndex < 0 ? Layers(profile, primary) : [primary];
        if (layers.Any(i => i != primary && profile.Parts[i].Frames.All(frame => frame.Offset is null)))
            profile = CaptureOffsets(project, profile);
        var head = layers.FirstOrDefault(i => PartRole(profile.Parts[i]) == Role.Head, -1);
        var definitions = profile.Definitions(project).ToDictionary(item => item.Id, StringComparer.Ordinal);
        var symbol = new DrawingObjectDefinition { Name = profile.Name };
        symbol.Scene.CreateEmpty(layers.Length, main.Frames.Length);
        var instances = new List<DrawingObjectInstanceDefinition>();
        using var batch = symbol.Timeline.BeginBatchUpdate();
        for (var layer = 0; layer < layers.Length; layer++)
        {
            var part = profile.Parts[layers[layer]];
            symbol.Scene.LayerNames[layer] = part.Name;
            var layerId = symbol.Scene.LayerIds[layer];
            var track = symbol.Timeline.FindTrackByTargetId(layerId) ?? throw InvalidPart();
            var bySymbol = new Dictionary<string, DrawingObjectInstanceDefinition>(StringComparer.Ordinal);
            DrawingObjectInstanceDefinition? previous = null;
            for (var frame = 0; frame < main.Frames.Length; frame++)
            {
                var source = main.Frames[frame];
                var entry = source;
                if (layers[layer] != primary)
                {
                    entry = source.Angle is { } angle
                        ? Array.Find(part.Frames, candidate => candidate.Angle == angle) : null;
                    if (PartRole(part) == Role.Hat && head >= 0
                        && !profile.Parts[head].Frames.Any(candidate => candidate.Angle == source.Angle))
                        entry = null;
                }
                if (previous is not null && previous.DrawingObjectId != entry?.SymbolId)
                    previous.SetStateAtFrame(frame, previous.EvaluateState(frame) with { Visible = false });
                if (entry is null)
                {
                    symbol.Timeline.InsertBlankKeyframe(track.Id, frame);
                    previous = null;
                    continue;
                }
                if (!definitions.TryGetValue(entry.SymbolId, out var child) || child.IsOpenCanvas
                    || (uint)entry.Frame >= child.FrameCount) throw InvalidPart();
                if (!bySymbol.TryGetValue(child.Id, out var instance))
                {
                    instance = new DrawingObjectInstanceDefinition
                    {
                        DrawingObjectId = child.Id, SceneLayerId = layerId, Name = child.Name,
                        PlaybackMode = DrawingObjectPlaybackMode.HoldFrame, Visible = false
                    };
                    bySymbol.Add(child.Id, instance);
                    instances.Add(instance);
                }
                var offset = partIndex < 0 ? entry.Offset.GetValueOrDefault() : PointF.Empty;
                if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y)) throw InvalidPart();
                instance.SetStateAtFrame(frame, instance.EvaluateState(frame) with
                {
                    Visible = true, HoldFrame = entry.Frame, X = offset.X, Y = offset.Y
                });
                symbol.Timeline.InsertKeyframe(track.Id, frame);
                previous = instance;
            }
        }
        symbol.RestoreInstanceSnapshot(instances);
        return symbol;
    }

    private static InvalidDataException InvalidPart() => new(UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
        ? "角色部件或对应帧不可用，请检查所选元件。" : "A character part or frame is unavailable. Check the selected symbols.");
}
