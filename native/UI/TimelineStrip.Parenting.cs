using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed class TimelineParentRequestedEventArgs(string trackId, string parentTrackId) : EventArgs
{
    public string TrackId { get; } = trackId;
    public string ParentTrackId { get; } = parentTrackId;
}

internal sealed partial class TimelineStrip
{
    private readonly SvgToggleButton _motionParentToggle = CreateTimelineToggle(
        SvgIconKind.LinearLayerParenting, "Layer parenting (2D edit following)");
    private bool _motionParentingAvailable;
    private bool _motionParentingVisible;
    private string? _motionParentDragTrackId;
    private Point _motionParentPointer;
    private string? _motionParentHoverTrackId;
    public Func<string, string>? MotionParentTargetResolver { get; set; }
    public Func<string, string, bool>? CanMotionParent { get; set; }
    public event EventHandler<TimelineParentRequestedEventArgs>? MotionParentRequested;

    public bool MotionParentingAvailable
    {
        get => _motionParentingAvailable;
        set
        {
            if (_motionParentingAvailable == value) return;
            _motionParentingAvailable = value;
            RefreshMotionParentingLayout();
        }
    }

    public bool MotionParentingVisible
    {
        get => _motionParentingVisible;
        set
        {
            if (_motionParentingVisible == value) return;
            _motionParentingVisible = value;
            _motionParentToggle.Checked = value;
            RefreshMotionParentingLayout();
        }
    }

    private int MotionParentingColumnWidth => !_shotFilterActive && MotionParentingAvailable && MotionParentingVisible ? ScaleTimelineMetric(112) : 0;
    private static string ParentingText(string english, string chinese) => UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese ? chinese : UiLocalization.T(english);
    private static string ParentingTitle => ParentingText("Layer parenting (2D edit following)", "图层父子关系（二维编辑跟随）");
    private static string ParentingUsageHint => ParentingText(
        "Drag from child to parent. Arrows point from child to parent. Each child has at most one parent; rebinding replaces it. Follows 2D pointer transforms only; parent animation is not inherited during playback.",
        "从子层拖向父层，箭头由子层指向父层；每个子层最多只有一个父级，重新绑定会替换原父级。仅跟随二维拖动与自由变换；播放时不继承父层动画。");

    private void RefreshMotionParentingLayout()
    {
        CancelMotionParentingDrag();
        LayoutMotionParentToggle(CreateLayout());
        EnsureCurrentFrameVisibleCore();
        Invalidate();
    }

    private void LayoutMotionParentToggle(TimelineLayout layout)
    {
        SetControlVisible(_motionParentToggle, MotionParentingAvailable && !_shotFilterActive);
        if (!MotionParentingAvailable || _shotFilterActive) return;
        var side = ScaleTimelineMetric(24);
        var left = LayerGutterRight(layout) - side - ScaleTimelineMetric(3);
        SetControlBounds(_motionParentToggle, new Rectangle(left, HeaderHeight + (RulerHeight - side) / 2, side, side));
        _motionParentToggle.AccessibleName = ParentingTitle;
        _layerControlToolTip.SetToolTip(_motionParentToggle, ParentingTitle + "\n" + ParentingUsageHint);
    }

    private Rectangle MotionParentColumnBounds(TimelineLayout layout) => new(layout.TrackLeft - MotionParentingColumnWidth, HeaderHeight,
        Math.Max(0, MotionParentingColumnWidth), Math.Max(0, layout.RowBottom - HeaderHeight));

    private void DrawParentingTimelineContent(Graphics graphics, TimelineLayout layout, Rectangle clip)
    {
        if (MotionParentingColumnWidth == 0)
        {
            DrawRuler(graphics, layout, clip);
            DrawTrackRows(graphics, layout, clip);
            return;
        }
        var gutterRight = layout.TrackLeft - MotionParentingColumnWidth;
        var gutterLayout = layout with { TrackLeft = gutterRight };
        var state = graphics.Save();
        var gutterClip = Rectangle.Intersect(clip, new Rectangle(0, HeaderHeight, Math.Max(0, gutterRight), Math.Max(0, layout.RowBottom - HeaderHeight)));
        graphics.SetClip(gutterClip, CombineMode.Intersect);
        DrawRuler(graphics, gutterLayout, gutterClip);
        DrawTrackRows(graphics, gutterLayout, gutterClip);
        graphics.Restore(state);
        state = graphics.Save();
        var frameClip = Rectangle.Intersect(clip, new Rectangle(layout.TrackLeft, HeaderHeight, Math.Max(0, Width - layout.TrackLeft), Math.Max(0, layout.RowBottom - HeaderHeight)));
        graphics.SetClip(frameClip, CombineMode.Intersect);
        DrawRuler(graphics, layout, frameClip);
        DrawTrackRows(graphics, layout, frameClip);
        graphics.Restore(state);
    }

