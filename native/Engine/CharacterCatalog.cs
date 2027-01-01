using System.Globalization;

namespace VectorAnimationEngine;

internal sealed record CharacterFrame(string SymbolId, int Frame, string Label, int? Angle)
{
    public PointF? Offset { get; init; }
    // A pending stack is packaged as a regular nested symbol. Its source
    // placements only live in the review dialog and never enter the JSON.
    internal CharacterStack? Stack { get; init; }
}

internal sealed record CharacterPart(string Name, CharacterFrame[] Frames);
internal enum CharacterAssetKind { Character, Weapon, Misc }

internal sealed record CharacterProfile(string Id, string Name, CharacterPart[] Parts)
{
    // Older packs have no category and remain in the character collection.
    public CharacterAssetKind Category { get; init; }

    internal IReadOnlyList<DrawingObjectDefinition> Definitions(VectorProject project)
    {
        var stacks = Parts.SelectMany(p => p.Frames).Select(f => f.Stack?.Symbol)
            .OfType<DrawingObjectDefinition>().DistinctBy(s => s.Id).ToArray();
        return stacks.Length == 0 ? project.DrawingObjects : [.. project.DrawingObjects, .. stacks];
    }
}

internal static class CharacterCatalog
{
    internal const int MaxFrames = 100_000;
    private static readonly char[] Separators = ['_', '-', ' ', '.', '·'];

    internal static CharacterProfile[] Recognize(VectorProject project, IReadOnlyList<string> symbolIds, bool review = false)
    {
        var symbols = project.DrawingObjects.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var folders = project.AssetFolders.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var groups = new Dictionary<CharacterAssetKind, Dictionary<string, Dictionary<string, List<CharacterFrame>>>>();
        var total = 0;
        foreach (var id in symbolIds.Distinct(StringComparer.Ordinal))
        {
            if (!symbols.TryGetValue(id, out var symbol))
                throw new InvalidDataException(Chinese ? "选中的元件已不可用，请重新选择。" : "A selected symbol is no longer available. Select it again.");
            if (symbol.IsOpenCanvas) continue;
            var count = symbol.FrameCount;
            if (count < 1 || count > MaxFrames - total)
                throw new InvalidDataException(Chinese ? "选择的帧过多，请分批添加角色。" : "Too many frames. Add the characters in smaller batches.");
            total += count;
            folders.TryGetValue(symbol.AssetFolderId, out var folder);
            ProjectAssetFolder? parent = null;
            if (folder != null) folders.TryGetValue(folder.ParentFolderId, out parent);
            var (character, part, suffix, angle) = Identify(symbol.Name, folder?.Name, parent?.Name);
            var category = IdentifyCategory(symbol.Name, folder?.Name, parent?.Name, ref character, ref part);
            if (count > 1)
            {
                // A multi-frame symbol has its own sequence. A direction in its name
                // describes the whole sequence and must not become an angle on every frame.
                part = symbol.Name;
                if (part.Length > character.Length + 1 && part.StartsWith(character + "_", StringComparison.OrdinalIgnoreCase))
                    part = part[(character.Length + 1)..];
            }
            if (!groups.TryGetValue(category, out var collection))
                groups.Add(category, collection = new(StringComparer.OrdinalIgnoreCase));
            if (!collection.TryGetValue(character, out var parts))
                collection.Add(character, parts = new(StringComparer.OrdinalIgnoreCase));
            if (!parts.TryGetValue(part, out var frames)) parts.Add(part, frames = []);
            for (var index = 0; index < count; index++)
            {
                frames.Add(count == 1
                    ? new CharacterFrame(id, 0, suffix, angle)
                    : new CharacterFrame(id, index, (index + 1).ToString("D2", CultureInfo.InvariantCulture), null));
            }
        }

        return groups.SelectMany(collection => collection.Value.Select(group =>
        {
            var parts = group.Value.Select(part => new CharacterPart(part.Key, Sort(part.Value, review))).ToArray();
            var profile = new CharacterProfile(Guid.NewGuid().ToString("N"), group.Key, parts) { Category = collection.Key };
            return review ? profile : CharacterRigBuilder.CaptureOffsets(project, profile);
        })).ToArray();
    }

