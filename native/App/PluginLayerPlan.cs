using System.Globalization;
using System.Text.RegularExpressions;
using Vector2D.ExtensionContracts;

namespace VectorAnimationEngine;

internal sealed record PluginLayer(string Id, string Name, bool Visible, bool Locked, bool Active);
internal sealed record PluginLayerEdit(PluginLayer? Source, string Name, bool Visible);

internal static class PluginLayerPlan
{
    internal static PluginLayer[] Read(VectorScene drawing) =>
        Enumerable.Range(0, drawing.LayerCount).Select(i => new PluginLayer(
            drawing.LayerIds[i], drawing.LayerNames[i], drawing.LayerVisible[i],
            drawing.IsLayerEffectivelyLocked(i), i == drawing.ActiveLayer)).ToArray();

    internal static PluginLayer[] Read(SceneDefinition scene) =>
        scene.Layers.Select(layer => new PluginLayer(layer.Id, layer.Name, layer.Visible,
            false, layer.Id == scene.ActiveLayerId)).ToArray();

    internal static PluginLayerEdit[] Build(PluginCommand command, string input, PluginLayer[] layers)
    {
        if (command.Action == "createLayer")
            return [new(null, Expand(command.Template, input, "", 0), true)];

        var edits = new List<PluginLayerEdit>();
        int index = 0;
        foreach (var layer in layers)
        {
            if (layer.Locked || command.Scope == "active" && !layer.Active
                || !layer.Name.Contains(command.Contains, StringComparison.OrdinalIgnoreCase)) continue;
            index++;
            var edit = command.Action switch
            {
                "renameLayers" => new PluginLayerEdit(layer, Expand(command.Template, input, layer.Name, index), layer.Visible),
                "showLayers" => new PluginLayerEdit(layer, layer.Name, true),
                "hideLayers" => new PluginLayerEdit(layer, layer.Name, false),
                _ => throw new InvalidDataException("Unknown plugin action.")
            };
            if (layer.Name != edit.Name || layer.Visible != edit.Visible) edits.Add(edit);
        }
        return edits.ToArray();
    }

    private static string Expand(string template, string input, string name, int index)
    {
        // Expand once. A layer name or user input may itself contain a literal "{index}".
        var value = Regex.Replace(template, @"\{(name|text|index)\}", match => match.Value switch
        {
            "{text}" => input,
            "{name}" => name,
            _ => index.ToString(CultureInfo.InvariantCulture)
        }).Trim();
        if (value.Length is 0 or > 80 || value.Any(char.IsControl))
            throw new InvalidDataException(UiLocalization.T("Layer names must contain 1 to 80 characters."));
        return value;
    }
}
