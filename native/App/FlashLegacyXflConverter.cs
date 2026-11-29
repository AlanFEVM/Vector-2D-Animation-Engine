using System.Diagnostics;
using System.Text;

namespace VectorAnimationEngine;

internal sealed class FlashLegacyXflConverter(string javaPath, string jarPath)
{
    private static readonly TimeSpan ConversionTimeout = TimeSpan.FromMinutes(2);

    internal static FlashLegacyXflConverter? FindInstalled()
    {
        var jar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Vector2DAnimationEngine", "Tools", "JpexsFlaConvert", "fla_convert.jar");
        if (!File.Exists(jar)) return null;

        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(javaHome) && Path.IsPathFullyQualified(javaHome))
        {
            var java = Path.Combine(javaHome, "bin", "java.exe");
            if (File.Exists(java)) return new(java, jar);
        }
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory)) continue;
            var java = Path.Combine(directory, "java.exe");
            if (File.Exists(java)) return new(java, jar);
        }
        return null;
    }

    internal FlashDocumentImportResult Import(string sourcePath, IProgress<FlashParseProgress>? progress, bool editableGeometry)
    {
        progress?.Report(new("Converting legacy Flash document", Item: Path.GetFileName(sourcePath)));
        var directory = Directory.CreateTempSubdirectory("v2d-legacy-fla-");
        try
        {
            var input = Path.Combine(directory.FullName, "source.fla");
            using (var source = FlashLegacyConversionBridge.OpenBinarySource(sourcePath))
            using (var copy = new FileStream(input, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                source.CopyTo(copy);

            var output = Path.Combine(directory.FullName, "converted.fla");
            try { Convert(input, output); }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException($"Legacy FLA conversion failed. {exception.Message}", exception);
            }
            if (!FlashDocumentImporter.IsZipContainer(output))
                throw new InvalidDataException("JPEXS FLA Convert did not produce a ZIP/XFL document.");

            return FlashDocumentImporter.LoadConvertedLegacy(sourcePath, output, editableGeometry, progress);
        }
        finally
        {
            try { directory.Delete(recursive: true); }
            catch (IOException exception) { AppLog.Warn($"Could not clean up legacy FLA conversion files: {exception.Message}"); }
            catch (UnauthorizedAccessException exception) { AppLog.Warn($"Could not clean up legacy FLA conversion files: {exception.Message}"); }
        }
    }

    private void Convert(string input, string output)
    {
        var start = new ProcessStartInfo(javaPath)
        {
            WorkingDirectory = Path.GetDirectoryName(input)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[]
            { "-Xmx1g", "-Dfile.encoding=UTF-8", "-jar", jarPath, "convert", "--format", "CS6", "--container", "zip", input, output })
            start.ArgumentList.Add(argument);
        start.StandardErrorEncoding = Encoding.UTF8;

        using var process = Process.Start(start) ?? throw new IOException("Could not start JPEXS FLA Convert.");
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var stderr = ReadDiagnosticAsync(process.StandardError);
        if (!process.WaitForExit((int)ConversionTimeout.TotalMilliseconds))
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            process.WaitForExit();
            Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
            throw new InvalidDataException("JPEXS FLA Convert exceeded its two-minute conversion limit.");
        }
        Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
        if (process.ExitCode != 0)
            throw new InvalidDataException($"JPEXS FLA Convert exited with code {process.ExitCode}.\n{stderr.Result.Trim()}");
    }

    private static async Task<string> ReadDiagnosticAsync(StreamReader reader)
    {
        const int maximumLength = 4096;
        var buffer = new char[1024];
        var diagnostic = new StringBuilder();
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) != 0)
            diagnostic.Append(buffer, 0, Math.Min(read, maximumLength - diagnostic.Length));
        return diagnostic.ToString();
    }
}
