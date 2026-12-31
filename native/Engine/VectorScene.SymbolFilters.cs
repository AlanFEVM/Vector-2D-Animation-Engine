namespace VectorAnimationEngine;

internal sealed partial class VectorScene
{
    // Derived instance groups use stable layer ids, so layer reordering cannot move an effect.
    private readonly Dictionary<string, SymbolFilters> _layerSymbolFilters = new(StringComparer.Ordinal);
    private bool? _hasAdditiveGlow;
    private bool? _colorTransformsOnly;
    private bool? _hasNativeGlow;
    private int _effectLayerHint;

    // Updating the color matrix of an existing filter cannot change this
    // classification. Invalidate it on stack replacement and snapshot load.
    internal bool HasOnlyColorTransforms => !HasSymbolFilters
        || (_colorTransformsOnly ??= _layerSymbolFilters.Values.All(static f => !f.HasEffectsBeyondColorTransform));

    // A quantized Flash glow still goes through the local filter compositor.
    // A positive dictionary match may refer to a removed layer. The renderer
    // must still check live layers and the emitter count before batching.
    internal bool MayHaveNativeGlow => HasSymbolFilters
        && (_hasNativeGlow ??= _layerSymbolFilters.Values.Any(static f => f.Glow is { Enabled: true, QuantizedBlur: false }));

    // Both planar color eligibility and local effects often stop on the same
    // sparse filter. Recheck its current ID and stack before using the hint.
    internal bool HasLiveLayerEffect(Func<SymbolFilters, bool> matches)
    {
        if (HasOnlyColorTransforms) return false;
        int hint = _effectLayerHint;
        if ((uint)hint < (uint)LayerCount && Matches(hint)) return true;
        for (int layer = 0; layer < LayerCount; layer++)
        {
            if (layer == hint || !Matches(layer)) continue;
            _effectLayerHint = layer;
            return true;
        }
        return false;

        bool Matches(int layer) => _layerSymbolFilters.TryGetValue(LayerIds[layer], out var filters) && matches(filters);
    }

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
        _hasAdditiveGlow = _colorTransformsOnly = _hasNativeGlow = null;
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
        _hasAdditiveGlow = _colorTransformsOnly = _hasNativeGlow = null;
        _layerSymbolFilters.Clear();
        foreach (var (id, filters) in snapshot.LayerSymbolFilters ?? [])
        {
            if (!filters.IsValid || !LayerIds.Contains(id, StringComparer.Ordinal))
                throw new InvalidDataException("A symbol filter group in the scene snapshot is invalid.");
            if (filters.HasEnabled) _layerSymbolFilters.Add(id, filters);
        }
    }
}
