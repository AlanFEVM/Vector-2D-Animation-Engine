using static VectorAnimationEngine.UiLocalization;
using AudioAction = VectorAnimationEngine.TimelineStrip.AudioAction;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private bool _postWorkspace;
    private double _postTimelineRatio = 0.44;
    private (bool Inspector, bool Timeline, bool Vault, bool StageEnabled, object? Scene, StageViewState View) _beforePost;
    private Panel _postInspector = null!, _postAssets = null!, _postItems = null!, _postTransport = null!;
    private Label _postSceneName = null!, _postDimensions = null!, _postRate = null!, _postTrackName = null!;
    private Label _postTitle = null!, _postTime = null!;
    private SvgIconButton _postPause = null!, _postFullscreen = null!;
    private Form? _postScreen;
    private InspectorModuleStyle.Section _postMix = null!, _postClipInfo = null!;
    private Label _clipSource = null!, _clipOutput = null!, _clipName = null!;
    private ModernToggleSwitch _postMute = null!, _postSolo = null!;
    private ModernNumericUpDown _postVolume = null!;

    private int ResolveTimelineHeight(ResponsiveWindowMetrics metrics) => _postWorkspace
        ? Math.Clamp((int)(ClientSize.Height * _postTimelineRatio), _timelinePanelMinimumSize.Height,
            Math.Max(_timelinePanelMinimumSize.Height, ClientSize.Height - ScaleDrawingObjectTabMetric(290)))
        : metrics.TimelineHeight;

    private void SetPostWorkspace(bool enabled)
    {
        if (enabled == _postWorkspace || _stage.Parent is not { } host) return;
        StopPlayback();
        FinishPointerInteractionForContextChange();
        HideToolFlyouts();
        _timeline.EndHeightResize(canceled: true);
        using var layout = new WorkspaceLayout(this);
        host.SuspendLayout();
        try
        {
            if (_postInspector is null) CreatePostWorkspace(host);
            _postWorkspace = enabled;
            if (enabled)
                _beforePost = (_inspectorPanelOpen, _timelinePanelOpen, _vaultDrawerOpen, _stage.Enabled,
                    _timeline.Context, _stage.CaptureViewState());
            _inspectorPanelOpen = !enabled && _beforePost.Inspector;
            _timelinePanelOpen = enabled || _beforePost.Timeline;
            _vaultDrawerOpen = !enabled && _beforePost.Vault;
            CompleteVaultDrawerAnimation();
            _stage.Enabled = !enabled && _beforePost.StageEnabled;
            _stageMetrics.Visible = _toolPalette.Visible = !enabled;
            _postInspector!.Visible = _postAssets.Visible = _postTitle.Visible = _postTransport.Visible = enabled;
            ApplyResponsiveWorkbenchLayout(CalculateResponsiveWindowMetrics(Screen.FromControl(this).WorkingArea,
                DeviceDpi, ClientSize, _timelinePanelPreferredHeight));
            UpdateWorkspacePanelButtonStyles();
        }
        finally { host.ResumeLayout(true); }
        _timeline.SetPostMode(enabled);
        LayoutShotPreviewOverlay();
        if (enabled)
        {
            _stage.Fit();
            _beforePostFrame = _frame;
            SetFrame(_frame);
        }
        else
        {
            ReplacePostImage(null, false);
            _stage.ReleaseShotPreviewResources();
            if (ReferenceEquals(_beforePost.Scene, _timeline.Context))
            {
                SetFrame(_beforePostFrame);
                _stage.RestoreViewState(_beforePost.View);
            }
            _beforePost = default;
        }
    }

    private void CreatePostWorkspace(Control host)
    {
        int Px(int value) => ScaleDrawingObjectTabMetric(value);
        Panel Surface(DockStyle dock) => new() { Dock = dock, BackColor = Theme.Panel, Visible = false };
        _postTitle = InspectorModuleStyle.CreateTextLabel();
        _postTitle.Dock = DockStyle.Top;
        _postTitle.Height = Px(38);
        _postTitle.Padding = new Padding(Px(12), 0, 0, 0);
        _postTitle.BackColor = Theme.Top;
        _postTitle.Visible = false;
        _postTransport = Surface(DockStyle.Bottom);
        _postTransport.Height = Px(40);
        _postTime = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true, ForeColor = Theme.Accent, Padding = new Padding(Px(10), 0, 0, 0) };
        _postPause = PostIcon(SvgIconKind.TimelinePlay, "Play animation", TogglePlayback);
        _postFullscreen = PostIcon(SvgIconKind.FullScreen, "Full screen", TogglePostFullscreen);
        _postPause.Width = _postFullscreen.Width = Px(40);
        _postTransport.Controls.AddRange([_postTime, _postPause, _postFullscreen]);
        _postAssets = Surface(DockStyle.Left);
        _postInspector = Surface(DockStyle.Right);
        _postAssets.Padding = new Padding(0, 0, Px(5), 0);
        _postInspector.Padding = new Padding(Px(5), 0, 0, 0);
        _postAssets.BackColor = _postInspector.BackColor = Theme.App;
        foreach (var surface in new Control[] { _postTitle, _postTransport, _postAssets, _postInspector })
        {
            host.Controls.Add(surface);
            surface.SendToBack();
        }
        void ResizeColumns()
        {
            var minimum = CurrentLanguage == UiLanguage.English ? 350 : 300;
            _postAssets.Width = Math.Max(ScaleDrawingObjectTabMetric(minimum), host.ClientSize.Width * 28 / 100);
            _postInspector.Width = host.ClientSize.Width * 26 / 100;
        }
        ResizeColumns();
        host.ClientSizeChanged += (_, _) => ResizeColumns();
        _stage.SizeChanged += (_, _) =>
        {
            if (_postWorkspace && !_switchingWorkspace && !TimelineHeightResizeActive) ResizePostPreview();
        };
        CreateMediaBin();
        _timeline.PostHistoryRequested += ReplayNumericDocumentHistory;
        CreatePostInspector();
        _postImage = new PictureBox { Dock = DockStyle.Fill, Visible = false, BackColor = Color.Black,
            SizeMode = PictureBoxSizeMode.Zoom, TabStop = false };
        _stage.Controls.Add(_postImage);
        _postGpu = new ShotPreviewOverlay.GpuPreviewSurface { Dock = DockStyle.Fill, Visible = false, TabStop = false };
        _stage.Controls.Add(_postGpu);
        _postGpu.HandleDestroyed += (_, _) =>
        {
            if (_postWorkspace) _stage.ReleaseShotPreviewOutput();
            _postFrameKey = null;
        };
        _postImage.Disposed += (_, _) => _postImage.Image?.Dispose();
        _timeline.PostEditRequested += CommitPostEdit;
        _timeline.PasteAudioRequested += PastePostAudio;
        _timeline.PostBindingChanged += RefreshPostWorkspace;
        _timeline.PostTransportChanged += RefreshPostTime;
    }

    private int _beforePostFrame;
    private PictureBox _postImage = null!;
    private ShotPreviewOverlay.GpuPreviewSurface _postGpu = null!;
    private ShotPreviewFrameKey? _postFrameKey;
    internal event Action<int, int>? PostGpuFramePresented;
    private int TransportFrame => _postWorkspace ? _timeline.CurrentFrame : _frame;

    private void ClampPostPlayhead()
    {
        if (_postWorkspace && TransportFrame > _timeline.EndFrame) SetFrame(_timeline.EndFrame);
    }

    private void PastePostAudio(DubbingClip clip, DubbingSource source)
    {
        if (!_postWorkspace || _timeline.Context is not SceneDefinition scene || !ReferenceEquals(scene, ActiveScene())) return;
        var audio = scene.Dubbing;
        var track = audio.Tracks.FirstOrDefault(t => t.Id == _timeline.AudioTrackId);
        if (track == null) return;
        StopPlayback();
        var pasted = clip with { Id = Guid.NewGuid(), Start = DubbingTimeline.FrameSample(TransportFrame, _playbackSettings.Fps) };
        if (!audio.Sources.Any(s => s.Id == source.Id)) audio = audio with { Sources = audio.Sources.Add(source) };
        try
        {
            var next = audio.Replace(track with { Clips = track.Clips.Add(pasted) });
            CommitDubbing(scene, next, track.Id, pasted.Id);
        }
        catch (InvalidDataException ex) { ReportAudioError(ex); }
    }

    private void CommitPostEdit(PostEdit next)
    {
        if (!_postWorkspace || _timeline.Context is not SceneDefinition scene || !ReferenceEquals(scene, ActiveScene())) return;
        var previous = scene.EditList;
        if (previous == next) return;
        var position = TransportFrame;
        void Apply(PostEdit state)
        {
            StopPlayback();
            scene.SetEditList(state);
            if (!_postWorkspace || !ReferenceEquals(_timeline.Context, scene)) return;
            _timeline.RefreshPostEdit();
            SetFrame(position);
        }
        Apply(next);
        PushPanelHistory(new(_project, () => Apply(previous), () => Apply(next)));
    }

    private void ResizePostPreview()
    {
        _stage.Fit();
        if (_timeline.Context is SceneDefinition scene && _postImage != null) ShowPostFrame(scene, TransportFrame);
    }

    private void ReplacePostImage(Bitmap? image, bool visible, bool gpu = false)
    {
        _postFrameKey = null;
        _stage.SetPostPreviewVisible(visible);
        if (!gpu && _postGpu.Visible) _stage.ReleaseShotPreviewOutput();
        _postGpu.Visible = gpu;
        var previous = _postImage.Image;
        if (previous != image)
        {
            _postImage.Image = image;
            previous?.Dispose();
        }
        _postImage.Visible = visible && !gpu;
    }

    private void ShowPostFrame(SceneDefinition scene, int output)
    {
        if (scene.SourceFrame(output) == null)
        {
            ReplacePostImage(null, true);
            return;
        }
        var shot = _timeline.PostCamera?.Invoke();
        var fps = _playbackSettings.Fps;
        if (shot != null && scene.SourceFrame(output, true) is int frame)
        {
            var settings = scene.TryEvaluateShotPlaybackSettings(shot.Id, frame, 0, fps, out var evaluated)
                ? evaluated : shot.Settings;
            SceneShotSettings? anchor = settings.Parallax.Enabled ? scene.ResolveShotParallaxAnchor(shot.Id, frame) : null;
            var time = shot.MicroMotion.Enabled ? shot.SamplePlaybackTime(frame / (double)fps) : 0;
            var size = _stage.ClientSize;
            var planar = _stage.UsesPlanarShotCapture(settings);
            var window = planar && _stage.GpuAccelerationActive && size.Width <= 4096 && size.Height <= 4096
                ? _postGpu.Handle : IntPtr.Zero;
            var key = new ShotPreviewFrameKey(_stage.CreateShotPreviewSourceState(planar), settings,
                anchor ?? default, size, time, shot.MicroMotion, window);
            if (_postFrameKey == key && (_postImage.Image != null || window != IntPtr.Zero && _stage.HasShotPreviewOutput(window)))
                return;
            _stage.SetPostPreviewVisible(true);
            if (_stage.TryCaptureShotPreview(settings, size, out var image, anchor, time, shot.MicroMotion,
                window == IntPtr.Zero ? null : (window, size)))
            {
                ReplacePostImage(image, true, gpu: image is null);
                _postFrameKey = key;
                if (image is null) PostGpuFramePresented?.Invoke(output, frame);
                return;
            }
        }
        ReplacePostImage(null, false);
    }

    private void RefreshPostTime()
    {
        string Clock(int frame) => TimeSpan.FromSeconds(frame / (double)Math.Max(1, _timeline.PlaybackFps)).ToString(@"hh\:mm\:ss\.ff");
        _postTime.Text = $"{Clock(_timeline.CurrentFrame)}  /  {Clock(_timeline.EndFrame + 1)}";
        var icon = _timeline.IsPlaying ? SvgIconKind.TimelinePause : SvgIconKind.TimelinePlay;
        if (_postPause.Icon != icon)
            SetPostIcon(_postPause, icon, _timeline.IsPlaying ? "Pause animation" : "Play animation");
    }

    private SvgIconButton PostIcon(SvgIconKind icon, string hint, Action action)
    {
        var button = new SvgIconButton(icon) { Dock = DockStyle.Right, Width = ScaleDrawingObjectTabMetric(32),
            AccessibleName = T(hint), TabStop = true };
        Theme.StyleToolbarButton(button);
        button.Click += (_, _) => action();
        button.MouseEnter += (_, _) => _toolTip.ShowFor(button, button.AccessibleName!);
        button.MouseLeave += (_, _) => _toolTip.HideTip();
        return button;
    }

    private static void SetPostIcon(SvgIconButton button, SvgIconKind icon, string hint)
    {
        button.Icon = icon;
        button.AccessibleName = T(hint);
        button.Invalidate();
    }

    private void TogglePostFullscreen()
    {
        if (_postScreen != null)
        {
            _postScreen.Close();
            return;
        }
        if (_stage.Parent is not { } host) return;
        var stageIndex = host.Controls.GetChildIndex(_stage);
        var barIndex = host.Controls.GetChildIndex(_postTransport);
        using var screen = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
            Bounds = Screen.FromControl(_stage).Bounds, BackColor = Color.Black, KeyPreview = true, ShowInTaskbar = false };
        screen.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Escape or Keys.Space)) return;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape) screen.Close();
            else TogglePlayback();
        };
        _postScreen = screen;
        host.SuspendLayout();
        try
        {
            screen.Controls.AddRange([_stage, _postTransport]);
            SetPostIcon(_postFullscreen, SvgIconKind.ExitFullScreen, "Exit full screen");
            screen.ShowDialog(this);
        }
        finally
        {
            _postScreen = null;
            SetPostIcon(_postFullscreen, SvgIconKind.FullScreen, "Full screen");
            host.Controls.AddRange([_stage, _postTransport]);
            host.Controls.SetChildIndex(_stage, stageIndex);
            host.Controls.SetChildIndex(_postTransport, barIndex);
            host.ResumeLayout(true);
            _postFullscreen.Focus();
        }
    }

    private void CreatePostInspector()
    {
        var page = new ThemedScrollPanel { Dock = DockStyle.Fill, IsInspectorPage = true };
        _postInspector.Controls.Add(page);
        var details = new Panel { Dock = DockStyle.Top, BackColor = Theme.Panel };
        page.Content.Controls.Add(details);
        InspectorModuleStyle.Section? sceneSection = null;
        sceneSection = new InspectorModuleStyle.Section(T("Scene properties"), Arrange);
        _postMix = new InspectorModuleStyle.Section(T("Track properties"), Arrange);
        _postClipInfo = new InspectorModuleStyle.Section(T("Clip properties"), Arrange) { Visible = false };
        details.Controls.AddRange([_postClipInfo, _postMix, sceneSection]);
        _clipName = InspectorModuleStyle.CreateReadOnlyValueLabel();
        _clipSource = InspectorModuleStyle.CreateReadOnlyValueLabel();
        _clipOutput = InspectorModuleStyle.CreateReadOnlyValueLabel();
        _postClipInfo.Body.Controls.AddRange([PostProperty("Output frames", _clipOutput),
            PostProperty("Source frames", _clipSource), PostProperty("Clip name", _clipName)]);
        _postClipInfo.VisibleChanged += (_, _) => Arrange();
        _postSceneName = InspectorModuleStyle.CreateReadOnlyValueLabel();
        _postDimensions = InspectorModuleStyle.CreateReadOnlyValueLabel();
        _postRate = InspectorModuleStyle.CreateReadOnlyValueLabel();
        sceneSection.Body.Controls.AddRange([PostProperty("Frame rate", _postRate),
            PostProperty("Canvas size", _postDimensions), PostProperty("Scene name", _postSceneName)]);
        _postTrackName = InspectorModuleStyle.CreateReadOnlyValueLabel();
        _postVolume = new ModernNumericUpDown { Minimum = 0, Maximum = 200, Value = 100, Increment = 1,
            Suffix = "%", ShowSuffix = true, MouseWheelChangesValue = false, AccessibleName = T("Track volume") };
        InspectorModuleStyle.StyleField(_postVolume);
        _postVolume.InteractionCompleted += (_, _) => CommitPostVolume();
        _postMute = new ModernToggleSwitch { Text = T("Mute") };
        _postSolo = new ModernToggleSwitch { Text = T("Solo track") };
        _postMute.Click += (_, _) => HandleAudioRequest(AudioAction.Mute);
        _postSolo.Click += (_, _) => HandleAudioRequest(AudioAction.Solo);
        var switches = new FlowLayoutPanel { Dock = DockStyle.Top, Height = ScaleDrawingObjectTabMetric(36),
            BackColor = Color.Transparent, WrapContents = false };
        switches.Controls.AddRange([_postMute, _postSolo]);
        _postMix.Body.Controls.AddRange([switches, PostProperty("Track volume", _postVolume),
            PostProperty("Track name", _postTrackName)]);
        _postMix.VisibleChanged += (_, _) => Arrange();
        details.SizeChanged += (_, _) => Arrange();
        Arrange();

        void Arrange()
        {
            if (sceneSection == null || _postMix == null) return;
            var height = ScaleDrawingObjectTabMetric(120);
            var top = _postMix.Visible ? _postMix.Arrange(0, details.ClientSize.Width, height) : 0;
            if (_postClipInfo.Visible) top = _postClipInfo.Arrange(top, details.ClientSize.Width, height);
            var bottom = sceneSection.Arrange(top, details.ClientSize.Width, height);
            if (details.Height != bottom) details.Height = bottom;
        }
    }

    private static Button PostButton(string key, Action action)
    {
        var button = new Button { Text = T(key), Dock = DockStyle.Fill, UseMnemonic = false, AutoEllipsis = true };
        Theme.StyleStandardButton(button);

        button.Click += (_, _) => action();
        return button;
    }

    private Panel PostProperty(string key, Control value)
    {
        var row = new Panel { Dock = DockStyle.Top, Height = ScaleDrawingObjectTabMetric(40),
            Padding = new Padding(0, ScaleDrawingObjectTabMetric(4), ScaleDrawingObjectTabMetric(12), ScaleDrawingObjectTabMetric(4)) };
        var title = InspectorModuleStyle.CreateFieldLabel(T(key));
        row.BackColor = Color.Transparent;
        title.Dock = DockStyle.Left;
        row.SizeChanged += (_, _) => title.Width = (int)(row.DisplayRectangle.Width * .48);
        value.Dock = DockStyle.Fill;
        row.Controls.AddRange([value, title]);
        return row;
    }

    private void RefreshPostWorkspace()
    {
        if (!_postWorkspace || _timeline.Context is not SceneDefinition scene) return;
        var selected = scene.Dubbing.Tracks.FirstOrDefault(t => t.Id == _timeline.AudioTrackId);
        _postSceneName.Text = scene.Name;
        _postDimensions.Text = scene.Canvas is { } canvas ? $"{canvas.Width} × {canvas.Height}" : T("Not added");
        _postRate.Text = $"{_timeline.PlaybackFps:0.##} fps";
        var visual = _timeline.VisualSelection;
        _postMix.Visible = selected != null && visual == null;
        _postClipInfo.Visible = visual != null;
        if (visual != null)
        {
            _clipName.Text = _timeline.CameraSelected ? _timeline.PostCamera?.Invoke()?.Name : scene.Name;
            _clipSource.Text = $"{visual.Offset} – {visual.Offset + visual.Length - 1}";
            _clipOutput.Text = $"{visual.Start} – {visual.End - 1}";
        }
        if (selected != null)
        {
            _postTrackName.Text = selected.Name;
            _postVolume.Value = selected.Volume;
            _postMute.Checked = selected.Muted;
            _postSolo.Checked = selected.Solo;
        }
        _postTitle.Text = $"{T("Scene")}   /   {scene.Name}";
        foreach (var (tab, button) in _postTabs) Theme.StyleTabButton(button, tab == _postTab);
        RefreshMediaCards(scene);
    }

    private void CommitPostVolume()
    {
        if (!_postWorkspace || _timeline.Context is not SceneDefinition scene || !ReferenceEquals(scene, ActiveScene())) return;
        var track = scene.Dubbing.Tracks.FirstOrDefault(t => t.Id == _timeline.AudioTrackId);
        var volume = (int)_postVolume.Value;
        if (track == null || track.Volume == volume || !CommitTextEdit()) return;
        StopPlayback();
        CommitDubbing(scene, scene.Dubbing.Replace(track with { Volume = volume }), track.Id, _timeline.AudioClipId);
    }
}
