using System.Diagnostics;
using static VectorAnimationEngine.DubbingTimeline;
using static VectorAnimationEngine.UiLocalization;

namespace VectorAnimationEngine;

internal sealed class DubbingEditorDialog : ModernDialogForm
{
    private sealed record State(DubbingTimeline Timeline, Guid? Track, Guid? Clip);
    private State _state;
    private readonly List<State> _undo = [], _redo = [];
    private readonly DubbingTimeline _original;
    private readonly decimal _fps;
    private readonly int _sceneFrames, _sceneEnd;
    private readonly Action<int> _previewFrame;
    private readonly DubbingTrackView _view = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly ModernNumericUpDown _volume = new()
    {
        Minimum = 0, Maximum = 200, Value = 100, Increment = 1, Suffix = "%", ShowSuffix = true,
        MouseWheelChangesValue = false, AccessibleName = T("Track volume")
    };
    private readonly Label _position = new() { ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleRight,
        AutoEllipsis = true, Dock = DockStyle.Fill, Margin = Padding.Empty, UseMnemonic = false };
    private readonly Label _hint = new() { ForeColor = Theme.SecondaryText, TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true, Dock = DockStyle.Fill, Margin = Padding.Empty, UseMnemonic = false };
    private readonly Button _play, _record, _undoButton, _redoButton, _export, _import, _apply;
    private readonly Button _mute, _solo, _rename, _remove, _split, _delete;
    private readonly FlowLayoutPanel _edit = Toolbar();
    private readonly ModernToggleSwitch _backing = new()
    {
        Text = T("Play existing tracks while recording"), Margin = new Padding(0, 2, 16, 0)
    };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 20 };
    private readonly DubbingAudioPlayer _player = new();
    private readonly DubbingAudioRecorder _recorder = new();
    private readonly Stopwatch _clock = new();
    private int _cursor, _origin, _end;
    private bool _recording, _busy;
    private bool Active => _timer.Enabled;
    internal DubbingTimeline Timeline => _state.Timeline;
    internal Guid? SelectedTrack => _state.Track;
    internal Guid? SelectedClip => _state.Clip;
    internal int PlayheadFrame => FrameAtSample(_cursor, _fps);
    internal Func<string, string?>? RenameTrack { get; set; }
    internal string? EncoderPath { get; set; }
    private DubbingTrack? Track => Timeline.Tracks.FirstOrDefault(t => t.Id == _state.Track);
    private DubbingClip? Clip => Track?.Clips.FirstOrDefault(c => c.Id == _state.Clip);

    internal DubbingEditorDialog(string scene, DubbingTimeline timeline, decimal fps, int frameCount,
        int frame, Action<int> previewFrame, Guid? selectedTrack = null, Guid? selectedClip = null)
        : base(T("Dubbing and Audio Tracks…") + "   /   " + scene, new Size(1020, 492))
    {
        MinimumSize = new Size(820, 380);
        _original = timeline;
        var track = timeline.Tracks.FirstOrDefault(t => t.Id == selectedTrack) ?? timeline.Tracks.FirstOrDefault();
        _state = new(timeline, track?.Id, track?.Clips.FirstOrDefault(c => c.Id == selectedClip)?.Id);
        _fps = fps;
        _sceneFrames = frameCount;
        _sceneEnd = FrameSample(frameCount, fps);
        _previewFrame = previewFrame;
        _cursor = FrameSample(frame, fps);
        DialogContent.Padding = new Padding(16, 10, 16, 4);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Theme.Panel, Margin = Padding.Empty, RowCount = 4, ColumnCount = 1
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 42));
        layout.RowStyles.Add(new(SizeType.Absolute, 42));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 30));
        DialogContent.Controls.Add(layout);
        var transport = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
        transport.ColumnStyles.Add(new(SizeType.AutoSize));
        transport.ColumnStyles.Add(new(SizeType.Percent, 100));
        var tools = Toolbar();
        transport.Controls.Add(tools, 0, 0);
        transport.Controls.Add(_position, 1, 0);
        layout.Controls.Add(transport, 0, 0);
        layout.Controls.Add(_edit, 0, 1);
        layout.Controls.Add(_view, 0, 2);
        layout.Controls.Add(_hint, 0, 3);

        _play = Add(tools, "Play", 86, () => Transport(false));
        _record = Add(tools, "Record", 86, () => Transport(true));
        _import = Add(tools, "Import audio…", 116, async () => await ImportAudio(_state.Track, _cursor));
        _export = Add(tools, "Export WAV…", 112, async () => await ExportMix());
        _undoButton = Add(tools, "Undo", 62, () => History(_undo, _redo));
        _redoButton = Add(tools, "Redo", 62, () => History(_redo, _undo));
        Add(tools, "−", 34, () => _view.Zoom(false)).AccessibleName = T("Zoom out");
        Add(tools, "+", 34, () => _view.Zoom(true)).AccessibleName = T("Zoom in");
        Add(_edit, "Add track", 89, AddTrack);
        _rename = Add(_edit, "Rename", 78, () =>
        {
            if (Track is { } track && RenameTrack?.Invoke(track.Name) is { } name && name != track.Name)
                ChangeTrack(track with { Name = name });
        });
        _remove = Add(_edit, "Remove track", 107, RemoveTrack);
        _mute = Add(_edit, "Mute", 62, () => { if (Track is { } t) ChangeTrack(t with { Muted = !t.Muted }); });
        _solo = Add(_edit, "Solo track", 80, () => { if (Track is { } t) ChangeTrack(t with { Solo = !t.Solo }); });
        _edit.Controls.Add(new Label { Text = T("Volume"), Width = 58, Height = Theme.ControlHeight,
            ForeColor = Theme.SecondaryText, TextAlign = ContentAlignment.MiddleRight, Margin = new Padding(0, 0, 6, 0) });
        _volume.Size = new Size(100, Theme.ControlHeight);
        _volume.Margin = new Padding(0, 0, 10, 0);
        _edit.Controls.Add(_volume);
        _volume.InteractionCompleted += (_, _) =>
        {
            if (Track is { } track && track.Volume != (int)_volume.Value) ChangeTrack(track with { Volume = (int)_volume.Value });
        };
        _split = Add(_edit, "Split", 60, SplitClip);
        _delete = Add(_edit, "Delete clip", 90, DeleteClip);

        _view.Selected += (track, clip, at) =>
        {
            _state = _state with { Track = track, Clip = clip };
            if (at.HasValue) Seek(at.Value, follow: false);
            RefreshEditor();
        };
        _view.ClipEdited += MoveClip;
        _view.AudioFilesDropped += async (files, track, at) =>
        {
            var original = Timeline;
            await Task.Yield(); // Return control to Explorer before opening any dialogs.
            if (!IsDisposed && Visible && ReferenceEquals(original, Timeline))
                await ImportAudio(track, at, files);
        };
        _timer.Tick += (_, _) => TickTransport();
        _apply = AddDialogAction(T("Apply"), DialogResult.OK, DialogActionStyle.Primary);
        CancelButton = AddDialogAction(T("Cancel"), DialogResult.Cancel);
        DialogActions.Controls.Add(_backing);
        RefreshEditor();
        _view.SetCursor(_cursor, follow: true);
    }

    protected override void OnShown(EventArgs e)
    {
        // Leave the upper part of the Stage visible for dialogue cues.
        if (Owner is { } owner)
        {
            var bounds = Screen.FromControl(owner).WorkingArea;
            Top = Math.Max(bounds.Top, Math.Min(bounds.Bottom, owner.Bottom) - Height);
        }
        base.OnShown(e);
    }

    private static FlowLayoutPanel Toolbar() => new()
    {
        Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty,
        AutoScroll = true, BackColor = Theme.Panel
    };

    private static Button Add(FlowLayoutPanel bar, string label, int width, Action onClick)
    {
        var button = new Button { Width = width, Height = Theme.ControlHeight, Text = T(label),
            UseMnemonic = false, Margin = new Padding(0, 0, 5, 0) };
        Theme.StyleStandardButton(button);
        button.Paint += (_, e) =>
        {
            if (button.Enabled || SystemInformation.HighContrast) return;
            var area = Rectangle.Inflate(button.ClientRectangle, -2, -2);
            using var brush = new SolidBrush(button.BackColor);
            e.Graphics.FillRectangle(brush, area);
            TextRenderer.DrawText(e.Graphics, button.Text, button.Font, area, Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        };
        button.Click += (_, _) => onClick();
        bar.Controls.Add(button);
        return button;
    }

    private void RefreshEditor()
    {
        var idle = !Active && !_busy;
        var track = Track;
        _view.Bind(Timeline, _fps, _sceneEnd, _state.Track, _state.Clip);
        _view.Enabled = _edit.Enabled = _import.Enabled = _apply.Enabled = idle;
        _backing.Enabled = idle && Timeline.IsAudible(0, Timeline.End);
        _play.Enabled = !_busy && !_recording;
        _record.Enabled = !_busy && (!Active || _recording);
        _play.Text = T(Active && !_recording ? "Stop audio" : "Play");
        _record.Text = T(_recording ? "End take" : "Record");
        if (_recording) Theme.StyleDangerButton(_record);
        else Theme.StyleStandardButton(_record);
        Theme.StyleStandardButton(_play, Active && !_recording);
        _undoButton.Enabled = idle && _undo.Count > 0;
        _redoButton.Enabled = idle && _redo.Count > 0;
        _export.Enabled = idle && Timeline.IsAudible(0, Timeline.End);
        _rename.Enabled = _remove.Enabled = _mute.Enabled = _solo.Enabled = _volume.Enabled = track is not null;
        _volume.Value = track?.Volume ?? 100;
        Theme.StyleStandardButton(_mute, track?.Muted == true);
        Theme.StyleStandardButton(_solo, track?.Solo == true);
        _delete.Enabled = Clip is not null;
        _hint.Text = T(_busy ? "Processing audio…" : _recording ? "Recording microphone input. Select End take to keep this recording."
            : Timeline.End > _sceneEnd ? "Clips extend beyond the scene. Video export uses only the selected frames."
            : "Click to seek. Drag a clip to move it or drag either edge to trim. Space plays or stops.");
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        var time = TimeSpan.FromSeconds(_cursor / (double)Rate);
        _position.Text = $"{time:mm\\:ss\\.fff}   /   {T("Frame")} {PlayheadFrame}";
        _split.Enabled = Clip is { } clip && _cursor > clip.Start && _cursor < clip.End;
    }

    private void Seek(int sample, bool follow = true)
    {
        _cursor = Math.Clamp(sample, 0, MaxSamples);
        _view.SetCursor(_cursor, follow);
        UpdatePosition();
        _previewFrame(Math.Min(_sceneFrames - 1, PlayheadFrame));
    }

    private void Report(Exception exception) => ModernMessageDialog.Show(this, T(exception.Message),
        T("Dubbing and Audio Tracks…"), MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private void Edit(Func<State> change)
    {
        if (Active || _busy) return;
        _view.CancelDrag();
        try
        {
            var next = change();
            if (next == _state) return;
            _undo.Add(_state);
            _redo.Clear();
            _state = next;
            // History shares immutable source buffers. Bound the total unique retained audio.
            if (_undo.Count > 100) _undo.RemoveAt(0);
            while (_undo.Count > 1 && _undo.SelectMany(s => s.Timeline.Sources)
                .Concat(Timeline.Sources).DistinctBy(source => source.Id).Sum(s => (long)s.Pcm.Length) > MaxTotalBytes)
                _undo.RemoveAt(0);
        }
        catch (InvalidDataException exception) { Report(exception); }
        finally { RefreshEditor(); }
    }

    private void History(List<State> from, List<State> to)
    {
        if (Active || _busy || from.Count == 0) return;
        _view.CancelDrag();
        to.Add(_state);
        _state = from[^1];
        from.RemoveAt(from.Count - 1);
        RefreshEditor();
    }

    private string NewName => T("Track") + " " + (Timeline.Tracks.Length + 1);

    private void AddTrack() => Edit(() =>
    {
        var track = DubbingTrack.Create(NewName);
        return new(Timeline.WithTracks(Timeline.Tracks.Add(track)), track.Id, null);
    });

    private void RemoveTrack()
    {
        if (Track is not { } track) return;
        if (track.Clips.Length != 0 && ModernMessageDialog.Show(this, T("Remove this track and its clips?"), T("Remove track"),
            MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        var tracks = Timeline.Tracks.Remove(track);
        Edit(() => new(Timeline.WithTracks(tracks), tracks.FirstOrDefault()?.Id, null));
    }

    private void ChangeTrack(DubbingTrack track) =>
        Edit(() => _state with { Timeline = Timeline.Replace(track) });

    private void DeleteClip()
    {
        if (Track is { } track && Clip is { } clip)
            Edit(() => new(Timeline.Replace(track with { Clips = track.Clips.Remove(clip) }), track.Id, null));
    }

    private void SplitClip()
    {
        if (Track is { } track && Clip is { } clip)
            Edit(() => _state with { Timeline = Timeline.Split(track, clip, _cursor) });
    }

    private void MoveClip(Guid trackId, DubbingClip clip, Guid targetId) =>
        Edit(() => new(Timeline.EditClip(trackId, clip, targetId), targetId, clip.Id));

    private State AddTake(State state, string name, int at, byte[] pcm)
    {
        var timeline = state.Timeline.AddClip(state.Track, T("Track") + " " + (state.Timeline.Tracks.Length + 1),
            name, at, pcm, out var id);
        return new(timeline, timeline.Tracks.First(t => t.Clips.Any(c => c.Id == id)).Id, id);
    }

    internal static string[] ResolveAudioFiles(IWin32Window owner, ref string? encoderPath, string[]? files)
    {
        if (files is null)
        {
            using var dialog = new OpenFileDialog
            {
                Title = T("Import audio…"), CheckFileExists = true, Multiselect = true,
                Filter = "Audio (*.wav, *.mp3, *.flac, *.ogg, *.m4a, *.aac)|*.wav;*.mp3;*.flac;*.ogg;*.m4a;*.aac|WAV (*.wav)|*.wav"
            };
            if (dialog.ShowDialog(owner) != DialogResult.OK) return [];
            files = dialog.FileNames;
        }
        if (files.Any(path => DubbingAudioFile.FormatForPath(path) != "wav")
            && !File.Exists(encoderPath))
        {
            encoderPath = AnimationExport.FindEncoder();
            if (encoderPath is null)
            {
                using var picker = new OpenFileDialog
                {
                    Title = T("Choose FFmpeg…"), Filter = "FFmpeg (*.exe)|*.exe",
                    FileName = "ffmpeg.exe", CheckFileExists = true
                };
                if (picker.ShowDialog(owner) != DialogResult.OK) return [];
                encoderPath = picker.FileName;
            }
        }
        return files;
    }

    internal static async Task<(DubbingTimeline Timeline, Guid? Track, Guid? Clip)> ReadAudio(
        string[] files, string? encoder, DubbingTimeline timeline, Guid? track, int at, CancellationToken cancellation = default, bool libraryOnly = false)
    {
        Guid? clip = null;
        foreach (var path in files)
        {
            cancellation.ThrowIfCancellationRequested();
            byte[] pcm;
            try { pcm = await Task.Run(() => DubbingAudioFile.Read(path, encoder), cancellation); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)}\n{T(ex.Message)}", ex);
            }
            cancellation.ThrowIfCancellationRequested();
            if (libraryOnly)
            {
                var source = new DubbingSource(Guid.NewGuid(), Path.GetFileName(path), pcm, InLibrary: true);
                timeline = DubbingTimeline.Validate(timeline with { Sources = timeline.Sources.Add(source) });
                continue;
            }
            timeline = timeline.AddClip(track, T("Track") + " " + (timeline.Tracks.Length + 1),
                Path.GetFileName(path), at, pcm, out var id);
            clip = id;
            track = timeline.Tracks.First(t => t.Clips.Any(c => c.Id == id)).Id;
        }
        return (timeline, track, clip);
    }

    private async Task ImportAudio(Guid? track, int at, string[]? dropped = null)
    {
        if (_busy || Active || !CommitNumericDrafts(DialogContent)) return;
        var encoder = EncoderPath;
        var files = ResolveAudioFiles(this, ref encoder, dropped);
        if (files.Length == 0) return;
        EncoderPath = encoder;
        _busy = true;
        RefreshEditor();
        try
        {
            var next = await ReadAudio(files, encoder, Timeline, track, at);
            _busy = false;
            Edit(() => new(next.Timeline, next.Track, next.Clip));
        }
        catch (Exception ex) { Report(ex); }
        finally { _busy = false; RefreshEditor(); }
    }

    private async Task ExportMix()
    {
        using var dialog = new SaveFileDialog { Title = T("Export WAV…"), Filter = "WAV (*.wav)|*.wav",
            FileName = "mix.wav", DefaultExt = "wav", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var path = dialog.FileName;
        var mix = Timeline;
        _busy = true;
        RefreshEditor();
        try
        {
            await Task.Run(() =>
            {
                var temp = Path.Combine(Path.GetDirectoryName(path)!, $".mix-{Guid.NewGuid():N}.tmp");
                try
                {
                    using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                        DubbingAudioFile.Write(file, mix.Mix(0, mix.End));
                    File.Move(temp, path, overwrite: true);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            });
        }
        catch (Exception ex) { Report(ex); }
        finally { _busy = false; RefreshEditor(); }
    }

    private void Transport(bool record)
    {
        if (Active) { StopTransport(); return; }
        if (_busy || !CommitNumericDrafts(DialogContent)) return;
        _view.CancelDrag();
        try
        {
            var audioEnd = Timeline.End;
            _end = Math.Max(_sceneEnd, audioEnd);
            if (_cursor >= (record ? MaxSamples : _end)) Seek(0);
            _origin = _cursor;
            if (record)
            {
                if (Timeline.Tracks.Length >= MaxTracks && (Track is null || Track.Clips.Any(c => c.End > _cursor)))
                    throw new InvalidDataException("Choose an empty track to record.");
                var remaining = Math.Min(MaxSourceBytes, MaxTotalBytes - Timeline.ByteCount) / 2;
                if (remaining <= 0 || Timeline.Tracks.Sum(t => t.Clips.Length) >= MaxClips)
                    throw new InvalidDataException("Audio is empty or exceeds the scene limit.");
                _end = Math.Min(MaxSamples, _origin + (int)remaining);
                var until = Math.Min(_end, audioEnd);
                var backing = _backing.Checked && Timeline.IsAudible(_origin, until) ? Timeline.Mix(_origin, until) : null;
                _recorder.Start();
                _recording = true;
                if (backing is not null) _player.Play(backing);
            }
            else if (Timeline.IsAudible(_origin, audioEnd))
                _player.Play(Timeline.Mix(_origin, audioEnd));
            _clock.Restart();
            _timer.Start();
        }
        catch (Exception ex)
        {
            // A failed monitoring device must not leave a partial take in history.
            _recorder.Discard();
            _recording = false;
            StopTransport();
            Report(ex);
        }
        RefreshEditor();
    }

    private void TickTransport()
    {
        var position = Math.Min(_end, _origin + (int)(_clock.Elapsed.TotalSeconds * Rate));
        Seek(position);
        if (position >= _end)
        {
            var reachedLimit = _recording;
            StopTransport();
            if (reachedLimit)
                _hint.Text = T("Recording stopped at the take or scene limit. Check the last clip before continuing.");
        }
    }

    private void StopTransport()
    {
        _timer.Stop();
        _clock.Reset();
        _player.Stop();
        if (_recording)
        {
            _recording = false;
            try
            {
                var pcm = _recorder.Stop();
                if (pcm.Length > 0)
                {
                    var length = Math.Min(pcm.Length / 2, _end - _origin);
                    if (length * 2 < pcm.Length) Array.Resize(ref pcm, length * 2);
                    var name = T("Take") + $" {DateTime.Now:HH-mm-ss}";
                    Edit(() => AddTake(_state, name, _origin, pcm));
                    Seek(_origin + length);
                }
            }
            catch (Exception ex) { Report(ex); }
        }
        RefreshEditor();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _view.CancelDrag()) return true;
        if (!_busy && !_volume.ContainsFocus && !_backing.Focused)
        {
            if (keyData == Keys.Space) { Transport(false); return true; }
            if (!Active)
            {
                switch (keyData)
                {
                    case Keys.Control | Keys.Z: History(_undo, _redo); return true;
                    case Keys.Control | Keys.Y: History(_redo, _undo); return true;
                    case Keys.Delete: DeleteClip(); return true;
                    case Keys.Home: Seek(0); return true;
                    case Keys.Left: Seek(FrameSample(PlayheadFrame - 1, _fps)); return true;
                    case Keys.Right: Seek(FrameSample(PlayheadFrame + 1, _fps)); return true;
                }
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (Active) StopTransport();
        if (_busy || DialogResult != DialogResult.OK && !ReferenceEquals(Timeline, _original) &&
            ModernMessageDialog.Show(this, T("Discard the audio edits and new recordings?"), T("Dubbing and Audio Tracks…"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            e.Cancel = true;
            DialogResult = DialogResult.None;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _player.Dispose();
            _recorder.Dispose();
        }
        base.Dispose(disposing);
    }
}