    private void DrawMotionParenting(Graphics graphics, TimelineLayout layout)
    {
        if (MotionParentingColumnWidth == 0) return;
        var bounds = MotionParentColumnBounds(layout);
        if (!graphics.IsVisible(bounds)) return;
        using var panel = new SolidBrush(Theme.Panel);
        var state = graphics.Save();
        graphics.SetClip(bounds, CombineMode.Intersect);
        using var body = new SolidBrush(TrackGutterColor);
        graphics.FillRectangle(body, bounds);
        graphics.FillRectangle(panel, bounds.Left, bounds.Top, bounds.Width, RulerHeight);
        using var border = new Pen(TrackDividerColor);
        graphics.DrawLine(border, bounds.Left, bounds.Top, bounds.Left, bounds.Bottom);
        graphics.DrawLine(border, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom);
        graphics.DrawLine(border, bounds.Left, layout.RowTop - 1, bounds.Right, layout.RowTop - 1);
        using var headerFont = Theme.UiFont(8);
        TextRenderer.DrawText(graphics, ParentingText("Parent links", "父子关系"), headerFont,
            new Rectangle(bounds.Left + ScaleTimelineMetric(8), HeaderHeight,
                Math.Max(0, bounds.Width - ScaleTimelineMetric(16)), RulerHeight),
            Theme.ReadableText(Theme.Panel, Theme.Muted), TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPadding);
        graphics.SetClip(new Rectangle(bounds.Left, layout.RowTop, bounds.Width,
            Math.Max(0, layout.RowBottom - layout.RowTop)), CombineMode.Intersect);
        if (!graphics.IsVisible(bounds))
        {
            graphics.Restore(state);
            return;
        }
        var tracks = VisibleTrackIndices();
        var lastRow = Math.Min(tracks.Count, _firstVisibleTrack + VisibleTrackCapacity(layout));
        var child = _motionParentDragTrackId is null ? -1 : TrackIndexForId(_motionParentDragTrackId);
        var selectedTrack = GetActiveTrackIndex();
        var active = _motionParentHoverTrackId is null ? selectedTrack : TrackIndexForId(_motionParentHoverTrackId);
        var related = new HashSet<int>();
        var ancestor = active;
        while (ancestor >= 0 && related.Add(ancestor)) ancestor = MotionParentTrackIndex(MotionParentTarget(ancestor));
        var links = new List<(int Child, int Parent, PointF Start, PointF End)>();
        using var rowDivider = new SolidBrush(TrackDividerColor);
        for (var row = _firstVisibleTrack; row < lastRow; row++)
        {
            var index = tracks[row];
            var rowTop = layout.RowTop + (row - _firstVisibleTrack) * _rowHeight;
            if (rowTop + _rowHeight / 2f >= layout.RowBottom) continue;
            if (index == selectedTrack || index == active)
            {
                using var selected = new SolidBrush(UseNeutralTracks ? ActiveLayerColor : Color.FromArgb(40, Theme.Accent));
                graphics.FillRectangle(selected, bounds.Left + 1, rowTop, Math.Max(0, bounds.Width - 2), _rowHeight);
            }
            FillAlignedRectangle(graphics, rowDivider, new Rectangle(bounds.Left, rowTop + _rowHeight - 1, bounds.Width, 1));
            if (child >= 0 && MotionParentTargetAllowed(child, index))
            {
                using var targetBrush = new SolidBrush(Color.FromArgb(35, Theme.Accent));
                graphics.FillRectangle(targetBrush, bounds.Left, rowTop, bounds.Width, _rowHeight);
            }
        }
        // A connection can cross the viewport even when both endpoints are outside it.
        for (var row = 0; row < tracks.Count; row++)
        {
            var index = tracks[row];
            var targetId = MotionParentTarget(index);
            if (string.IsNullOrEmpty(targetId)) continue;
            var parent = MotionParentTrackIndex(targetId);
            var parentRow = VisibleTrackPosition(parent);
            if (parentRow >= 0)
            {
                if (Math.Max(row, parentRow) >= _firstVisibleTrack - 1 && Math.Min(row, parentRow) < lastRow)
                    links.Add((index, parent, MotionParentNode(index, layout), MotionParentNode(parent, layout)));
                continue;
            }
            if (row < _firstVisibleTrack || row >= lastRow) continue;
            var node = MotionParentNode(index, layout);
            if (node.Y >= layout.RowBottom) continue;
            var highlight = related.Contains(index);
            var legal = child >= 0 && MotionParentTargetAllowed(child, index);
            var color = Theme.ReadableUiColor(Theme.PanelStrong, Enabled && (highlight || legal) ? Theme.Accent : Theme.Muted);
            using var line = new Pen(color, highlight ? 2f : 1f) { DashStyle = DashStyle.Dash };
            graphics.DrawLine(line, node.X + 5, node.Y, node.X + ScaleTimelineMetric(16), node.Y);
            TextRenderer.DrawText(graphics, ParentingText("Hidden parent", "隐藏父级"), headerFont,
                new Rectangle((int)node.X + ScaleTimelineMetric(20), (int)(node.Y - _rowHeight / 2f),
                    Math.Max(0, bounds.Right - (int)node.X - ScaleTimelineMetric(24)), _rowHeight), color,
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping);
        }
        var orderedLinks = links.OrderBy(link => Math.Abs(link.Start.Y - link.End.Y))
            .ThenBy(link => link.Child).ToArray();
        for (var emphasis = 0; emphasis < 2; emphasis++)
        {
            for (var linkIndex = 0; linkIndex < orderedLinks.Length; linkIndex++)
            {
                var link = orderedLinks[linkIndex];
                var highlight = related.Contains(link.Child);
                if (highlight != (emphasis == 1)) continue;
                var color = MotionParentColor(link.Parent, highlight);
                using var line = new Pen(color, highlight ? 2f : 1.2f) { LineJoin = LineJoin.Round };
                var innerBend = bounds.Left + ScaleTimelineMetric(36);
                var outerBend = Math.Max(innerBend, bounds.Right - ScaleTimelineMetric(8));
                var bend = innerBend + (outerBend - innerBend) * linkIndex / Math.Max(1, orderedLinks.Length - 1);
                DrawMotionParentCurve(graphics, line, link.Start, link.End, bend);
            }
        }
        // 最后绘制节点，避免其他图层的连线覆盖拖拽目标。
        for (var row = _firstVisibleTrack; row < lastRow; row++)
        {
            var index = tracks[row];
            var node = MotionParentNode(index, layout);
            if (node.Y < layout.RowTop || node.Y >= layout.RowBottom) continue;
            var emphasized = related.Contains(index) || child >= 0 && MotionParentTargetAllowed(child, index);
            var color = MotionParentColor(index, emphasized);
            var marker = new RectangleF(node.X - ScaleTimelineMetric(3), node.Y - ScaleTimelineMetric(6),
                ScaleTimelineMetric(6), ScaleTimelineMetric(12));
            if (emphasized)
            {
                var halo = RectangleF.Inflate(marker, ScaleTimelineMetric(3), ScaleTimelineMetric(2));
                using var haloFill = new SolidBrush(Color.FromArgb(45, color));
                graphics.FillRectangle(haloFill, halo);
                using var outline = new Pen(color, 1f);
                graphics.DrawRectangle(outline, halo.X, halo.Y, halo.Width, halo.Height);
            }
            using var fill = new SolidBrush(color);
            graphics.FillRectangle(fill, marker);
            using var edge = new Pen(Theme.ReadableText(color, Theme.Text), 1f);
            graphics.DrawLine(edge, marker.Left, marker.Top, marker.Right, marker.Top);
        }
        if (child >= 0 && VisibleTrackPosition(child) >= 0)
        {
            using var preview = new Pen(Theme.Accent, 2) { DashStyle = DashStyle.Dash };
            DrawMotionParentPreview(graphics, preview, MotionParentNode(child, layout), _motionParentPointer,
                bounds.Right - ScaleTimelineMetric(8));
        }
        graphics.Restore(state);
    }

