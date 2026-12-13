namespace VectorAnimationEngine;

/// <summary>
/// Payload of a single placed bitmap object. Kept small: the pixel data lives once in
/// the managed image asset, and every placed object only points at it. That keeps a
/// symbol with the same image used twenty times from storing twenty copies.
/// </summary>
internal sealed class BitmapObjectData
{
    public string ImageAssetId { get; init; } = "";

    // Scene block projection identity; older projects used its complement for shadow objects.
    public long? BlockGridKey { get; init; }

    // Detached terrain still needs the same shared pixel edges as the source grid.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AlignTileEdges { get; init; }

    internal bool UsesAlignedTileEdges => BlockGridKey.HasValue || AlignTileEdges;

    // Packed top-left, top-right, bottom-left, bottom-right darkness (0 = unchanged).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public uint ShadowCorners { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public uint WarmLightCorners { get; init; }

    // Optional Minecraft grass/foliage tint; null preserves legacy untinted objects.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? BiomeTintArgb { get; init; }

    // Grass block sides tint only the grass overlay, not the dirt in the base texture.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool BiomeTintGrassSide { get; init; }

    // Values 0–3 are legacy flips. Values 4–19 encode wrapped offsets on a 4×4 grid.
    internal const int FirstLeafTextureOffset = 4;
    private const int LastLeafTextureOffset = FirstLeafTextureOffset + 15;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte LeafTextureVariant { get; init; }

    /// <summary>
    /// Object size in vector units the image should cover. Derived from the asset import
    /// settings at placement time and re-derived when those settings change.
    /// </summary>
    public SizeF PlacedSize { get; init; }

    // Normalized image coordinates; null means the whole image, empty means erased.
    public PointF[][]? VisibleContours { get; init; }

    // Editable texture fill: marquee/lasso may detach a clipped region while
    // retaining the original asset and its pixel-to-world mapping.
    public bool IsBrokenApart { get; init; }

    public bool IsValid =>
        (VisibleContours is null || (VisibleContours.Length <= 65536
            && VisibleContours.All(contour => contour is { Length: >= 3 }
                && contour.All(point => float.IsFinite(point.X) && float.IsFinite(point.Y)))))
        &&
        !string.IsNullOrWhiteSpace(ImageAssetId)
        && ImageAssetId.Length <= 128
        && ImageAssetId.IndexOf('\0') < 0
        && (BiomeTintArgb is { } tint ? (uint)tint >> 24 == 0xff : !BiomeTintGrassSide)
        && LeafTextureVariant <= LastLeafTextureOffset
        && float.IsFinite(PlacedSize.Width)
        && float.IsFinite(PlacedSize.Height)
        && PlacedSize.Width >= 1
        && PlacedSize.Height >= 1;

    public BitmapObjectData WithPlacedSize(SizeF placedSize) =>
        placedSize == PlacedSize ? this : WithAppearance(ShadowCorners, WarmLightCorners, LeafTextureVariant, placedSize);

    // Full images have only init-only scalar values and an immutable asset ID. A clipped
    // image also owns editable arrays, which cannot be shared across objects or undo states.
    internal BitmapObjectData ForNewOwner() => VisibleContours is null
        ? this
        : WithAppearance(ShadowCorners, WarmLightCorners, LeafTextureVariant);

    internal long EstimateMemoryBytes()
    {
        var bytes = 64L + (string.IsNullOrEmpty(ImageAssetId) ? 0 : 26L + ImageAssetId.Length * 2L);
        if (VisibleContours is not { } contours) return bytes;
        bytes += 24L + contours.Length * IntPtr.Size;
        foreach (var contour in contours) bytes += 24L + contour.Length * 8L;
        return bytes;
    }

    internal BitmapObjectData AsIndependentArtwork(string imageAssetId, bool alignTileEdges = false) =>
        WithAppearance(ShadowCorners, WarmLightCorners, LeafTextureVariant,
            imageAssetId: imageAssetId, detachFromBlockGrid: true, alignTileEdges: alignTileEdges);

    internal BitmapObjectData WithAppearance(uint shadows, uint warmth, byte leafTextureVariant, SizeF? placedSize = null,
        string? imageAssetId = null, bool detachFromBlockGrid = false, bool alignTileEdges = false)
    {
        if (VisibleContours is null && !detachFromBlockGrid && !alignTileEdges && imageAssetId is null
            && placedSize is null && shadows == ShadowCorners && warmth == WarmLightCorners
            && leafTextureVariant == LeafTextureVariant) return this;

        return new BitmapObjectData
        {
            ImageAssetId = imageAssetId ?? ImageAssetId,
            BlockGridKey = detachFromBlockGrid ? null : BlockGridKey,
            AlignTileEdges = AlignTileEdges || alignTileEdges || detachFromBlockGrid && BlockGridKey.HasValue,
            ShadowCorners = shadows,
            WarmLightCorners = warmth,
            BiomeTintArgb = BiomeTintArgb,
            BiomeTintGrassSide = BiomeTintGrassSide,
            LeafTextureVariant = leafTextureVariant,
            VisibleContours = VisibleContours?.Select(contour => contour.ToArray()).ToArray(),
            IsBrokenApart = IsBrokenApart,
            PlacedSize = placedSize ?? PlacedSize
        };
    }
}
