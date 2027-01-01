using System.Security.Cryptography;
using System.Text.Json;

namespace VectorAnimationEngine;

/// <summary>
/// V2DCHAR1 | little-endian header length | SHA-256 of header | JSON header | V2DSymbol bytes.
/// The library can list profiles without decoding any artwork. The payload is
/// the same self-contained, validated symbol package used by the Vault.
/// </summary>
internal static class CharacterLibraryStore
{
    internal const string Extension = ".v2dCharacter";
    private const int MaxHeaderBytes = 16 * 1024 * 1024;
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VectorAnimationEngine", "Characters");
    private sealed record Header(CharacterProfile Profile, byte[] PackageHash);

    internal static CharacterProfile[] List()
    {
        CheckDirectory(Root);
        if (!Directory.Exists(Root)) return [];
        var profiles = new List<CharacterProfile>();
        foreach (var path in Directory.EnumerateFiles(Root, "*" + Extension))
        {
            try
            {
                using var file = Open(path);
                profiles.Add(ReadHeader(file, Path.GetFileNameWithoutExtension(path)).Profile);
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"Skipping unreadable character {Path.GetFileName(path)}: {error.Message}");
            }
        }
        return profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static void Save(VectorProject project, CharacterProfile profile)
    {
        ValidateProfile(profile);
        var ids = profile.Parts.SelectMany(p => p.Frames).Select(f => f.SymbolId).Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length > DrawingObjectSymbolPackage.MaxSymbolCount) throw InvalidPackage();
        var definitions = profile.Definitions(project).ToDictionary(s => s.Id, StringComparer.Ordinal);
        var roots = ids.Select(id => definitions.TryGetValue(id, out var symbol) ? symbol : throw InvalidPackage()).ToArray();
        if (roots.Any(root => root.Instances.Any(child => !project.ContainsDrawingObject(child.DrawingObjectId))))
            throw InvalidPackage();
        var package = DrawingObjectSymbolPackageService.CaptureRoots(project, roots);
        ValidateReferences(profile, package);
        Write(PathFor(profile.Id), profile, package.Encode());
    }

    internal static void Delete(string id)
    {
        var path = PathFor(id);
        if (!File.Exists(path)) return;
        RejectLink(path);
        File.Delete(path);
    }

    internal static CharacterProfile Import(VectorProject project, string id)
    {
        var (profile, package, _) = Read(PathFor(id), id);
        DrawingObjectSymbolPackageService.Import(project, package, out var definitions);
        return profile with
        {
            Parts = profile.Parts.Select(p => p with
            {
                Frames = p.Frames.Select(f => f with { SymbolId = definitions[f.SymbolId].Id }).ToArray()
            }).ToArray()
        };
    }

    internal static void Export(string id, string destination)
    {
        var (profile, _, payload) = Read(PathFor(id), id);
        var target = Path.GetFullPath(destination);
        if (string.Equals(Path.GetDirectoryName(target), Root, StringComparison.OrdinalIgnoreCase))
            throw InvalidPackage();
        Write(target, profile, payload);
    }

    internal static CharacterProfile Install(string source)
    {
        var (profile, package, payload) = Read(Path.GetFullPath(source), null);
        // Check the SVG payloads and nested timelines before committing an external package.
        var scratch = new VectorProject();
        try { DrawingObjectSymbolPackageService.Import(scratch, package); }
        finally { ProjectTemporaryResources.DiscardUnopenedImport(scratch.Id); }
        var installed = profile with { Id = Guid.NewGuid().ToString("N") };
        Write(PathFor(installed.Id), installed, payload);
        return installed;
    }

    private static (CharacterProfile, DrawingObjectSymbolPackage, byte[]) Read(string path, string? expectedId)
    {
        using var file = Open(path);
        var header = ReadHeader(file, expectedId);
        var payload = new byte[checked((int)(file.Length - file.Position))];
        file.ReadExactly(payload);
        if (!SHA256.HashData(payload).AsSpan().SequenceEqual(header.PackageHash)) throw InvalidPackage();
        var package = DrawingObjectSymbolPackage.Decode(payload);
        ValidateReferences(header.Profile, package);
        return (header.Profile, package, payload);
    }

    private static FileStream Open(string path)
    {
        RejectLink(path);
        return File.OpenRead(path);
    }

    private static Header ReadHeader(FileStream file, string? expectedId)
    {
        using var reader = new BinaryReader(file, System.Text.Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual("V2DCHAR1"u8)) throw InvalidPackage();
        var size = reader.ReadInt32();
        var payloadSize = file.Length - file.Position - SHA256.HashSizeInBytes - size;
        if (size is < 1 or > MaxHeaderBytes || payloadSize is < 1 or > DrawingObjectSymbolPackage.MaxPackageBytes)
            throw InvalidPackage();
        var digest = reader.ReadBytes(SHA256.HashSizeInBytes);
        var json = reader.ReadBytes(size);
        if (!SHA256.HashData(json).AsSpan().SequenceEqual(digest)) throw InvalidPackage();
        Header header;
        try { header = JsonSerializer.Deserialize<Header>(json) ?? throw InvalidPackage(); }
        catch (JsonException error) { throw InvalidPackage(error); }
        ValidateProfile(header.Profile);
        if (header.PackageHash is not { Length: SHA256.HashSizeInBytes }
            || expectedId != null && header.Profile.Id != expectedId) throw InvalidPackage();
        return header;
    }

    private static void Write(string path, CharacterProfile profile, byte[] payload)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new Header(profile, SHA256.HashData(payload)));
        if (json.Length > MaxHeaderBytes) throw InvalidPackage();
        var directory = Path.GetDirectoryName(path)!;
        CheckDirectory(directory);
        Directory.CreateDirectory(directory);
        if (File.Exists(path)) RejectLink(path);
        var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var writer = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true);
                writer.Write("V2DCHAR1"u8);
                writer.Write(json.Length);
                writer.Write(SHA256.HashData(json));
                writer.Write(json);
                writer.Write(payload);
                writer.Flush();
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void ValidateProfile(CharacterProfile profile)
    {
        static bool ValidName(string text) => !string.IsNullOrWhiteSpace(text)
            && text.Length <= DrawingObjectSymbolPackage.MaxSymbolNameLength && !text.Any(char.IsControl);
        if (profile == null || !IsCharacterId(profile.Id) || !ValidName(profile.Name) || !Enum.IsDefined(profile.Category)
            || profile.Parts is not { Length: > 0 and <= DrawingObjectSymbolPackage.MaxSymbolCount })
            throw InvalidPackage();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        foreach (var part in profile.Parts)
        {
            if (part == null || !ValidName(part.Name) || !names.Add(part.Name)
                || part.Frames is not { Length: > 0 } || part.Frames.Length > CharacterCatalog.MaxFrames - count)
                throw InvalidPackage();
            count += part.Frames.Length;
            foreach (var frame in part.Frames)
            {
                if (frame == null || !DrawingObjectSymbolPackage.IsSafeId(frame.SymbolId)
                    || !ValidName(frame.Label) || frame.Frame < 0 || frame.Angle is < -180 or > 180
                    || frame.Offset is { } offset && (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y)
                        || Math.Abs(offset.X) > VectorProject.MaximumSnapPointCoordinate
                        || Math.Abs(offset.Y) > VectorProject.MaximumSnapPointCoordinate))
                    throw InvalidPackage();
            }
        }
    }

    private static void ValidateReferences(CharacterProfile profile, DrawingObjectSymbolPackage package)
    {
        var durations = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var symbol in package.Symbols)
        {
            var tracks = symbol.Timeline.Tracks;
            if (symbol.Kind == "OpenCanvas" || symbol.Geometry.Layers == null || symbol.Geometry.ObjectLayer == null
                || symbol.Geometry.ObjectKeyframeFrame == null || symbol.Timeline.MotionParents == null
                || symbol.Timeline.TabGroups == null || tracks == null || tracks.Any(t => t == null || t.Duration < 1
                    || t.Keyframes == null || t.Tweens == null || t.InterruptedTweens == null))
                throw InvalidPackage();
            durations.Add(symbol.Id, tracks.Length == 0 ? AnimationTimeline.DefaultDuration : tracks.Max(t => t.Duration));
        }
        foreach (var frame in profile.Parts.SelectMany(part => part.Frames))
            if (!durations.TryGetValue(frame.SymbolId, out var duration) || frame.Frame >= duration)
                throw InvalidPackage();
    }

    private static bool IsCharacterId(string id) => id is { Length: 32 } && Guid.TryParseExact(id, "N", out var guid)
        && guid != Guid.Empty;

    private static string PathFor(string id)
    {
        if (!IsCharacterId(id)) throw InvalidPackage();
        CheckDirectory(Root);
        return Path.Combine(Root, id + Extension);
    }

    private static void CheckDirectory(string path)
    {
        for (var directory = new DirectoryInfo(path); directory != null; directory = directory.Parent)
            if (directory.Exists) RejectLink(directory.FullName);
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw InvalidPackage();
    }

    private static InvalidDataException InvalidPackage(Exception? inner = null) =>
        new(UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
            ? "角色包无效或损坏，请检查角色名称、部件和帧映射。" : "Invalid character package. Check names, parts and frame mappings.", inner);
}
