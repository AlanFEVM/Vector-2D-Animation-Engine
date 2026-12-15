using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace VectorAnimationEngine;

// The importer's ordinary Load and FindInstalled paths stay offline. Only the
// interactive import command may request installation, after explicit consent.
internal static class FlashLegacyTools
{
    private sealed record Package(string Name, string Folder, string EntryPoint, string Url,
        int Bytes, string ArchiveHash, string EntryHash);

    // Pin both release archives. Keep their license files and the complete JRE
    // together in separate versioned folders so a failed install can't replace
    // an existing tool, a manually supplied jar or the machine's Java runtime.
    private static readonly Package Converter = new(
        "JPEXS FLA Convert 3.1.0", "3.1.0", "fla_convert.jar",
        "https://github.com/jindrapetrik/jpexs-fla-convert/releases/download/v3.1.0/fla_convert_3.1.0.zip",
        741_318, "3444B8FBFABF90BB8FD882ED643F4DB4E5AAC144C1AA32764E37CC29437986BC",
        "4462CC90D66E2F22B1054D11364D5A05F44D12AB499A0CBA296D538762B186E1");
    private static readonly Package Runtime = new(
        "Eclipse Temurin 17", "temurin-17.0.21.1+2", @"jdk-17.0.21.1+2-jre\bin\java.exe",
        "https://github.com/adoptium/temurin17-binaries/releases/download/jdk-17.0.21.1%2B2/OpenJDK17U-jre_x64_windows_hotspot_17.0.21.1_2.zip",
        43_874_958, "739D8F2FD286DC2736D55CC8C9260980BAEFD275AD48CDA242335BB0F08E0795",
        "5FB34863F076D9478F4B0E0C0501296323D07DCA7F3181C579A95FEA1F8408E6");
    private static readonly HttpClient Client = new();

    private static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Vector2DAnimationEngine", "Tools", "JpexsFlaConvert");

    internal static string? FindJar()
    {
        var manual = Path.Combine(Root, "fla_convert.jar");
        CheckPath(manual);
        return File.Exists(manual) ? manual : FindLocal(Converter);
    }

    internal static string? FindJava()
    {
        var home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(home) && Path.IsPathFullyQualified(home))
        {
            var java = Path.Combine(home, "bin", "java.exe");
            if (File.Exists(java)) return java;
        }
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory)) continue;
            var java = Path.Combine(directory, "java.exe");
            if (File.Exists(java)) return java;
        }
        return FindLocal(Runtime);
    }

    private static string? FindLocal(Package package)
    {
        var directory = Path.Combine(Root, package.Folder);
        CheckPath(directory);
        return Directory.Exists(directory) ? VerifyEntryPoint(package, directory) : null;
    }

    private static string VerifyEntryPoint(Package package, string directory)
    {
        var path = Path.Combine(directory, package.EntryPoint);
        CheckPath(path);
        using var file = File.OpenRead(path);
        if (file.Length > 1024 * 1024 || Convert.ToHexString(SHA256.HashData(file)) != package.EntryHash)
            throw new InvalidDataException($"Invalid {package.Name} installation at {path}.");
        return path;
    }

    private static void CheckPath(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new InvalidDataException("A local application data folder is required for Flash conversion.");
        for (var current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            if ((File.Exists(current) || Directory.Exists(current))
                && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Flash conversion tools cannot use a reparse point at {current}.");
        }
    }

    internal static async Task InstallMissingAsync(IProgress<FlashParseProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FindJar() is null) await InstallAsync(Converter, progress, cancellationToken).ConfigureAwait(false);
        if (FindJava() is null) await InstallAsync(Runtime, progress, cancellationToken).ConfigureAwait(false);
    }

    private static async Task InstallAsync(Package package, IProgress<FlashParseProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stage = Path.Combine(Root, ".install-" + Guid.NewGuid().ToString("N"));
        CheckPath(stage);
        Directory.CreateDirectory(stage);
        CheckPath(stage);
        try
        {
            var payload = Path.Combine(stage, "payload");
            using var file = new FileStream(Path.Combine(stage, "download.zip"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            await DownloadAsync(package, file, progress, cancellationToken).ConfigureAwait(false);
            progress?.Report(new("Installing Flash conversion tools", Item: package.Name));
            file.Position = 0;
            using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            Extract(archive, payload, cancellationToken);
            VerifyEntryPoint(package, payload);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(payload, Path.Combine(Root, package.Folder));
        }
        finally
        {
            try { Directory.Delete(stage, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"Could not clean up Flash conversion tool staging files: {exception.Message}");
            }
        }
    }

    private static async Task DownloadAsync(Package package, Stream destination,
        IProgress<FlashParseProgress>? progress, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var token = timeout.Token;
        const string stage = "Downloading Flash conversion tools";
        progress?.Report(new(stage, Item: package.Name));
        using var response = await Client.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps
            || response.Content.Headers.ContentLength is long length && length != package.Bytes)
            throw new InvalidDataException($"Unexpected download response for {package.Name}.");
        using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read, received = 0;
        while ((read = await source.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            received += read;
            if (received > package.Bytes) throw new InvalidDataException($"{package.Name} exceeded its download limit.");
            hash.AppendData(buffer, 0, read);
            await destination.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            progress?.Report(new(stage, received / 1024, package.Bytes / 1024, package.Name + " · KiB"));
        }
        if (received != package.Bytes || Convert.ToHexString(hash.GetHashAndReset()) != package.ArchiveHash)
            throw new InvalidDataException($"SHA-256 verification failed for {package.Name}.");
    }

    private static void Extract(ZipArchive archive, string payload, CancellationToken cancellationToken)
    {
        if (archive.Entries.Count > 512) throw new InvalidDataException("Too many files in the Flash tools archive.");
        long remaining = 160L * 1024 * 1024;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Length > remaining) throw new InvalidDataException("The Flash tools archive is too large.");
            remaining -= entry.Length;
            var parts = entry.FullName.TrimEnd('/').Split('/');
            if ((entry.ExternalAttributes >> 16 & 0xf000) == 0xa000
                || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0
                || parts.Any(part => part.Length == 0 || part.EndsWith('.')
                    || part.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or '+'))))
                throw new InvalidDataException($"Unsafe Flash tools archive entry {entry.FullName}.");
            var target = Path.Combine(payload, Path.Combine(parts));
            CheckPath(target);
            if (entry.FullName.EndsWith('/')) Directory.CreateDirectory(target);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: false);
            }
        }
    }
}
