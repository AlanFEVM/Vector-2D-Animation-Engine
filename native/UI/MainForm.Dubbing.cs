using System.Diagnostics;
using static VectorAnimationEngine.UiLocalization;
using AudioAction = VectorAnimationEngine.TimelineStrip.AudioAction;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private readonly DubbingAudioPlayer _dubbingPlayer = new();
    private ToolTip? _dubbingWarning;
    private readonly Stopwatch _dubbingClock = new();
    private DubbingTimeline? _dubbingSource;
    private byte[]? _dubbingMix;
    private int _dubbingFirst, _dubbingEnd, _dubbingAnchor;
    private bool _dubbingUnavailable;

    private void ShowDubbingEditorContextHint() => ModernMessageDialog.Show(this,
        T("Return to the scene timeline to edit audio."), T("Dubbing and Audio Tracks…"),
        MessageBoxButtons.OK, MessageBoxIcon.Information);

    private void ShowDubbingEditor()
    {
        if (!CommitTextEdit()) return;
        StopPlayback();
        if (!IsSceneWorkspaceSelected && !IsSymbolEditing) _workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
        if (_timeline.Context is not SceneDefinition scene || !ReferenceEquals(ActiveScene(), scene))
        {
            ShowDubbingEditorContextHint();
            return;
        }
        var previous = scene.Dubbing;
        var previousFrame = TransportFrame;
        var duration = _postWorkspace ? scene.PostDuration(_playbackSettings.Fps) : scene.FrameCount;
        using var dialog = new DubbingEditorDialog(scene.Name, previous, _playbackSettings.Fps,
            duration, previousFrame, frame =>
            {
                if (frame != TransportFrame) SetFrame(frame, refreshScenePanels: false);
            }, _timeline.AudioTrackId, _timeline.AudioClipId);
        dialog.EncoderPath = _animationEncoderPath;
        dialog.RenameTrack = name => DrawingObjectNameDialog.TryAsk(dialog, "Rename track", "Track name", name,
            out var changed) ? changed : null;
        var apply = dialog.ShowDialog(this) == DialogResult.OK;
        _animationEncoderPath = dialog.EncoderPath;
        SetFrame(apply ? Math.Min(duration - 1, dialog.PlayheadFrame) : previousFrame);
        if (apply) CommitDubbing(scene, dialog.Timeline, dialog.SelectedTrack, dialog.SelectedClip);
    }

    private void CommitDubbing(SceneDefinition scene, DubbingTimeline next, Guid? track, Guid? clip)
    {
        var previous = scene.Dubbing;
        var oldTrack = _timeline.AudioTrackId;
        var oldClip = _timeline.AudioClipId;
        void Restore(DubbingTimeline state, Guid? trackId, Guid? clipId)
        {
            StopPlayback();
            scene.SetDubbing(state);
            _timeline.RefreshAudio(scene, trackId, clipId, reveal: false);
            ClampPostPlayhead();
            MarkProjectDirty();
        }
        if (!ReferenceEquals(previous, next))
        {
            scene.SetDubbing(next);
            var retained = previous.Sources.Concat(next.Sources).DistinctBy(source => source.Id).Sum(source => (long)source.Pcm.Length);
            PushPanelHistory(new(_project, () => Restore(previous, oldTrack, oldClip), () => Restore(next, track, clip), retained));
        }
        _timeline.RefreshAudio(scene, track, clip, reveal: true);
        ClampPostPlayhead();
    }

    private void MoveTimelineAudioClip(Guid from, DubbingClip clip, Guid to)
    {
        if (_timeline.Context is not SceneDefinition scene || !ReferenceEquals(ActiveScene(), scene) || !CommitTextEdit()) return;
        StopPlayback();
        try { CommitDubbing(scene, scene.Dubbing.EditClip(from, clip, to), to, clip.Id); }
        catch (InvalidDataException ex) { ReportAudioError(ex); }
    }

    private void ReportAudioError(Exception ex) => ModernMessageDialog.Show(this, T(ex.Message),
        T("Dubbing and Audio Tracks…"), MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private void HandleAudioRequest(AudioAction action)
    {
        if (action == AudioAction.Editor) { ShowDubbingEditor(); return; }
        if (_timeline.Context is not SceneDefinition scene || !ReferenceEquals(ActiveScene(), scene) || !CommitTextEdit()) return;
        if (action is not (AudioAction.Mute or AudioAction.Solo)) StopPlayback();
        var audio = scene.Dubbing;
        var track = audio.Tracks.FirstOrDefault(t => t.Id == _timeline.AudioTrackId);
        var clip = track?.Clips.FirstOrDefault(c => c.Id == _timeline.AudioClipId);
        var at = DubbingTimeline.FrameSample(TransportFrame, _playbackSettings.Fps);
        try
        {
            switch (action)
            {
                case AudioAction.Import:
                    ImportTimelineAudio(scene, track?.Id, at);
                    break;
                case AudioAction.Add:
                    var added = DubbingTrack.Create(T("Track") + " " + (audio.Tracks.Length + 1));
                    CommitDubbing(scene, audio.WithTracks(audio.Tracks.Add(added)), added.Id, null);
                    break;
                case AudioAction.Quieter when track is not null:
                case AudioAction.Louder when track is not null:
                    var volume = Math.Clamp(track.Volume + (action == AudioAction.Louder ? 5 : -5), 0, 200);
                    if (volume != track.Volume)
                        CommitDubbing(scene, audio.Replace(track with { Volume = volume }), track.Id, clip?.Id);
                    break;
                case AudioAction.Mute when track is not null:
                case AudioAction.Solo when track is not null:
                    var edited = action == AudioAction.Mute ? track with { Muted = !track.Muted } : track with { Solo = !track.Solo };
                    CommitDubbing(scene, audio.Replace(edited), track.Id, clip?.Id);
                    break;
                case AudioAction.TrimLeft or AudioAction.TrimRight when track != null && clip != null:
                    if (at <= clip.Start || at >= clip.End) return;
                    var trimmed = action == AudioAction.TrimLeft
                        ? clip with { Start = at, Offset = clip.Offset + at - clip.Start, Length = clip.End - at }
                        : clip with { Length = at - clip.Start };
                    CommitDubbing(scene, audio.EditClip(track.Id, trimmed, track.Id), track.Id, clip.Id);
                    break;
                case AudioAction.Split when track is not null && clip is not null:
                    CommitDubbing(scene, audio.Split(track, clip, at), track.Id, clip.Id);
                    break;
                case AudioAction.Delete when track is not null && clip is not null:
                    CommitDubbing(scene, audio.Replace(track with { Clips = track.Clips.Remove(clip) }), track.Id, null);
                    break;
            }
        }
        catch (InvalidDataException ex) { ReportAudioError(ex); }
    }

    private void ImportDroppedAudio(string[] files, Guid? track, int at)
    {
        if (_timeline.Context is not SceneDefinition scene) return;
        var original = scene.Dubbing;
        // Finish the OLE drop before opening a modal progress or FFmpeg dialog.
        _timeline.BeginInvoke(() =>
        {
            if (IsDisposed || !ReferenceEquals(_timeline.Context, scene) || !ReferenceEquals(ActiveScene(), scene)
                || !ReferenceEquals(scene.Dubbing, original) || !CommitTextEdit()) return;
            StopPlayback();
            ImportTimelineAudio(scene, track, at, files);
        });
    }

    private void ImportTimelineAudio(SceneDefinition scene, Guid? track, int at, string[]? dropped = null, bool libraryOnly = false)
    {
        var original = scene.Dubbing;
        var files = DubbingEditorDialog.ResolveAudioFiles(this, ref _animationEncoderPath, dropped);
        if (files.Length == 0) return;
        using var progress = new AudioImportProgress();
        using var cancel = new CancellationTokenSource();
        var token = cancel.Token;
        (DubbingTimeline Timeline, Guid? Track, Guid? Clip)? result = null;
        Exception? error = null;
        progress.Shown += async (_, _) =>
        {
            try { result = await DubbingEditorDialog.ReadAudio(files, _animationEncoderPath, original, track, at, token, libraryOnly); }
            catch (Exception ex) { error = ex; }
            finally { if (!token.IsCancellationRequested) progress.DialogResult = DialogResult.OK; }
        };
        if (progress.ShowDialog(this) != DialogResult.OK)
        {
            cancel.Cancel();
            return;
        }
        if (error is not null) ReportAudioError(error);
        else if (result is { } imported && ReferenceEquals(_timeline.Context, scene)
            && ReferenceEquals(ActiveScene(), scene) && ReferenceEquals(original, scene.Dubbing))
            CommitDubbing(scene, imported.Timeline, imported.Track, libraryOnly ? _timeline.AudioClipId : imported.Clip);
    }

    private sealed class AudioImportProgress : ModernDialogForm
    {
        internal AudioImportProgress() : base(T("Processing audio…"), new Size(440, 170))
        {
            DialogContent.Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Dock = DockStyle.Fill,
                AccessibleName = T("Processing audio…") });
            CancelButton = AddDialogAction(T("Cancel"), DialogResult.Cancel);
        }
    }

    private void StopDubbingPlayback()
    {
        _dubbingClock.Reset();
        _dubbingPlayer.Stop();
        _dubbingSource = null;
        _dubbingMix = null;
        _dubbingUnavailable = false;
    }

    // The stage clock owns the playhead. Reuse the same mix across loop wraps and
    // resynchronize after a stalled presentation without restarting on each frame.
    private void SyncDubbingPlayback(int start, int end, bool restart = false)
    {
        if (_playbackWarmupPending || _dubbingUnavailable) return;
        if (_timeline.Context is not SceneDefinition { Dubbing.Sources.Length: > 0 } scene)
        {
            if (_dubbingSource is not null) StopDubbingPlayback();
            return;
        }
        var fps = _playbackSettings.Fps;
        var first = DubbingTimeline.FrameSample(start, fps);
        var last = DubbingTimeline.FrameSample(end + 1, fps);
        if (!ReferenceEquals(_dubbingSource, scene.Dubbing) || first != _dubbingFirst || last != _dubbingEnd)
        {
            StopDubbingPlayback();
            _dubbingSource = scene.Dubbing;
            _dubbingFirst = first;
            _dubbingEnd = last;
            if (!scene.Dubbing.IsAudible(first, last)) return;
            _dubbingMix = scene.Dubbing.Mix(first, Math.Min(last, scene.Dubbing.End));
            restart = true;
        }
        if (_dubbingMix is null) return;
        var position = Math.Clamp(DubbingTimeline.FrameSample(TransportFrame, fps)
            + (int)(Math.Min(_playbackAccumulator, 1d / (double)fps) * DubbingTimeline.Rate), first, last);
        if (position - first >= _dubbingMix.Length / 2)
        {
            if (_dubbingClock.IsRunning)
            {
                _dubbingPlayer.Stop();
                _dubbingClock.Reset();
            }
            return;
        }
        if (!restart && _dubbingClock.IsRunning && Math.Abs(position - _dubbingAnchor - _dubbingClock.Elapsed.TotalSeconds * DubbingTimeline.Rate)
            < DubbingTimeline.Rate * 0.12) return;
        try
        {
            _dubbingAnchor = position;
            _dubbingPlayer.Play(_dubbingMix, (position - first) * 2);
            _dubbingClock.Restart();
        }
        catch (IOException exception)
        {
            StopDubbingPlayback();
            _dubbingUnavailable = true;
            AppLog.Warn(exception.Message);
            if (_timeline.Visible)
                (_dubbingWarning ??= new ToolTip()).Show(exception.Message, _timeline, 20, 24, 4000);
        }
    }
}
