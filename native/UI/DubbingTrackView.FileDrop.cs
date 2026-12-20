using System.Runtime.InteropServices;
using static VectorAnimationEngine.DubbingTimeline;

namespace VectorAnimationEngine;

internal sealed partial class DubbingTrackView
{
    private readonly AudioDrop _fileDrop;

    internal readonly record struct DropTarget(Guid? Track, int Sample, int Frame, int? X, Rectangle Area);

    private DropTarget? AudioTargetAt(Point p)
    {
        if (_drag is not null || _seeking || p.X >= RightEdge || p.Y >= BottomEdge
            || _rows.Visible && _rows.Bounds.Contains(p)) return null;

        if (PostScene != null && p.Y < AudioTop) return null;
        var row = RowAt(p.Y);
        var track = (uint)row < _timeline.Tracks.Length ? _timeline.Tracks[row] : null;
        var sample = Embedded ? FrameSample(p.X < Header ? _frame : FrameAtX(p.X), _fps)
            : p.X < Header ? _cursor : Snap((int)((p.X - Header + _time.Value) / Pixels));
        var top = row < 0 ? 0 : Math.Max(Ruler, AudioTop + row * Row);
        var bottom = row < 0 ? Ruler : Math.Min(BottomEdge, AudioTop + (row + 1) * Row);
        var x = X(sample);
        // An occupied start always creates a new track. Later overlap is checked after decoding.
        if (track?.Clips.Any(clip => clip.Start <= sample && sample < clip.End) == true) track = null;
        return new(track?.Id, sample, SampleFrame(sample, _fps), x >= Header && x < RightEdge ? x : null,
            Rectangle.FromLTRB(0, top, RightEdge, bottom));
    }

    // The scene grid and the two waveform views use the same Explorer file contract.
    internal sealed class AudioDrop
    {
        private readonly Control _owner;
        private readonly Func<Point, DropTarget?> _hitTest;
        private int _count;
        private DropTarget? _preview;
        internal bool Covers(int top, int bottom) =>
            _preview is { } target && target.Area.Top < bottom && target.Area.Bottom > top;

        internal AudioDrop(Control owner, Func<Point, DropTarget?> hitTest, Action<string[], Guid?, int> import)
        {
            _owner = owner;
            _hitTest = hitTest;
            owner.AllowDrop = true;
            owner.DragEnter += (_, e) =>
            {
                _count = Files(e.Data).Length;
                Update(e);
            };
            owner.DragOver += (_, e) => Update(e);
            owner.DragLeave += (_, _) => Clear();
            owner.VisibleChanged += (_, _) => Clear();
            owner.EnabledChanged += (_, _) => Clear();
            owner.DragDrop += (_, e) =>
            {
                var files = Files(e.Data);
                var target = files.Length == _count ? Resolve(e) : null;
                Clear();
                e.Effect = target.HasValue ? DragDropEffects.Copy : DragDropEffects.None;
                if (target is { } drop) import(files, drop.Track, drop.Sample);
            };
        }

        internal static string[] Files(IDataObject? data)
        {
            // No disk access or decoding while the pointer is moving, including on network shares.
            try
            {
                if (data?.GetDataPresent(DataFormats.FileDrop, false) == true
                    && data.GetData(DataFormats.FileDrop, false) is string[] { Length: > 0 and <= MaxTracks } paths
                    && paths.All(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
                        && DubbingAudioFile.FormatForPath(path) is not null))
                    return paths;
            }
            catch (ExternalException) { } // The source can cancel an OLE transfer.
            return [];
        }

        private DropTarget? Resolve(DragEventArgs e)
        {
            if (_count == 0 || !_owner.Enabled || !_owner.Visible || (e.AllowedEffect & DragDropEffects.Copy) == 0)
                return null;
            var point = _owner.PointToClient(new Point(e.X, e.Y));
            if (!_owner.ClientRectangle.Contains(point)) return null;
            var target = _hitTest(point);
            return target is { Sample: >= 0 and < MaxSamples } ? target : null;
        }

        private void Update(DragEventArgs e)
        {
            var next = Resolve(e);
            e.Effect = next.HasValue ? DragDropEffects.Copy : DragDropEffects.None;
            if (next == _preview) return;
            if (_preview is { } old) _owner.Invalidate(old.Area);
            _preview = next;
            if (next is { } current) _owner.Invalidate(current.Area);
        }

        internal void Clear()
        {
            _count = 0;
            if (_preview is not { } old) return;
            _preview = null;
            _owner.Invalidate(old.Area);
        }

        internal void Draw(Graphics g)
        {
            if (_preview is not { } target) return;
            var area = target.Area;
            var gap = _owner.LogicalToDeviceUnits(5);
            using var tint = new SolidBrush(Color.FromArgb(45, Theme.Accent));
            using var marker = new SolidBrush(Theme.Warning);
            g.FillRectangle(tint, area);
            if (target.X is int x)
                g.FillRectangle(marker, x, area.Top, _owner.LogicalToDeviceUnits(2), area.Height);

            var text = $"{UiLocalization.T("Frame")} {target.Frame}";
            if (_count > 1) text += $"  ×{_count}";
            if (target.Track is null) text += "  ·  " + UiLocalization.T("New track");
            var size = TextRenderer.MeasureText(text, _owner.Font);
            var width = Math.Min(area.Width, size.Width + 2 * gap);
            var height = Math.Min(area.Height, size.Height + gap);
            var left = (target.X ?? area.Left) + gap;
            if (left + width > area.Right) left = Math.Max(area.Left, left - width - 2 * gap);
            if (_owner is DubbingTrackView { Embedded: true } view && view._rows.Visible
                && left < view._rows.Right && left + width > view._rows.Left)
                left = Math.Max(area.Left, view._rows.Left - gap - width);
            var badge = new Rectangle(left, area.Top + (area.Height - height) / 2, width, height);
            g.FillRectangle(marker, badge);
            TextRenderer.DrawText(g, text, _owner.Font, badge, Theme.ReadableText(Theme.Warning, Theme.Text),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        }
    }
}
