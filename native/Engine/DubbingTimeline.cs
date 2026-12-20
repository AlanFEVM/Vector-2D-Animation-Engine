using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

// Positions and trims are sample offsets, including after a frame-rate change.
// Source data is owned once and shared read-only by splits, history and restart snapshots.
internal sealed record DubbingSource(Guid Id, string Name, ReadOnlyMemory<byte> Pcm, bool InLibrary = false);
internal sealed record DubbingClip(Guid Id, Guid SourceId, int Start, int Offset, int Length)
{
    internal int End => Start + Length;
}

internal sealed record DubbingTrack(Guid Id, string Name, int Volume, bool Muted, bool Solo,
    ImmutableArray<DubbingClip> Clips)
{
    internal static DubbingTrack Create(string name) => new(Guid.NewGuid(), name, 100, false, false, []);
}

internal sealed record DubbingTimeline(ImmutableArray<DubbingTrack> Tracks, ImmutableArray<DubbingSource> Sources)
{
    internal static readonly DubbingTimeline Empty = new([], []);
    internal const int Rate = 44100;
    internal const int MaxSamples = 30 * 60 * Rate;
    internal const int MaxSourceBytes = 32 * 1024 * 1024;
    internal const int MaxTotalBytes = 256 * 1024 * 1024;
    internal const int MaxTracks = 64;
    internal const int MaxClips = 4096;

    internal long ByteCount => Sources.Sum(source => (long)source.Pcm.Length);
    internal int End => Tracks.SelectMany(track => track.Clips).Max(clip => (int?)clip.End) ?? 0;
    internal static int FrameSample(int frame, decimal fps) =>
        (int)Math.Clamp(decimal.Round(frame * (decimal)Rate / fps, MidpointRounding.AwayFromZero), 0, MaxSamples);
    internal static int SampleFrame(int sample, decimal fps) =>
        (int)decimal.Round(sample * fps / Rate, MidpointRounding.AwayFromZero);

    // Pointer snapping uses the nearest boundary. During playback show the
    // exposure containing the sample, including rounded fractional-FPS boundaries.
    internal static int FrameAtSample(int sample, decimal fps)
    {
        var nearest = SampleFrame(sample, fps);
        return nearest > 0 && sample < FrameSample(nearest, fps) ? nearest - 1 : nearest;
    }

    internal static DubbingTimeline Validate(DubbingTimeline? value)
    {
        static bool NameValid(string? name) =>
            name is { Length: <= 256 } && !string.IsNullOrWhiteSpace(name) && !name.Any(char.IsControl);

        if (value is null || value.Sources.IsDefault || value.Tracks.IsDefault ||
            value.Tracks.Length > MaxTracks || value.Sources.Length > MaxClips)
            throw new InvalidDataException("Invalid audio timeline.");
        var ids = new HashSet<Guid> { Guid.Empty };
        var sources = new Dictionary<Guid, int>();
        var used = new HashSet<Guid>();
        foreach (var source in value.Sources)
        {
            if (source is null || !ids.Add(source.Id) || !NameValid(source.Name) ||
                source.Pcm.Length is < 2 or > MaxSourceBytes || source.Pcm.Length % 2 != 0)
                throw new InvalidDataException("Invalid audio source.");
            sources.Add(source.Id, source.Pcm.Length / 2);
            if (source.InLibrary) used.Add(source.Id);
        }
        if (value.ByteCount > MaxTotalBytes) throw new InvalidDataException("Scene audio exceeds 256 MiB.");
        var count = 0;
        foreach (var track in value.Tracks)
        {
            if (track is null || !NameValid(track.Name) || !ids.Add(track.Id) ||
                track.Volume is < 0 or > 200 || track.Clips.IsDefault || track.Clips.Length > MaxClips - count)
                throw new InvalidDataException("Invalid audio track.");
            count += track.Clips.Length;
            var previousEnd = 0;
            foreach (var clip in track.Clips)
            {
                if (clip is null || !ids.Add(clip.Id) || !sources.TryGetValue(clip.SourceId, out var samples) ||
                    clip.Start < 0 || clip.Length <= 0 || clip.Offset < 0 || clip.Offset > samples - clip.Length ||
                    clip.Start > MaxSamples - clip.Length)
                    throw new InvalidDataException("Invalid audio clip or time outside the 30 minute range.");
                if (clip.Start < previousEnd)
                    throw new InvalidDataException("Clips overlap. Choose another track or move the clip.");
                previousEnd = clip.End;
                used.Add(clip.SourceId);
            }
        }
        if (used.Count != sources.Count) throw new InvalidDataException("Unused audio source.");
        return value;
    }

    internal DubbingTimeline WithTracks(ImmutableArray<DubbingTrack> tracks)
    {
        var used = tracks.SelectMany(track => track.Clips).Select(clip => clip.SourceId).ToHashSet();
        return Validate(new(tracks, Sources.Where(source => source.InLibrary || used.Contains(source.Id)).ToImmutableArray()));
    }

    internal DubbingTimeline Replace(DubbingTrack track)
    {
        var previous = Tracks.First(item => item.Id == track.Id);
        return WithTracks(Tracks.Replace(previous, track with { Clips = track.Clips.OrderBy(c => c.Start).ToImmutableArray() }));
    }

