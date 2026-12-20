namespace VectorAnimationEngine;

internal sealed partial class TimelineStrip
{
    internal enum AudioAction { Tracks, Add, Import, Editor, Split, Delete, Mute, Solo, Quieter, Louder, TrimLeft, TrimRight }
    internal event Action<AudioAction>? AudioRequested;
    internal event Action<Guid, DubbingClip, Guid>? AudioClipEdited;
    internal event Action<string[], Guid?, int>? AudioFilesDropped;
    internal Guid? AudioTrackId { get; private set; }
    internal Guid? AudioClipId { get; private set; }
    private readonly DubbingTrackView _audioRows = new() { Visible = false };
    private DubbingTrackView.AudioDrop _gridAudioDrop = null!;
    private readonly List<(SvgIconButton Button, AudioAction Action, string Hint)> _audioButtons = [];
    private DubbingTimeline _audio = DubbingTimeline.Empty;
    private bool _showAudio;
    private DubbingClip? _selectedAudioClip;
    private int _lastAudioSample;

    private void InitializeAudioUi()
    {
        Add(SvgIconKind.AudioWave, AudioAction.Tracks, "Show or hide audio tracks");
        Add(SvgIconKind.AudioAdd, AudioAction.Add, "Add track");
        Add(SvgIconKind.AudioImport, AudioAction.Import, "Import audio…");
        Add(SvgIconKind.AudioMicrophone, AudioAction.Editor, "Dubbing and Audio Tracks…");
        Add(SvgIconKind.AudioSplit, AudioAction.Split, "Split");
        Add(SvgIconKind.AudioDelete, AudioAction.Delete, "Delete clip");
        Controls.Add(_audioRows);
        _gridAudioDrop = new(this, GridAudioTargetAt, (files, track, at) => AudioFilesDropped?.Invoke(files, track, at));
        _audioRows.AudioFilesDropped += (files, track, at) => AudioFilesDropped?.Invoke(files, track, at);
        _audioRows.Selected += (track, clip, _) => SelectAudio(track, clip);
        _audioRows.FrameRequested += frame =>
        {
            if (IsPlaying) PlaybackRequested?.Invoke(this, EventArgs.Empty);
            if (frame <= EndFrame || _firstVisibleFrame <= EndFrame) CurrentFrame = frame;
        };
        _audioRows.SeekCompleted += () => PlayheadScrubCompleted?.Invoke(this, EventArgs.Empty);
        _audioRows.ScrollRequested += delta => SetFirstVisibleFrame(_firstVisibleFrame + delta);
        _audioRows.TrackSwitchRequested += solo => AudioRequested?.Invoke(solo ? AudioAction.Solo : AudioAction.Mute);
        _audioRows.ClipEdited += (from, clip, to) => AudioClipEdited?.Invoke(from, clip, to);
        _audioRows.EditorRequested += () => AudioRequested?.Invoke(AudioAction.Editor);

        void Add(SvgIconKind icon, AudioAction action, string hint)
        {
            var button = new SvgIconButton(icon) { AccessibleName = UiLocalization.T(hint), Visible = false, TabStop = true };
            Theme.StyleToolbarButton(button);
            _layerControlToolTip.SetToolTip(button, button.AccessibleName);
            button.Click += (_, _) =>
            {
                if (action == AudioAction.Tracks)
                {
                    _showAudio = !_audioRows.Visible;
                    if (_showAudio) MakeRoomForAudio();
                    RefreshAudioLayout();
                }
                else AudioRequested?.Invoke(action);
            };
            _audioButtons.Add((button, action, hint));
            Controls.Add(button);
        }
    }

    private DubbingTrackView.DropTarget? GridAudioTargetAt(Point point)
    {
        if (_sceneDefinition is null || _shotFilterActive || HeightResizeActive || !DockContentBounds.Contains(point))
            return null;
        var layout = CreateLayout();
        if (point.Y < HeaderHeight || point.Y >= layout.RowBottom || point.X >= layout.TrackRight) return null;
        var frame = point.X < layout.TrackLeft ? _currentFrame : FrameFromX(point.X, layout);
        var x = layout.TrackLeft + (frame - _firstVisibleFrame) * _frameCellWidth;
        return new(null, DubbingTimeline.FrameSample(frame, PlaybackFps), frame,
            x >= layout.TrackLeft && x < layout.TrackRight ? x : null,
            Rectangle.FromLTRB(DockContentBounds.Left, HeaderHeight, layout.TrackRight, layout.RowBottom));
    }

