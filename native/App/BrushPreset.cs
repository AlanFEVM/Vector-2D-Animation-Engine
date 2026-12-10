namespace VectorAnimationEngine;

internal sealed record BrushPreset(string? Name, decimal SizePoints, BrushPresetSettings? Settings = null);

internal sealed record BrushPresetSettings(
    ToolMode Tool,
    BrushTipPreset? Tip,
    int Frequency,
    bool Continuous,
    int Smoothing,
    PressureBrushOptions? Pressure,
    MixingBrushSettings? Mixing);

internal sealed record BrushTipPreset(
    string Name,
    bool SoftRound,
    TraditionalBrushTipKind Kind,
    int WidthPercent,
    int DirectionDegrees,
    int Hardness,
    float[]? Mask);
