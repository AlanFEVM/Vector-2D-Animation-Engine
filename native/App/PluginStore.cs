using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using Vector2D.ExtensionContracts;

namespace VectorAnimationEngine;

internal sealed record InstalledPlugin(PluginManifest Manifest, string Directory, bool Enabled, string? PreviousVersion);

internal sealed class PluginConflictException(InstalledPlugin existing, PluginManifest incoming)
    : IOException($"Plugin {incoming.Id} is already installed.")
{
    public InstalledPlugin Existing { get; } = existing;
    public PluginManifest Incoming { get; } = incoming;
}

internal sealed class PluginStore(string root)
{
    private const int MiB = 1024 * 1024;
    private const int ManifestLimit = 64 * 1024;
    private const string Descriptor = "plugin.json";
    private const string NativeDescriptor = "minecraft-scene.v2dextension";
    private const string RemovedSuffix = ".removed";
    private readonly string _root = Path.GetFullPath(root);
    private readonly object _gate = new();

    // Only the small state file is replaced. A partially extracted generation is never published.
    private sealed record State(Guid Current, Guid? Previous, bool Enabled);

    public static PluginStore Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VectorAnimationEngine", "Plugins"));

    public static bool IsPluginZip(string zipPath)
    {
        using var file = File.OpenRead(zipPath);
        // Both .V2DPlugin and legacy .zip packages route by content. MC has a larger archive budget.
        if (file.Length >= 128L * MiB) throw TooLarge();
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        var declarative = zip.GetEntry(Descriptor) is not null;
        var native = zip.GetEntry(NativeDescriptor) is not null;
        if (declarative == native) throw InvalidPackage();
        return declarative;
    }

