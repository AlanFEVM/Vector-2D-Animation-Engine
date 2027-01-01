namespace VectorAnimationEngine;

// The ordinary bitmap Cels remain playable without the extension. These immutable
// values describe how to regenerate them when the effect is edited.
internal sealed record McParticleEffect(
    McParticleSettings Settings, int StartFrame, PointF Origin, float CellSize,
    string? TextureId, string? InstanceId, int Depth)
{
    internal const int MaxColliders = 4096;
    public string? ContentStamp { get; init; }
    public string? ArtworkLayerId { get; init; }

    private static bool Coordinate(float value) =>
        float.IsFinite(value) && Math.Abs(value) <= SceneShotSettings.MaximumPosition;

    internal static bool ValidCollider(RectangleF bounds) =>
        bounds.Width > 0 && bounds.Height > 0
        && Coordinate(bounds.Left) && Coordinate(bounds.Top)
        && Coordinate(bounds.Right) && Coordinate(bounds.Bottom);

    private static bool ValidReference(string? id) =>
        id is null || id is { Length: > 0 and <= 128 } && !string.IsNullOrWhiteSpace(id) && !id.Contains('\0');

    internal bool IsValid() =>
        Settings is { Id.Length: > 0 and <= 80, Delay: >= 0 and <= 600, Duration: >= 1 and <= 600,
            Stagger: >= 0 and <= 60, Count: >= 1 and <= 128, Seed: >= 1 and <= 999999,
            Rate: >= .1f and <= 5, Size: >= .1f and <= 5, Speed: >= 0 and <= 5,
            Gravity: >= 0 and <= 5, Spread: >= 0 and <= 5,
            OffsetX: >= -1000 and <= 1000, OffsetY: >= -1000 and <= 1000 }
        && Settings.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
        && StartFrame >= 0 && (long)StartFrame + Settings.Delay + Settings.Duration < int.MaxValue
        && Coordinate(Origin.X) && Coordinate(Origin.Y)
        && CellSize is > 0 and <= SceneShotSettings.MaximumPosition
        && Depth is >= -1 and <= 64_000_000
        && ValidReference(TextureId) && ValidReference(InstanceId) && ValidReference(ArtworkLayerId)
        && (InstanceId is null || ArtworkLayerId is null)
        && (ContentStamp is null || ContentStamp.Length == 64 && ContentStamp.All(char.IsAsciiHexDigit));

    internal static void ValidateSnapshot(SceneLayerSnapshot snapshot, IReadOnlySet<string>? imageIds = null)
    {
        if (snapshot.ParticleColliders is not { Length: <= MaxColliders }
            || !snapshot.ParticleColliders.All(ValidCollider))
            throw new InvalidDataException("Invalid particle collision bounds.");

        HashSet<string>? artwork = null;
        foreach (var layer in snapshot.Layers)
        {
            if (layer?.Particle is not { } effect) continue;
            if (effect.ArtworkLayerId is { } source)
            {
                artwork ??= snapshot.Layers.Where(l => l is { Kind: SceneLayerKind.Content, Particle: null })
                    .Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
                if (!artwork.Contains(source)) throw new InvalidDataException("Invalid particle artwork binding.");
            }
            if (layer.Kind != SceneLayerKind.Content || !effect.IsValid()
                || imageIds is not null && (effect.TextureId is { } texture && !imageIds.Contains(texture)
                    || effect.InstanceId is { } target && !snapshot.InstanceLayerIds.ContainsKey(target)))
                throw new InvalidDataException($"Invalid particle metadata on layer '{layer.Id}'.");
        }
    }

    // Keep references in undo history so restoring a deleted source reattaches it.
    // Durable snapshots cannot keep dangling references. A missing source texture
    // leaves a regular frame-by-frame layer, and a missing target detaches motion.
    internal McParticleEffect? ForProjectSnapshot(
        IReadOnlySet<string> imageIds, IReadOnlyDictionary<string, string> instanceLayers)
    {
        if (TextureId is { } texture && !imageIds.Contains(texture)) return null;
        return InstanceId is { } target && !instanceLayers.ContainsKey(target)
            ? this with { InstanceId = null } : this;
    }
}
