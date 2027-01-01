using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace VectorAnimationEngine;

internal sealed record ReleasePublishResult(
    int SchemaVersion,
    string Version,
    string Path,
    long SizeBytes,
    long? MaximumBytes,
    string Sha256,
    string? Id = null)
{
    public override string ToString() => System.IO.Path.GetFileName(Path);
}

internal sealed record ReleasePlugin(string Id, string Name, string Version, string Hash)
{
    public bool IsMinecraft => Id == "minecraft-scene";
    public string FileName => $"{(IsMinecraft ? "MinecraftScene" : Id)}-{Version}.V2DPlugin";
    public override string ToString() => $"{Name}    v{Version}    ·    {Id}";
}

internal sealed class ReleasePublishRunner
{
    private readonly string _repositoryRoot;

    public ReleasePublishRunner(string repositoryRoot)
    {
        _repositoryRoot = RepositoryLocator.Validate(repositoryRoot);
    }

    private sealed record PluginBatch(int SchemaVersion, ReleasePublishResult[] Artifacts);

    internal IEnumerable<ReleasePlugin> ReadPlugins(bool chinese)
    {
        if (ReadExtensionVersion() is { } mc)
            yield return new ReleasePlugin("minecraft-scene", chinese ? "MC 场景扩展" : "Minecraft Scene", mc.Version.ToString(3), mc.Hash);
        foreach (var source in PluginSource.Discover(_repositoryRoot))
            yield return new ReleasePlugin(source.Id, chinese ? source.Name : source.EnglishName, source.Version, source.Hash);
    }