    public void InstallBundledPlugins()
    {
        const string prefix = "BundledPlugins.";
        const string suffix = ".V2DPlugin";
        var assembly = typeof(PluginStore).Assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                var id = name[prefix.Length..^suffix.Length];
                InstallBundledPlugin(id, () => assembly.GetManifestResourceStream(name) ?? throw InvalidPackage());
            }
            catch (Exception error) { AppLog.Error($"Skipping invalid bundled plugin: {name}", error); }
        }
    }

    internal bool InstallBundledPlugin(string id, Func<Stream> openPackage)
    {
        lock (_gate)
        {
            CheckRoot();
            var path = StatePath(id);
            // A bundle supplies a first install only. Even a disabled, rolled-back or removed
            // copy belongs to the user, including after an engine replacement.
            if (File.Exists(path) || File.Exists(path + RemovedSuffix)) return false;
            using var package = openPackage();
            InstallArchive(package, replace: false, expectedId: id);
            return true;
        }
    }

    public IReadOnlyList<InstalledPlugin> List()
    {
        var plugins = new List<InstalledPlugin>();
        lock (_gate)
        {
            try
            {
                if (!Directory.Exists(_root)) return plugins;
                CheckRoot();
                foreach (var path in Directory.EnumerateFiles(_root, "plugin-*.state"))
                {
                    try
                    {
                        var id = Path.GetFileNameWithoutExtension(path)["plugin-".Length..];
                        plugins.Add(Describe(id, ReadState(id)));
                    }
                    catch (Exception error) { AppLog.Error($"Skipping invalid plugin: {path}", error); }
                }
            }
            catch (Exception error) { AppLog.Error("Could not list plugins", error); }
        }
        return plugins;
    }

    public InstalledPlugin Install(string zipPath, bool replace = false)
    {
        using var file = File.OpenRead(zipPath);
        return InstallArchive(file, replace);
    }

    private InstalledPlugin InstallArchive(Stream file, bool replace, string? expectedId = null)
    {
        if (file.Length > 72L * MiB) throw TooLarge();
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > 65) throw TooLarge();
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            if ((entry.ExternalAttributes & (int)(FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0
                || ((entry.ExternalAttributes >> 16) & 0xf000) is not (0 or 0x8000)
                || !entries.TryAdd(entry.FullName, entry)) throw InvalidPackage();
        }
        if (!entries.Remove(Descriptor, out var descriptor)) throw InvalidPackage();
        var json = ReadEntry(descriptor, ManifestLimit);
        var manifest = PluginManifest.Parse(json);
        var id = manifest.Id;
        if (expectedId is not null && id != expectedId) throw InvalidPackage();
        // The SDK validates flat PNG names. Never construct an output path from an archive entry.
        if (entries.Count != manifest.Files.Count() || !manifest.Files.All(entries.ContainsKey)) throw InvalidPackage();
        if (entries.Values.Any(e => e.Length is <= 0 or > 8 * MiB)
            || entries.Values.Sum(e => e.Length) > 64L * MiB) throw TooLarge();

        lock (_gate)
        {
            CheckRoot();
            Directory.CreateDirectory(_root);
            var old = File.Exists(StatePath(id)) ? ReadState(id) : null;
            var installed = old is null ? null : Describe(id, old);
            if (installed is not null && !replace) throw new PluginConflictException(installed, manifest);

            var state = new State(Guid.NewGuid(), old?.Current, old?.Enabled ?? true);
            var directory = Generation(id, state.Current);
            Directory.CreateDirectory(directory);
            RejectLink(directory);
            try
            {
                WriteNew(Path.Combine(directory, Descriptor), json);
                long remainingPixels = 64L * MiB;
                foreach (var name in manifest.Files)
                {
                    var png = ReadEntry(entries[name], 8 * MiB);
                    ValidateImage(png, ref remainingPixels);
                    WriteNew(Path.Combine(directory, name), png);
                }
                Commit(id, state, overwrite: old is not null);
            }
            catch
            {
                Clean(directory, manifest);
                throw;
            }
            if (old?.Previous is { } obsolete) Clean(Generation(id, obsolete));
            return new InstalledPlugin(manifest, directory, state.Enabled, installed?.Manifest.Version);
        }
    }

    public void SetEnabled(string id, bool enabled)
    {
        lock (_gate)
        {
            CheckRoot();
            var state = ReadState(id);
            Commit(id, state with { Enabled = enabled });
        }
    }

    public void Rollback(string id)
    {
        lock (_gate)
        {
            CheckRoot();
            var state = ReadState(id);
            if (state.Previous is not { } previous) throw InvalidPackage();
            ReadManifest(id, previous, validateImages: true);
            Commit(id, new State(previous, state.Current, state.Enabled));
        }
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            CheckRoot();
            var state = ReadState(id);
            // Remove from the active list and remember the opt-out in one atomic rename.
            var path = StatePath(id);
            File.Move(path, path + RemovedSuffix, overwrite: true);
            Clean(Generation(id, state.Current));
            if (state.Previous is { } previous) Clean(Generation(id, previous));
        }
    }

    private InstalledPlugin Describe(string id, State state)
    {
        var manifest = ReadManifest(id, state.Current);
        string? previousVersion = null;
        if (state.Previous is { } previous)
        {
            try { previousVersion = ReadManifest(id, previous).Version; }
            catch (Exception error) { AppLog.Error($"Invalid rollback for {id}", error); }
        }
        return new InstalledPlugin(manifest, Generation(id, state.Current), state.Enabled, previousVersion);
    }

    private string StatePath(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64
            || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_'))) throw InvalidPackage();
        return Path.Combine(_root, $"plugin-{id}.state");
    }

    private string Generation(string id, Guid token) => Path.Combine(_root, $"plugin-{id}.{token:N}");

    private State ReadState(string id)
    {
        State? state;
        try { state = JsonSerializer.Deserialize<State>(ReadFile(StatePath(id), 1024)); }
        catch (JsonException) { throw InvalidPackage(); }
        if (state is null || state.Current == Guid.Empty || state.Current == state.Previous
            || state.Previous == Guid.Empty) throw InvalidPackage();
        return state;
    }

    private PluginManifest ReadManifest(string id, Guid token, bool validateImages = false)
    {
        var directory = Generation(id, token);
        RejectLink(directory);
        var manifest = PluginManifest.Parse(ReadFile(Path.Combine(directory, Descriptor), ManifestLimit));
        if (manifest.Id != id) throw InvalidPackage();
        long remainingBytes = 64L * MiB;
        long remainingPixels = 64L * MiB;
        foreach (var name in manifest.Files)
        {
            var path = Path.Combine(directory, name);
            RejectLink(path);
            var length = new FileInfo(path).Length;
            if (length is <= 0 or > 8 * MiB || (remainingBytes -= length) < 0) throw InvalidPackage();
            if (validateImages) ValidateImage(ReadFile(path, 8 * MiB), ref remainingPixels);
        }
        return manifest;
    }

    private void Commit(string id, State state, bool overwrite = true)
    {
        var path = StatePath(id);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            WriteNew(temporary, JsonSerializer.SerializeToUtf8Bytes(state));
            File.Move(temporary, path, overwrite);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (Exception error) { AppLog.Error("Could not remove temporary plugin state", error); }
            throw;
        }
    }

    private static void Clean(string directory, PluginManifest? manifest = null)
    {
        try
        {
            RejectLink(directory);
            var descriptor = Path.Combine(directory, Descriptor);
            manifest ??= PluginManifest.Parse(ReadFile(descriptor, ManifestLimit));
            foreach (var name in manifest.Files) File.Delete(Path.Combine(directory, name));
            File.Delete(descriptor);
            Directory.Delete(directory, recursive: false);
        }
        catch (Exception error) { AppLog.Error($"Could not clean plugin directory: {directory}", error); }
    }

    private void CheckRoot()
    {
        for (var directory = new DirectoryInfo(_root); directory is not null; directory = directory.Parent)
            if (directory.Exists) RejectLink(directory.FullName);
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw InvalidPackage();
    }

    private static void WriteNew(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static byte[] ReadFile(string path, int limit)
    {
        RejectLink(path);
        using var stream = File.OpenRead(path);
        return ReadBounded(stream, stream.Length, limit);
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
    {
        using var stream = entry.Open();
        return ReadBounded(stream, entry.Length, limit);
    }

    private static byte[] ReadBounded(Stream stream, long length, int limit)
    {
        if (length <= 0 || length > limit) throw TooLarge();
        var data = new byte[(int)length];
        stream.ReadExactly(data);
        if (stream.ReadByte() != -1) throw TooLarge();
        return data;
    }

    private static void ValidateImage(byte[] data, ref long remainingPixels)
    {
        if (data.Length < 33 || !data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            || !data.AsSpan(12, 4).SequenceEqual("IHDR"u8)) throw InvalidPackage();
        var width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16));
        var height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
        if (width is < 1 or > 4096 || height is < 1 or > 4096
            || (remainingPixels -= (long)width * height) < 0) throw TooLarge();
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
            if (image.Width != width || image.Height != height) throw InvalidPackage();
        }
        catch (Exception error) when (error is ArgumentException or OutOfMemoryException
            or System.Runtime.InteropServices.ExternalException)
        {
            throw InvalidPackage();
        }
    }

    private static InvalidDataException InvalidPackage() => new(UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
        ? "插件文件无效。请检查清单、文件名和 PNG 图片。" : "Invalid plugin. Check the manifest, file names and PNG images.");

    private static InvalidDataException TooLarge() => new(UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
        ? "插件文件数、大小或图片尺寸超过上限。" : "Plugin file count, size or image dimensions exceed the limit.");
}
