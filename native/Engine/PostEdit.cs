using System.Collections.Immutable;

namespace VectorAnimationEngine;

// Half-open frame ranges. Only source positions are stored, never sampled artwork or keys.
internal sealed record PostClip(Guid Id, int Start, int Offset, int Length)
{
    internal int End => Start + Length;
    internal bool Contains(int frame) => frame >= Start && frame < End;
}

internal sealed record PostEdit(ImmutableArray<PostClip>? Picture, ImmutableArray<PostClip>? Camera)
{
    internal static readonly PostEdit Original = new(null, null);
    internal const int Limit = 10_000_000;

    internal PostEdit Validate()
    {
        Check(Picture);
        Check(Camera);
        return this;

        static void Check(ImmutableArray<PostClip>? lane)
        {
            if (lane is not { } clips) return;
            if (clips.IsDefault || clips.Length > DubbingTimeline.MaxClips)
                throw new InvalidDataException("Invalid post track.");
            var ids = new HashSet<Guid> { Guid.Empty };
            var end = 0;
            foreach (var clip in clips)
            {
                if (clip is null || !ids.Add(clip.Id) || clip.Start < end || clip.Offset < 0 || clip.Length <= 0
                    || clip.Start > Limit - clip.Length || clip.Offset > Limit - clip.Length)
                    throw new InvalidDataException("Invalid post clip.");
                end = clip.End;
            }
        }
    }
}

internal sealed partial class SceneDefinition
{
    private readonly Guid _originalClipId = Guid.NewGuid();
    internal PostEdit EditList { get; private set; } = PostEdit.Original;
    internal void SetEditList(PostEdit edit) => EditList = edit.Validate();

    // A null picture lane follows changes in scene duration. A null camera lane follows picture cuts.
    internal ImmutableArray<PostClip> PostClips(bool camera) =>
        (camera ? EditList.Camera : null) ?? EditList.Picture ?? [new(_originalClipId, 0, 0, FrameCount)];

    internal int? SourceFrame(int output, bool camera = false)
    {
        var lane = (camera ? EditList.Camera : null) ?? EditList.Picture;
        if (lane is not { } clips) return (uint)output < FrameCount ? output : null;
        foreach (var clip in clips)
        {
            if (clip.Start > output) break;
            if (!clip.Contains(output)) continue;
            var source = clip.Offset + output - clip.Start;
            return source < FrameCount ? source : null;
        }
        return null;
    }

    internal int PostDuration(decimal fps)
    {
        var picture = EditList.Picture is { } clips ? (clips.IsEmpty ? 0 : clips[^1].End) : FrameCount;
        var audio = Dubbing.End;
        var audioFrames = audio == 0 ? 0 : DubbingTimeline.FrameAtSample(audio - 1, fps) + 1;
        return Math.Max(1, Math.Max(picture, audioFrames));
    }
}
