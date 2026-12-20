namespace Vector2D.ExtensionContracts;

// V1 is immutable. New capabilities get their own interfaces so existing binaries keep loading.
public readonly record struct EffectFrame(int Mode, float Width, float Height, double Seconds);

// A line from (X,Y) to (EndX,EndY). Coincident endpoints draw a square of the given size.
public readonly record struct EffectMark(float X, float Y, float EndX, float EndY, float Size, int Argb);

public interface ISurfaceEffectV1
{
    bool Blocks(string materialId, bool opaque);

    // Stateless, safe for concurrent preview and export. Heights are sampled left to right in
    // fractions of frame height. Positive infinity denotes open space. Return the number of marks written.
    int Sample(EffectFrame frame, ReadOnlySpan<float> heights, Span<EffectMark> output);
}

// Fill the destination rectangle with a repeating texture. U and V are the normalized
// coordinates at its top left. A single repeat with zero offsets draws a sprite.
public readonly record struct EffectTile(int Texture, float X, float Y, float Width, float Height,
    float RepeatWidth, float RepeatHeight, float U = 0, float V = 0);

public interface ISurfaceEffectV2
{
    // Relative PNG paths, in texture index order. The host resolves these once per binding.
    IReadOnlyList<string> Textures { get; }
    bool Blocks(string materialId, bool opaque);

    // Same normalized, read-only surface as V1. The host clips tiles to the surface.
    int Sample(EffectFrame frame, ReadOnlySpan<float> heights, Span<EffectTile> output);

    // Optional grid input. Cell dimensions and exposed horizontal spans are in frame units.
    // Multiple spans may overlap in X. Keep the original entry point for existing V2 binaries.
    int SampleGrid(EffectFrame frame, ReadOnlySpan<float> heights, float cellWidth, float cellHeight,
        ReadOnlySpan<(float Left, float Right, float Top)> surfaces, Span<EffectTile> output)
        => Sample(frame, heights, output);
}