    private void BindAudio(bool contextChanged)
    {
        var next = _sceneDefinition?.Dubbing ?? DubbingTimeline.Empty;
        if (!contextChanged && ReferenceEquals(next, _audio)) return;
        _gridAudioDrop.Clear();
        _audioRows.CancelDrag();
        if (contextChanged || _audio.Tracks.IsEmpty && !next.Tracks.IsEmpty) _showAudio = !next.Tracks.IsEmpty;
        _audio = next;
        _lastAudioSample = next.End;
        SelectAudio(contextChanged ? null : AudioTrackId, contextChanged ? null : AudioClipId);
    }

    private void SelectAudio(Guid? trackId, Guid? clipId)
    {
        var track = _audio.Tracks.FirstOrDefault(t => t.Id == trackId) ?? _audio.Tracks.FirstOrDefault();
        _selectedAudioClip = track?.Clips.FirstOrDefault(c => c.Id == clipId);
        AudioTrackId = track?.Id;
        AudioClipId = _selectedAudioClip?.Id;
        _audioRows.Bind(_audio, PlaybackFps, 0, AudioTrackId, AudioClipId);
        BindPostTracks();
        UpdateAudioCommands();
    }

    internal void RefreshAudio(SceneDefinition scene, Guid? track, Guid? clip, bool reveal)
    {
        if (!ReferenceEquals(_sceneDefinition, scene)) return;
        _postTracks?.ClearPostSelection();
        _audio = scene.Dubbing;
        _lastAudioSample = _audio.End;
        if (reveal && !_audio.Tracks.IsEmpty)
        {
            _showAudio = true;
            MakeRoomForAudio();
        }
        RefreshAudioLayout();
        SelectAudio(track, clip);
    }

    private void RefreshAudioLayout()
    {
        if (!_showAudio) _audioRows.CancelDrag();
        LayoutHeaderControls(CreateLayout(), IsOnionSkinControlsAvailable());
        EnsureActiveTrackVisible();
        SetFirstVisibleFrame(_firstVisibleFrame, invalidate: false);
        Invalidate();
    }

    private void MakeRoomForAudio()
    {
        if (_shotFilterActive || ContentHeight == 0 || HeightResizeActive || CanStartHeightResize?.Invoke() == false) return;
        var layout = CreateLayout();
        if (layout.RowBottom < layout.ScrollTop) return;
        var height = layout.RowTop - DockContentBounds.Top + _rowHeight
            + ScaleTimelineMetric(DubbingTrackView.CompactHeight) + HorizontalScrollHeight;
        height = Math.Min(height, MaximumContentHeight?.Invoke() ?? height);
        if (height <= ContentHeight) return;
        HeightResizeStarted?.Invoke(this, EventArgs.Empty);
        SetContentHeight(height);
        HeightResizeCompleted?.Invoke(true);
    }

    private int AudioHeight(int available)
    {
        if (!_showAudio || _sceneDefinition is null || _shotFilterActive) return 0;
        var row = ScaleTimelineMetric(DubbingTrackView.CompactHeight);
        // Reserve one animation row. A very short dock can still show a compact waveform.
        var room = available - _rowHeight;
        if (room < ScaleTimelineMetric(22)) return 0;
        if (room < row) return room;
        var rows = Math.Max(1, Math.Min(room / row, (available * 2 / 3 + ScaleTimelineMetric(3)) / row));
        return row * Math.Min(rows, Math.Max(1, _audio.Tracks.Length));
    }

    private int AudioButtonCount => _sceneDefinition is null || _shotFilterActive ? 0
        : DockContentBounds.Width >= ScaleTimelineMetric(410) ? _audioButtons.Count
        : DockContentBounds.Width >= ScaleTimelineMetric(310) ? 4 : 2;
    private int AudioButtonPitch => ScaleTimelineMetric(29);
    private int AudioToolsWidth => AudioButtonCount == 0 ? 0 : AudioButtonCount * AudioButtonPitch + ScaleTimelineMetric(8);