    internal DubbingTimeline AddClip(Guid? trackId, string trackName, string name, int start, byte[] pcm, out Guid clipId)
    {
        if (pcm.Length is < 2 or > MaxSourceBytes || pcm.Length % 2 != 0 || ByteCount + pcm.Length > MaxTotalBytes)
            throw new InvalidDataException("Audio is empty or exceeds the scene limit.");
        var source = new DubbingSource(Guid.NewGuid(), name, pcm.ToArray());
        return (this with { Sources = Sources.Add(source) }).PlaceSource(trackId, trackName, source, start, out clipId);
    }

    internal DubbingTimeline PlaceSource(Guid? trackId, string trackName, DubbingSource source, int start, out Guid clipId)
    {
        var clip = new DubbingClip(Guid.NewGuid(), source.Id, start, 0, source.Pcm.Length / 2);
        clipId = clip.Id;
        var track = Tracks.FirstOrDefault(item => item.Id == trackId);
        var tracks = Tracks;
        if (track is null || track.Clips.Any(item => item.Start < clip.End && clip.Start < item.End))
        {
            track = DubbingTrack.Create(trackName);
            tracks = tracks.Add(track);
        }
        return Validate(new(tracks.Replace(track, track with
        {
            Clips = track.Clips.Add(clip).OrderBy(item => item.Start).ToImmutableArray()
        }), Sources));
    }

    internal DubbingTimeline Split(DubbingTrack track, DubbingClip clip, int at)
    {
        if (at <= clip.Start || at >= clip.End) return this;
        var left = at - clip.Start;
        return Replace(track with
        {
            Clips = track.Clips.Replace(clip, clip with { Length = left }).Add(
                new(Guid.NewGuid(), clip.SourceId, at, clip.Offset + left, clip.Length - left))
        });
    }

    internal DubbingTimeline EditClip(Guid fromId, DubbingClip clip, Guid toId)
    {
        var origin = Tracks.FirstOrDefault(track => track.Id == fromId);
        var to = Tracks.FirstOrDefault(track => track.Id == toId);
        var original = origin?.Clips.FirstOrDefault(item => item.Id == clip.Id);
        if (origin is null || to is null || original is null || original.SourceId != clip.SourceId)
            throw new InvalidDataException("Invalid audio clip or time outside the 30 minute range.");
        if (origin == to && clip == original) return this;
        var without = origin with { Clips = origin.Clips.Remove(original) };
        if (origin == to) to = without;
        var moved = to with { Clips = to.Clips.Add(clip).OrderBy(item => item.Start).ToImmutableArray() };
        return WithTracks(Tracks.Replace(origin, without).Replace(to, moved));
    }

    private IEnumerable<(DubbingClip Clip, int Gain)> AudibleClips(int first, int end)
    {
        var solo = Tracks.Any(track => track.Solo);
        foreach (var track in Tracks)
        {
            if (track.Muted || track.Volume == 0 || solo && !track.Solo) continue;
            foreach (var clip in track.Clips)
            {
                if (clip.Start >= end) break;
                if (clip.End > first) yield return (clip, track.Volume);
            }
        }
    }

    internal bool IsAudible(int first, int end) => first < end && AudibleClips(first, end).Any();

    internal byte[] Mix(int first, int end, CancellationToken cancellation = default)
    {
        if (first < 0 || end < first || end > MaxSamples) throw new ArgumentOutOfRangeException(nameof(end));
        var bytes = new byte[(end - first) * 2];
        var output = MemoryMarshal.Cast<byte, short>(bytes);
        var sources = Sources.ToDictionary(item => item.Id);
        // Bound working storage and clamp once after summing all voices.
        var sums = new int[Math.Min(8192, output.Length)];
        var voices = AudibleClips(first, end).OrderBy(item => item.Clip.Start).ToArray();
        var head = 0;
        for (var position = first; position < end; position += sums.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            var limit = Math.Min(position + sums.Length, end);
            Array.Clear(sums);
            while (head < voices.Length && voices[head].Clip.End <= position) head++;
            for (var i = head; i < voices.Length && voices[i].Clip.Start < limit; i++)
            {
                var (clip, gain) = voices[i];
                var from = Math.Max(clip.Start, position);
                var until = Math.Min(clip.End, limit);
                if (from >= until) continue;
                var input = MemoryMarshal.Cast<byte, short>(sources[clip.SourceId].Pcm.Span);
                for (var sample = from; sample < until; sample++)
                    sums[sample - position] += input[clip.Offset + sample - clip.Start] * gain;
            }
            for (var sample = position; sample < limit; sample++)
                output[sample - first] = (short)Math.Clamp(sums[sample - position] / 100, short.MinValue, short.MaxValue);
        }
        return bytes;
    }
}

internal sealed partial class SceneDefinition
{
    internal DubbingTimeline Dubbing { get; private set; } = DubbingTimeline.Empty;

    internal void SetDubbing(DubbingTimeline timeline) => Dubbing = DubbingTimeline.Validate(timeline);
}
