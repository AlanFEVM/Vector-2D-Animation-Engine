using static VectorAnimationEngine.UiLocalization;

namespace VectorAnimationEngine;

internal sealed partial class TimelineStrip
{
    private Panel? _postPanel;
    private DubbingTrackView? _postTracks;
    private bool _postMode;
    private bool _switchingWorkspace;
    private readonly Dictionary<AudioAction, Button> _postAudioButtons = [];
    internal Func<SceneShotDefinition?>? PostCamera { get; set; }
    internal event Action? PostBindingChanged;
    internal event Action? PostTransportChanged;
    internal event Action<PostEdit>? PostEditRequested;
    internal event Action<DubbingClip, DubbingSource>? PasteAudioRequested;
    internal PostClip? VisualSelection => _postMode ? _postTracks?.SelectedPostClip : null;
    internal bool HasVisualSelection => VisualSelection != null;
    internal bool CameraSelected => _postTracks?.CameraSelected == true;
    private Button _restorePost = null!, _postCut = null!, _postCopy = null!, _postPaste = null!;
    internal event Action<bool>? PostHistoryRequested;

    internal Guid? SelectedSourceId => _selectedAudioClip?.SourceId;

    internal void RefreshPostEdit()
    {
        _postTracks?.CancelDrag();
        BindPostTracks();
    }

    private void RequestPostAction(AudioAction action)
    {
        var key = action switch
        {
            AudioAction.Split => Keys.Control | Keys.B,
            AudioAction.TrimLeft => Keys.Q,
            AudioAction.TrimRight => Keys.W,
            AudioAction.Delete => Keys.Delete,
            _ => Keys.None
        };
        if (HasVisualSelection && key != Keys.None) _postTracks!.EditPostSelection(key);
        else AudioRequested?.Invoke(action);
    }

    // Both the inspector width and the timeline height may change while switching
    // workspaces. Keep the outgoing controls at their old size until the new
    // context and final dock bounds are available.
    internal void BeginWorkspaceLayout()
    {
        _switchingWorkspace = true;
        SuspendLayout();
    }

    internal void EndWorkspaceLayout()
    {
        _switchingWorkspace = false;
        try
        {
            if (_postMode) LayoutPostPanel();
            else LayoutHeaderControls(CreateLayout(), IsOnionSkinControlsAvailable());
        }
        finally { ResumeLayout(true); }
    }

    internal void SetPostMode(bool enabled)
    {
        if (!enabled && _postPanel?.ContainsFocus == true) Focus();
        _postMode = enabled;
        if (enabled && _postPanel is null) CreatePostPanel();
        BindPostTracks();
        if (enabled) _postTracks?.Focus();
    }

