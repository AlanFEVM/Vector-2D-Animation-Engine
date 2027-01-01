using System.IO.Compression;
using System.Text.Json;
using VectorAnimationEngine;

try
{
    if (args.Length is 4 or 5 && args[0] == "--pack-selected")
    {
        var plugins = SelectPlugins(args[1], args[3], args.ElementAtOrDefault(4));
        PackSelected(plugins, Path.GetFullPath(args[2]));
    }
    else if (args.Length == 4 && args[0] == "--check-selected")
    {
        SelectPlugins(args[1], args[2], args[3]);
    }
    else if (args.Length == 2 && (args[1].EndsWith(".V2DPlugin", StringComparison.OrdinalIgnoreCase)
        || args[1].EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
    {
        var output = Path.GetFullPath(args[1]);
        var plugin = Pack(args[0], output);
        Console.WriteLine($"{plugin.Id} v{plugin.Version} -> {output}");
    }
    else
    {
        Console.Error.WriteLine("Usage: PluginSdk <source-directory> <output.V2DPlugin|output.zip>");
        Console.Error.WriteLine("       PluginSdk --pack-selected <repository> <staging-directory> <ids> [<hashes>]");
        Console.Error.WriteLine("       PluginSdk --check-selected <repository> <ids> <hashes>");
        return 2;
    }
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static PluginSource[] SelectPlugins(string root, string selection, string? fingerprints)
{
    var ids = selection.Split(',');
    var hashes = fingerprints?.Split(',');
    if (ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length
        || hashes is not null && hashes.Length != ids.Length)
        throw new InvalidDataException("Expected unique plugin IDs and one source fingerprint per ID.");
    var sources = PluginSource.Discover(root).ToDictionary(source => source.Id, StringComparer.Ordinal);
    return ids.Select((id, index) =>
    {
        if (!sources.TryGetValue(id, out var source))
            throw new InvalidDataException("Plugin not found: " + id);
        if (hashes is not null && !source.Hash.Equals(hashes[index], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Plugin source changed. Reload before publishing: " + id);
        return source;
    }).ToArray();
}

static void PackSelected(PluginSource[] plugins, string directory)
{
    var results = plugins.Select(p => new
    {
        id = p.Id, version = p.Version, hash = p.Hash, file = $"{p.Id}-{p.Version}.V2DPlugin"
    }).ToArray();
    var written = new List<string>();
    try
    {
        for (var index = 0; index < plugins.Length; index++)
        {
            var path = Path.Combine(directory, results[index].file);
            Pack(plugins[index].DirectoryPath, path, plugins[index].Hash);
            written.Add(path);
        }
        WriteAtomic(Path.Combine(directory, "plugins.json"), false, stream => JsonSerializer.Serialize(stream, results));
    }
    catch
    {
        foreach (var path in written) File.Delete(path);
        throw;
    }
}

static PluginSource Pack(string directory, string output, string? expectedHash = null)
{
    PluginSource? source = null;
    WriteAtomic(output, expectedHash is null, stream =>
    {
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            source = PluginSource.Read(directory, (name, bytes) =>
            {
                var entry = zip.CreateEntry(name, name == "plugin.json" ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                entry.ExternalAttributes = 0;
                using var content = entry.Open();
                content.Write(bytes);
            });
        }
        if (stream.Length > 72L << 20) throw new InvalidDataException("Plugin exceeds 72 MiB.");
        if (expectedHash is not null && source.Hash != expectedHash)
            throw new InvalidDataException("Plugin source changed while packing: " + directory);
    });
    return source!;
}

static void WriteAtomic(string output, bool overwrite, Action<FileStream> write)
{
    var directory = Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    PluginSource.CheckDirectory(directory.FullName);
    var temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            write(stream);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, output, overwrite);
    }
    finally { File.Delete(temporary); }
}
