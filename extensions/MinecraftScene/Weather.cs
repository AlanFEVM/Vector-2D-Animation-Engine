using Vector2D.ExtensionContracts;

namespace MinecraftScene;

public sealed class Weather : ISurfaceEffectV2
{
    public IReadOnlyList<string> Textures { get; } = Array.AsReadOnly<string>([
        "environment/rain.png", "environment/snow.png", "particle/splash_0.png",
        "particle/splash_1.png", "particle/splash_2.png", "particle/splash_3.png"
    ]);

    public bool Blocks(string materialId, bool opaque) => opaque || materialId.EndsWith("glass", StringComparison.Ordinal)
        || materialId.EndsWith("_leaves", StringComparison.Ordinal) || materialId is "minecraft:water" or "minecraft:lava";

    public int Sample(EffectFrame frame, ReadOnlySpan<float> heights, Span<EffectTile> output)
        => SampleGrid(frame, heights, 32, 32, [], output);

    public int SampleGrid(EffectFrame frame, ReadOnlySpan<float> heights, float cellWidth, float cellHeight,
        ReadOnlySpan<(float Left, float Right, float Top)> surfaces, Span<EffectTile> output)
    {
        // WeatherEffectRenderer repeats U once per block and V every four blocks.
        // Group adjacent repeats on very wide views so the batch always covers the frame.
        if (output.IsEmpty || cellWidth <= 0 || cellHeight <= 0) return 0;
        var ticks = frame.Seconds * 20;
        var snow = frame.Mode == 2;
        var budget = snow ? output.Length : Math.Max(1, output.Length / 2);
        var width = cellWidth * Math.Max(1, MathF.Ceiling(frame.Width / cellWidth / budget));
        var written = 0;
        for (var i = 0; i * width < frame.Width && written < output.Length; i++)
        {
            var left = i * width;
            var u = snow ? Fraction(RandomUnit(i, 31) + ticks * .01 * Gaussian(i, 32)) : 0;
            var v = snow ? RandomUnit(i, 35) + ticks * (.001 * Gaussian(i, 36) - 1.0 / 512)
                : -(ticks + ((i * i * 3121 + i * 45238971) & 255)) * (3 + RandomUnit(i, 38)) / 32;
            output[written++] = new(snow ? 1 : 0, left, 0, Math.Min(width, frame.Width - left), frame.Height,
                cellWidth, cellHeight * 4, u, Fraction(v));
        }
        if (snow || (surfaces.IsEmpty && heights.IsEmpty)) return written;

        // ClientLevel samples exposed locations independently of the rain sheet. Replay
        // only the ticks in which a WaterDropParticle could still be above its origin.
        var tick = (int)Math.Floor(ticks);
        var attempts = surfaces.IsEmpty ? (int)Math.Ceiling(frame.Width / cellWidth / 3)
            : (surfaces.Length + 7) / 8;
        attempts = Math.Min(attempts, (output.Length - written) / 10);
        for (var age = 0; age < 10; age++)
        for (var i = 0; i < attempts && written < output.Length; i++)
        {
            var seed = unchecked((tick - age) * 65537 + i);
            float x, surface;
            if (surfaces.IsEmpty)
            {
                x = RandomUnit(seed, 1) * frame.Width;
                var column = Math.Min((int)(x / frame.Width * heights.Length), heights.Length - 1);
                surface = heights[column] * frame.Height;
            }
            else
            {
                var span = surfaces[Math.Min((int)(RandomUnit(seed, 6) * surfaces.Length), surfaces.Length - 1)];
                x = span.Left + RandomUnit(seed, 1) * (span.Right - span.Left);
                surface = span.Top;
            }
            if (surface <= 0 || surface > frame.Height) continue;
            var velocity = .1f + .2f * RandomUnit(seed, 2);
            var lift = 0f;
            var travel = 0f;
            var drift = (RandomUnit(seed, 3) - .5f) * .08f;
            for (var step = 0; step <= age; step++)
            {
                var fraction = step == age ? Fraction(ticks) : 1;
                velocity -= .06f;
                lift += velocity * fraction;
                travel += drift * fraction;
                velocity *= .98f;
                drift *= .98f;
            }
            if (lift < 0) continue;
            var size = .375f + RandomUnit(seed, 4) * .125f;
            // rain.json supplies four alternatives. The provider picks once at spawn.
            var texture = 2 + (int)(RandomUnit(seed, 5) * 4);
            output[written++] = new(texture, x + (travel - size / 2) * cellWidth, surface - (lift + size) * cellHeight,
                size * cellWidth, size * cellHeight, size * cellWidth, size * cellHeight);
        }
        return written;
    }

    private static double Gaussian(int column, int salt) => Math.Sqrt(-2 * Math.Log(1 - RandomUnit(column, salt)))
        * Math.Cos(Math.Tau * RandomUnit(column, salt + 1));

    private static float Fraction(double value) => (float)(value - Math.Floor(value));

    private static float RandomUnit(int x, int y)
    {
        var hash = unchecked((uint)x * 0x9e3779b9u + (uint)y * 0x85ebca6bu + 0x2c1b3c6du);
        hash ^= hash >> 16;
        hash = unchecked(hash * 0x7feb352du);
        hash ^= hash >> 15;
        return (hash >> 8) / 16777216f;
    }
}
