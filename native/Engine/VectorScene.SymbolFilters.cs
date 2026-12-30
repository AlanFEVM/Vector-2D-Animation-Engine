namespace VectorAnimationEngine;

internal sealed partial class VectorScene
{
    // Derived instance groups use stable layer ids, so layer reordering cannot move an effect.
    private readonly Dictionary<string, SymbolFilters> _layerSymbolFilters = new(StringComparer.Ordinal);
    private bool? _hasAdditiveGlow;

    public bool HasSymbolFilters => _layerSymbolFilters.Count != 0;
    internal bool HasAdditiveGlow => HasSymbolFilters
        && (_hasAdditiveGlow ??= _layerSymbolFilters.Values.Any(static filters => filters.UsesAdditiveGlow));
    public bool RequiresIsolatedLayerCompositing => HasNonNormalLayerBlendModes || HasSymbolFilters;

    internal SymbolFilters GetLayerSymbolFilters(int layer) =>
        (uint)layer < LayerIds.Length && _layerSymbolFilters.TryGetValue(LayerIds[layer], out var filters)
            ? filters : default;

    internal void SetLayerSymbolFilters(int layer, SymbolFilters filters)
    {
        if ((uint)layer >= LayerCount) throw new ArgumentOutOfRangeException(nameof(layer));
        if (!filters.IsValid) throw new ArgumentOutOfRangeException(nameof(filters));
        if (GetLayerSymbolFilters(layer) == filters) return;
        _hasAdditiveGlow = null;
        if (filters.HasEnabled) _layerSymbolFilters[LayerIds[layer]] = filters;
        else _layerSymbolFilters.Remove(LayerIds[layer]);
        GeometryRevision++;
    }

    internal bool UpdateLayerColorTransform(int layer, SymbolFlashColorTransform color)
    {
        var filters = GetLayerSymbolFilters(layer);
        if (!filters.ColorTransform.Enabled || !color.Enabled || !color.IsValid)
            throw new ArgumentOutOfRangeException(nameof(color));
        if (filters.ColorTransform == color) return false;
        _layerSymbolFilters[LayerIds[layer]] = filters with { ColorTransform = color };
        unchecked { LayerPresentationRevision++; }
        return true;
    }

    private void RestoreLayerSymbolFilters(VectorSceneSnapshot snapshot)
    {
        _hasAdditiveGlow = null;
        _layerSymbolFilters.Clear();
        foreach (var (id, filters) in snapshot.LayerSymbolFilters ?? [])
        {
            if (!filters.IsValid || !LayerIds.Contains(id, StringComparer.Ordinal))
                throw new InvalidDataException("A symbol filter group in the scene snapshot is invalid.");
            if (filters.HasEnabled) _layerSymbolFilters.Add(id, filters);
        }
    }
}