    private void LayoutAudio(TimelineLayout layout, Rectangle addBounds)
    {
        var count = AudioButtonCount;
        var left = addBounds.Left - AudioToolsWidth;
        for (var i = 0; i < _audioButtons.Count; i++)
        {
            var (button, action, hint) = _audioButtons[i];
            var visible = count == 2 ? action is AudioAction.Tracks or AudioAction.Editor : i < count;
            SetControlVisible(button, visible);
            if (!visible) continue;
            var label = UiLocalization.T(hint);
            if (_layerControlToolTip.GetToolTip(button) != label)
            {
                button.AccessibleName = label;
                _layerControlToolTip.SetToolTip(button, label);
            }
            SetControlBounds(button, new Rectangle(left, addBounds.Top, addBounds.Width, addBounds.Height));
            left += AudioButtonPitch;
        }
        var show = layout.RowBottom < layout.ScrollTop;
        if (count > 0 && UiMotion.IsActive(_audioButtons[0].Button) != show)
            Theme.StyleToolbarButton(_audioButtons[0].Button, show);
        if (show)
        {
            SetControlBounds(_audioRows, Rectangle.FromLTRB(DockContentBounds.Left, layout.RowBottom, layout.TrackRight, layout.ScrollTop));
            SyncAudioWindow(layout);
        }
        else _audioRows.CancelDrag();
        SetControlVisible(_audioRows, show);
        UpdateAudioCommands();
    }

    private void SyncAudioWindow(TimelineLayout layout)
    {
        if (layout.ScrollTop <= layout.RowBottom) return;
        _audioRows.SetFrameWindow(layout.TrackLeft - DockContentBounds.Left, _frameCellWidth, _firstVisibleFrame,
            _currentFrame, _knownFrameCount, PlaybackFps);
    }

    private void UpdateAudioCommands()
    {
        if (_sceneDefinition is null) return;
        var at = DubbingTimeline.FrameSample(_currentFrame, PlaybackFps);
        foreach (var (button, action, _) in _audioButtons)
        {
            button.Enabled = action switch
            {
                AudioAction.Add => _audio.Tracks.Length < DubbingTimeline.MaxTracks,
                AudioAction.Import => at < DubbingTimeline.MaxSamples,
                AudioAction.Split => _audioRows.Visible && _selectedAudioClip is { } c && at > c.Start && at < c.End,
                AudioAction.Delete => _audioRows.Visible && AudioClipId.HasValue,
                _ => true
            };
        }
    }

    internal bool HandleAudioKey(Keys key)
    {
        if (_postMode && _postPanel?.ContainsFocus == true && _postTracks != null)
        {
            switch (key)
            {
                case Keys.Escape: return _postTracks.CancelDrag();
                case Keys.Q: RequestPostAction(AudioAction.TrimLeft); return true;
                case Keys.W: RequestPostAction(AudioAction.TrimRight); return true;
                case Keys.Control | Keys.B: RequestPostAction(AudioAction.Split); return true;
                case Keys.Delete:
                case Keys.Back: RequestPostAction(AudioAction.Delete); return true;
                case (Keys.Control | Keys.C) or (Keys.Control | Keys.X) when !HasVisualSelection && _selectedAudioClip != null:
                    _postTracks.CopyAudio(_selectedAudioClip);
                    if (key == (Keys.Control | Keys.X)) RequestPostAction(AudioAction.Delete);
                    UpdatePostCommands();
                    return true;
                case Keys.Control | Keys.C:
                case Keys.Control | Keys.X:
                case Keys.Control | Keys.V:
                    _postTracks.EditPostSelection(key);
                    UpdatePostCommands();
                    return true;
                case Keys.Up:
                case Keys.Down: _postTracks.ClearPostSelection(); break;
            }
        }
        if (!_audioRows.ContainsFocus && _postTracks?.ContainsFocus != true) return false;
        switch (key)
        {
            case Keys.Escape: return _audioRows.CancelDrag();
            case Keys.Space: PlaybackRequested?.Invoke(this, EventArgs.Empty); break;
            case Keys.Left: CurrentFrame--; break;
            case Keys.Right: CurrentFrame++; break;
            case Keys.Up:
            case Keys.Down:
                if (_audio.Tracks.Length == 0) break;
                var index = _audio.Tracks.IndexOf(_audio.Tracks.First(t => t.Id == AudioTrackId));
                SelectAudio(_audio.Tracks[Math.Clamp(index + (key == Keys.Up ? -1 : 1), 0, _audio.Tracks.Length - 1)].Id, null);
                break;
            case Keys.M: AudioRequested?.Invoke(AudioAction.Mute); break;
            case Keys.S: AudioRequested?.Invoke(AudioAction.Solo); break;
            case Keys.Enter: AudioRequested?.Invoke(AudioAction.Editor); break;
            case Keys.Delete:
            case Keys.Back:
                if (AudioClipId.HasValue) AudioRequested?.Invoke(AudioAction.Delete);
                break;
            default: return false;
        }
        return true;
    }
}
