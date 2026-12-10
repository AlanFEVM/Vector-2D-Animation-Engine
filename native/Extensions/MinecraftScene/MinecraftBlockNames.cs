using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace VectorAnimationEngine;

internal static class MinecraftBlockNames
{
    // minecraft/lang/zh_cn.json from Mojang's Java Edition 26.3 asset index (34).
    private const string AssetHash = "a89aca01fd0955d28441b062821040acb7233902";
    private const string AssetSha256 = "A4562C5C40AC0344D08EDAA2591F59E2030F27DEF7A643DF9D36237FD8F07598";
    private const int AssetSize = 572710;
    private const string BlockPrefix = "block.minecraft.";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static readonly SemaphoreSlim LoadGate = new(1);
    private static volatile Dictionary<string, string>? _names;

    private static readonly (string Suffix, string Label)[] TextureSuffixes =
    [
        ("_side_overlay", "侧面叠层"), ("_side", "侧面"), ("_top", "顶部"), ("_bottom", "底部"),
        ("_front", "正面"), ("_back", "背面"), ("_end", "端面"), ("_inner", "内侧"),
        ("_snow", "覆雪"), ("_still", "静止"), ("_flow", "流动"),
        ("_lit", "点亮"), ("_on", "开启"), ("_off", "关闭"), ("_open", "打开")
    ];

    internal static bool IsLoaded => _names is not null;

    internal static async Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (IsLoaded) return;
        await LoadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsLoaded) return;
            var cacheDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Vector2DAnimationEngine", "MinecraftLanguage");
            var cacheFile = Path.Combine(cacheDirectory, $"{AssetHash}.json");
            var gameFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                ".minecraft", "assets", "objects", AssetHash[..2], AssetHash);
            var names = await ReadLocalAsync(cacheFile, cancellationToken).ConfigureAwait(false)
                ?? await ReadLocalAsync(gameFile, cancellationToken).ConfigureAwait(false);
            if (names is null)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(Client.Timeout);
                var url = $"https://resources.download.minecraft.net/{AssetHash[..2]}/{AssetHash}";
                using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                var bytes = await ReadAssetAsync(stream, timeout.Token).ConfigureAwait(false);
                names = ParseNames(bytes);
                if (names is not null) SaveCache(cacheFile, bytes);
            }
            _names = names;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            AppLog.Warn("Timed out downloading Minecraft block names.");
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or JsonException)
        {
            AppLog.Warn($"Could not load Minecraft block names: {exception.Message}");
        }
        finally
        {
            LoadGate.Release();
        }
    }

    private static async Task<Dictionary<string, string>?> ReadLocalAsync(string path, CancellationToken token)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            return stream.Length == AssetSize ? ParseNames(await ReadAssetAsync(stream, token).ConfigureAwait(false)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private static async Task<byte[]> ReadAssetAsync(Stream stream, CancellationToken token)
    {
        var bytes = new byte[AssetSize];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        if (await stream.ReadAsync(new byte[1], token).ConfigureAwait(false) != 0)
            throw new InvalidDataException("Unexpected Minecraft language file size.");
        return bytes;
    }

    private static Dictionary<string, string>? ParseNames(byte[] bytes)
    {
        if (Convert.ToHexString(SHA256.HashData(bytes)) != AssetSha256) return null;
        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.EnumerateObject()
            .Where(entry => entry.Name.StartsWith(BlockPrefix, StringComparison.Ordinal))
            .ToDictionary(entry => entry.Name[BlockPrefix.Length..], entry => entry.Value.GetString()!, StringComparer.Ordinal);
    }

    private static void SaveCache(string path, byte[] bytes)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Could not cache Minecraft block names: {exception.Message}");
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static string DisplayName(string id) => Translate(id) ?? id;

    internal static string TextureName(string stem, IEnumerable<string> textureKeys)
    {
        if (stem == MinecraftSectionImport.PlaceholderTextureName) return "缺失贴图";
        if (stem.Any(c => c is >= '㐀' and <= '鿿')) return stem;
        if (!textureKeys.Any(IsVanilla)) return stem;
        if (Translate(stem) is { } translated) return translated;
        // A custom filename may be mapped to a vanilla block. Use its name when the
        // texture has a single translated owner. Shared textures retain their source name.
        var owners = textureKeys.Select(Translate).OfType<string>().Distinct(StringComparer.Ordinal).Take(2).ToArray();
        return owners.Length == 1 ? owners[0] : stem;
    }

    private static bool IsVanilla(string id) =>
        id.StartsWith("minecraft:", StringComparison.Ordinal) || !id.Contains(':');

    private static string? Translate(string id)
    {
        if (_names is not { } names || !IsVanilla(id)) return null;
        var name = MinecraftLightMaterials.VanillaBlockName(id);
        if (names.TryGetValue(name, out var exact)) return exact;
        const string dripstone = "pointed_dripstone_";
        if (name.StartsWith(dripstone, StringComparison.Ordinal)
            && names.TryGetValue(dripstone[..^1], out var spike))
        {
            var variant = name[dripstone.Length..];
            var (direction, part) = variant.StartsWith("up_", StringComparison.Ordinal)
                ? ("朝上", variant[3..]) : variant.StartsWith("down_", StringComparison.Ordinal)
                    ? ("朝下", variant[5..]) : ("", "");
            var shape = part switch
            {
                "tip" => "尖端", "tip_merge" => "相接尖端", "frustum" => "过渡段",
                "middle" => "中段", "base" => "基部", _ => ""
            };
            if (shape.Length != 0) return $"{spike}（{direction}・{shape}）";
        }
        var labels = new List<string>();
        while (true)
        {
            var (suffix, label) = Array.Find(TextureSuffixes, entry => name.EndsWith(entry.Suffix, StringComparison.Ordinal));
            if (suffix is null) return null;
            name = name[..^suffix.Length];
            labels.Insert(0, label);
            if (names.TryGetValue(name, out var block)) return $"{block}（{string.Join("・", labels)}）";
        }
    }
}
