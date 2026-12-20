using System.Runtime.InteropServices;
using static VectorAnimationEngine.UiLocalization;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private enum PostTab { Scene, Camera, Media, Text, Audio }
    private enum PostSort { Original, Ascending, Descending }
    private readonly Dictionary<PostTab, Button> _postTabs = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<VectorProject, List<FileInfo>> _postVideos = new();
    private PostTab _postTab;
    private PostSort _postSort;
    private int _postFilter;
    private bool _postList;
    private SvgIconButton _viewButton = null!, _filterButton = null!, _sortButton = null!;

    private void CreateMediaBin()
    {
        int Px(int value) => ScaleDrawingObjectTabMetric(value);
        _postItems = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Panel,
            AutoScroll = true, Padding = new Padding(Px(6)), AllowDrop = true };
        _postItems.ClientSizeChanged += (_, _) => SizeMediaCards();
        _postItems.DragEnter += (_, e) => e.Effect = DubbingTrackView.AudioDrop.Files(e.Data).Length > 0
            ? e.AllowedEffect & DragDropEffects.Copy : DragDropEffects.None;
        _postItems.DragDrop += (_, e) =>
        {
            var files = DubbingTrackView.AudioDrop.Files(e.Data);
            var scene = _timeline.Context;
            if (files.Length > 0) BeginInvoke(() =>
            {
                if (!IsDisposed && ReferenceEquals(_timeline.Context, scene)) ImportMedia(files);
            });
        };
        var tabs = new TableLayoutPanel { Dock = DockStyle.Top, Height = Px(38), BackColor = Theme.Top,
            ColumnCount = 5, RowCount = 1 };
        foreach (var category in Enum.GetValues<PostTab>())
        {
            tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            var tab = PostButton(category.ToString(), () => SwitchPostTab(category));
            tab.Margin = new Padding(Px(1), Px(4), Px(1), Px(4));
            tabs.Controls.Add(tab);
            _postTabs.Add(category, tab);
        }
        var actions = new Panel { Dock = DockStyle.Top, BackColor = Theme.Panel, Height = Px(40),
            Padding = new Padding(Px(9), Px(6), Px(6), Px(6)) };
        var import = PostButton("Import", () => ImportMedia(null));
        Theme.StylePrimaryButton(import);
        import.Dock = DockStyle.Left;
        import.Width = Px(76);
        _viewButton = PostIcon(SvgIconKind.MediaList, "List view", () =>
        {
            _postList = !_postList;
            SetPostIcon(_viewButton, _postList ? SvgIconKind.MediaGrid : SvgIconKind.MediaList,
                _postList ? "Grid view" : "List view");
            _postItems.AutoScrollPosition = Point.Empty;
            SizeMediaCards();
        });
        _filterButton = PostIcon(SvgIconKind.MediaFilter, "Filter", () =>
        {
            string[] choices = _postTab switch
            {
                PostTab.Media => ["All", "Videos", "Images"],
                PostTab.Audio => ["All", "Used audio", "Unused audio"],
                PostTab.Text => ["All", "In final cut", "Outside final cut"],
                _ => ["All", "Current only", "Others"]
            };
            ShowOptions(_filterButton, choices, _postFilter, value => _postFilter = value);
        });
        _sortButton = PostIcon(SvgIconKind.MediaSort, "Sort", () =>
            ShowOptions(_sortButton, ["Default order", "Name A–Z", "Name Z–A"], (int)_postSort,
                value => _postSort = (PostSort)value));
        actions.Controls.AddRange([import, _viewButton, _filterButton, _sortButton]);
        _postAssets.Controls.AddRange([_postItems, actions, tabs]);
    }

    private void ShowOptions(Button owner, string[] options, int current, Action<int> select)
    {
        var menu = new AnimatedContextMenuStrip();
        for (var i = 0; i < options.Length; i++)
        {
            var value = i;
            var option = new ToolStripMenuItem(T(options[i])) { Checked = current == i };
            option.Click += (_, _) =>
            {
                select(value);
                Theme.StyleToolbarButton(owner, value != 0);
                _postItems.AutoScrollPosition = Point.Empty;
                RefreshPostWorkspace();
            };
            menu.Items.Add(option);
        }
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(owner, new Point(owner.Width, owner.Height), ToolStripDropDownDirection.BelowLeft);
    }

    private void SwitchPostTab(PostTab tab)
    {
        _postTab = tab;
        _postFilter = 0;
        Theme.StyleToolbarButton(_filterButton);
        _postItems.AutoScrollPosition = Point.Empty;
        RefreshPostWorkspace();
    }

    private static readonly string[] VideoExtensions = [".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v"];

    private void ImportMedia(string[]? files)
    {
        if (!_postWorkspace || _timeline.Context is not SceneDefinition scene ||
            !ReferenceEquals(ActiveScene(), scene) || !CommitTextEdit()) return;
        StopPlayback();
        if (files == null)
        {
            var images = string.Join(";", BitmapImageFormats.Extensions.Select(ext => "*" + ext));
            var videos = string.Join(";", VideoExtensions.Select(ext => "*" + ext));
            const string audio = "*.wav;*.mp3;*.flac;*.ogg;*.m4a;*.aac";
            using var dialog = new OpenFileDialog { Title = T("Import files…"), Multiselect = true,
                Filter = $"{T("All")}|{images};{videos};{audio}|{T("Images")}|{images}|{T("Videos")}|{videos}|{T("Audio")}|{audio}" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            files = dialog.FileNames;
        }
        var audioFiles = files.Where(path => DubbingAudioFile.FormatForPath(path) != null).ToArray();
        var clips = _postVideos.GetOrCreateValue(_project);
        foreach (var path in files)
        {
            var extension = Path.GetExtension(path);
            if (VideoExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                if (!clips.Any(file => string.Equals(file.FullName, path, StringComparison.OrdinalIgnoreCase)))
                    clips.Add(new FileInfo(path));
            }
            else if (BitmapImageFormats.IsSupportedExtension(extension) && FindDroppedImageFileAsset(path) == null
                && TryProbeImageFile(path, out var probe))
                RegisterImageAsset(probe, BitmapImageImportSettings.Default);
        }
        SwitchPostTab(audioFiles.Length > 0 ? PostTab.Audio : PostTab.Media);
        if (audioFiles.Length > 0) ImportTimelineAudio(scene, _timeline.AudioTrackId, 0, audioFiles, libraryOnly: true);
    }

    private void SizeMediaCards()
    {
        var width = Math.Max(1, _postItems.ClientSize.Width - _postItems.Padding.Horizontal);
        var columns = _postList ? 1 : Math.Max(1, width / ScaleDrawingObjectTabMetric(width < ScaleDrawingObjectTabMetric(300) ? 96 : 124));
        foreach (MediaCard card in _postItems.Controls)
        {
            card.ListView = _postList;
            card.Size = new Size(Math.Max(1, width / columns - card.Margin.Horizontal),
                ScaleDrawingObjectTabMetric(_postList ? 36 : 108));
        }
    }

    private void RefreshMediaCards(SceneDefinition scene)
    {
        var index = 0;
        _postItems.SuspendLayout();
        try
        {
            var entries = new List<(string Name, object Item, bool Active)>();
            void Include(string name, object item, bool active, bool firstGroup)
            {
                if (_postFilter == 0 || (_postFilter == 1) == firstGroup) entries.Add((name, item, active));
            }
            switch (_postTab)
            {
                case PostTab.Scene:
                    foreach (var candidate in _scenes)
                        Include(candidate.Name, candidate, candidate == scene, candidate == scene);
                    break;
                case PostTab.Camera:
                    var camera = _timeline.PostCamera?.Invoke();
                    foreach (var shot in scene.Shots.Where(IsSceneShotAllowed))
                        Include(shot.Name, shot.Id, shot.Id == camera?.Id, shot.Id == camera?.Id);
                    break;
                case PostTab.Media:
                    foreach (var image in _project.ImageAssets) Include(image.Name, image, false, false);
                    foreach (var video in _postVideos.GetOrCreateValue(_project)) Include(video.Name, video, false, true);
                    break;
                case PostTab.Text:
                    var drawing = scene.DrawingScene;
                    var lane = scene.PostClips(false);
                    for (var i = 0; i < drawing.ObjectCount; i++)
                    {
                        if (!drawing.TryGetTextObjectData(i, out var text)) continue;
                        var frame = drawing.ObjectKeyframeFrame[i];
                        var clip = lane.FirstOrDefault(c => frame >= c.Offset && frame < c.Offset + c.Length);
                        var output = clip == null ? -1 : clip.Start + frame - clip.Offset;
                        Include(text.Content.ReplaceLineEndings(" "), output, false, output >= 0);
                    }
                    break;
                case PostTab.Audio:
                    if (_postFilter == 0) AddCard(T("Drop audio files here"), SvgIconKind.AudioImport, false);
                    var used = scene.Dubbing.Tracks.SelectMany(track => track.Clips).Select(c => c.SourceId).ToHashSet();
                    foreach (var source in scene.Dubbing.Sources)
                        Include(source.Name, source, source.Id == _timeline.SelectedSourceId, used.Contains(source.Id));
                    break;
            }
            IEnumerable<(string Name, object Item, bool Active)> ordered = _postSort switch
            {
                PostSort.Ascending => entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
                PostSort.Descending => entries.OrderByDescending(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
                _ => entries
            };
            foreach (var entry in ordered) AddCard(entry.Name, entry.Item, entry.Active);
            if (index == 0) AddCard(T(_postTab == PostTab.Camera && _postFilter == 0 ? "No camera yet" : "No items"), null, false);
            while (_postItems.Controls.Count > index) _postItems.Controls[index].Dispose();
            SizeMediaCards();
        }
        finally { _postItems.ResumeLayout(true); }

        void AddCard(string name, object? item, bool active)
        {
            if (_postItems.Controls.Count == index)
            {
                var card = new MediaCard { Height = ScaleDrawingObjectTabMetric(108),
                    Margin = new Padding(ScaleDrawingObjectTabMetric(4)) };
                card.Click += (_, _) => UseMediaCard(card.Tag);
                card.MouseEnter += (_, _) => _toolTip.ShowFor(card, card.AccessibleName ?? card.Text);
                card.MouseLeave += (_, _) => _toolTip.HideTip();
                card.KeyDown += (_, e) =>
                {
                    if (e.KeyCode == Keys.Delete && card.Tag is DubbingSource source)
                    {
                        e.Handled = true;
                        RemoveUnusedSource(source);
                    }
                };
                var menu = new AnimatedContextMenuStrip();
                menu.Items.Add(T("Add at playhead"), null, (_, _) => UseMediaCard(card.Tag));
                var remove = menu.Items.Add(T("Remove unused media"), null, (_, _) =>
                {
                    if (card.Tag is DubbingSource source) RemoveUnusedSource(source);
                });
                menu.Opening += (_, e) =>
                {
                    if (card.Tag is not DubbingSource source) e.Cancel = true;
                    else remove.Enabled = CanRemoveSource(source);
                };
                card.ContextMenuStrip = menu;
                card.Disposed += (_, _) => menu.Dispose();
                _postItems.Controls.Add(card);
            }
            ((MediaCard)_postItems.Controls[index++]).Bind(name, item, active);
        }
    }

    private bool CanRemoveSource(DubbingSource source) => _timeline.Context is SceneDefinition scene &&
        scene.Dubbing.Sources.Contains(source) && !scene.Dubbing.Tracks.Any(t => t.Clips.Any(c => c.SourceId == source.Id));

    private void RemoveUnusedSource(DubbingSource source)
    {
        if (!CanRemoveSource(source) || _timeline.Context is not SceneDefinition scene || !ReferenceEquals(scene, ActiveScene())) return;
        StopPlayback();
        CommitDubbing(scene, scene.Dubbing with { Sources = scene.Dubbing.Sources.Remove(source) },
            _timeline.AudioTrackId, _timeline.AudioClipId);
    }

    private void UseMediaCard(object? item)
    {
        if (!_postWorkspace || _timeline.Context is not SceneDefinition scene || !ReferenceEquals(scene, ActiveScene())) return;
        if (item is SvgIconKind.AudioImport)
        {
            StopPlayback();
            ImportTimelineAudio(scene, _timeline.AudioTrackId, 0, libraryOnly: true);
            return;
        }
        if (item is SceneDefinition target && target != scene && _scenes.Contains(target))
        {
            SelectScene(_scenes.ToList().IndexOf(target));
            _stage.Fit();
            SetFrame(0);
            RefreshPostWorkspace();
        }
        if (item is int frame && frame >= 0)
        {
            StopPlayback();
            SetFrame(frame);
        }
        if (item is FileInfo video)
        {
            StopPlayback();
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(video.FullName) { UseShellExecute = true })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception ex)
            {
                ModernMessageDialog.Show(this, ex.Message, T("Videos"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        if (item is ImageAssetDefinition image)
        {
            StopPlayback();
            var raster = ResolveBitmapImageRaster(image.Id);
            if (raster == null) ShowImageAssetError("The image is missing.", image.Name);
            else
            {
                using var lease = raster.AcquireBitmap();
                using var preview = new Form { Text = image.Name, StartPosition = FormStartPosition.CenterParent,
                    Size = new Size(720, 480), BackColor = Theme.App };
                preview.Controls.Add(new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = lease.Bitmap });
                preview.ShowDialog(this);
            }
        }
        if (item is string shotId)
        {
            ActivateSceneShot(shotId);
            SetFrame(TransportFrame);
            RefreshPostWorkspace();
        }
        if (item is not DubbingSource source || !scene.Dubbing.Sources.Contains(source) || !CommitTextEdit()) return;
        StopPlayback();
        var audio = scene.Dubbing;
        try
        {
            var at = DubbingTimeline.FrameSample(TransportFrame, _playbackSettings.Fps);
            var next = audio.PlaceSource(_timeline.AudioTrackId, T("Track") + " " + (audio.Tracks.Length + 1), source, at, out var id);
            var track = next.Tracks.First(t => t.Clips.Any(c => c.Id == id));
            CommitDubbing(scene, next, track.Id, id);
        }
        catch (InvalidDataException ex) { ReportAudioError(ex); }
    }

    private sealed class MediaCard : Button
    {
        private readonly float[] _peaks = new float[48];
        private string _duration = "";

        internal bool ListView { get; set; }

        internal void Bind(string name, object? item, bool active)
        {
            if (item is DubbingSource source && !Equals(Tag, source))
            {
                var samples = MemoryMarshal.Cast<byte, short>(source.Pcm.Span);
                _duration = TimeSpan.FromSeconds(samples.Length / (double)DubbingTimeline.Rate).ToString(@"mm\:ss\.f");
                Array.Clear(_peaks);
                for (var i = 0; i < samples.Length; i++)
                {
                    var bin = (int)((long)i * _peaks.Length / samples.Length);
                    _peaks[bin] = Math.Max(_peaks[bin], Math.Abs((int)samples[i]) / 32768f);
                }
            }
            Tag = item;
            Text = name;
            Enabled = item != null && item is not -1;
            AccessibleName = item is DubbingSource ? $"{name}  {_duration}  ·  {T("Add at playhead")}" : name;
            Theme.StyleStandardButton(this, active);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int Px(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96d));
            var active = UiMotion.IsActive(this);
            var tint = Tag is string ? Color.FromArgb(162, 132, 239) : Theme.Accent;
            var box = new Rectangle(0, 0, Width - 1, ListView ? Height - 1 : Height - Px(26));
            if (box.Width <= 0 || box.Height <= 0) return;
            g.Clear(Theme.Panel);
            using var background = new SolidBrush(Theme.Mix(Theme.PanelStrong, tint, active ? .24f : .08f + UiMotion.HoverProgress(this) * .12f));
            g.FillRectangle(background, box);
            if (active || Focused && ShowFocusCues)
            {
                using var border = new Pen(Theme.Accent, Px(1));
                g.DrawRectangle(border, box);
            }
            var icon = Tag switch
            {
                SceneDefinition => SvgIconKind.SceneSlate,
                ImageAssetDefinition => SvgIconKind.Image,
                FileInfo => SvgIconKind.TimelinePlay,
                int => SvgIconKind.Text,
                DubbingSource => SvgIconKind.AudioWave,
                SvgIconKind kind => kind,
                string => SvgIconKind.Camera,
                _ => SvgIconKind.Folder
            };
            if (ListView)
            {
                SvgIcons.Draw(g, icon, new Rectangle(Px(5), Px(5), Px(26), Px(26)), Enabled ? tint : Theme.SecondaryText);
                var right = Tag is DubbingSource ? Px(76) : Px(6);
                const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(g, Text, Font, new Rectangle(Px(35), 0, Width - Px(35) - right, Height),
                    Enabled ? Theme.Text : Theme.SecondaryText, flags);
                if (Tag is DubbingSource) TextRenderer.DrawText(g, _duration, Font,
                    new Rectangle(Width - right, 0, right - Px(5), Height), Theme.Text, flags | TextFormatFlags.Right);
                return;
            }
            if (Tag is DubbingSource)
            {
                var step = (Width - 2f * Px(10)) / _peaks.Length;
                using var pen = new Pen(tint, Math.Max(1, step * .62f));
                for (var i = 0; i < _peaks.Length; i++)
                {
                    var x = Px(10) + (i + .5f) * step;
                    var h = Math.Max(1, _peaks[i] * Px(20));
                    g.DrawLine(pen, x, Px(29) - h, x, Px(29) + h);
                }
                TextRenderer.DrawText(g, _duration, Font, new Point(Px(6), box.Bottom - Px(23)), Theme.Text);
                SvgIcons.Draw(g, SvgIconKind.Add, new Rectangle(Width - Px(25), box.Bottom - Px(24), Px(19), Px(19)), Theme.Text);
            }
            else SvgIcons.Draw(g, icon,
                new Rectangle((Width - Px(30)) / 2, (box.Height - Px(30)) / 2, Px(30), Px(30)), Enabled ? tint : Theme.SecondaryText);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, box.Bottom, Width, Height - box.Bottom),
                Enabled ? Theme.Text : Theme.SecondaryText, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }
}