    private (Version Version, string Hash)? ReadExtensionVersion()
    {
        var path = Path.Combine(_repositoryRoot, "extensions", "MinecraftScene", "MinecraftScene.csproj");
        try
        {
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes, writable: false);
            var project = System.Xml.Linq.XDocument.Load(stream);
            var text = project.Root?.Element("PropertyGroup")?.Element("Version")?.Value;
            return ReleaseDocumentStore.TryParseStrictVersion(text, out var version)
                ? (version, Convert.ToHexString(SHA256.HashData(bytes))) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return null;
        }
    }

    public async Task<ReleasePublishResult[]> PublishAsync(
        Version version,
        string outputDirectory,
        ReleaseSourceFingerprints? sourceFingerprints,
        Action<string> log,
        CancellationToken cancellationToken,
        ReleasePlugin[] plugins)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        var pluginsOnly = sourceFingerprints is null;
        if (pluginsOnly && plugins.Length == 0) throw new ArgumentException("Select at least one plugin.");
        ArgumentNullException.ThrowIfNull(log);

        var scriptPath = Path.Combine(_repositoryRoot, "scripts", "publish-single-exe.ps1");
        var resultPath = Path.Combine(
            Path.GetTempPath(),
            "v2d-release-manager-" + Guid.NewGuid().ToString("N") + ".json");
        var cancellationPath = Path.Combine(
            Path.GetTempPath(),
            "v2d-release-manager-cancel-" + Guid.NewGuid().ToString("N") + ".signal");
        var startInfo = new ProcessStartInfo
        {
            FileName = ResolvePowerShell(),
            WorkingDirectory = _repositoryRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        // A manager launched from pwsh inherits its module paths. Let Windows PowerShell
        // resolve its own built-in cmdlets (including Get-FileHash) in the child process.
        if (Path.GetFileName(startInfo.FileName).Equals("powershell.exe", StringComparison.OrdinalIgnoreCase))
            startInfo.Environment.Remove("PSModulePath");
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);
        startInfo.ArgumentList.Add("-OutputDirectory");
        startInfo.ArgumentList.Add(Path.GetFullPath(outputDirectory));
        startInfo.ArgumentList.Add("-ResultPath");
        startInfo.ArgumentList.Add(resultPath);
        startInfo.ArgumentList.Add("-CancellationPath");
        startInfo.ArgumentList.Add(cancellationPath);
        if (plugins.Length != 0)
        {
            startInfo.ArgumentList.Add("-PluginIds");
            startInfo.ArgumentList.Add(string.Join(",", plugins.Select(p => p.Id)));
            if (plugins.SingleOrDefault(p => p.IsMinecraft) is { } mc)
            {
                startInfo.ArgumentList.Add("-ExpectedExtensionSha256");
                startInfo.ArgumentList.Add(mc.Hash);
            }
            var generic = plugins.Where(p => !p.IsMinecraft).ToArray();
            if (generic.Length != 0)
            {
                startInfo.ArgumentList.Add("-ExpectedPluginSha256");
                startInfo.ArgumentList.Add(string.Join(",", generic.Select(p => p.Hash)));
            }
        }
        if (sourceFingerprints is not null)
        {
            startInfo.ArgumentList.Add("-Version");
            startInfo.ArgumentList.Add(version.ToString(3));
            startInfo.ArgumentList.Add("-ExpectedManifestSha256");
            startInfo.ArgumentList.Add(sourceFingerprints.ManifestSha256);
            startInfo.ArgumentList.Add("-ExpectedPropsSha256");
            startInfo.ArgumentList.Add(sourceFingerprints.PropsSha256);
        }
        startInfo.ArgumentList.Add("-Package");
        startInfo.ArgumentList.Add(pluginsOnly ? "Plugins" : "Engine");

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        var cancellationAcknowledged = false;
        process.OutputDataReceived += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(args.Data)) return;
            if (string.Equals(args.Data, "V2D_RELEASE_CANCELLED=1", StringComparison.Ordinal))
            {
                cancellationAcknowledged = true;
            }
            log(args.Data);
        };
        process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data)) log("ERROR: " + args.Data);
        };

        try
        {
            log($"> {Path.GetFileName(scriptPath)} {(pluginsOnly ? "Plugins" : $"Engine {version.ToString(3)}")} [{string.Join(", ", plugins.Select(p => p.Id))}]");
            if (!process.Start()) throw new InvalidOperationException("The release publish process did not start.");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var cancellationRegistration = cancellationToken.Register(() =>
            {
                try
                {
                    File.WriteAllText(cancellationPath, string.Empty);
                    log("Cancellation requested. The current packaging step will finish before publishing stops.");
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            });
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if (!cancellationAcknowledged
                && cancellationToken.IsCancellationRequested
                && File.Exists(cancellationPath))
            {
                try
                {
                    cancellationAcknowledged = string.Equals(
                        File.ReadAllText(cancellationPath).Trim(),
                        "acknowledged",
                        StringComparison.Ordinal);
                }
                catch (IOException)
                {
                }
            }
            if (cancellationAcknowledged) throw new OperationCanceledException(cancellationToken);
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Release publishing failed with exit code {process.ExitCode}.");
            }
            if (!File.Exists(resultPath))
            {
                throw new InvalidDataException("The publish script did not write its result contract.");
            }

            var json = await File.ReadAllTextAsync(resultPath, CancellationToken.None).ConfigureAwait(false);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            if (!pluginsOnly)
            {
                var result = JsonSerializer.Deserialize<ReleasePublishResult>(json, options)
                    ?? throw new InvalidDataException("The publish result contract is empty.");
                await VerifyResultAsync(result, version.ToString(3), outputDirectory, null).ConfigureAwait(false);
                return [result];
            }

            var batch = JsonSerializer.Deserialize<PluginBatch>(json, options);
            if (batch is not { SchemaVersion: 2, Artifacts: { } artifacts } || artifacts.Length != plugins.Length)
                throw new InvalidDataException("The plugin batch is incomplete.");
            var verified = new List<ReleasePublishResult>();
            foreach (var plugin in plugins)
            {
                var result = artifacts.SingleOrDefault(item => item.Id == plugin.Id)
                    ?? throw new InvalidDataException($"Missing plugin: {plugin.Id}");
                await VerifyResultAsync(result, plugin.Version, outputDirectory, plugin).ConfigureAwait(false);
                verified.Add(result);
            }
            return verified.ToArray();
        }
        finally
        {
            if (File.Exists(resultPath)) File.Delete(resultPath);
            if (File.Exists(cancellationPath)) File.Delete(cancellationPath);
        }
    }

    private static async Task VerifyResultAsync(
        ReleasePublishResult result,
        string requestedVersion,
        string outputDirectory,
        ReleasePlugin? plugin)
    {
        if (result.SchemaVersion != 1) throw new InvalidDataException("Unsupported publish result schema.");
        if (result.Id != plugin?.Id || !string.Equals(result.Version, requestedVersion, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The published artifact version does not match the requested version.");
        }

        var artifactPath = Path.GetFullPath(result.Path);
        var expectedName = plugin?.FileName ?? $"VectorAnimationEngine-{requestedVersion}-win-x64.exe";
        if (!string.Equals(artifactPath, Path.GetFullPath(Path.Combine(outputDirectory, expectedName)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The artifact path does not match the selected output directory and package.");
        if (!File.Exists(artifactPath)) throw new FileNotFoundException("The published artifact is missing.", artifactPath);

        long? expectedLimit = plugin is null ? null : (plugin.IsMinecraft ? 128L : 72L) << 20;
        var fileInfo = new FileInfo(artifactPath);
        if (fileInfo.Length != result.SizeBytes
            || result.SizeBytes <= 0
            || result.MaximumBytes != expectedLimit
            || result.SizeBytes > expectedLimit
            || (plugin is { IsMinecraft: true } && result.SizeBytes == expectedLimit))
        {
            throw new InvalidDataException("The published artifact size does not match the verified result.");
        }

        await using var stream = File.OpenRead(artifactPath);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, CancellationToken.None).ConfigureAwait(false));
        if (result.Sha256.Length != 64
            || !result.Sha256.All(Uri.IsHexDigit)
            || !string.Equals(hash, result.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The published artifact SHA-256 does not match the verified result.");
        }
    }

    private static string ResolvePowerShell()
    {
        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var windowsPowerShell = Path.Combine(systemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        return File.Exists(windowsPowerShell) ? windowsPowerShell : "pwsh.exe";
    }
}
