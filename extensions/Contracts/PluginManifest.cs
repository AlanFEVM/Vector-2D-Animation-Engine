using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Vector2D.ExtensionContracts;

/// <summary>Version 1 has no executable entry point. The editor renders and executes these declarations.</summary>
public sealed record PluginManifest
{
    public required int ApiVersion { get; init; }
    public required string Id { get; init; }
    public required string Version { get; init; }
    public required string Name { get; init; }
    public string NameZh { get; init; } = "";
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public string DescriptionZh { get; init; } = "";
    public string[] Images { get; init; } = [];
    public string[] Colors { get; init; } = [];
    public PluginCommand[] Commands { get; init; } = [];

    [JsonIgnore] public IEnumerable<string> Files => Images;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8,
        WriteIndented = true
    };

    public byte[] ToJson()
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(this, Options);
        Parse(data);
        return data;
    }

    public static PluginManifest Parse(byte[] data)
    {
        if (data.Length > 65536) throw new InvalidDataException("plugin.json exceeds 64 KiB.");
        try
        {
            var offset = data.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
            using var json = JsonDocument.Parse(data.AsMemory(offset), new JsonDocumentOptions { MaxDepth = 8 });
            CheckKeys(json.RootElement);
            var plugin = json.Deserialize<PluginManifest>(Options) ?? throw new InvalidDataException("Missing plugin.json object.");
            plugin.Validate();
            return plugin;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid plugin.json: " + error.Message, error);
        }
    }

    private static void CheckKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) CheckKeys(item);
        if (element.ValueKind != JsonValueKind.Object) return;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!keys.Add(property.Name) || property.Name == "files")
                throw new InvalidDataException("Duplicate or reserved field: " + property.Name);
            CheckKeys(property.Value);
        }
    }

    private static bool ValidText(string? value, int limit, bool required = false) =>
        value is not null && value.Length <= limit && (!required || !string.IsNullOrWhiteSpace(value))
        && !value.Any(c => char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069');

    private static bool ValidFileStem(string value) =>
        Regex.IsMatch(value, @"\A[a-z0-9](?:[a-z0-9._-]*[a-z0-9])?\z")
        && !value.Contains("..", StringComparison.Ordinal)
        && !Regex.IsMatch(value, @"\A(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|\z)");

    private void Validate()
    {
        if (ApiVersion != 1) throw new InvalidDataException("Unsupported plugin API. Expected apiVersion 1.");
        if (Id is not { Length: >= 1 and <= 64 } || !ValidFileStem(Id) || Id is "minecraft-scene" or "minecraftscene")
            throw new InvalidDataException("Invalid or reserved plugin id.");
        if (!System.Version.TryParse(Version, out var version) || version.Build < 0 || version.ToString(3) != Version)
            throw new InvalidDataException("Expected version major.minor.patch.");
        if (!ValidText(Name, 64, true) || !ValidText(NameZh, 64) || !ValidText(Author, 80)
            || !ValidText(Description, 512) || !ValidText(DescriptionZh, 512))
            throw new InvalidDataException("Invalid name, author or description.");
        if (Images is not { Length: <= 64 } || Colors is not { Length: <= 64 } || Commands is not { Length: <= 16 }
            || Images.Length + Colors.Length + Commands.Length == 0)
            throw new InvalidDataException("Expected 1 or more contributions, up to 64 images, 64 colors and 16 commands.");
        if (Images.Distinct().Count() != Images.Length || Images.Any(file => file is not { Length: >= 5 and <= 64 }
            || !file.EndsWith(".png", StringComparison.Ordinal) || !ValidFileStem(file[..^4])))
            throw new InvalidDataException("Invalid or duplicate PNG filename.");
        if (Colors.Any(color => color is null || !Regex.IsMatch(color, @"\A#[0-9a-fA-F]{6}\z")))
            throw new InvalidDataException("Expected #RRGGBB.");
        var ids = new HashSet<string>();
        foreach (var command in Commands)
        {
            if (command is null || !ValidText(command.Id, 48, true) || !ValidFileStem(command.Id) || !ids.Add(command.Id)
                || !ValidText(command.Title, 64, true) || !ValidText(command.TitleZh, 64)
                || !ValidText(command.Input, 64) || !ValidText(command.InputZh, 64)
                || !ValidText(command.DefaultText, 80) || !ValidText(command.Contains, 80)
                || !ValidText(command.Template, 160) || command.Scope is not ("all" or "active"))
                throw new InvalidDataException("Invalid command identity, scope or field.");
            var tokens = Regex.Replace(command.Template, @"\{(text|name|index)\}", "");
            if (tokens.Contains('{') || tokens.Contains('}')
                || command.Template.Contains("{text}") != (command.Input.Length > 0)
                || (command.Input.Length == 0 && (command.DefaultText.Length > 0 || command.InputZh.Length > 0))
                || !(command.Action switch
                {
                    "renameLayers" => !string.IsNullOrWhiteSpace(command.Template),
                    "createLayer" => !string.IsNullOrWhiteSpace(command.Template) && command.Contains == ""
                        && command.Scope == "all" && !command.Template.Contains("{name}") && !command.Template.Contains("{index}"),
                    "showLayers" or "hideLayers" => command.Template == "",
                    _ => false
                }))
                throw new InvalidDataException("Invalid action or template: " + command.Id);
        }
    }
}

public sealed record PluginCommand
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string TitleZh { get; init; } = "";
    public required string Action { get; init; }
    public string Scope { get; init; } = "all";
    public string Contains { get; init; } = "";
    public string Template { get; init; } = "";
    public string Input { get; init; } = "";
    public string InputZh { get; init; } = "";
    public string DefaultText { get; init; } = "";
}
