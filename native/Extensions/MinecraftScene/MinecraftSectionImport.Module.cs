using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using Vector2D.ExtensionContracts;

namespace VectorAnimationEngine;

internal static partial class MinecraftSectionImport
{
    private const string ModuleFile = "MinecraftScene.dll";

    // Read and verify the same bytes we load. A running editor never holds the installed DLL open.
    private static SurfaceEffect? VerifyModule(string directory, bool installing = false)
    {
        using var json = ReadJson(Path.Combine(directory, Descriptor), 4096);
        var root = json.RootElement;
        var path = Path.Combine(directory, ModuleFile);
        if (root.GetProperty("formatVersion").GetInt32() == 1)
        {
            if (File.Exists(path)) throw new InvalidDataException("Resource packages cannot contain executable modules.");
            return null;
        }
        if (!root.TryGetProperty("requires", out var requires) || requires.ValueKind != JsonValueKind.Object
            || requires.EnumerateObject().Count() != 1 || !requires.TryGetProperty("surface-effect", out var api)
            || api.ValueKind != JsonValueKind.Number || !api.TryGetInt32(out var major) || major is not (1 or 2))
            throw new InvalidDataException(UiLocalization.T("This extension requires a different engine interface."));
        if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.String
            || !Version.TryParse(version.GetString(), out var parsed) || parsed.Build < 0 || parsed.ToString(3) != version.GetString()
            || !root.TryGetProperty("signature", out var signature) || signature.ValueKind != JsonValueKind.String
            || !signature.TryGetBytesFromBase64(out var bytes) || bytes.Length != 64)
            throw new InvalidDataException("Invalid MC module descriptor.");

        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > MaxTextureBytes) throw new InvalidDataException("Invalid MC module size.");
        var module = new byte[(int)file.Length];
        file.ReadExactly(module);
        var hash = Convert.ToHexString(SHA256.HashData(module));
        var payload = System.Text.Encoding.UTF8.GetBytes($"minecraft-scene/2/surface-effect/{major}/{parsed}/{hash}");
        using var reader = new StreamReader(typeof(MinecraftSectionImport).Assembly.GetManifestResourceStream("MinecraftScene.Publisher")!);
        using var key = CngKey.Import(Convert.FromBase64String(reader.ReadToEnd().Trim()), CngKeyBlobFormat.EccPublicBlob);
        using var verifier = new ECDsaCng(key);
        if (!verifier.VerifyData(payload, bytes, HashAlgorithmName.SHA256))
            throw new InvalidDataException(UiLocalization.T("The MC extension signature is invalid."));
        var context = new AssemblyLoadContext("minecraft-scene", isCollectible: true);
        try
        {
            using var stream = new MemoryStream(module, writable: false);
            var assembly = context.LoadFromStream(stream);
            var type = assembly.GetType("MinecraftScene.Weather", throwOnError: true)!;
            var contract = major == 1 ? typeof(ISurfaceEffectV1) : typeof(ISurfaceEffectV2);
            if (!contract.IsAssignableFrom(type) || type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null)
                throw new InvalidDataException(UiLocalization.T("This extension requires a different engine interface."));
            if (installing) return null;
            var moduleInstance = Activator.CreateInstance(type)!;
            return major == 1 ? new SurfaceEffect((ISurfaceEffectV1)moduleInstance)
                : BindWeather((ISurfaceEffectV2)moduleInstance, Path.Combine(directory, "Textures"));
        }
        catch (Exception error) when (error is BadImageFormatException or TypeLoadException or FileLoadException)
        {
            throw new InvalidDataException(UiLocalization.T("This extension requires a different engine interface."), error);
        }
        finally
        {
            if (installing) context.Unload();
        }
    }

    internal static readonly Lazy<SurfaceEffect?> Effect = new(LoadEffect);

    private static SurfaceEffect? LoadEffect()
    {
        if (!IsExtensionEnabled) return null;
        try
        {
            if (HasInstalledExtension && VerifyModule(InstalledExtensionDirectory) is { } installed) return installed;
#if BUNDLED_MC_EFFECT
            if (IsAvailable(AppContext.BaseDirectory))
                return BindWeather(new global::MinecraftScene.Weather(), EnvironmentTextureDirectory(AppContext.BaseDirectory));
#endif
            return null;
        }
        catch (Exception error)
        {
            AppLog.Error("MC module unavailable", error);
            return null;
        }
    }

    internal static string WeatherFolderSetting => Path.Combine(ExtensionDirectory, "MinecraftScene.weather-folder");

    private static SurfaceEffect BindWeather(ISurfaceEffectV2 module, string packageTextures)
    {
        var directory = packageTextures;
        try
        {
            if (File.Exists(WeatherFolderSetting))
            {
                var folder = File.ReadAllText(WeatherFolderSetting).Trim();
                if (Path.IsPathFullyQualified(folder) && Directory.Exists(folder)) directory = folder;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not read weather folder setting", error);
        }
        return new SurfaceEffect(module, name => ReadEffectTexture(directory, name));
    }

    internal static BitmapImageRaster? ReadEffectTexture(string directory, string name)
    {
        if (directory.Length == 0 || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            || name.Split('/').Any(part => part is "" or "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            return null;
        var path = Path.Combine(directory, name);
        if (!File.Exists(path)) return null;
        try
        {
            BitmapImageRaster? raster = null;
            ReadBlockTexture(path, image =>
            {
                raster = new BitmapImageRaster(new BitmapImageRasterKey(path, image.Width, image.Height));
                using var lease = raster.AcquireBitmap();
                using var graphics = Graphics.FromImage(lease.Bitmap);
                graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                graphics.DrawImageUnscaled(image, 0, 0);
            });
            return raster;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
        {
            AppLog.Error("Could not load weather texture", error);
            return null;
        }
    }
}
