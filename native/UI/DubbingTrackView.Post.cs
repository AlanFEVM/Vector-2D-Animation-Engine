using System.Collections.Immutable;
using static VectorAnimationEngine.DubbingTimeline;
using static VectorAnimationEngine.UiLocalization;

namespace VectorAnimationEngine;

internal sealed partial class DubbingTrackView
{
    internal SceneDefinition? PostScene { get; private set; }
    internal Func<SceneShotDefinition?>? CameraProvider { get; set; }
    internal bool FrameGrid { get; set; }
    internal bool CameraExpanded { get; private set; }
    internal const int MaxPostZoom = 120;
    private int _postZoom = 60;
    internal event Action<int>? PostZoomChanged;
    internal int PostZoom
    {
        get => _postZoom;
        set
        {
            var next = Math.Clamp(value, 0, MaxPostZoom);
            if (_postZoom == next) return;
            // Keep the visible playhead stationary, or zoom around the viewport center.
            var width = RightEdge - Header;
            var anchor = _cursor * Pixels - _time.Value;
            if (anchor < 0 || anchor > width) anchor = width / 2d;
            var sample = (_time.Value + anchor) / Pixels;
            _postZoom = next;
            _zoom = (int)Math.Round(10 * Math.Pow(2, next / 20d));
            LayoutScrollBars();
            ScrollTo(_time, (int)Math.Round(sample * Pixels - anchor));
            Invalidate();
            PostZoomChanged?.Invoke(next);
        }
    }
    private int PostRow => ScalePx(34);
    private int SceneRow => ScalePx(58);
    private int PostHeight => PostScene is null ? 0 : PostRow * (CameraExpanded ? 3 : 1) + SceneRow;

    internal void BindPost(SceneDefinition? scene, decimal fps, Guid? track, Guid? clip)
    {
        if (!ReferenceEquals(PostScene, scene))
        {
            CancelDrag();
            ClearPostSelection();
            _cut = null;
            _cutAudio = null;
            _time.Value = 0;
            _rows.Value = 0;
        }
        PostScene = scene;
        var duration = scene?.PostDuration(fps) ?? 0;
        if (scene?.EditList.Camera is { IsEmpty: false } cameras) duration = Math.Max(duration, cameras[^1].End);
        Bind(scene?.Dubbing ?? Empty, fps, FrameSample(duration, fps), track, SelectedPostClip == null ? clip : null);
    }

    internal void SetPostFrame(int frame, bool follow)
    {
        _frame = frame;
        SetCursor(FrameSample(frame, _fps), follow: follow && !_seeking && _drag is null);
    }

    internal void ToggleCameraDetails()
    {
        CameraExpanded = !CameraExpanded;
        _rows.Value = 0;
        LayoutScrollBars();
        Invalidate();
    }

    private int PostFrameAt(int x)
    {
        var sample = (int)((Math.Max(Header, x) - Header + _time.Value) / Pixels);
        return SampleFrame(Math.Clamp(sample, 0, MaxSamples), _fps);
    }

    private Guid? _postId;
    private bool _cameraLane;
    private (PostClip Clip, Gesture Mode, int X)? _postDrag;
    private PostClip? _postPreview;
    private (PostClip Clip, bool Camera)? _cut;
    private (DubbingClip Clip, DubbingSource Source)? _cutAudio;
    internal event Action<DubbingClip, DubbingSource>? PasteAudioRequested;
    internal bool CameraSelected => _cameraLane && SelectedPostClip != null;

    internal bool CanPaste => _cut != null || _cutAudio != null;

    internal void CopyAudio(DubbingClip clip)
    {
        _cut = null;
        _cutAudio = (clip, _sources[clip.SourceId]);
    }
    internal event Action<PostEdit>? PostEdited;
    internal PostClip? SelectedPostClip => _postId.HasValue
        ? PostScene?.PostClips(_cameraLane).FirstOrDefault(c => c.Id == _postId) : null;
    internal void ClearPostSelection() => _postId = null;
    private int FrameX(int frame) => X(FrameSample(frame, _fps));

    private PostClip? HitPost(Point point, out bool camera, out Gesture mode)
    {
        camera = point.Y < AudioTop - SceneRow;
        mode = Gesture.Move;
        if (point.X < Header || point.Y < Ruler || point.Y >= AudioTop || camera && CameraProvider?.Invoke() == null)
            return null;
        foreach (var clip in PostScene!.PostClips(camera))
        {
            var left = FrameX(clip.Start);
            var right = FrameX(clip.End);
            if (point.X < left || point.X >= Math.Max(left + 1, right)) continue;
            var grip = Math.Min((right - left) / 3, ScalePx(7));
            if (point.X - left < grip) mode = Gesture.Left;
            else if (right - point.X <= grip) mode = Gesture.Right;
            return clip;
        }
        return null;
    }