    private void DrawMotionParentCurve(Graphics graphics, Pen line, PointF child, PointF parent, float bend)
    {
        var start = new PointF(child.X + ScaleTimelineMetric(child.X > parent.X ? -4 : 4), child.Y);
        var end = new PointF(parent.X + ScaleTimelineMetric(5), parent.Y);
        DrawMotionParentConnection(graphics, line, start, end, bend, child.X > parent.X);
    }

    private void DrawMotionParentPreview(Graphics graphics, Pen line, PointF source, PointF pointer, float bend)
    {
        if (Math.Abs(pointer.X - source.X) + Math.Abs(pointer.Y - source.Y) < ScaleTimelineMetric(4)) return;
        var start = new PointF(source.X + ScaleTimelineMetric(pointer.X < source.X ? -4 : 4), source.Y);
        DrawMotionParentConnection(graphics, line, start, pointer, bend, Math.Abs(pointer.X - source.X) > ScaleTimelineMetric(8));
    }

    private void DrawMotionParentConnection(Graphics graphics, Pen line, PointF start, PointF end, float bend, bool stepped)
    {
        var edge = Math.Max(start.X, end.X);
        var control = stepped ? (start.X + end.X) / 2f : Math.Max(edge + ScaleTimelineMetric(8), edge + (bend - edge) / 0.75f);
        graphics.DrawBezier(line, start, new PointF(control, start.Y), new PointF(control, end.Y), end);
        var arrow = ScaleTimelineMetric(2);
        var direction = end.X >= control ? 1 : -1;
        var dashStyle = line.DashStyle;
        line.DashStyle = DashStyle.Solid;
        graphics.DrawLines(line, new[] { new PointF(end.X - direction * arrow * 2, end.Y - arrow), end,
            new PointF(end.X - direction * arrow * 2, end.Y + arrow) });
        line.DashStyle = dashStyle;
    }