    private void CreatePostPanel()
    {
        var tracks = new DubbingTrackView { Dock = DockStyle.Fill, CameraProvider = PostCamera };
        _postTracks = tracks;
        tracks.PostEdited += edit =>
        {
            if (AudioClipId.HasValue) SelectAudio(AudioTrackId, null);
            PostEditRequested?.Invoke(edit);
        };
        tracks.PasteAudioRequested += (clip, source) => PasteAudioRequested?.Invoke(clip, source);
        var tools = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = ScaleTimelineMetric(36), BackColor = Theme.Panel,
            WrapContents = true, AutoScroll = false, Padding = new Padding(ScaleTimelineMetric(4), 0, 0, 0)
        };
        _postPanel = new Panel { BackColor = Theme.Panel, Visible = false };
        _postPanel.Controls.Add(tracks);
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3, RowCount = 1, BackColor = Theme.Panel
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var audioTools = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Margin = Padding.Empty, BackColor = Theme.Panel
        };
        tools.Margin = Padding.Empty;
        toolbar.Controls.Add(tools, 0, 0);
        toolbar.Controls.Add(audioTools, 1, 0);
        _postPanel.Controls.Add(toolbar);
        Controls.Add(_postPanel);
        _postPanel.BringToFront();
        SizeChanged += (_, _) =>
        {
            if (!_switchingWorkspace) LayoutPostPanel();
        };
        IconButton(SvgIconKind.Camera, "Camera details", tracks.ToggleCameraDetails);
        var grid = IconButton(SvgIconKind.Grid, "Frame grid", () =>
        {
            tracks.FrameGrid = !tracks.FrameGrid;
            tracks.Invalidate();
        });
        grid.Click += (_, _) => Theme.StyleToolbarButton(grid, tracks.FrameGrid);
        var zoomBar = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Margin = new Padding(0, 0, ScaleTimelineMetric(6), 0)
        };
        toolbar.Controls.Add(zoomBar, 2, 0);
        var zoom = new ModernSlider
        {
            Minimum = 0, Maximum = DubbingTrackView.MaxPostZoom, Value = tracks.PostZoom,
            SmallChange = 1, LargeChange = 20, TickFrequency = 0, CompactWidth = true,
            Width = ScaleTimelineMetric(132), Height = ScaleTimelineMetric(28),
            Margin = new Padding(0, ScaleTimelineMetric(4), 0, 0), AccessibleName = T("Timeline zoom")
        };
        _layerControlToolTip.SetToolTip(zoom, zoom.AccessibleName);
        var zoomOut = IconButton(SvgIconKind.ZoomOut, "Zoom out", () => tracks.Zoom(false), zoomBar);
        zoomBar.Controls.Add(zoom);
        var zoomIn = IconButton(SvgIconKind.ZoomIn, "Zoom in", () => tracks.Zoom(true), zoomBar);
        zoom.ValueChanged += (_, _) => tracks.PostZoom = zoom.Value;
        tracks.PostZoomChanged += value =>
        {
            zoom.Value = value;
            zoomOut.Enabled = value > zoom.Minimum;
            zoomIn.Enabled = value < zoom.Maximum;
        };
        Separator();
        IconButton(SvgIconKind.Undo, "Undo", () => PostHistoryRequested?.Invoke(false));
        IconButton(SvgIconKind.Redo, "Redo", () => PostHistoryRequested?.Invoke(true));
        Separator();
        AddAudioButton(SvgIconKind.SplitClip, AudioAction.Split, "Split at playhead (Ctrl+B)");
        AddAudioButton(SvgIconKind.TrimLeft, AudioAction.TrimLeft, "Trim left to playhead (Q)");
        AddAudioButton(SvgIconKind.TrimRight, AudioAction.TrimRight, "Trim right to playhead (W)");
        Separator();
        _postCut = ClipboardButton(SvgIconKind.AudioSplit, "Cut", Keys.X);
        _postCopy = ClipboardButton(SvgIconKind.Copy, "Copy", Keys.C);
        _postPaste = ClipboardButton(SvgIconKind.PasteClip, "Paste", Keys.V);
        AddAudioButton(SvgIconKind.AudioDelete, AudioAction.Delete, "Delete clip");
        Separator();
        _restorePost = IconButton(SvgIconKind.ResetEdit, "Restore picture and camera", () =>
        {
            tracks.ClearPostSelection();
            PostEditRequested?.Invoke(PostEdit.Original);
        });

        foreach (var (source, action, hint) in _audioButtons)
            if (action is AudioAction.Add or AudioAction.Import or AudioAction.Editor)
                AddAudioButton(source.Icon, action, hint, audioTools);
        Separator(audioTools);
        AddAudioButton(SvgIconKind.AudioSpeaker, AudioAction.Mute, "Mute", audioTools);
        AddAudioButton(SvgIconKind.AudioSolo, AudioAction.Solo, "Solo track", audioTools);
        AddAudioButton(SvgIconKind.Remove, AudioAction.Quieter, "Lower track volume", audioTools);
        AddAudioButton(SvgIconKind.Add, AudioAction.Louder, "Raise track volume", audioTools);
        Separator(audioTools);
        tools.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        tools.AutoSize = true;
        toolbar.SizeChanged += (_, _) => FitTools();
        FitTools();

        void FitTools()
        {
            var compact = toolbar.Width < ScaleTimelineMetric(980);
            var wide = toolbar.Width >= ScaleTimelineMetric(1180);
            zoom.Width = ScaleTimelineMetric(compact ? 80 : 132);
            var gap = ScaleTimelineMetric(compact ? 3 : wide ? 12 : 6);
            var width = ScaleTimelineMetric(compact ? 26 : wide ? 34 : 30);
            foreach (var group in new[] { tools, audioTools })
            {
                group.SuspendLayout();
                foreach (Control tool in group.Controls)
                {
                    if (tool is Button) tool.Width = width;
                    else tool.Margin = new Padding(gap, ScaleTimelineMetric(10), gap, 0);
                }
                group.ResumeLayout(true);
            }
        }

        tracks.AudioFilesDropped += (files, track, at) => AudioFilesDropped?.Invoke(files, track, at);
        tracks.ClipEdited += (from, clip, to) => AudioClipEdited?.Invoke(from, clip, to);
        tracks.TrackSwitchRequested += solo => AudioRequested?.Invoke(solo ? AudioAction.Solo : AudioAction.Mute);
        tracks.Selected += (track, clip, sample) =>
        {
            SelectAudio(track, clip);
            if (sample.HasValue) Seek(DubbingTimeline.SampleFrame(sample.Value, PlaybackFps));
        };
        tracks.FrameRequested += Seek;
        tracks.SeekCompleted += () => PlayheadScrubCompleted?.Invoke(this, EventArgs.Empty);

        void Seek(int frame)
        {
            if (IsPlaying) PlaybackRequested?.Invoke(this, EventArgs.Empty);
            CurrentFrame = frame;
        }

        void AddAudioButton(SvgIconKind icon, AudioAction action, string hint, Control? parent = null) =>
            _postAudioButtons[action] = IconButton(icon, hint, () => RequestPostAction(action), parent);

        void Separator(Control? parent = null) => (parent ?? tools).Controls.Add(new Panel
        {
            Width = 1, Height = ScaleTimelineMetric(16), BackColor = Theme.Mix(Theme.Panel, Theme.Text, .2f),
            Margin = new Padding(ScaleTimelineMetric(6), ScaleTimelineMetric(10), ScaleTimelineMetric(6), 0)
        });

        Button ClipboardButton(SvgIconKind icon, string hint, Keys key) => IconButton(icon, hint, () =>
        {
            tracks.Focus();
            HandleAudioKey(Keys.Control | key);
        });

        SvgIconButton IconButton(SvgIconKind icon, string hint, Action execute, Control? parent = null)
        {
            var button = new SvgIconButton(icon);
            Configure(button, hint, execute, parent);
            return button;
        }

        void Configure(Button button, string hint, Action execute, Control? parent = null)
        {
            Theme.StyleToolbarButton(button);
            button.Size = new Size(ScaleTimelineMetric(30), ScaleTimelineMetric(28));
            button.Margin = new Padding(1, ScaleTimelineMetric(4), 1, 0);
            button.AccessibleName = T(hint);
            button.TabStop = true;
            _layerControlToolTip.SetToolTip(button, button.AccessibleName);
            button.Click += (_, _) => execute();
            (parent ?? tools).Controls.Add(button);
        }
    }

    internal void RefreshPostCamera() => _postTracks?.Invalidate();

    private void LayoutPostPanel()
    {
        if (_postPanel is null || !_postMode) return;
        var bounds = DockContentBounds;
        var top = Math.Min(bounds.Bottom, Math.Max(bounds.Top, DockGripBounds.Bottom));
        _postPanel.Bounds = Rectangle.FromLTRB(bounds.Left, top, bounds.Right, bounds.Bottom);
    }

    private void BindPostTracks()
    {
        if (_postTracks is null || _postPanel is null) return;
        var scene = _postMode ? _sceneDefinition : null;
        if (scene is null && _postTracks.PostScene is null) return;
        LayoutPostPanel();
        var wasOpen = _postTracks.PostScene != null;
        _postTracks.BindPost(scene, PlaybackFps, AudioTrackId, AudioClipId);
        if (wasOpen != (scene != null))
        {
            _postPanel.Visible = scene != null;
            if (scene != null)
            {
                _audioRows.CancelDrag();
                foreach (Control child in Controls)
                    if (child != _postPanel) child.Visible = false;
            }
            else
            {
                _headerLayoutKey = null;
                LayoutHeaderControls(CreateLayout(), IsOnionSkinControlsAvailable());
                Invalidate();
            }
        }
        UpdatePostCursor(follow: !wasOpen);
        if (scene != null) PostBindingChanged?.Invoke();
    }

    private void UpdatePostCursor(bool follow = true)
    {
        if (_postTracks?.PostScene is null) return;
        _postTracks.SetPostFrame(CurrentFrame, follow);
        UpdatePostCommands();
    }

    private void UpdatePostCommands()
    {
        if (_postTracks?.PostScene is null) return;
        PostTransportChanged?.Invoke();
        _restorePost.Enabled = _postTracks.PostScene.EditList != PostEdit.Original;
        var visual = _postTracks.SelectedPostClip;
        _postCut.Enabled = _postCopy.Enabled = visual != null || AudioClipId.HasValue;
        _postPaste.Enabled = _postTracks.CanPaste;
        var track = visual != null ? null : _audio.Tracks.FirstOrDefault(t => t.Id == AudioTrackId);
        var at = DubbingTimeline.FrameSample(CurrentFrame, PlaybackFps);
        foreach (var (action, button) in _postAudioButtons)
        {
            button.Enabled = action switch
            {
                AudioAction.Add => _audio.Tracks.Length < DubbingTimeline.MaxTracks,
                AudioAction.Import => at < DubbingTimeline.MaxSamples,
                AudioAction.Split or AudioAction.TrimLeft or AudioAction.TrimRight when visual != null => visual.Start < CurrentFrame && CurrentFrame < visual.End,
                AudioAction.Split or AudioAction.TrimLeft or AudioAction.TrimRight => _selectedAudioClip is { } c && at > c.Start && at < c.End,
                AudioAction.Delete => visual != null || AudioClipId.HasValue,
                AudioAction.Mute or AudioAction.Solo => track != null,
                AudioAction.Quieter => track?.Volume > 0,
                AudioAction.Louder => track?.Volume < 200,
                _ => true
            };
            if (action is AudioAction.Mute or AudioAction.Solo)
            {
                var active = action == AudioAction.Mute ? track?.Muted == true : track?.Solo == true;
                if (UiMotion.IsActive(button) != active) Theme.StyleToolbarButton(button, active);
            }
        }
    }
}
