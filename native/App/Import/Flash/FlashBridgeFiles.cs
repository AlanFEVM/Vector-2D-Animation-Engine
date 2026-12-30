using System.Text;

namespace VectorAnimationEngine;

/// <summary>File operations common to the two Adobe conversion workflows.</summary>
internal static class FlashBridgeFiles
{
    internal const long MaximumFlaBytes = 512L * 1024 * 1024;
    internal static ReadOnlySpan<byte> OleSignature => [0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1];
    internal static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static void EnsureSafePath(string path, string error)
    {
        for (string? current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current))
                && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException(error);
    }

    internal static void PrepareDirectory(string directory, string operation, string reparseError)
    {
        EnsureSafePath(directory, reparseError);
        if (File.Exists(directory)) throw new IOException($"The {operation} destination must be a directory.");
        Directory.CreateDirectory(directory);
        EnsureSafePath(directory, reparseError);
        if (Directory.EnumerateFileSystemEntries(directory).Any())
            throw new IOException($"The {operation} destination must be empty; existing files will not be overwritten.");
    }

    internal static void CopySource(Stream input, string path)
    {
        using var copy = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        input.CopyTo(copy);
        copy.Flush(true);
    }

    internal static void WriteNewText(string path, string text)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(StrictUtf8.GetBytes(text));
        stream.Flush(true);
    }

    internal static (string State, string? Detail) ReadStatus(string path, string sizeError)
    {
        if (new FileInfo(path).Length is <= 0 or > 64 * 1024)
            throw new InvalidDataException(sizeError);
        var status = File.ReadAllText(path, StrictUtf8).TrimStart('\ufeff');
        var end = status.IndexOf('\n');
        return end < 0
            ? (status.TrimEnd('\r'), null)
            : (status[..end].TrimEnd('\r'), status[(end + 1)..].Trim());
    }
}