    private bool HandlePostMouseDown(Point point)
    {
        if (point.Y >= Ruler && point.Y >= AudioTop)
        {
            ClearPostSelection();
            return false;
        }
        if (point.X < Header)
        {
            if (point.Y >= Ruler && point.Y + _rows.Value < Ruler + PostRow) ToggleCameraDetails();
            return true;
        }
        if (point.Y >= Ruler)
        {
            var clip = HitPost(point, out _cameraLane, out var mode);
            _postId = clip?.Id;
            Selected?.Invoke(_selectedTrack, null, null);
            if (clip != null)
            {
                FrameRequested?.Invoke(Math.Clamp(PostFrameAt(point.X), clip.Start, clip.End - 1));
                _postDrag = (clip, mode, point.X);
                Capture = true;
                return true;
            }
        }
        _seeking = true;
        Capture = true;
        FrameRequested?.Invoke(PostFrameAt(point.X));
        return true;
    }

    private bool HandlePostMouseMove(Point point)
    {
        if (_seeking || _drag != null) return false;
        if (_postDrag is not { } drag)
        {
            if (HitPost(point, out _, out var mode) == null) return false;
            Cursor = mode == Gesture.Move ? Cursors.SizeAll : Cursors.SizeWE;
            return true;
        }
        if (_postPreview == null && Math.Abs(point.X - drag.X) < SystemInformation.DragSize.Width / 2) return true;
        var delta = (int)Math.Round((point.X - drag.X) * (double)_fps / (Pixels * Rate));
        var clip = drag.Clip;
        var lane = PostScene!.PostClips(_cameraLane);
        var index = lane.IndexOf(clip);
        if (index < 0) return CancelDrag();
        var min = index == 0 ? 0 : lane[index - 1].End;
        var max = index + 1 < lane.Length ? lane[index + 1].Start : SampleFrame(MaxSamples, _fps);
        if (drag.Mode == Gesture.Left)
        {
            var start = Math.Clamp(clip.Start + delta, Math.Max(min, clip.Start - clip.Offset), clip.End - 1);
            _postPreview = clip with { Start = start, Offset = clip.Offset + start - clip.Start, Length = clip.End - start };
        }
        else if (drag.Mode == Gesture.Right)
        {
            var available = Math.Max(1, Math.Min(max - clip.Start, PostScene.FrameCount - clip.Offset));
            _postPreview = clip with { Length = Math.Clamp(clip.Length + delta, 1, available) };
        }
        else
        {
            var start = Math.Clamp(clip.Start + delta, 0, Math.Max(0, SampleFrame(MaxSamples, _fps) - clip.Length));
            _postPreview = clip with { Start = start };
        }
        Invalidate();
        return true;
    }

    internal void EditPostSelection(Keys key)
    {
        if (PostScene == null) return;
        CancelDrag();
        if (key == (Keys.Control | Keys.V) && _cutAudio is { } audio)
        {
            PasteAudioRequested?.Invoke(audio.Clip, audio.Source);
            return;
        }
        if (key == (Keys.Control | Keys.V) && _cut is { } cut)
        {
            var pasted = cut.Clip with { Id = Guid.NewGuid(), Start = _frame };
            InsertPostClip(pasted, PostScene.PostClips(cut.Camera), cut.Camera);
            return;
        }
        if (SelectedPostClip is not { } clip) return;
        if (key is (Keys.Control | Keys.B) or Keys.Q or Keys.W)
        {
            var left = _frame - clip.Start;
            if (left <= 0 || left >= clip.Length) return;
            if (key == Keys.Q)
            {
                ReplacePostClip(clip with { Start = _frame, Offset = clip.Offset + left, Length = clip.Length - left });
                return;
            }
            if (key == Keys.W)
            {
                ReplacePostClip(clip with { Length = left });
                return;
            }
            var right = new PostClip(Guid.NewGuid(), _frame, clip.Offset + left, clip.Length - left);
            InsertPostClip(right, PostScene.PostClips(_cameraLane).Replace(clip, clip with { Length = left }));
            return;
        }
        if (key is (Keys.Control | Keys.X) or (Keys.Control | Keys.C))
        {
            _cutAudio = null;
            _cut = (clip, _cameraLane);
            if (key == (Keys.Control | Keys.C)) return;
        }
        else if (key != Keys.Delete) return;
        ReplacePostClip(null);
    }

    private void ReplacePostClip(PostClip? replacement)
    {
        if (PostScene == null || SelectedPostClip is not { } clip) return;
        InsertPostClip(replacement, PostScene.PostClips(_cameraLane).Remove(clip));
    }

    private void InsertPostClip(PostClip? clip, ImmutableArray<PostClip> lane, bool? camera = null)
    {
        if (clip != null)
        {
            if (lane.Length >= MaxClips || clip.End > SampleFrame(MaxSamples, _fps) ||
                lane.Any(other => other.Start < clip.End && clip.Start < other.End))
            {
                (_audioTip ??= new ToolTip()).Show(T("Choose an empty range on this track."), this, Header, Ruler, 2500);
                return;
            }
            var index = 0;
            while (index < lane.Length && lane[index].Start < clip.Start) index++;
            lane = lane.Insert(index, clip);
        }
        _cameraLane = camera ?? _cameraLane;
        _postId = clip?.Id;
        var edit = PostScene!.EditList;
        PostEdited?.Invoke(_cameraLane ? edit with { Camera = lane } : edit with { Picture = lane });
    }