    private Color MotionParentColor(int track, bool emphasized)
    {
        var color = GetTrackColor(track);
        if (!Enabled) color = Theme.Muted;
        else if (!emphasized) color = Theme.Mix(Theme.PanelStrong, color, 0.72f);
        return Theme.ReadableUiColor(Theme.PanelStrong, color);
    }

    private bool HandleMotionParentingMouseDown(MouseEventArgs args)
    {
        var layout = CreateLayout();
        if (MotionParentingColumnWidth == 0 || !MotionParentColumnBounds(layout).Contains(args.Location)) return false;
        SetLayerControlToolTip("");
        if (!Enabled || !TryGetTrackIndex(args.Location, layout, out var track)) return true;
        Focus();
        if (args.Button == MouseButtons.Right)
        {
            ShowMotionParentMenu(track, args.Location);
            return true;
        }
        if (args.Button != MouseButtons.Left) return true;
        SelectLayerTrack(track, Keys.None);
        var node = MotionParentNode(track, layout);
        if (Math.Abs(args.X - node.X) <= ScaleTimelineMetric(10) && Math.Abs(args.Y - node.Y) <= ScaleTimelineMetric(10))
        {
            _motionParentDragTrackId = _timeline.Tracks[track].Id;
            _motionParentPointer = args.Location;
            Capture = true;
        }
        InvalidateMotionParentRows(layout);
        return true;
    }

    private void InvalidateMotionParentRows(TimelineLayout layout)
    {
        var bounds = MotionParentColumnBounds(layout);
        if (bounds.Width > 0 && layout.RowBottom > layout.RowTop)
            Invalidate(Rectangle.FromLTRB(bounds.Left, layout.RowTop, bounds.Right, layout.RowBottom));
    }

    private void ClearMotionParentHover()
    {
        if (_motionParentHoverTrackId is null) return;
        _motionParentHoverTrackId = null;
        InvalidateMotionParentRows(CreateLayout());
    }

    private bool HandleMotionParentingMouseMove(Point point)
    {
        var layout = CreateLayout();
        if (_motionParentDragTrackId is not null)
        {
            SetLayerControlToolTip("");
            if (!Enabled || MotionParentingColumnWidth == 0 || TrackIndexForId(_motionParentDragTrackId) < 0)
            {
                CancelMotionParentingDrag();
                return true;
            }
            _motionParentPointer = point;
            var target = MotionParentColumnBounds(layout).Contains(point) && TryGetTrackIndex(point, layout, out var index) ? index : -1;
            Cursor = MotionParentTargetAllowed(TrackIndexForId(_motionParentDragTrackId), target) ? Cursors.Hand : Cursors.No;
            InvalidateMotionParentRows(layout);
            return true;
        }
        if (Capture) return false;
        if (MotionParentingColumnWidth > 0 && MotionParentColumnBounds(layout).Contains(point))
        {
            ClearTimelineHover();
            var hovered = TryGetTrackIndex(point, layout, out var track)
                ? _timeline.Tracks[track].Id : null;
            Cursor = Enabled && hovered is not null ? Cursors.Hand : BlackArrowCursor;
            if (_motionParentHoverTrackId == hovered) return true;
            _motionParentHoverTrackId = hovered;
            InvalidateMotionParentRows(layout);
            return true;
        }
        ClearMotionParentHover();
        return false;
    }

