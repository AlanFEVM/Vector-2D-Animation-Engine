namespace VectorAnimationEngine;

internal sealed record McParticleSettings
{
    public string Id { get; init; } = "flame";
    public int Delay { get; init; }
    public int Duration { get; init; } = 24;
    public int Seed { get; init; } = 1;
    public int Count { get; init; } = 16;
    public float Rate { get; init; } = 1;
    public float Size { get; init; } = 1;
    public float Speed { get; init; } = 1;
    public float Spread { get; init; } = 1;
    public float Gravity { get; init; } = 1;
    public int? TintArgb { get; init; }
    public bool Collision { get; init; } = true;
    public bool Cracks { get; init; }
    public bool Drop { get; init; }
    public int Stagger { get; init; }
    public float OffsetX { get; init; }
    public float OffsetY { get; init; }
}