    internal static CharacterAssetKind IdentifyCategory(string name, string? folder, string? parent,
        ref string character, ref string part)
    {
        static bool Weapons(string? value) => value?.Trim().ToLowerInvariant() is
            "武器" or "枪械" or "枪支" or "刀具" or "weapon" or "weapons" or "guns";
        static bool Props(string? value) => value?.Trim().ToLowerInvariant() is
            "杂物" or "杂项" or "道具" or "共用" or "物品" or "props" or "misc" or "items" or "shared";
        static bool WeaponName(string? value) => value is not null &&
            (value.Contains('枪') || value.Contains("左轮", StringComparison.Ordinal) || value.EndsWith('刀') ||
             value.EndsWith('剑') || value.ToLowerInvariant() is "revolver" or "shotgun" or "rifle" or "pistol" or "sword" or "knife");

        var nested = Weapons(parent) || Props(parent);
        var loose = Weapons(folder) || Props(folder);
        var words = name.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var stem = words.FirstOrDefault() ?? name;
        if (!loose && !nested && !Weapons(stem) && !Props(stem) && !WeaponName(character)
            && !(folder == null && WeaponName(stem))) return CharacterAssetKind.Character;

        // A container such as Props/Revolver owns one card per subfolder.
        // Direct children such as Props/Cigarette get their own card too.
        if (nested && !loose && folder != null) character = folder;
        else if (loose || folder == null)
            character = (Weapons(stem) || Props(stem)) && words.Length > 1 ? words[1] : stem;
        var weapon = Weapons(parent) || Weapons(folder) || Weapons(stem) || WeaponName(character) || WeaponName(stem);
        if (nested || loose) part = character;
        return weapon ? CharacterAssetKind.Weapon : CharacterAssetKind.Misc;
    }

    private static bool Chinese => UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese;

    private static CharacterFrame[] Sort(List<CharacterFrame> frames, bool leftToRight)
    {
        if (frames.All(f => f.Angle.HasValue))
            return frames.OrderBy(f => leftToRight ? f.Angle!.Value : (f.Angle!.Value + 360) % 360).ToArray();
        if (frames.All(f => int.TryParse(f.Label, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
            return frames.OrderBy(f => int.Parse(f.Label, CultureInfo.InvariantCulture)).ToArray();
        return frames.ToArray();
    }

    // Flash imports the leaf name and the folder chain separately. Prefer the
    // two innermost folders (character/part) over guessing from localized names.
    internal static (string Character, string Part, string Suffix, int? Angle) Identify(
        string name, string? folder, string? parent)
    {
        var path = name.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (path.Length > 2) parent ??= path[^3];
        if (path.Length > 1) folder ??= path[^2];
        var leaf = path.LastOrDefault() ?? name;
        var words = leaf.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var suffix = words.LastOrDefault() ?? leaf;
        var angle = Direction(suffix);
        if (angle.HasValue && (suffix.EndsWith('°') || suffix.EndsWith('度')) &&
            leaf.EndsWith("-" + suffix, StringComparison.Ordinal) && char.IsDigit(suffix[0]))
        {
            suffix = "-" + suffix;
            angle = -angle;
        }
        var numbered = int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out _);
        var stem = words.Length - (numbered || angle.HasValue ? 1 : 0);
        if (numbered && stem > 0 && Direction(words[stem - 1] + suffix) is { } splitAngle)
        {
            suffix = words[--stem] + suffix;
            angle = splitAngle;
        }
        if (!numbered && !angle.HasValue) suffix = leaf;

        var character = parent ?? folder ?? (stem >= 2 ? words[0] : Chinese ? "新角色" : "New character");
        var part = parent != null ? folder : stem >= 2 ? string.Join("_", words[1..stem])
            : stem == 1 && words[0].ToLowerInvariant() is "头" or "头部" or "head" or "躯体" or "躯体组" or "torso"
                or "身体" or "body" or "腰部" or "waist" or "帽子" or "hat"
                or "手" or "手部" or "手势" or "hand" or "hands" or "脚" or "脚部" or "foot" or "feet"
                or "鞋" or "鞋靴" or "boot" or "boots" ? words[0]
            : stem == 1 && (numbered || angle.HasValue) && !words[0].Equals(character, StringComparison.OrdinalIgnoreCase)
                ? words[0] : null;
        return (character, part ?? (Chinese ? "姿势" : "Poses"), suffix, angle);
    }

    private static int? Direction(string suffix)
    {
        var text = suffix.TrimEnd('°', '度').ToLowerInvariant();
        if (text.Length < suffix.Length && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture,
            out var explicitAngle) && explicitAngle <= 360)
            return explicitAngle > 180 ? explicitAngle - 360 : explicitAngle;
        if (text is "正面" or "正" or "前" or "前面" or "front") return 0;
        if (text is "背面" or "背" or "后" or "后面" or "back" or "rear") return 180;
        if (text is "左侧" or "左侧面") return -90;
        if (text is "右侧" or "右侧面") return 90;
        var digits = text.AsSpan().IndexOfAnyInRange('0', '9');
        var side = digits < 0 ? text : text[..digits];
        var sign = side switch
        {
            "左" or "left" or "l" => -1,
            "右" or "right" or "r" => 1,
            _ => 0
        };
        if (sign == 0) return null;
        if (digits < 0) return sign * 90;
        return int.TryParse(text.AsSpan(digits), NumberStyles.None, CultureInfo.InvariantCulture, out var degrees)
            && degrees <= 180 ? sign * degrees : null;
    }
}