    private bool CompleteMotionParentingDrag(MouseEventArgs args)
    {
        if (_motionParentDragTrackId is null || args.Button != MouseButtons.Left) return false;
        var trackId = _motionParentDragTrackId;
        var child = TrackIndexForId(trackId);
        var layout = CreateLayout();
        var target = MotionParentColumnBounds(layout).Contains(args.Location) && TryGetTrackIndex(args.Location, layout, out var index) ? index : -1;
        var parentTrackId = MotionParentTargetAllowed(child, target) ? _timeline.Tracks[target].Id : null;
        CancelMotionParentingDrag();
        if (parentTrackId is not null) MotionParentRequested?.Invoke(this, new TimelineParentRequestedEventArgs(trackId, parentTrackId));
        return true;
    }

    private void CancelMotionParentingDrag()
    {
        if (_motionParentDragTrackId is null) return;
        _motionParentDragTrackId = null;
        if (Capture) Capture = false;
        Cursor = BlackArrowCursor;
        InvalidateMotionParentRows(CreateLayout());
    }

    private bool HandleMotionParentingKeyDown(KeyEventArgs args)
    {
        if (args.KeyCode == Keys.Escape && _motionParentDragTrackId is not null) CancelMotionParentingDrag();
        else if (args.Control && args.Shift && args.KeyCode == Keys.P && MotionParentingAvailable) MotionParentingVisible = !MotionParentingVisible;
        else return false;
        args.Handled = true;
        args.SuppressKeyPress = true;
        return true;
    }

    private void ShowMotionParentMenu(int track, Point point)
    {
        CreateMotionParentMenu(track).Show(this, point);
    }

    private AnimatedContextMenuStrip CreateMotionParentMenu(int track)
    {
        var timeline = _timeline;
        var trackId = timeline.Tracks[track].Id;
        var parentTarget = MotionParentTarget(track);
        var parent = MotionParentTrackIndex(parentTarget);
        var parentTrackId = parent >= 0 ? timeline.Tracks[parent].Id : "";
        var menu = new AnimatedContextMenuStrip { AccessibleName = ParentingTitle };
        var detach = new ToolStripMenuItem(ParentingText("Remove layer parent", "解除父子关系")) { Enabled = !string.IsNullOrEmpty(parentTarget) };
        detach.Click += (_, _) =>
        {
            if (Enabled && MotionParentingAvailable && ReferenceEquals(timeline, _timeline) && TrackIndexForId(trackId) >= 0)
                MotionParentRequested?.Invoke(this, new TimelineParentRequestedEventArgs(trackId, ""));
        };
        var locate = new ToolStripMenuItem(ParentingText("Locate parent layer", "定位父层")) { Enabled = parent >= 0 };
        locate.Click += (_, _) =>
        {
            if (!ReferenceEquals(timeline, _timeline)) return;
            var parentIndex = TrackIndexForId(parentTrackId);
            if (parentIndex < 0) return;
            SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
            ExpandAncestorsForTrack(parentIndex);
            SelectLayerTrack(parentIndex, Keys.None);
            EnsureActiveTrackVisible();
            Invalidate();
        };
        menu.Items.Add(detach);
        menu.Items.Add(locate);
        menu.Closed += (_, _) => menu.BeginInvoke((Action)menu.Dispose);
        return menu;
    }

    private int MotionParentTrackIndex(string targetId) => TrackIndexForTarget(targetId);
    private string MotionParentTarget(int index) => index >= 0 && index < TrackCount ? MotionParentTargetResolver?.Invoke(_timeline.Tracks[index].TargetId) ?? "" : "";
    private PointF MotionParentNode(int index, TimelineLayout layout)
    {
        var depth = 0;
        var ancestor = MotionParentTrackIndex(MotionParentTarget(index));
        while (ancestor >= 0 && depth < 3)
        {
            depth++;
            ancestor = MotionParentTrackIndex(MotionParentTarget(ancestor));
        }
        return new PointF(MotionParentColumnBounds(layout).Left + ScaleTimelineMetric(15 + depth * 22),
            layout.RowTop + (VisibleTrackPosition(index) - _firstVisibleTrack) * _rowHeight + _rowHeight / 2f);
    }
    private bool MotionParentTargetAllowed(int child, int parent) => Enabled && MotionParentingAvailable
        && child >= 0 && child < TrackCount && parent >= 0 && parent < TrackCount && child != parent
        && CanMotionParent?.Invoke(_timeline.Tracks[child].TargetId, _timeline.Tracks[parent].TargetId) == true;
}
