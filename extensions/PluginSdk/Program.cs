using System.Buffers.Binary;
using System.IO.Compression;
using Vector2D.ExtensionContracts;

if (args.Length != 2 || !args[1].EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Usage: PluginSdk <source-directory> <output.zip>");
    return 2;
}

try
{
    var source = Path.GetFullPath(args[0]);
    var output = Path.GetFullPath(args[1]);
    var manifest = PluginManifest.Parse(ReadSource(source, "plugin.json", 65536));
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    var temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
        {
            using (var json = zip.CreateEntry("plugin.json").Open()) json.Write(manifest.ToJson());
            long remainingBytes = 64L << 20;
            long remainingPixels = 64L << 20;
            foreach (var name in manifest.Files)
            {
                var png = ReadSource(source, name, 8 << 20);
                if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                    || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8))
                    throw new InvalidDataException("Expected PNG: " + name);
                var w = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
                var h = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
                if (w is < 1 or > 4096 || h is < 1 or > 4096 || (remainingPixels -= (long)w * h) < 0
                    || (remainingBytes -= png.Length) < 0) throw new InvalidDataException("Image limit exceeded: " + name);
                using var image = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                image.Write(png);
            }
        }
        File.Move(temporary, output, overwrite: true);
    }
    finally { File.Delete(temporary); }
    Console.WriteLine($"{manifest.Id} v{manifest.Version} -> {output}");
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static byte[] ReadSource(string source, string name, int maximum)
{
    var path = Path.Combine(source, name);
    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        throw new InvalidDataException("Linked files are not supported: " + name);
    using var file = File.OpenRead(path);
    if (file.Length <= 0 || file.Length > maximum) throw new InvalidDataException("Invalid size: " + name);
    var bytes = new byte[file.Length];
    file.ReadExactly(bytes);
    return bytes;
}
