using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed class TimelineParentRequestedEventArgs(string trackId, string parentTrackId) : EventArgs
{
    public string TrackId { get; } = trackId;
    public string ParentTrackId { get; } = parentTrackId;
}

internal sealed partial class TimelineStrip
{
    private const int MotionParentToolbarWidth = AddLayerButtonWidth;
    private bool _motionParentingAvailable;
    private bool _motionParentingVisible;
    private bool _motionParentToggleHovered;
    private string? _motionParentDragTrackId;
    private Point _motionParentPointer;
    private string? _motionParentHoverTrackId;
    public Func<string, string>? MotionParentTargetResolver { get; set; }
    public Func<string, string, bool>? CanMotionParent { get; set; }
    public event EventHandler<TimelineParentRequestedEventArgs>? MotionParentRequested;

    public bool MotionParentingAvailable
    {
        get => _motionParentingAvailable;
        set { if (_motionParentingAvailable == value) return; _motionParentingAvailable = value; CancelMotionParentingDrag(); Invalidate(); }
    }

    public bool MotionParentingVisible
    {
        get => _motionParentingVisible;
        set { if (_motionParentingVisible == value) return; _motionParentingVisible = value; CancelMotionParentingDrag(); Invalidate(); }
    }

    private int MotionParentingColumnWidth => MotionParentingAvailable && MotionParentingVisible ? ScaleTimelineMetric(112) : 0;
    private static string ParentingText(string english, string chinese) => UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese ? chinese : UiLocalization.T(english);
    private static string ParentingTitle => ParentingText("Layer parenting (2D edit following)", "图层父子关系（二维编辑跟随）");
    private static string ParentingUsageHint => ParentingText(
        "Drag from child to parent. Arrows point from child to parent. Each child has at most one parent; rebinding replaces it. Follows 2D pointer transforms only; parent animation is not inherited during playback.",
        "从子层拖向父层，箭头由子层指向父层；每个子层最多只有一个父级，重新绑定会替换原父级。仅跟随二维拖动与自由变换；播放时不继承父层动画。");
    private Rectangle MotionParentToggleBounds(TimelineLayout layout)
    {
        if (!MotionParentingAvailable) return Rectangle.Empty;
        var addLayer = AddLayerButtonBounds(layout);
        return new Rectangle(addLayer.Right + ScaleTimelineMetric(2), addLayer.Top,
            addLayer.Width, addLayer.Height);
    }
    private Rectangle MotionParentColumnBounds(TimelineLayout layout) => new(layout.TrackLeft - MotionParentingColumnWidth, HeaderHeight,
        Math.Max(0, MotionParentingColumnWidth - VerticalScrollWidth), Math.Max(0, layout.RowBottom - HeaderHeight));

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
        var gutterClip = Rectangle.Intersect(clip, new Rectangle(0, HeaderHeight, Math.Max(0, gutterRight), Math.Max(0, Height - HeaderHeight)));
        graphics.SetClip(gutterClip, CombineMode.Intersect);
        DrawRuler(graphics, gutterLayout, gutterClip);
        DrawTrackRows(graphics, gutterLayout, gutterClip);
        graphics.Restore(state);
        state = graphics.Save();
        var frameClip = Rectangle.Intersect(clip, new Rectangle(layout.TrackLeft, HeaderHeight, Math.Max(0, Width - layout.TrackLeft), Math.Max(0, Height - HeaderHeight)));
        graphics.SetClip(frameClip, CombineMode.Intersect);
        DrawRuler(graphics, layout, frameClip);
        DrawTrackRows(graphics, layout, frameClip);
        graphics.Restore(state);
    }

    private void DrawMotionParenting(Graphics graphics, TimelineLayout layout)
    {
        if (!MotionParentingAvailable) return;
        var toggle = MotionParentToggleBounds(layout);
        using var panel = new SolidBrush(Theme.Top);
        var hovered = _motionParentToggleHovered;
        var surface = DrawToolbarCapsule(graphics, toggle, Enabled && MotionParentingVisible, hovered);
        var iconSize = Math.Min(ScaleTimelineMetric(20), Math.Min(toggle.Width, toggle.Height));
        var iconBounds = new Rectangle(toggle.Left + (toggle.Width - iconSize) / 2,
            toggle.Top + (toggle.Height - iconSize) / 2, iconSize, iconSize);
        _headerIconCache.Draw(graphics, SvgIconKind.LinearLayerParenting, iconBounds,
            SystemInformation.HighContrast ? MotionParentingVisible ? SystemColors.HighlightText : SystemColors.ControlText
                : Theme.ReadableText(surface, Enabled && (MotionParentingVisible || hovered) ? Theme.Text : Theme.Muted));
        if (MotionParentingColumnWidth == 0) return;
        var bounds = MotionParentColumnBounds(layout);
        var state = graphics.Save();
        graphics.SetClip(bounds, CombineMode.Intersect);
        using var body = new SolidBrush(Theme.PanelStrong);
        graphics.FillRectangle(body, bounds);
        graphics.FillRectangle(panel, bounds.Left, bounds.Top, bounds.Width, RulerHeight);
        using var border = new Pen(Theme.Border);
        graphics.DrawLine(border, bounds.Left, bounds.Top, bounds.Left, bounds.Bottom);
        graphics.DrawLine(border, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom);
        graphics.DrawLine(border, bounds.Left, layout.RowTop - 1, bounds.Right, layout.RowTop - 1);
        using var headerFont = Theme.UiFont(8);
        TextRenderer.DrawText(graphics, ParentingText("Parent links", "父子关系"), headerFont,
            new Rectangle(bounds.Left + ScaleTimelineMetric(8), HeaderHeight, Math.Max(0, bounds.Width - ScaleTimelineMetric(16)), RulerHeight),
            Theme.ReadableText(Theme.Top, Theme.Muted), TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPadding);
        graphics.SetClip(new Rectangle(bounds.Left, layout.RowTop, bounds.Width,
            Math.Max(0, layout.RowBottom - layout.RowTop)), CombineMode.Intersect);
        var child = _motionParentDragTrackId is null ? -1 : TrackIndexForId(_motionParentDragTrackId);
        var active = _motionParentHoverTrackId is null ? GetActiveTrackIndex() : TrackIndexForId(_motionParentHoverTrackId);
        var related = new HashSet<int>();
        var ancestor = active;
        while (ancestor >= 0 && related.Add(ancestor)) ancestor = MotionParentTrackIndex(MotionParentTarget(ancestor));
        var links = new List<(int Child, int Parent, PointF Start, PointF End)>();
        foreach (var index in VisibleTrackIndices())
        {
            var node = MotionParentNode(index, layout);
            if (node.Y < layout.RowTop || node.Y >= layout.RowBottom) continue;
            var rowTop = node.Y - _rowHeight / 2f;
            if (index == GetActiveTrackIndex() || index == active)
            {
                using var selected = new SolidBrush(Color.FromArgb(40, Theme.Accent));
                graphics.FillRectangle(selected, bounds.Left + 1, rowTop, Math.Max(0, bounds.Width - 2), _rowHeight);
            }
            graphics.DrawLine(border, bounds.Left, rowTop + _rowHeight - 1, bounds.Right, rowTop + _rowHeight - 1);
        }
        foreach (var index in VisibleTrackIndices())
        {
            var node = MotionParentNode(index, layout);
            var targetId = MotionParentTarget(index);
            var parent = MotionParentTrackIndex(targetId);
            var highlight = related.Contains(index);
            var legal = child >= 0 && MotionParentTargetAllowed(child, index);
            if (legal && node.Y >= layout.RowTop && node.Y < layout.RowBottom)
            {
                using var targetBrush = new SolidBrush(Color.FromArgb(35, Theme.Accent));
                graphics.FillRectangle(targetBrush, bounds.Left, node.Y - _rowHeight / 2f, bounds.Width, _rowHeight);
            }
            var color = Theme.ReadableUiColor(Theme.PanelStrong, Enabled && (highlight || legal) ? Theme.Accent : Theme.Muted);
            using var line = new Pen(color, highlight ? 2f : 1f) { LineJoin = LineJoin.Round };
            if (!string.IsNullOrEmpty(targetId))
            {
                if (parent >= 0 && VisibleTrackPosition(parent) >= 0)
                {
                    var parentNode = MotionParentNode(parent, layout);
                    if (Math.Max(node.Y, parentNode.Y) + _rowHeight / 2f >= layout.RowTop
                        && Math.Min(node.Y, parentNode.Y) - _rowHeight / 2f < layout.RowBottom)
                        links.Add((index, parent, node, parentNode));
                }
                else if (node.Y >= layout.RowTop && node.Y < layout.RowBottom)
                {
                    line.DashStyle = DashStyle.Dash;
                    graphics.DrawLine(line, node.X + 5, node.Y, node.X + ScaleTimelineMetric(16), node.Y);
                    TextRenderer.DrawText(graphics, ParentingText("Hidden parent", "隐藏父级"), headerFont,
                        new Rectangle((int)node.X + ScaleTimelineMetric(20), (int)(node.Y - _rowHeight / 2f),
                            Math.Max(0, bounds.Right - (int)node.X - ScaleTimelineMetric(24)), _rowHeight), color,
                        TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping);
                }
            }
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
        foreach (var index in VisibleTrackIndices())
        {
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
        if (MotionParentToggleBounds(layout).Contains(args.Location))
        {
            if (args.Button == MouseButtons.Left && Enabled)
            {
                Focus();
                MotionParentingVisible = !MotionParentingVisible;
            }
            return true;
        }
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
        Invalidate();
        return true;
    }

    private void ClearMotionParentHover()
    {
        if (!_motionParentToggleHovered && _motionParentHoverTrackId is null) return;
        _motionParentToggleHovered = false;
        _motionParentHoverTrackId = null;
        Invalidate();
    }

    private bool HandleMotionParentingMouseMove(Point point)
    {
        var layout = CreateLayout();
        var toggleHovered = MotionParentToggleBounds(layout).Contains(point);
        if (_motionParentToggleHovered != toggleHovered)
        {
            _motionParentToggleHovered = toggleHovered;
            Invalidate(MotionParentToggleBounds(layout));
        }
        if (toggleHovered && _hoveredHeaderCommand != HeaderCommand.None)
        {
            _hoveredHeaderCommand = HeaderCommand.None;
            Invalidate(new Rectangle(0, 0, Width, ToolbarHeaderHeight));
        }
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
            Invalidate();
            return true;
        }
        if (toggleHovered || MotionParentingColumnWidth > 0 && MotionParentColumnBounds(layout).Contains(point))
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            _motionParentHoverTrackId = !toggleHovered && TryGetTrackIndex(point, layout, out var track)
                ? _timeline.Tracks[track].Id : null;
            SetLayerControlToolTip(toggleHovered ? ParentingTitle + "\n" + ParentingUsageHint : "");
            Invalidate();
            return true;
        }
        if (_motionParentHoverTrackId is not null)
        {
            _motionParentHoverTrackId = null;
            Invalidate();
        }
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
        Cursor = Cursors.Default;
        Invalidate();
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

    private int MotionParentTrackIndex(string targetId)
    {
        if (string.IsNullOrEmpty(targetId)) return -1;
        for (var index = 0; index < TrackCount; index++) if (_timeline.Tracks[index].TargetId == targetId) return index;
        return -1;
    }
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
