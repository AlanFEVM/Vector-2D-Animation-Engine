using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VectorAnimationEngine;

internal enum EnvironmentDimension { Overworld, Nether, End }
internal enum EnvironmentWeather { Clear, Rain, Snow, Thunder }

// Canvas data stays readable even in builds without the extension editor.
internal sealed record SceneEnvironmentSettings
{
    public EnvironmentDimension Dimension { get; init; }
    public EnvironmentWeather Weather { get; init; }
    public int Minutes { get; init; } = 720;
    public bool AutoCycle { get; init; }
    public float TimeScale { get; init; } = 1;
    public bool Sun { get; init; } = true;
    public bool Moon { get; init; } = true;
    public bool Stars { get; init; } = true;
    public bool Glow { get; init; } = true;
    public int MoonPhase { get; init; }
    public int Horizon { get; init; } = 65;
    public int SunSize { get; init; } = 100;
    public int MoonSize { get; init; } = 100;
    public bool Clouds { get; init; } = true;
    public int CloudHeight { get; init; } = 23;
    public int CloudSize { get; init; } = 100;
    public int CloudThickness { get; init; } = 100;
    public int CloudOpacity { get; init; } = 85;
    public float CloudSpeed { get; init; } = 1;
    public int Pitch { get; init; } = 15;
    public int Yaw { get; init; }
    public int Parallax { get; init; } = 5;
    public ImmutableSortedDictionary<int, int> TimeKeys { get; init; } = ImmutableSortedDictionary<int, int>.Empty;

    internal bool IsAnimated => Dimension == EnvironmentDimension.Overworld
        && (Weather != EnvironmentWeather.Clear || Clouds && CloudOpacity > 0 && CloudSpeed != 0
            || TimeKeys.Count > 1 || TimeKeys.IsEmpty && AutoCycle);

    // Evaluate from the playhead so seeks, reverse scrubbing and offline renders agree.
    internal double SampleMinutes(double frame, double seconds)
    {
        if (TimeKeys.Count == 0)
            return AutoCycle ? (Minutes + seconds * TimeScale * 1.2) % 1440 : Minutes;

        KeyValuePair<int, int>? previous = null;
        foreach (var key in TimeKeys)
        {
            if (frame <= key.Key)
            {
                if (previous is not { } start) return key.Value;
                var span = (key.Value - start.Value + 1440) % 1440;
                return (start.Value + span * ((frame - start.Key) / (key.Key - start.Key))) % 1440;
            }
            previous = key;
        }
        return previous?.Value ?? Minutes;
    }

    [JsonIgnore]
    public bool IsValid => Enum.IsDefined(Dimension) && Enum.IsDefined(Weather)
        && Minutes is >= 0 and < 1440 && TimeScale is >= 0.1f and <= 1000
        && MoonPhase is >= 0 and <= 7 && Horizon is >= 0 and <= 100
        && SunSize is >= 10 and <= 300 && MoonSize is >= 10 and <= 300
        && CloudHeight is >= 0 and <= 100 && CloudSize is >= 25 and <= 400
        && CloudThickness is >= 0 and <= 300 && CloudOpacity is >= 0 and <= 100
        && CloudSpeed is >= -20 and <= 20 && Pitch is >= 0 and <= 90 && Yaw is >= -180 and <= 180
        && Parallax is >= 0 and <= 100 && TimeKeys is not null
        && TimeKeys.All(pair => pair.Key >= 0 && pair.Value is >= 0 and < 1440);
}
