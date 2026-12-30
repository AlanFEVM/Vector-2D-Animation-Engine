using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace VectorAnimationEngine;

internal sealed class FlashLegacyXflConverter(string javaPath, string jarPath)
{
    private static readonly TimeSpan ConversionTimeout = TimeSpan.FromMinutes(2);

    internal static FlashLegacyXflConverter? FindInstalled()
    {
        if (FlashLegacyTools.FindJar() is { } jar && FlashLegacyTools.FindJava() is { } java)
            return new(java, jar);
        return null;
    }

    // JPEXS uses this only for non-Unicode fields. Match the Windows locale
    // for old authoring tools, retaining the converter's default as fallback.
    internal static string LegacyCharset(int codePage) => codePage switch
    {
        874 => "x-windows-874",
        932 => "windows-31j",
        936 => "GBK",
        949 => "x-windows-949",
        950 => "x-windows-950",
        >= 1250 and <= 1258 => "windows-" + codePage.ToString(CultureInfo.InvariantCulture),
        65001 => "UTF-8",
        _ => "windows-1252"
    };

    internal (string Output, string Charset) ConvertToXfl(string sourcePath, string directory, CancellationToken cancellation)
    {
        var input = Path.Combine(directory, "source.fla");
        using (var source = FlashLegacyConversionBridge.OpenBinarySource(sourcePath))
        using (var copy = new FileStream(input, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            source.CopyTo(copy);

        var output = Path.Combine(directory, "converted.fla");
        var charset = LegacyCharset(CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
        try { Convert(input, output, charset, cancellation); }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException($"Legacy FLA conversion failed. {exception.Message}", exception);
        }
        return (output, charset);
    }

    private void Convert(string input, string output, string charset, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(javaPath)
        {
            WorkingDirectory = Path.GetDirectoryName(input)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        // Large binary libraries keep the authoring model alive during XFL
        // serialization. Avoid Java 8's parallel collector repeatedly filling
        // its old generation. Keep the existing heap and time limits.
        if (new FileInfo(input).Length >= 16L * 1024 * 1024)
        {
            start.ArgumentList.Add("-XX:+UseG1GC");
            start.ArgumentList.Add("-XX:+UseStringDeduplication");
        }
        foreach (var argument in new[]
            { "-Xmx1g", "-Dfile.encoding=UTF-8", "-jar", jarPath, "convert", "--format", "CS6",
                "--charset", charset, "--container", "zip", input, output })
            start.ArgumentList.Add(argument);
        start.StandardErrorEncoding = Encoding.UTF8;

        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException("Could not start JPEXS FLA Convert.");
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var stderr = ReadDiagnosticAsync(process.StandardError);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        wait.CancelAfter(ConversionTimeout);
        try { process.WaitForExitAsync(wait.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) when (wait.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            process.WaitForExit();
            Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
            cancellation.ThrowIfCancellationRequested();
            throw new InvalidDataException("JPEXS FLA Convert exceeded its two-minute conversion limit.");
        }
        Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
        cancellation.ThrowIfCancellationRequested();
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
