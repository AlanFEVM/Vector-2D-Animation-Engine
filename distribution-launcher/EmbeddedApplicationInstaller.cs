using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace VectorAnimationEngine.DistributionLauncher;

internal static class EmbeddedApplicationInstaller
{
    private const string ResourceName = "VectorAnimationEngine.EmbeddedPayload.zip.lzms";
    private const string ApplicationDirectoryName = ".V2DEngine";
    private const string PayloadMarkerName = ".payload.sha256";
    private const int MaximumEntries = 4_096;
    private const long MaximumExtractedBytes = 64L * 1024 * 1024;

    private const string FlaImporter = "Tools/q0fla/v2d-q0fla.exe";
    private static readonly string[] RequiredFiles =
    {
        "VectorAnimationEngine.dll", "Vector2D.ExtensionContracts.dll", "Vector2D.RenderCore.dll",
        "VectorAnimationEngine.deps.json", "VectorAnimationEngine.runtimeconfig.json", "release.json",
        FlaImporter, "Tools/q0fla/LICENSE", "Tools/q0fla/README.md"
    };

    public static void EnsureInstalled(string root)
    {
        var applicationDirectory = Path.Combine(root, ApplicationDirectoryName);
        var payloadHash = EmbeddedPayloadHash();

        using var mutex = new Mutex(false, InstallMutexName(root));
        var ownsMutex = false;
        try
        {
            try
            {
                ownsMutex = mutex.WaitOne(TimeSpan.FromMinutes(5));
            }
            catch (AbandonedMutexException)
            {
                ownsMutex = true;
            }
            if (!ownsMutex) throw new TimeoutException("等待软件主体更新超时。");

            var operationId = Guid.NewGuid().ToString("N").Substring(0, 8);
            var stagingDirectory = Path.Combine(root, $".v2i-{operationId}");
            var backupDirectory = Path.Combine(root, $".v2b-{operationId}");
            try
            {
                using (var stream = PayloadCompression.OpenArchive(OpenPayload()))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false))
                {
                    if (RequiredFiles.Any(name => archive.GetEntry(name) is not { Length: > 0 }))
                        throw new InvalidDataException("内置软件主体或 FLA 导入器不完整。");
                    SafeArchive.Extract(
                        archive,
                        stagingDirectory,
                        MaximumEntries,
                        MaximumExtractedBytes,
                        CancellationToken.None);
                }

                if (!HasRequiredApplicationFiles(stagingDirectory))
                {
                    throw new InvalidDataException("内置软件主体不完整。");
                }
                File.WriteAllText(Path.Combine(stagingDirectory, PayloadMarkerName), payloadHash);
                ReplaceDirectory(applicationDirectory, stagingDirectory, backupDirectory);
                TryDeleteDirectory(backupDirectory);
            }
            finally
            {
                TryDeleteDirectory(stagingDirectory);
                if (!Directory.Exists(applicationDirectory) && Directory.Exists(backupDirectory))
                {
                    Directory.Move(backupDirectory, applicationDirectory);
                }
            }
        }
        finally
        {
            if (ownsMutex) mutex.ReleaseMutex();
        }
    }

    public static bool RunSelfTest()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"v2d-payload-self-test-{Guid.NewGuid():N}");
        try
        {
            _ = SafeArchive.ResolveTargetPath(root, "VectorAnimationEngine.dll");
            try
            {
                _ = SafeArchive.ResolveTargetPath(root, "../outside.dll");
                return false;
            }
            catch (InvalidDataException)
            {
            }

            EnsureInstalled(root);
            var applicationDirectory = Path.Combine(root, ApplicationDirectoryName);
            if (!HasRequiredApplicationFiles(applicationDirectory)) return false;

            var sentinel = Path.Combine(applicationDirectory, ".stale-install-sentinel");
            File.WriteAllText(sentinel, "stale");
            File.Delete(Path.Combine(applicationDirectory, FlaImporter));
            if (HasRequiredApplicationFiles(applicationDirectory)) return false;
            EnsureInstalled(root);
            return HasRequiredApplicationFiles(applicationDirectory)
                && !File.Exists(sentinel)
                && TestFlaImporter(root, applicationDirectory);
        }
        catch
        {
            return false;
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static Stream OpenPayload()
    {
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("EXE 中没有内置软件主体。");
    }

    private static string EmbeddedPayloadHash()
    {
        using var sha256 = SHA256.Create();
        using var stream = OpenPayload();
        return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", string.Empty);
    }

    internal static bool HasRequiredApplicationFiles(string directory)
    {
        return RequiredFiles.All(name => new FileInfo(Path.Combine(directory, name)) is { Exists: true, Length: > 0 });
    }

    // Exercise the extracted executable only in --validate-single-exe, never on normal startup.
    private static bool TestFlaImporter(string root, string applicationDirectory)
    {
        var fixture = Path.Combine(root, "import test.fla");
        using (var archive = ZipFile.Open(fixture, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("DOMDocument.xml").Open()))
        {
            writer.Write("""
                <DOMDocument xmlns="http://ns.adobe.com/xfl/2008/" width="160" height="120" frameRate="24">
                  <timelines><DOMTimeline name="Scene"><layers><DOMLayer name="Art"><frames>
                    <DOMFrame index="0" duration="2"><elements><DOMShape>
                      <fills><FillStyle index="1"><SolidColor color="#FF0000"/></FillStyle></fills>
                      <edges><Edge fillStyle1="1" edges="!0 0|200 0|200 200|0 200|0 0"/></edges>
                    </DOMShape></elements></DOMFrame>
                  </frames></DOMLayer></layers></DOMTimeline></timelines>
                </DOMDocument>
                """);
        }

        var exe = Path.Combine(applicationDirectory, FlaImporter);
        using var process = Process.Start(new ProcessStartInfo(exe, $"\"{fixture}\"")
        {
            WorkingDirectory = Path.GetDirectoryName(exe),
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        });
        if (process is null) return false;
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
        if (!process.WaitForExit(30000))
        {
            process.Kill();
            return false;
        }
        copy.GetAwaiter().GetResult();
        if (process.ExitCode != 0 || output.Length <= sizeof(int)) return false;
        int headerLength = BitConverter.ToInt32(output.GetBuffer(), 0);
        return headerLength > 0 && headerLength < output.Length - sizeof(int);
    }

    private static void ReplaceDirectory(string destination, string staging, string backup)
    {
        var backedUp = false;
        var installed = false;
        try
        {
            if (Directory.Exists(destination))
            {
                Directory.Move(destination, backup);
                backedUp = true;
            }
            Directory.Move(staging, destination);
            installed = true;
            if (!HasRequiredApplicationFiles(destination))
            {
                throw new InvalidDataException("软件主体更新后校验失败。");
            }
        }
        catch
        {
            if (installed && Directory.Exists(destination)) TryDeleteDirectory(destination);
            if (!Directory.Exists(destination) && backedUp && Directory.Exists(backup))
            {
                Directory.Move(backup, destination);
            }
            throw;
        }
    }

    private static string InstallMutexName(string root)
    {
        using var sha256 = SHA256.Create();
        var normalized = Path.GetFullPath(root).TrimEnd('\\', '/').ToUpperInvariant();
        var hash = BitConverter.ToString(sha256.ComputeHash(System.Text.Encoding.UTF8.GetBytes(normalized)))
            .Replace("-", string.Empty)
            .Substring(0, 24);
        return $"Local\\Vector2D.ApplicationInstall.{hash}";
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Cleanup failures do not invalidate an installed payload.
        }
    }
}
