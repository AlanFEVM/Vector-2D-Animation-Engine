using System.Buffers.Binary;
using System.Security.Cryptography;
using Vector2D.ExtensionContracts;

namespace VectorAnimationEngine;

// The manager and the SDK must fingerprint exactly the same files, in manifest order.
internal sealed record PluginSource(string Id, string Name, string Version, string Hash, string DirectoryPath)
{
    public string EnglishName { get; init; } = Name;

    public static IReadOnlyList<PluginSource> Discover(string repositoryRoot)
    {
        var plugins = new SortedDictionary<string, PluginSource>(StringComparer.Ordinal);
        foreach (var category in new[] { "Examples", "Plugins" })
        {
            var root = Path.Combine(Path.GetFullPath(repositoryRoot), "extensions", category);
            if (!Directory.Exists(root)) continue;
            CheckDirectory(root);
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                RejectLink(directory);
                if (!File.Exists(Path.Combine(directory, "plugin.json"))) continue;
                var source = Read(directory);
                if (!plugins.TryAdd(source.Id, source))
                    throw new InvalidDataException($"Duplicate plugin ID {source.Id}: {plugins[source.Id].DirectoryPath}, {directory}");
            }
        }
        return plugins.Values.ToArray();
    }

    internal static PluginSource Read(string directory, Action<string, byte[]>? writeEntry = null)
    {
        directory = Path.GetFullPath(directory);
        CheckDirectory(directory);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Include(string name, byte[] bytes)
        {
            // The manifest supplies all file names. Prefix lengths to bind each file boundary.
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
            writeEntry?.Invoke(name, bytes);
        }

        var json = ReadFile(directory, "plugin.json", 65536);
        var manifest = PluginManifest.Parse(json);
        Include("plugin.json", json);
        long remainingBytes = 64L << 20;
        long remainingPixels = 64L << 20;
        foreach (var name in manifest.Files)
        {
            var png = ReadFile(directory, name, 8 << 20);
            if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8))
                throw new InvalidDataException("Expected PNG: " + name);
            var width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
            var height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
            if (width is < 1 or > 4096 || height is < 1 or > 4096 || (remainingPixels -= (long)width * height) < 0
                || (remainingBytes -= png.Length) < 0) throw new InvalidDataException("Image limit exceeded: " + name);
            Include(name, png);
        }
        return new PluginSource(manifest.Id, string.IsNullOrWhiteSpace(manifest.NameZh) ? manifest.Name : manifest.NameZh,
            manifest.Version, Convert.ToHexString(hash.GetHashAndReset()), directory) { EnglishName = manifest.Name };
    }

    internal static void CheckDirectory(string path)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
            RejectLink(directory.FullName);
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked paths are not supported: " + path);
    }

    private static byte[] ReadFile(string directory, string name, int maximum)
    {
        var path = Path.Combine(directory, name);
        RejectLink(path);
        using var file = File.OpenRead(path);
        var length = file.Length;
        if (length <= 0 || length > maximum) throw new InvalidDataException("Invalid size: " + path);
        var bytes = new byte[(int)length];
        file.ReadExactly(bytes);
        return bytes;
    }
}