    private void DrawPostTracks(Graphics g, Action<string, Rectangle, Color> label, Action<Color, Rectangle> fill)
    {
        if (PostScene is not { } scene || RightEdge <= Header + ScalePx(16)) return;
        var camera = CameraProvider?.Invoke();
        var start = Ruler - _rows.Value;
        var gap = ScalePx(8);
        var cameraTint = Color.FromArgb(162, 132, 239);
        var sceneTint = Color.FromArgb(64, 167, 224);
        var effectTint = Color.FromArgb(226, 158, 76);
        var cameraFrame = scene.SourceFrame(_frame, true);
        DrawLane(start, PostRow, (CameraExpanded ? "▼  " : "▶  ") + T("Camera"), camera?.Name ?? T("No camera yet"), cameraTint, true);
        if (CameraExpanded)
        {
            DrawLane(start + PostRow, PostRow, "     " + T("Micro motion"), T(camera?.MicroMotion.Enabled == true ? "On" : "Off"), effectTint, true);
            DrawLane(start + 2 * PostRow, PostRow, "     " + T("2D parallax"), "", effectTint, true);
        }
        DrawLane(AudioTop - SceneRow, SceneRow, "V1     " + T("Scene"), scene.Name, sceneTint, false);
        if (_timeline.Tracks.IsEmpty && !_fileDrop.Covers(AudioTop, AudioTop + Row))
        {
            label(T("Audio tracks"), new(gap, AudioTop, Header - gap, Row), Theme.SecondaryText);
            label(T("Drop audio here, import a file or record to create your first track."),
                new(Header + gap, AudioTop, RightEdge - Header - gap, Row), Theme.SecondaryText);
        }
        if (FrameGrid)
        {
            var pixelsPerFrame = Pixels * Rate / (double)_fps;
            var stride = Math.Max(1, (int)Math.Ceiling(3 / pixelsPerFrame));
            var firstFrame = (int)(_time.Value / pixelsPerFrame) / stride * stride;
            using var pen = new Pen(Color.FromArgb(65, Theme.SecondaryText));
            var duration = scene.PostDuration(_fps);
            for (var frame = firstFrame; frame < duration; frame += stride)
            {
                var x = FrameX(frame);
                if (x >= RightEdge) break;
                g.DrawLine(pen, x, Ruler, x, BottomEdge);
            }
        }

        void DrawLane(int y, int height, string title, string name, Color tint, bool isCamera)
        {
            if (y + height <= Ruler || y >= BottomEdge) return;
            fill(Theme.PanelStrong, new(0, y, Header, height - 1));
            label(title, new(gap, y, Header - gap * 2, height), Theme.Text);
            if (isCamera && camera == null)
            {
                if (y == start) label(name, new(Header + gap, y, RightEdge - Header - gap, height), Theme.SecondaryText);
                return;
            }
            foreach (var original in scene.PostClips(isCamera))
            {
                var selected = isCamera == _cameraLane && original.Id == _postId;
                var linked = isCamera && !_cameraLane && scene.EditList.Camera == null && original.Id == _postId;
                var clip = selected || linked ? _postPreview ?? original : original;
                var left = Math.Max(Header, FrameX(clip.Start));
                var right = Math.Min(RightEdge, FrameX(clip.End));
                if (right <= left) continue;
                var width = Math.Max(1, right - left - 1);
                fill(Theme.Mix(Theme.Panel, tint, selected ? .55f : .32f), new(left, y + 2, width, height - 4));
                fill(tint, new(left, y + 2, width, 2));
                if (selected)
                {
                    using var pen = new Pen(Theme.Text, ScalePx(2));
                    g.DrawRectangle(pen, left + 1, y + 2, Math.Max(0, width - 2), height - 5);
                }
                if (width <= gap * 2) continue;
                var text = name;
                if (isCamera && y == start + 2 * PostRow)
                {
                    var sample = clip.Contains(_frame) && cameraFrame.HasValue ? cameraFrame.Value : clip.Offset;
                    var parallax = scene.TryEvaluateShotSettings(camera!.Id, sample, out var settings) && settings.Parallax.Enabled;
                    text = T(parallax ? "On" : "Off");
                }
                if (!isCamera)
                {
                    var tween = scene.DrawingScene.Timeline.Tracks
                        .Where(track => scene.FindLayer(track.TargetId) != null)
                        .Any(track => track.Tweens.Any(t => t.StartFrame < clip.Offset + clip.Length && t.EndFrame > clip.Offset));
                    if (tween) text += "   ·   " + T("Tween");
                    text += "   ·   " + string.Format(T(clip.Length == 1 ? "{0} frame" : "{0} frames"), clip.Length);
                }
                label(text, new(left + gap, y, width - gap * 2, height), Theme.Text);
            }
        }
    }
}
