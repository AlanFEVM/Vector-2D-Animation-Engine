using System.Drawing.Drawing2D;
using System.Globalization;

namespace VectorAnimationEngine;

internal sealed partial class TimelineStrip : Control
{
    private static Color EditingHighlightColor => SystemInformation.HighContrast
        ? SystemColors.Highlight
        : Color.FromArgb(255, 174, 52);

    private static Color EditingHighlightEdgeColor => SystemInformation.HighContrast
        ? SystemColors.Highlight
        : Theme.IsLight ? Color.FromArgb(172, 88, 0) : Color.FromArgb(255, 190, 76);

    // The playhead follows the application accent instead of a fixed amber, so it reads as part of the
    // themed workbench. The glow is blended toward the plain text color and the handle is nudged a step
    // away from it, which separates the handle from its halo without inventing a second color family.
    // High contrast keeps the system highlight/highlight-text pair; the frame chip picks its ink with
    // Theme.ReadableText, so every accent hue stays readable.
    private static Color PlayheadColor => SystemInformation.HighContrast
        ? SystemColors.Highlight
        : Theme.Accent;

    private static Color PlayheadAccentColor => SystemInformation.HighContrast
        ? SystemColors.HighlightText
        : ThemeNeutral(Theme.Mix(Theme.Accent, Theme.Text, 0.22f), Theme.AccentLabel);

    private float EditingHighlightPulse => _editingHighlightTimer.Enabled
        ? 0.5f - 0.5f * MathF.Cos(_editingHighlightPhase * MathF.Tau)
        : 0.5f;

    private bool CanAnimateEditingHighlight => IsHandleCreated && Visible && Enabled
        && !IsDisposed && !Disposing && UiMotion.AnimationsEnabled
        && _timeline is not null && _timeline.Tracks.Count > 0
        && FindForm()?.WindowState != FormWindowState.Minimized;

    private void UpdateEditingHighlightAnimation()
    {
        if (CanAnimateEditingHighlight)
        {
            if (_editingHighlightTimer.Enabled) return;
            _editingHighlightTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
            _editingHighlightTimer.Start();
        }
        else
        {
            _editingHighlightTimer.Stop();
            _editingHighlightTimestamp = 0;
        }
    }

    private void TickEditingHighlight()
    {
        if (!CanAnimateEditingHighlight)
        {
            UpdateEditingHighlightAnimation();
            return;
        }

        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var elapsed = _editingHighlightTimestamp == 0 ? _editingHighlightTimer.Interval
            : Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(_editingHighlightTimestamp, now).TotalMilliseconds, 0, 250);
        _editingHighlightTimestamp = now;
        _editingHighlightPhase = (_editingHighlightPhase + (float)(elapsed / 2200d)) % 1f;
        var layout = CreateLayout();
        if (!_editingSelectionVisualBounds.IsEmpty)
        {
            var selectionBounds = Rectangle.Intersect(
                _editingSelectionVisualBounds,
                Rectangle.FromLTRB(Math.Max(0, layout.TrackLeft - ScaleTimelineMetric(8)), layout.RowTop,
                    layout.TrackRight, layout.RowBottom));
            if (!selectionBounds.IsEmpty) Invalidate(selectionBounds);
        }
        var column = CurrentFrame - _firstVisibleFrame;
        if (column < 0 || column >= VisibleFrameDrawCount(layout)) return;
        var margin = ScaleTimelineMetric(8);
        var left = Math.Max(layout.TrackLeft, layout.TrackLeft + column * _frameCellWidth - margin);
        var right = Math.Min(layout.TrackRight, layout.TrackLeft + (column + 1) * _frameCellWidth + margin);
        Invalidate(Rectangle.FromLTRB(left, HeaderHeight, right, layout.RowBottom));
    }

    private void DrawHeaderDividers(Graphics graphics)
    {
        // Fill inside the header after content painting, so fractional strokes
        // cannot fade or be overwritten along the ruler boundary.
        var thickness = Math.Max(1, (int)Math.Ceiling(1.5f * DeviceDpi / 96f));
        using var brush = new SolidBrush(Theme.ControlOutline);
        FillAlignedRectangle(graphics, brush, new Rectangle(0, ToolbarTop - thickness, Width, thickness));
        FillAlignedRectangle(graphics, brush, new Rectangle(0, HeaderHeight - thickness, Width, thickness));
    }
    private void DrawShell(Graphics graphics, TimelineLayout layout, Rectangle clipBounds)
    {
        using var headerBrush = new SolidBrush(Theme.Panel);
        using var gutterBrush = new SolidBrush(ThemeNeutral(Color.FromArgb(28, 31, 34), Theme.PanelStrong));
        using var softPen = new Pen(ThemeNeutral(Color.FromArgb(48, 54, 58), Theme.Border));

        var headerPaintBounds = Rectangle.Intersect(layout.HeaderBounds, clipBounds);
        var gutterPaintBounds = Rectangle.Intersect(layout.GutterBounds, clipBounds);
        if (headerPaintBounds.Width > 0 && headerPaintBounds.Height > 0)
        {
            FillAlignedRectangle(graphics, headerBrush, headerPaintBounds);
        }
        if (gutterPaintBounds.Width > 0 && gutterPaintBounds.Height > 0)
        {
            FillAlignedRectangle(graphics, gutterBrush, gutterPaintBounds);
        }
        graphics.DrawLine(softPen, 0, layout.RowTop - 1, Width, layout.RowTop - 1);

        if (graphics.IsVisible(new Rectangle(0, ToolbarTop, Width, ToolbarHeaderHeight)))
            DrawToolbarHeader(graphics, layout);
        var tabGroupBounds = TabGroupBarBounds();
        if (graphics.IsVisible(tabGroupBounds))
        {
            var tabGroupState = graphics.Save();
            graphics.SetClip(tabGroupBounds, CombineMode.Intersect);
            DrawTabGroupBar(graphics, layout, clipBounds);
            graphics.Restore(tabGroupState);
        }
        DrawHeightResizeHandle(graphics);
    }

    private void DrawToolbarHeader(Graphics graphics, TimelineLayout layout)
    {
        using var titleFont = Theme.UiFont(10, FontStyle.Bold);
        var allBounds = AllButtonBounds(layout);
        var soloBounds = SoloButtonBounds(layout);
        var addLayerBounds = AddLayerButtonBounds(layout);
        var addFolderLayerBounds = AddFolderLayerButtonBounds(layout);
        if (_shotFilterActive)
        {
            var titleRight = Math.Max(42, addFolderLayerBounds.Left - 6);
            var titleBounds = Rectangle.FromLTRB(10, ToolbarTop + 1, titleRight, HeaderHeight - 1);
            if (graphics.IsVisible(titleBounds))
                TextRenderer.DrawText(
                    graphics, UiLocalization.T("Cameras"), titleFont,
                    titleBounds, Theme.ReadableText(Theme.Panel, Theme.Text),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }
        else if (graphics.IsVisible(TimelineTitleIconBounds()))
        {
            SvgIcons.Draw(graphics, SvgIconKind.TimelineTitle, TimelineTitleIconBounds(),
                SystemInformation.HighContrast ? SystemColors.ControlText
                    : Theme.ReadableUiColor(Theme.Panel, Theme.Mix(Theme.Panel, Theme.Text, 0.5f)));
        }

        if (!_shotFilterActive)
        {
            DrawHeaderIconButton(
                graphics,
                soloBounds,
                SvgIconKind.SoloLayerVisible,
                _hoveredHeaderCommand == HeaderCommand.Solo);
            DrawHeaderIconButton(
                graphics,
                allBounds,
                SvgIconKind.AllLayersVisible,
                _hoveredHeaderCommand == HeaderCommand.All);
            DrawHeaderIconButton(
                graphics,
                addLayerBounds,
                SvgIconKind.AssetAdd,
                _hoveredHeaderCommand == HeaderCommand.AddLayer);
            DrawHeaderIconButton(
                graphics,
                addFolderLayerBounds,
                SvgIconKind.TimelineFolder,
                _hoveredHeaderCommand == HeaderCommand.AddFolderLayer);
        }

        DrawToolbarGroupSeparators(graphics, layout);
        var timeText = FormatCursorTimeSeconds(CurrentFrame, PlaybackFps);
        var timeBounds = CursorTimeBounds(layout, CurrentFrame);
        if (!timeBounds.IsEmpty && graphics.IsVisible(timeBounds))
        {
            TextRenderer.DrawText(
                graphics,
                timeText,
                Font,
                timeBounds,
                Theme.ReadableText(Theme.Panel, Theme.AccentLabel),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }
    }

    private Rectangle CursorTimeBounds(TimelineLayout layout, int frame)
    {
        var timeText = FormatCursorTimeSeconds(frame, PlaybackFps);
        var timeWidth = TextRenderer.MeasureText(
                timeText,
                Font,
                Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width
            + ScaleTimelineMetric(8);
        var timeRight = layout.TrackRight - ScaleTimelineMetric(8);
        if (_frameWidthLabel.Visible) timeRight = Math.Min(timeRight, _frameWidthLabel.Left - ScaleTimelineMetric(8));
        if (_frameHeightLabel.Visible) timeRight = Math.Min(timeRight, _frameHeightLabel.Left - ScaleTimelineMetric(8));
        var animationRight = Controls.Cast<Control>()
            .Where(control => control.Visible && (ReferenceEquals(control, _autoKeyframeToggle)
                || ReferenceEquals(control, _motionTrackToggle) || ReferenceEquals(control, _onionSkinToggle)
                || ReferenceEquals(control, _onionNextFrames) || ReferenceEquals(control, _playbackButton)))
            .Select(control => control.Right).DefaultIfEmpty(HeaderControlsLeft()).Max();
        return timeRight - animationRight >= timeWidth + ScaleTimelineMetric(24)
            ? Rectangle.FromLTRB(timeRight - timeWidth, ToolbarTop + 1, timeRight, HeaderHeight - 1)
            : Rectangle.Empty;
    }

    private void DrawToolbarGroupSeparators(Graphics graphics, TimelineLayout layout)
    {
        var inset = ScaleTimelineMetric(14);
        var top = ToolbarTop + inset;
        var bottom = HeaderHeight - inset;
        if (bottom <= top) return;
        using var separator = new Pen(SystemInformation.HighContrast
            ? SystemColors.ControlText : Theme.Border, Math.Max(1f, DeviceDpi / 96f))
        { StartCap = LineCap.Round, EndCap = LineCap.Round };
        void DrawSeparator(int x)
        {
            if (x > 0 && x < layout.TrackRight) graphics.DrawLine(separator, x, top, x, bottom);
        }
        if (!_shotFilterActive)
        {
            DrawSeparator(TimelineTitleIconBounds().Right + ScaleTimelineMetric(6));
            DrawSeparator(SoloUnlockButtonBounds(layout).Left - ScaleTimelineMetric(6));
            DrawSeparator(AllButtonBounds(layout).Right + ScaleTimelineMetric(10));
        }
        if (_autoKeyframeToggle.Visible)
            DrawSeparator(_autoKeyframeToggle.Left - ScaleTimelineMetric(12));
        else if (_motionTrackToggle.Visible)
            DrawSeparator(_motionTrackToggle.Left - ScaleTimelineMetric(12));
        else if (_onionSkinToggle.Visible)
            DrawSeparator(_onionSkinToggle.Left - ScaleTimelineMetric(12));
        if (_onionPreviousFrames.Visible && _onionSkinToggle.Visible)
            DrawSeparator(_onionSkinToggle.Right + ScaleTimelineMetric(12));
        if (_loopPlaybackButton.Visible && _playbackButton.Visible)
        {
            DrawSeparator(_loopPlaybackButton.Left - ScaleTimelineMetric(7));
            DrawSeparator(_playbackButton.Right + ScaleTimelineMetric(4));
        }
        else if (_onionNextFrames.Visible)
            DrawSeparator(_onionNextFrames.Right + ScaleTimelineMetric(12));
        else if (_onionSkinToggle.Visible)
            DrawSeparator(_onionSkinToggle.Right + ScaleTimelineMetric(12));
    }

    private Rectangle TimelineTitleIconBounds()
    {
        var size = Math.Min(ScaleTimelineMetric(22), ToolbarHeaderHeight - ScaleTimelineMetric(4));
        return new Rectangle(ScaleTimelineMetric(8), ToolbarTop + (ToolbarHeaderHeight - size) / 2, size, size);
    }

    internal static double CursorTimeSeconds(int frame, decimal playbackFps)
    {
        return Math.Max(0, frame) / (double)Math.Max(1m, playbackFps);
    }

    internal static string FormatCursorTimeSeconds(int frame, decimal playbackFps)
    {
        return CursorTimeSeconds(frame, playbackFps).ToString("0.000", CultureInfo.InvariantCulture) + " s";
    }

    private void DrawHeightResizeHandle(Graphics graphics)
    {
        if (!graphics.IsVisible(HeightResizeHandleBounds())) return;
        var scale = DeviceDpi / 96f;
        var y = Math.Max(2f * scale, HeightResizeHandleHeight / 2f);
        var color = SystemInformation.HighContrast ? SystemColors.ControlText
            : _draggingHeightResize ? Theme.Accent : Theme.ControlOutline;
        using var dots = new SolidBrush(color);
        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (Control control in Controls)
        {
            if (control.Visible) graphics.ExcludeClip(control.Bounds);
        }
        var diameter = 2f * scale;
        for (var index = -1; index <= 1; index++)
            graphics.FillEllipse(dots, Width / 2f + index * 5f * scale - diameter / 2f,
                y - diameter / 2f, diameter, diameter);
        graphics.Restore(state);
    }

    private void DrawGutterDivider(Graphics graphics, TimelineLayout layout)
    {
        using var border = new SolidBrush(SystemInformation.HighContrast ? SystemColors.WindowText : Theme.Border);
        FillAlignedRectangle(graphics, border, new Rectangle(layout.TrackLeft - 1, HeaderHeight, 1, layout.ScrollTop - HeaderHeight));
        DrawGutterSplitterHandle(graphics, layout);
    }

    private void DrawGutterSplitterHandle(Graphics graphics, TimelineLayout layout)
    {
        var bounds = GutterSplitterBounds(layout);
        if (bounds.Width <= 0 || bounds.Height <= 0 || !graphics.IsVisible(bounds)) return;
        var scale = DeviceDpi / 96f;
        if (!_draggingGutterSplitter && !_hoveringGutterSplitter) return;
        var color = SystemInformation.HighContrast ? SystemColors.ControlText : Theme.Accent;
        var centerX = layout.TrackLeft - 1f;
        var middle = bounds.Top + RulerHeight * 0.5f;
        using var dots = new SolidBrush(color);
        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var diameter = 2f * scale;
        for (var index = -1; index <= 1; index++)
            graphics.FillEllipse(dots, centerX - diameter / 2f,
                middle + index * 5f * scale - diameter / 2f, diameter, diameter);
        graphics.Restore(state);
    }

    private void DrawRuler(Graphics graphics, TimelineLayout layout, Rectangle clipBounds)
    {
        if (!graphics.IsVisible(new Rectangle(0, HeaderHeight, Width, layout.RowTop - HeaderHeight))) return;
        using var rulerBrush = new SolidBrush(ThemeNeutral(Color.FromArgb(23, 26, 29), Theme.Top));
        using var majorBrush = new SolidBrush(ThemeNeutral(Color.FromArgb(32, 37, 40), Theme.PanelStrong));
        using var selectedBrush = new SolidBrush(Color.FromArgb(90, EditingHighlightColor));
        using var hoverBrush = new SolidBrush(Color.FromArgb(34, Theme.Accent));
        using var gridPen = new Pen(ThemeNeutral(Color.FromArgb(64, 72, 77), Theme.BorderHover));
        using var minorPen = new Pen(ThemeNeutral(Color.FromArgb(48, 55, 59), Theme.Border));
        using var rulerFont = Theme.UiFont(7.5f);

        var rulerPaintBounds = Rectangle.Intersect(layout.RulerBounds, clipBounds);
        if (rulerPaintBounds.Width > 0 && rulerPaintBounds.Height > 0)
        {
            FillAlignedRectangle(graphics, rulerBrush, rulerPaintBounds);
        }
        DrawShotRangeBands(graphics, layout, clipBounds);
        var layerHeaderBounds = Rectangle.FromLTRB(0, HeaderHeight, layout.TrackLeft, layout.RowTop);
        if (clipBounds.IntersectsWith(layerHeaderBounds))
        {
            if (_shotFilterActive)
            {
                SvgIcons.Draw(
                    graphics,
                    SvgIconKind.Camera,
                    new Rectangle(ScaleTimelineMetric(9), HeaderHeight + ScaleTimelineMetric(7), ScaleTimelineMetric(15), ScaleTimelineMetric(15)),
                    Theme.ReadableUiColor(Theme.Top, Theme.Accent));
                TextRenderer.DrawText(
                    graphics,
                    UiLocalization.T("Camera"),
                    Font,
                    new Rectangle(
                        ScaleTimelineMetric(30),
                        HeaderHeight,
                        Math.Max(24, layout.TrackLeft - ScaleTimelineMetric(38)),
                        RulerHeight),
                    Theme.ReadableText(Theme.Top, Theme.Text),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
            }
            else
            {
                var controlsLeft = LayerControlsLeft(layout.TrackLeft);
                using var headerIconPen = new Pen(Theme.ReadableUiColor(Theme.Top, Theme.Muted), 1.1f);
                using var activeHeaderIconPen = new Pen(Theme.ReadableUiColor(Theme.Top, Theme.Text), 1.2f);
                DrawMasterControlCell(
                    graphics,
                    new Rectangle(controlsLeft, HeaderHeight, VisibilityColumnWidth, RulerHeight),
                    HeaderCommand.AllVisibility);
                DrawMasterControlCell(
                    graphics,
                    new Rectangle(controlsLeft + VisibilityColumnWidth, HeaderHeight, LockColumnWidth, RulerHeight),
                    HeaderCommand.AllLocks);
                DrawMasterControlCell(
                    graphics,
                    new Rectangle(controlsLeft + LockColumnRight, HeaderHeight, OutlineColumnWidth, RulerHeight),
                    HeaderCommand.AllOutlines);

                var allLayersVisible = AreAllLayersVisible();
                var allLayersLocked = AreAllLayersLocked();
                var allLayersOutlined = AreAllLayersOutlined();
                DrawVisibilityIcon(
                    graphics,
                    allLayersVisible,
                    controlsLeft + VisibilityColumnWidth / 2,
                    HeaderHeight + RulerHeight / 2f,
                    allLayersVisible ? headerIconPen : activeHeaderIconPen);
                DrawLockIcon(
                    graphics,
                    allLayersLocked,
                    controlsLeft + VisibilityColumnWidth + LockColumnWidth / 2,
                    HeaderHeight + RulerHeight / 2,
                    headerIconPen,
                    headerIconPen);
                DrawOutlineSwatch(
                    graphics,
                    new Rectangle(controlsLeft + LockColumnRight, HeaderHeight, OutlineColumnWidth, RulerHeight),
                    allLayersOutlined ? Theme.Accent : Theme.Muted,
                    outlined: allLayersOutlined);
                TextRenderer.DrawText(
                    graphics,
                    UiLocalization.T("Layer"),
                    Font,
                    new Rectangle(ScaleTimelineMetric(12), HeaderHeight, Math.Max(1, controlsLeft - ScaleTimelineMetric(16)), RulerHeight),
                    SystemInformation.HighContrast ? SystemColors.ControlText : Theme.SecondaryText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
            }
        }

        var state = graphics.Save();
        graphics.SetClip(Rectangle.FromLTRB(layout.TrackLeft, HeaderHeight, layout.TrackRight, layout.RowTop), CombineMode.Intersect);
        var frameRulerTop = FrameRulerTop;
        DrawSecondsRuler(graphics, layout, clipBounds, minorPen, rulerFont);
        var (firstColumn, lastColumnExclusive) = VisibleFramePaintRange(layout, clipBounds, includeLeadingColumn: true);
        for (var column = firstColumn; column < lastColumnExclusive; column++)
        {
            var frame = _firstVisibleFrame + column;
            var x = layout.TrackLeft + column * _frameCellWidth;
            var bounds = new Rectangle(x, frameRulerTop, _frameCellWidth, layout.RowTop - frameRulerTop);
            if (!graphics.IsVisible(bounds)) continue;
            if (frame == 0)
            {
                graphics.DrawLine(minorPen, x, frameRulerTop + ScaleTimelineMetric(2), x, layout.RowTop - 1);
                continue;
            }
            var inTimelineRange = frame <= EndFrame;
            var inSelectableRange = frame <= MaximumSelectableFrame(layout);
            var major = frame == StartFrame || frame % 5 == 0;
            var textBackground = Theme.Top;
            if (inTimelineRange && major) graphics.FillRectangle(majorBrush, bounds);
            if (inTimelineRange && major) textBackground = Theme.PanelStrong;
            if (inSelectableRange && frame == _hoverFrame && frame != CurrentFrame) graphics.FillRectangle(hoverBrush, bounds);
            if (inSelectableRange && frame == _hoverFrame && frame != CurrentFrame)
            {
                textBackground = Theme.Mix(textBackground, Theme.Accent, 34f / 255f);
            }
            if (inTimelineRange && frame == CurrentFrame) graphics.FillRectangle(selectedBrush, bounds);
            if (inTimelineRange && frame == CurrentFrame)
            {
                textBackground = Theme.Mix(Theme.Top, EditingHighlightColor, 90f / 255f);
            }

            graphics.DrawLine(inSelectableRange && major ? gridPen : minorPen, x, major ? frameRulerTop + ScaleTimelineMetric(2) : layout.RowTop - ScaleTimelineMetric(5), x, layout.RowTop - 1);
            if (!major) continue;
            TextRenderer.DrawText(
                graphics,
                frame.ToString(),
                rulerFont,
                new Rectangle(x + ScaleTimelineMetric(3), frameRulerTop, _frameCellWidth * 2 - 2, RulerBandHeight - 1),
                inTimelineRange && frame == CurrentFrame
                    ? Theme.ReadableText(textBackground, EditingHighlightEdgeColor)
                    : inTimelineRange
                        ? Theme.ReadableText(textBackground, Theme.Muted)
                        : Theme.ReadableText(textBackground, Theme.DisabledText),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }

        graphics.DrawLine(gridPen, layout.TrackRight - 1, HeaderHeight, layout.TrackRight - 1, layout.RowTop);
        DrawShotRangeEdges(graphics, layout, clipBounds);
        DrawOnionSkinRangeHandles(graphics, layout);
        graphics.Restore(state);
    }

    private int FrameRulerTop => HeaderHeight + RulerBandHeight;

    private void DrawSecondsRuler(Graphics graphics, TimelineLayout layout, Rectangle clipBounds, Pen tickPen, Font rulerFont)
    {
        var bottom = FrameRulerTop - 1;
        if (clipBounds.Top > bottom || clipBounds.Bottom <= HeaderHeight) return;
        graphics.DrawLine(tickPen, layout.TrackLeft, bottom, layout.TrackRight - 1, bottom);
        var (firstColumn, lastColumnExclusive) = VisibleFramePaintRange(layout, clipBounds);
        const int framesPerDivision = 5;
        var offset = (int)(((long)_firstVisibleFrame + firstColumn) % framesPerDivision);
        for (var column = firstColumn + (framesPerDivision - offset) % framesPerDivision;
            column < lastColumnExclusive; column += framesPerDivision)
        {
            var x = layout.TrackLeft + column * _frameCellWidth;
            graphics.DrawLine(tickPen, x, HeaderHeight, x, bottom);
        }
        var pixelsPerSecond = PlaybackFps * _frameCellWidth;
        var labelSpacing = ScaleTimelineMetric(48);
        var secondsPerLabel = Math.Max(1, (int)Math.Ceiling(labelSpacing / pixelsPerSecond));
        var firstSecond = (long)Math.Max(1, Math.Floor((_firstVisibleFrame
            + (decimal)(clipBounds.Left - layout.TrackLeft - labelSpacing) / _frameCellWidth)
            / PlaybackFps / secondsPerLabel)) * secondsPerLabel;
        var labelColor = Theme.ReadableText(Theme.Top, Theme.Muted);
        for (var second = firstSecond; ; second += secondsPerLabel)
        {
            var x = layout.TrackLeft + (second * PlaybackFps - _firstVisibleFrame) * _frameCellWidth;
            if (x >= Math.Min(layout.TrackRight, clipBounds.Right)) break;
            if (x < layout.TrackLeft) continue;
            var labelBounds = new Rectangle((int)Math.Round(x) + ScaleTimelineMetric(3), HeaderHeight,
                labelSpacing, bottom - HeaderHeight);
            TextRenderer.DrawText(graphics, $"{second}s", rulerFont, labelBounds, labelColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }
        if (!LoopPlayback) return;

        var (rangeLeft, rangeRight) = LoopRangePixels(layout);
        var left = Math.Max(layout.TrackLeft, rangeLeft);
        var right = Math.Min(layout.TrackRight, rangeRight);
        if (right <= left || bottom <= HeaderHeight) return;

        var accent = SystemInformation.HighContrast ? SystemColors.HighlightText : Theme.Accent;
        var fill = SystemInformation.HighContrast ? SystemColors.Highlight : Theme.Mix(Theme.Top, accent, 0.42f);
        using var fillBrush = new SolidBrush(fill);
        using var accentBrush = new SolidBrush(accent);
        using var accentPen = new Pen(accent);
        var bounds = Rectangle.FromLTRB((int)left, HeaderHeight, (int)right, bottom);
        graphics.FillRectangle(fillBrush, bounds);
        var center = bounds.Top + bounds.Height / 2f;
        var arrowWidth = Math.Min(ScaleTimelineMetric(7), (rangeRight - rangeLeft) / 3f);
        var arrowHeight = Math.Min(ScaleTimelineMetric(4), bounds.Height / 3f);

        if (rangeLeft >= layout.TrackLeft)
        {
            var x = bounds.Left;
            graphics.DrawLine(accentPen, x, bounds.Top, x, bounds.Bottom - 1);
            graphics.FillPolygon(accentBrush, [new PointF(x, center),
                new PointF(x + arrowWidth, center - arrowHeight), new PointF(x + arrowWidth, center + arrowHeight)]);
        }
        if (rangeRight <= layout.TrackRight)
        {
            var x = bounds.Right - 1;
            graphics.DrawLine(accentPen, x, bounds.Top, x, bounds.Bottom - 1);
            graphics.FillPolygon(accentBrush, [new PointF(x, center),
                new PointF(x - arrowWidth, center - arrowHeight), new PointF(x - arrowWidth, center + arrowHeight)]);
        }
    }

    private void DrawOnionSkinRangeHandles(Graphics graphics, TimelineLayout layout)
    {
        if (!TryGetOnionSkinRange(out var previousFrames, out var nextFrames, out var enabled) || !enabled) return;

        // With a track presented the handles mark its absolute window instead of an onion-skin offset
        // around the playhead, so they stay put however the playhead travels.
        var absolute = MotionTrackRangeVisible;
        var previousFrame = absolute
            ? MotionTrackRangeFirst
            : Math.Max(StartFrame, CurrentFrame - previousFrames);
        var nextFrame = absolute
            ? MotionTrackRangeLast
            : Math.Min(EndFrame, CurrentFrame + nextFrames);
        var previousX = FrameCenterX(previousFrame, layout);
        var currentX = FrameCenterX(CurrentFrame, layout);
        var nextX = FrameCenterX(nextFrame, layout);
        if (float.IsNaN(currentX)) return;

        var previousColor = Color.FromArgb(232, 224, 134, 126);
        var nextColor = Color.FromArgb(232, 111, 195, 218);
        var handleY = HeaderHeight + RulerHeight - ScaleTimelineMetric(7);
        using var previousPen = new Pen(previousColor, ScaleTimelineMetric(1));
        using var nextPen = new Pen(nextColor, ScaleTimelineMetric(1));
        if (absolute)
        {
            // One span from the first frame to the last: the playhead is not an endpoint any more.
            if (!float.IsNaN(previousX) && !float.IsNaN(nextX) && nextFrame != previousFrame)
            {
                graphics.DrawLine(previousPen, previousX, handleY, nextX, handleY);
            }
        }
        else
        {
            if (!float.IsNaN(previousX) && previousFrame != CurrentFrame)
            {
                graphics.DrawLine(previousPen, previousX, handleY, currentX, handleY);
            }
            if (!float.IsNaN(nextX) && nextFrame != CurrentFrame)
            {
                graphics.DrawLine(nextPen, currentX, handleY, nextX, handleY);
            }
        }

        DrawOnionSkinRangeHandle(
            graphics,
            OnionSkinRangeHandleBounds(TimelineOnionSkinRangeHandle.Previous, layout),
            previousColor,
            _hoveredOnionSkinRangeHandle == TimelineOnionSkinRangeHandle.Previous
                || _draggingOnionSkinRangeHandle == TimelineOnionSkinRangeHandle.Previous);
        DrawOnionSkinRangeHandle(
            graphics,
            OnionSkinRangeHandleBounds(TimelineOnionSkinRangeHandle.Next, layout),
            nextColor,
            _hoveredOnionSkinRangeHandle == TimelineOnionSkinRangeHandle.Next
                || _draggingOnionSkinRangeHandle == TimelineOnionSkinRangeHandle.Next);
    }

    private static void DrawOnionSkinRangeHandle(Graphics graphics, Rectangle bounds, Color color, bool emphasized)
    {
        if (bounds.IsEmpty) return;
        var grip = Rectangle.Inflate(bounds, -2, -1);
        var centerX = bounds.Left + bounds.Width / 2;
        using var stem = new Pen(Color.FromArgb(Math.Min(255, color.A + 18), color), emphasized ? 2f : 1.2f);
        using var fill = new SolidBrush(emphasized ? Color.FromArgb(255, color) : color);
        using var outline = new Pen(emphasized ? Color.White : Color.FromArgb(218, 222, 228, 228), 1f);
        graphics.DrawLine(stem, centerX, bounds.Top, centerX, grip.Top + 1);
        graphics.FillRectangle(fill, grip);
        graphics.DrawRectangle(outline, grip);
        using var detail = new Pen(Color.FromArgb(emphasized ? 224 : 148, Color.White), 1f);
        graphics.DrawLine(detail, centerX - 1, grip.Top + 2, centerX - 1, grip.Bottom - 2);
        graphics.DrawLine(detail, centerX + 1, grip.Top + 2, centerX + 1, grip.Bottom - 2);
    }

    private bool TryBeginOnionSkinRangeDrag(Point location, TimelineLayout layout)
    {
        var handle = HitTestOnionSkinRangeHandle(location, layout);
        if (handle == TimelineOnionSkinRangeHandle.None) return false;

        _draggingOnionSkinRangeHandle = handle;
        OnionSkinRangeInteractionStarted?.Invoke(this, EventArgs.Empty);
        Capture = true;
        Invalidate();
        return true;
    }

    private void UpdateOnionSkinRangeDrag(int x, TimelineLayout layout)
    {
        if (_draggingOnionSkinRangeHandle == TimelineOnionSkinRangeHandle.None
            || !TryGetOnionSkinRange(out var previousFrames, out var nextFrames, out var enabled)
            || !enabled)
        {
            return;
        }

        var targetFrame = FrameFromX(x, layout);
        if (MotionTrackRangeVisible)
        {
            // Dragging a handle moves that end of the absolute window; the other end stays put.
            if (_draggingOnionSkinRangeHandle == TimelineOnionSkinRangeHandle.Previous)
            {
                MotionTrackRangeChanged?.Invoke(
                    this,
                    new TimelineMotionTrackRangeChangedEventArgs(
                        Math.Clamp(targetFrame, StartFrame, MotionTrackRangeLast),
                        MotionTrackRangeLast));
            }
            else
            {
                MotionTrackRangeChanged?.Invoke(
                    this,
                    new TimelineMotionTrackRangeChangedEventArgs(
                        MotionTrackRangeFirst,
                        Math.Clamp(targetFrame, MotionTrackRangeFirst, EndFrame)));
            }

            Invalidate();
            return;
        }

        if (_draggingOnionSkinRangeHandle == TimelineOnionSkinRangeHandle.Previous)
        {
            previousFrames = Math.Clamp(
                CurrentFrame - targetFrame,
                0,
                Math.Min(VectorScene.MaximumOnionSkinFrames, CurrentFrame - StartFrame));
        }
        else
        {
            nextFrames = Math.Clamp(
                targetFrame - CurrentFrame,
                0,
                Math.Min(VectorScene.MaximumOnionSkinFrames, EndFrame - CurrentFrame));
        }

        OnionSkinRangeChanged?.Invoke(this, new TimelineOnionSkinRangeChangedEventArgs(previousFrames, nextFrames));
        Invalidate();
    }

    private TimelineOnionSkinRangeHandle HitTestOnionSkinRangeHandle(Point location, TimelineLayout layout)
    {
        if (!layout.RulerBounds.Contains(location)
            || !TryGetOnionSkinRange(out _, out _, out var enabled)
            || !enabled)
        {
            return TimelineOnionSkinRangeHandle.None;
        }
        var previous = OnionSkinRangeHandleBounds(TimelineOnionSkinRangeHandle.Previous, layout);
        var next = OnionSkinRangeHandleBounds(TimelineOnionSkinRangeHandle.Next, layout);
        if (previous.Contains(location) && next.Contains(location))
        {
            // In absolute mode the playhead is not between the handles any more, so the two are split
            // at the middle of their own overlap instead.
            var pivotX = MotionTrackRangeVisible
                ? (previous.Left + next.Right) * 0.5f
                : FrameCenterX(CurrentFrame, layout);
            return location.X <= pivotX
                ? TimelineOnionSkinRangeHandle.Previous
                : TimelineOnionSkinRangeHandle.Next;
        }

        if (previous.Contains(location)) return TimelineOnionSkinRangeHandle.Previous;
        return next.Contains(location) ? TimelineOnionSkinRangeHandle.Next : TimelineOnionSkinRangeHandle.None;
    }

    private Rectangle OnionSkinRangeHandleBounds(TimelineOnionSkinRangeHandle handle, TimelineLayout layout)
    {
        if (!TryGetOnionSkinRange(out var previousFrames, out var nextFrames, out var enabled) || !enabled)
        {
            return Rectangle.Empty;
        }
        var frame = handle switch
        {
            TimelineOnionSkinRangeHandle.Previous => MotionTrackRangeVisible
                ? MotionTrackRangeFirst
                : Math.Max(StartFrame, CurrentFrame - previousFrames),
            TimelineOnionSkinRangeHandle.Next => MotionTrackRangeVisible
                ? MotionTrackRangeLast
                : Math.Min(EndFrame, CurrentFrame + nextFrames),
            _ => -1
        };
        var centerX = FrameCenterX(frame, layout);
        if (float.IsNaN(centerX)) return Rectangle.Empty;

        var width = ScaleTimelineMetric(10);
        return new Rectangle(
            (int)Math.Round(centerX - width * 0.5f),
            HeaderHeight + RulerHeight - width,
            width,
            width);
    }

    private bool TryGetOnionSkinRange(out int previousFrames, out int nextFrames, out bool enabled)
    {
        previousFrames = 0;
        nextFrames = 0;
        enabled = false;
        if (_shotFilterActive) return false;
        if (DrawingScene() is { } drawingScene)
        {
            previousFrames = drawingScene.OnionSkinPreviousFrames;
            nextFrames = drawingScene.OnionSkinNextFrames;
            enabled = drawingScene.OnionSkinEnabled;
            return true;
        }

        // The scene composition timeline keeps the same range on its scene
        // definition, so its ruler handles drag exactly like the drawing ones.
        if (_sceneDefinition is not { } sceneDefinition) return false;
        previousFrames = sceneDefinition.OnionSkinPreviousFrames;
        nextFrames = sceneDefinition.OnionSkinNextFrames;
        enabled = sceneDefinition.OnionSkinEnabled;
        return true;
    }

    private float FrameCenterX(int frame, TimelineLayout layout)
    {
        if (frame < _firstVisibleFrame || frame >= _firstVisibleFrame + VisibleFrameDrawCount(layout)) return float.NaN;
        var center = layout.TrackLeft + (frame - _firstVisibleFrame) * _frameCellWidth + _frameCellWidth * 0.5f;
        return center < layout.TrackLeft || center >= layout.TrackRight ? float.NaN : center;
    }

    private bool UsesTabGroupMarkerColor(int trackIndex) => UsesAllTabGroupCollapse && IsTrackLayer(trackIndex);

    private Color GetLayerItemColor(int trackIndex)
    {
        if (!UsesTabGroupMarkerColor(trackIndex)) return GetTrackColor(trackIndex);
        return GetTabGroupDisplayColor(_timeline.Tracks[trackIndex].TabGroupId);
    }

    private Color GetTabGroupDisplayColor(string id)
    {
        if (GetTabGroupColor(id) is { } custom) return custom;
        if (id == AnimationTimeline.DefaultTabGroupId) return Theme.Accent;
        if (id == AnimationTimeline.TerrainTabGroupId) return Color.FromArgb(179, 151, 91);
        // Stable IDs keep fallback colours unchanged when groups move or are renamed.
        uint hash = 2166136261;
        foreach (var character in id) hash = unchecked((hash ^ character) * 16777619);
        return (hash % 8) switch
        {
            0 => Color.FromArgb(107, 167, 219),
            1 => Color.FromArgb(181, 133, 215),
            2 => Color.FromArgb(218, 145, 110),
            3 => Color.FromArgb(107, 180, 146),
            4 => Color.FromArgb(211, 128, 153),
            5 => Color.FromArgb(152, 166, 105),
            6 => Color.FromArgb(123, 152, 218),
            _ => Color.FromArgb(102, 180, 188)
        };
    }

    private void DrawTrackRows(Graphics graphics, TimelineLayout layout, Rectangle clipBounds)
    {
        if (!graphics.IsVisible(new Rectangle(0, layout.RowTop, layout.TrackRight, layout.RowBottom - layout.RowTop))) return;
        using var rowBrush = new SolidBrush(ThemeNeutral(Color.FromArgb(29, 32, 35), Theme.Panel));
        using var alternateRowBrush = new SolidBrush(ThemeNeutral(
            Color.FromArgb(32, 35, 38),
            Theme.Mix(Theme.Panel, Theme.PanelStrong, 0.38f)));
        using var activeRowBrush = new SolidBrush(ThemeNeutral(Color.FromArgb(40, 46, 51), Theme.AccentSurface));
        using var activeEdgeBrush = new SolidBrush(Theme.Accent);
        using var classicTweenBrush = new SolidBrush(Color.FromArgb(220, 92, 151, 222));
        using var shapeTweenBrush = new SolidBrush(Color.FromArgb(220, 78, 181, 132));
        var editingPulse = EditingHighlightPulse;
        using var currentCellPen = new Pen(EditingHighlightEdgeColor, 1.6f + editingPulse * 0.4f);
        using var selectionPen = new Pen(Color.FromArgb(120, EditingHighlightEdgeColor), 1.6f);
        using var hiddenBrush = new SolidBrush(ThemeNeutral(
            Color.FromArgb(126, 12, 14, 16),
            Color.FromArgb(36, Color.Black)));
        using var currentColumnBrush = new SolidBrush(Color.FromArgb(28, EditingHighlightColor));
        using var hoverCellBrush = new SolidBrush(Color.FromArgb(30, 104, 181, 230));
        using var selectionBrush = new SolidBrush(Color.FromArgb((int)(64 + editingPulse * 24), EditingHighlightColor));
        using var layerDropFill = new SolidBrush(Color.FromArgb(52, Theme.Accent));
        using var layerDropPen = new Pen(Theme.Accent, 2f);
        using var eyePen = new Pen(ThemeNeutral(Color.FromArgb(214, 224, 224, 224), Theme.Text), 1.35f);
        using var hiddenEyePen = new Pen(ThemeNeutral(Color.FromArgb(130, 144, 148, 148), Theme.Muted), 1.2f);
        using var lockPen = new Pen(ThemeNeutral(Color.FromArgb(212, 224, 224, 224), Theme.Text), 1.25f);
        using var unlockedLockPen = new Pen(ThemeNeutral(Color.FromArgb(126, 144, 148, 148), Theme.Muted), 1.2f);

        var visibleTracks = VisibleTrackIndices();
        var visibleRows = VisibleTrackCapacity(layout);
        var activeTrack = GetActiveTrackIndex();
        var rowCount = Math.Min(visibleRows, Math.Max(0, visibleTracks.Count - _firstVisibleTrack));
        var paintLayerGutter = clipBounds.Left < layout.TrackLeft;
        var controlsLeft = LayerControlsLeft(layout.TrackLeft);
        var labelsRight = _shotFilterActive ? layout.TrackLeft - ScaleTimelineMetric(3) : controlsLeft;
        using var layerNameFont = paintLayerGutter && rowCount > 0
            ? Theme.UiFont(_frameHeightPreset switch
            {
                TimelineFrameHeightPreset.Low => 9f,
                TimelineFrameHeightPreset.High => 11f,
                _ => 10f
            })
            : null;

        if (rowCount == 0)
        {
            TextRenderer.DrawText(
                graphics,
                UiLocalization.T("No timeline tracks"),
                Font,
                layout.GridBounds,
                Theme.ReadableText(BackColor, Theme.Muted),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
            return;
        }

        var graphicsState = graphics.Save();
        graphics.SetClip(Rectangle.FromLTRB(0, layout.RowTop, layout.TrackRight, layout.RowBottom), CombineMode.Intersect);
        var firstPaintRow = Math.Clamp((clipBounds.Top - layout.RowTop) / _rowHeight, 0, rowCount);
        var lastPaintRowExclusive = Math.Clamp(
            (int)Math.Ceiling((clipBounds.Bottom - layout.RowTop) / (double)_rowHeight),
            firstPaintRow,
            rowCount);

        for (var visibleRow = firstPaintRow; visibleRow < lastPaintRowExclusive; visibleRow++)
        {
            var trackIndex = visibleTracks[_firstVisibleTrack + visibleRow];
            var track = _timeline.Tracks[trackIndex];
            var y = layout.RowTop + visibleRow * _rowHeight;
            var rowBounds = new Rectangle(0, y, layout.TrackRight, _rowHeight);
            if (!graphics.IsVisible(rowBounds)) continue;
            var active = trackIndex == activeTrack;
            var rowBackground = SystemInformation.HighContrast ? SystemColors.Window
                : active && !UsesAllTabGroupCollapse ? activeRowBrush.Color
                : visibleRow % 2 == 0 ? rowBrush.Color : alternateRowBrush.Color;
            using var trackRowBrush = new SolidBrush(rowBackground);
            FillAlignedRectangle(graphics, trackRowBrush, rowBounds);
            var visible = IsTrackVisible(trackIndex);
            if (paintLayerGutter)
            {
                var selectedLayer = IsTrackSelected(trackIndex);
                var neutralGutter = SystemInformation.HighContrast ? SystemColors.Window : Theme.Panel;
                var highlighted = !UsesAllTabGroupCollapse && (active || selectedLayer);
                var rowHovered = !UsesAllTabGroupCollapse && _hoverTrack == trackIndex;
                var layerItemBackground = SystemInformation.HighContrast
                    ? highlighted ? SystemColors.Highlight : SystemColors.Window
                    : highlighted ? Theme.Mix(Theme.PanelStrong, Theme.Accent, active ? 0.16f : 0.09f)
                    : rowHovered ? Theme.Mix(Theme.Panel, Theme.Text, 0.045f) : neutralGutter;
                var layerItemBounds = new Rectangle(0, y, Math.Max(0, layout.TrackLeft), _rowHeight);
                using (var baseBrush = new SolidBrush(neutralGutter))
                    FillAlignedRectangle(graphics, baseBrush, layerItemBounds);
                var inset = ScaleTimelineMetric(2);
                var surfaceBounds = Rectangle.Inflate(layerItemBounds, -inset, -inset);
                if (surfaceBounds.Width > 0 && surfaceBounds.Height > 0)
                {
                    using var surfaceBrush = new SolidBrush(layerItemBackground);
                    Theme.FillUiRectangle(graphics, surfaceBrush, surfaceBounds);
                }
                if (active || UsesAllTabGroupCollapse && selectedLayer)
                {
                    using var colorMarker = new SolidBrush(SystemInformation.HighContrast
                        ? SystemColors.WindowText : GetLayerItemColor(trackIndex));
                    graphics.FillRectangle(colorMarker, ScaleTimelineMetric(3), y + ScaleTimelineMetric(5),
                        ScaleTimelineMetric(2), Math.Max(1, _rowHeight - ScaleTimelineMetric(10)));
                }

                var locked = IsTrackLocked(trackIndex);
                var textBackground = layerItemBackground;
                var preferredTextColor = SystemInformation.HighContrast
                    ? highlighted ? SystemColors.HighlightText : SystemColors.WindowText
                    : !visible || locked ? Theme.SecondaryText : Theme.Text;
                var outlined = IsTrackOutlined(trackIndex);
                if (!IsSceneLightTrack(trackIndex) && !IsSceneShotTrack(trackIndex))
                {
                    DrawVisibilityIcon(graphics, visible, controlsLeft + VisibilityColumnWidth / 2, y + _rowHeight / 2f, visible ? eyePen : hiddenEyePen);
                    DrawLockIcon(graphics, locked, controlsLeft + VisibilityColumnWidth + LockColumnWidth / 2, y + _rowHeight / 2, lockPen, unlockedLockPen);
                    DrawOutlineSwatch(
                        graphics,
                        new Rectangle(controlsLeft + LockColumnRight, y, OutlineColumnWidth, _rowHeight),
                        GetLayerItemColor(trackIndex),
                        outlined);
                }
                var labelState = graphics.Save();
                graphics.SetClip(new Rectangle(0, y, Math.Max(0, labelsRight - ScaleTimelineMetric(3)), _rowHeight), CombineMode.Intersect);
                var layerDepth = GetTrackDisplayDepth(trackIndex);
                var labelLeft = GetTrackLabelLeft(trackIndex);
                DrawLayerHierarchyGuide(graphics, layerDepth, y, labelLeft, textBackground);
                if (IsCollapsedTabGroupRow(trackIndex) || IsTrackCollapsible(trackIndex))
                    DrawLayerGroupDisclosure(graphics, LayerGroupDisclosureBounds(trackIndex, y), IsCollapsedTabGroupRow(trackIndex) || IsTrackCollapsed(trackIndex));
                DrawTrackKindGlyph(graphics, trackIndex, labelLeft, y + _rowHeight / 2, textBackground);
                TextRenderer.DrawText(
                    graphics,
                    GetPresentedTrackName(trackIndex),
                    layerNameFont ?? Font,
                    new Rectangle(labelLeft + ScaleTimelineMetric(18), y, Math.Max(1, labelsRight - labelLeft - ScaleTimelineMetric(20)), _rowHeight),
                    Theme.ReadableText(textBackground, preferredTextColor),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
                graphics.Restore(labelState);
            }

            DrawTrackCells(
                graphics,
                layout,
                track,
                trackIndex,
                y,
                active,
                visible,
                rowBackground,
                classicTweenBrush,
                shapeTweenBrush,
                currentCellPen,
                hiddenBrush,
                currentColumnBrush,
                hoverCellBrush,
                clipBounds);
        }

        DrawSelectedTweenOverlay(graphics, layout, visibleTracks, rowCount);
        DrawFrameSelectionOverlay(graphics, layout, visibleTracks, rowCount, selectionBrush, selectionPen, clipBounds);
        DrawLayerDragDropIndicator(graphics, layout, layerDropFill, layerDropPen);

        graphics.Restore(graphicsState);
    }

    private void DrawLayerDragDropIndicator(
        Graphics graphics,
        TimelineLayout layout,
        Brush layerDropFill,
        Pen layerDropPen)
    {
        if (!_draggingLayer || !_layerDragPreviewValid || _layerDropTrack < 0) return;
        var visiblePosition = VisibleTrackPosition(_layerDropTrack);
        var visibleRow = visiblePosition - _firstVisibleTrack;
        if (visibleRow < 0 || visibleRow >= VisibleTrackCapacity(layout)) return;
        var y = layout.RowTop + visibleRow * _rowHeight;
        if (_layerDropPlacement is TimelineLayerDropPlacement.Inside or TimelineLayerDropPlacement.Mask)
        {
            var maximumInset = Math.Max(4, layout.TrackLeft - 10);
            var inset = Math.Clamp(
                ScaleTimelineMetric(17 + GetTrackDisplayDepth(_layerDropTrack) * 12),
                4,
                maximumInset);
            graphics.FillRectangle(layerDropFill, inset, y + 2, Math.Max(8, layout.TrackRight - inset - 3), _rowHeight - 4);
            graphics.DrawRectangle(layerDropPen, inset, y + 2, Math.Max(7, layout.TrackRight - inset - 4), _rowHeight - 5);
            return;
        }

        var dropY = _layerDropPlacement == TimelineLayerDropPlacement.Before ? y : y + _rowHeight;
        dropY = Math.Clamp(dropY, layout.RowTop + 1, layout.RowBottom - 1);
        graphics.DrawLine(layerDropPen, 4, dropY, layout.TrackRight - 1, dropY);
        using var marker = new SolidBrush(layerDropPen.Color);
        graphics.FillEllipse(marker, 2, dropY - 3, 7, 7);
    }

    private void DrawTrackCells(
        Graphics graphics,
        TimelineLayout layout,
        AnimationTimelineTrack track,
        int trackIndex,
        int y,
        bool active,
        bool visible,
        Color rowBackground,
        SolidBrush classicTweenBrush,
        SolidBrush shapeTweenBrush,
        Pen currentCellPen,
        Brush hiddenBrush,
        Brush currentColumnBrush,
        Brush hoverCellBrush,
        Rectangle clipBounds)
    {
        var state = graphics.Save();
        graphics.SetClip(new Rectangle(layout.TrackLeft, y, layout.TrackRight - layout.TrackLeft, _rowHeight), CombineMode.Intersect);
        var cameraTrack = IsSceneShotTrack(trackIndex);
        var cameraColor = GetTrackColor(trackIndex);
        var highContrast = SystemInformation.HighContrast;
        var rowInk = highContrast ? SystemColors.WindowText : Theme.ReadableUiColor(rowBackground, Theme.Text);
        var exposureEdge = highContrast ? rowInk
            : Theme.ReadableUiColor(rowBackground, Theme.Mix(rowBackground, rowInk, 0.62f));
        var useExposureTint = !cameraTrack && !highContrast && _exposureColorMode != TimelineExposureColorMode.Default;
        var exposureInk = useExposureTint
            ? _exposureColorMode == TimelineExposureColorMode.ThemeHighlight ? Theme.Accent : _customExposureColor
            : rowInk;
        using var populatedExposureBrush = new SolidBrush(Theme.Mix(rowBackground, exposureInk, useExposureTint ? 0.52f : 0.20f));
        using var paleExposureBrush = new SolidBrush(Theme.Mix(rowBackground, exposureInk, useExposureTint ? 0.13f : 0.05f));
        using var exposureLinePen = _showExposureOutline ? new Pen(exposureEdge, Math.Max(1f, DeviceDpi / 96f)) : null;
        using var gridPen = new Pen(highContrast ? rowInk
            : Theme.Mix(rowBackground, Color.Black, Theme.IsLight ? 0.22f : 0.24f));
        using var majorGridPen = new Pen(highContrast ? rowInk
            : Theme.Mix(rowBackground, Color.Black, Theme.IsLight ? 0.34f : 0.40f),
            Math.Max(1f, DeviceDpi / 96f));
        using var cameraExposureBrush = cameraTrack
            ? new SolidBrush(Theme.Mix(rowBackground, cameraColor, 0.20f))
            : null;
        using var cameraLinePen = cameraTrack && _showExposureOutline
            ? new Pen(highContrast ? rowInk : Theme.ReadableUiColor(rowBackground, cameraColor),
                Math.Max(1f, DeviceDpi / 96f))
            : null;
        using var cameraTweenBrush = cameraTrack
            ? new SolidBrush(Color.FromArgb(88, cameraColor.R, cameraColor.G, cameraColor.B))
            : null;
        using var cameraTweenEdgePen = cameraTrack
            ? new Pen(Color.FromArgb(210, cameraColor.R, cameraColor.G, cameraColor.B), 1f)
            : null;
        using var cameraTweenCenterPen = cameraTrack
            ? new Pen(Color.FromArgb(150, cameraColor.R, cameraColor.G, cameraColor.B), 1f)
            : null;
        var (firstColumn, lastColumnExclusive) = VisibleFramePaintRange(layout, Rectangle.Inflate(clipBounds, 2, 2));
        var maximumSelectableFrame = MaximumSelectableFrame(layout);
        var exposure = TimelineExposure.None(_firstVisibleFrame + firstColumn);
        var exposureEndFrame = _firstVisibleFrame + firstColumn - 1;
        var exposureEndsAtBlankKeyframe = false;
        for (var column = firstColumn; column < lastColumnExclusive; column++)
        {
            var frame = _firstVisibleFrame + column;
            var x = layout.TrackLeft + column * _frameCellWidth;
            var cellBounds = new Rectangle(x, y, _frameCellWidth, _rowHeight);
            if (!graphics.IsVisible(Rectangle.Inflate(cellBounds, 2, 2))) continue;
            var inTimelineRange = frame < track.Duration;
            var inSelectableRange = frame <= maximumSelectableFrame;
            var hasExposure = false;
            if (inSelectableRange)
            {
                if (!visible) graphics.FillRectangle(hiddenBrush, cellBounds);
                if (trackIndex == _hoverTrack && frame == _hoverFrame && frame != CurrentFrame)
                {
                    graphics.FillRectangle(hoverCellBrush, cellBounds);
                }
                if (frame == CurrentFrame) graphics.FillRectangle(currentColumnBrush, cellBounds);

                if (inTimelineRange)
                {
                    if (frame > exposureEndFrame)
                    {
                        exposure = track.EvaluateExposure(frame);
                        exposureEndFrame = exposure.EndFrame;
                        exposureEndsAtBlankKeyframe = false;
                        if (!cameraTrack && exposure.SourceKind is not null && exposure.EndFrame < track.Duration - 1)
                        {
                            var nextExposure = track.EvaluateExposure(exposure.EndFrame + 1);
                            exposureEndsAtBlankKeyframe = nextExposure.SourceKind is { } nextKind
                                && ResolveDisplayedKeyframeKind(_sceneDefinition, track.TargetId,
                                    nextKind, nextExposure.SourceKeyframeFrame) == TimelineKeyframeKind.Blank;
                        }
                    }
                    if (exposure.SourceKind is { } sourceKind)
                    {
                        hasExposure = true;
                        var effectiveKind = ResolveDisplayedKeyframeKind(
                            _sceneDefinition,
                            track.TargetId,
                            sourceKind,
                            frame);
                        var tween = !cameraTrack || effectiveKind == TimelineKeyframeKind.Populated
                            ? track.EvaluateTween(frame) : null;
                        var interruptedTween = cameraTrack ? null : track.EvaluateInterruptedTween(frame);
                        var tweenInterior = (tween ?? interruptedTween) is { } span
                            && frame > span.StartFrame
                            && frame < span.EndFrame;
                        var isKeyframe = cameraTrack
                            ? ShouldDisplayKeyframeMarker(track, exposure, frame)
                            : exposure.SourceKeyframeFrame == frame && !tweenInterior;
                        var bandInset = Math.Max(ScaleTimelineMetric(3), _rowHeight / 4);
                        var bandTop = y + bandInset;
                        var bandBottom = y + _rowHeight - bandInset;
                        var segmentEnd = frame == exposure.EndFrame && !tweenInterior;
                        var segmentLeft = x + (isKeyframe ? ScaleTimelineMetric(2) : 0);
                        var segmentRight = x + _frameCellWidth - (segmentEnd ? ScaleTimelineMetric(2) : 0);
                        var exposureBounds = Rectangle.FromLTRB(segmentLeft, bandTop, segmentRight, bandBottom);
                        if (!cameraTrack)
                        {
                            graphics.FillRectangle(effectiveKind == TimelineKeyframeKind.Blank || exposureEndsAtBlankKeyframe
                                ? paleExposureBrush : populatedExposureBrush, exposureBounds);
                        }
                        else if (effectiveKind == TimelineKeyframeKind.Populated)
                        {
                            graphics.FillRectangle(cameraExposureBrush!, exposureBounds);
                        }
                        var exposurePen = cameraTrack && effectiveKind == TimelineKeyframeKind.Populated
                            ? cameraLinePen : exposureLinePen;
                        if (exposurePen is not null)
                        {
                            graphics.DrawLine(exposurePen, segmentLeft, bandTop, segmentRight - 1, bandTop);
                            graphics.DrawLine(exposurePen, segmentLeft, bandBottom - 1, segmentRight - 1, bandBottom - 1);
                            if (isKeyframe)
                                graphics.DrawLine(exposurePen, segmentLeft, bandTop, segmentLeft, bandBottom - 1);
                            if (segmentEnd)
                                graphics.DrawLine(exposurePen, segmentRight - 1, bandTop, segmentRight - 1, bandBottom - 1);
                        }

                        if (isKeyframe)
                        {
                            DrawKeyframeMarker(
                                graphics,
                                effectiveKind,
                                x + _frameCellWidth / 2f,
                                y + _rowHeight / 2f,
                                cameraTrack,
                                cameraColor,
                                rowInk);
                        }

                        if (tween is { } tweenSpan)
                        {
                            if (cameraTrack && tweenSpan.Kind == TimelineTweenKind.Classic)
                            {
                                var cameraBandTop = y + Math.Max(4, _rowHeight / 3);
                                var cameraBandBottom = y + _rowHeight - Math.Max(4, _rowHeight / 4);
                                var bandHeight = Math.Max(4, cameraBandBottom - cameraBandTop);
                                graphics.FillRectangle(
                                    cameraTweenBrush!,
                                    x + 1,
                                    cameraBandTop,
                                    _frameCellWidth,
                                    bandHeight);
                                graphics.DrawLine(
                                    cameraTweenEdgePen!,
                                    x + 1,
                                    cameraBandTop,
                                    x + _frameCellWidth,
                                    cameraBandTop);
                                graphics.DrawLine(
                                    cameraTweenEdgePen!,
                                    x + 1,
                                    cameraBandBottom - 1,
                                    x + _frameCellWidth,
                                    cameraBandBottom - 1);
                                graphics.DrawLine(
                                    cameraTweenCenterPen!,
                                    x + 1,
                                    cameraBandTop + bandHeight / 2f,
                                    x + _frameCellWidth,
                                    cameraBandTop + bandHeight / 2f);
                            }
                            else
                            {
                                DrawTimelineTweenArrow(graphics, layout, cellBounds, tweenSpan,
                                    tweenSpan.Kind == TimelineTweenKind.Classic ? classicTweenBrush.Color : shapeTweenBrush.Color);
                                if (frame == tweenSpan.StartFrame && track.EvaluateTween(frame - 1) is { } previous
                                    && previous.EndFrame == frame)
                                {
                                    DrawTimelineTweenArrow(graphics, layout, cellBounds, previous,
                                        previous.Kind == TimelineTweenKind.Classic ? classicTweenBrush.Color : shapeTweenBrush.Color);
                                }
                            }
                        }
                        if (interruptedTween is { } interrupted)
                        {
                            DrawTimelineTweenArrow(graphics, layout, cellBounds, interrupted,
                                interrupted.Kind == TimelineTweenKind.Classic ? classicTweenBrush.Color : shapeTweenBrush.Color,
                                interrupted: !interrupted.IsEmptyPlaceholder);
                            if (frame == interrupted.StartFrame && track.EvaluateInterruptedTween(frame - 1) is { } previous
                                && previous.EndFrame == frame)
                            {
                                DrawTimelineTweenArrow(graphics, layout, cellBounds, previous,
                                    previous.Kind == TimelineTweenKind.Classic ? classicTweenBrush.Color : shapeTweenBrush.Color,
                                    interrupted: !previous.IsEmptyPlaceholder);
                            }
                        }
                    }
                }
            }

            var cellGridPen = inSelectableRange && frame % 5 == 0 ? majorGridPen : gridPen;
            if (hasExposure)
            {
                var tickHeight = ScaleTimelineMetric(Theme.IsLight && !highContrast
                    ? frame % 5 == 0 ? 4 : 2
                    : frame % 5 == 0 ? 2 : 1);
                graphics.DrawLine(cellGridPen, x, y, x, y + tickHeight);
                graphics.DrawLine(cellGridPen, x, y + _rowHeight - tickHeight, x, y + _rowHeight - 1);
            }
            else
            {
                graphics.DrawLine(cellGridPen, x, y, x, y + _rowHeight);
            }
            graphics.DrawLine(gridPen, x, y + _rowHeight - 1, x + _frameCellWidth, y + _rowHeight - 1);

            if (!HasFrameSelection && active && frame == CurrentFrame)
            {
                using var editingFill = new SolidBrush(Color.FromArgb((int)(54 + EditingHighlightPulse * 24), EditingHighlightColor));
                graphics.FillRectangle(editingFill, x + 1, y + 1, _frameCellWidth - 2, _rowHeight - 2);
                graphics.DrawRectangle(currentCellPen, x + 1, y + 1, _frameCellWidth - 3, _rowHeight - 3);
            }
        }

        graphics.Restore(state);
    }

    private void DrawTimelineTweenArrow(
        Graphics graphics, TimelineLayout layout, Rectangle cellBounds, TimelineTween tween, Color color,
        bool interrupted = false)
    {
        var markerOffset = _frameCellWidth / 2f;
        var clearance = Math.Min(ScaleTimelineMetric(4), _frameCellWidth / 3f);
        var arrowStart = layout.TrackLeft + ((long)tween.StartFrame - _firstVisibleFrame) * _frameCellWidth
            + markerOffset + clearance;
        var arrowEnd = layout.TrackLeft + ((long)tween.EndFrame - _firstVisibleFrame) * _frameCellWidth
            + markerOffset - clearance;
        var arrowY = cellBounds.Top + _rowHeight / 2f;
        var arrowSize = Math.Min(ScaleTimelineMetric(5), (arrowEnd - arrowStart) / 2f);
        var state = graphics.Save();
        graphics.SetClip(cellBounds, CombineMode.Intersect);
        var highContrast = SystemInformation.HighContrast;
        var strokeColor = highContrast ? SystemColors.WindowText : color;
        var scale = Math.Max(1f, DeviceDpi / 96f);
        using var outlinePen = new Pen(highContrast ? SystemColors.Window : Theme.PanelStrong, 4f * scale)
        {
            DashStyle = interrupted ? DashStyle.Dash : DashStyle.Solid
        };
        using var pen = new Pen(strokeColor, 2.2f * scale)
        {
            DashStyle = interrupted ? DashStyle.Dash : DashStyle.Solid
        };
        if (interrupted) outlinePen.DashPattern = [3f * pen.Width / outlinePen.Width, pen.Width / outlinePen.Width];
        graphics.DrawLine(outlinePen, arrowStart, arrowY, arrowEnd, arrowY);
        graphics.DrawLine(pen, arrowStart, arrowY, arrowEnd, arrowY);
        outlinePen.DashStyle = DashStyle.Solid;
        pen.DashStyle = DashStyle.Solid;
        graphics.DrawLine(outlinePen, arrowEnd - arrowSize, arrowY - arrowSize, arrowEnd, arrowY);
        graphics.DrawLine(outlinePen, arrowEnd - arrowSize, arrowY + arrowSize, arrowEnd, arrowY);
        graphics.DrawLine(pen, arrowEnd - arrowSize, arrowY - arrowSize, arrowEnd, arrowY);
        graphics.DrawLine(pen, arrowEnd - arrowSize, arrowY + arrowSize, arrowEnd, arrowY);
        graphics.Restore(state);
    }

    private void DrawFrameSelectionOverlay(
        Graphics graphics,
        TimelineLayout layout,
        IReadOnlyList<int> visibleTracks,
        int rowCount,
        Brush selectionBrush,
        Pen selectionPen,
        Rectangle clipBounds)
    {
        if (_selectedFrameCells.Count == 0 || rowCount == 0) return;

        var hasTransformPreview = _draggingFrameTransform && _frameTransformPreviewCells.Length > 0;
        IEnumerable<TimelineFrameCell> previewCells = hasTransformPreview
            ? _frameTransformPreviewCells
            : _selectedFrameCells;
        if (!TryResolveVisibleFrameSelectionBounds(previewCells, out var selection)) return;

        var transformBounds = GetFrameSelectionTransformBounds(layout, selection);
        var visualBounds = Rectangle.Inflate(transformBounds, ScaleTimelineMetric(6), ScaleTimelineMetric(6));
        _editingSelectionVisualBounds = visualBounds;
        if (!graphics.IsVisible(visualBounds) && !_draggingFrameTransform) return;

        IReadOnlySet<TimelineFrameCell> previewCellSet = hasTransformPreview
            ? _frameTransformPreviewCells.ToHashSet()
            : _selectedFrameCells;

        void DrawCells(IReadOnlySet<TimelineFrameCell> selected, Brush fill, Pen pen)
        {
            var columns = VisibleFrameDrawCount(layout);
            var maximumSelectableFrame = MaximumSelectableFrame(layout);
            var visibleCellCapacity = Math.Min(selected.Count, rowCount * columns);
            var visibleCellPoints = new List<Point>(visibleCellCapacity);
            if (selected.Count <= rowCount * columns)
            {
                foreach (var cell in selected)
                {
                    var trackPosition = VisibleTrackPosition(TrackIndexForId(cell.TrackId));
                    var visibleRow = trackPosition - _firstVisibleTrack;
                    var column = cell.Frame - _firstVisibleFrame;
                    if (visibleRow < 0
                        || visibleRow >= rowCount
                        || column < 0
                        || column >= columns
                        || cell.Frame > maximumSelectableFrame)
                    {
                        continue;
                    }

                    var cellBounds = new Rectangle(
                        layout.TrackLeft + column * _frameCellWidth,
                        layout.RowTop + visibleRow * _rowHeight,
                        _frameCellWidth,
                        _rowHeight);
                    if (!graphics.IsVisible(cellBounds)) continue;
                    visibleCellPoints.Add(new Point(column, visibleRow));
                }
            }
            else
            {
                var (firstColumn, lastColumnExclusive) = VisibleFramePaintRange(layout, clipBounds);
                for (var visibleRow = 0; visibleRow < rowCount; visibleRow++)
                {
                    var trackIndex = visibleTracks[_firstVisibleTrack + visibleRow];
                    var trackId = _timeline.Tracks[trackIndex].Id;
                    for (var column = firstColumn; column < lastColumnExclusive; column++)
                    {
                        var frame = _firstVisibleFrame + column;
                        var cellBounds = new Rectangle(
                            layout.TrackLeft + column * _frameCellWidth,
                            layout.RowTop + visibleRow * _rowHeight,
                            _frameCellWidth,
                            _rowHeight);
                        if (frame > maximumSelectableFrame
                            || !graphics.IsVisible(cellBounds)
                            || !selected.Contains(new TimelineFrameCell(trackId, frame)))
                        {
                            continue;
                        }

                        visibleCellPoints.Add(new Point(column, visibleRow));
                    }
                }
            }

            foreach (var block in CoalesceFrameSelectionCells(visibleCellPoints))
            {
                var bounds = new Rectangle(
                    layout.TrackLeft + block.X * _frameCellWidth + 1,
                    layout.RowTop + block.Y * _rowHeight + 1,
                    Math.Max(1, block.Width * _frameCellWidth - 2),
                    Math.Max(1, block.Height * _rowHeight - 2));
                graphics.FillRectangle(fill, bounds);
                graphics.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            }
        }

        if (_draggingFrameTransform)
        {
            using var sourceGhostBrush = new SolidBrush(Color.FromArgb(191,
                SystemInformation.HighContrast ? SystemColors.Window : Theme.Panel));
            using var sourceGhostPen = new Pen(Color.FromArgb(150, Theme.Muted), 1f) { DashStyle = DashStyle.Dash };
            var originCells = _selectedFrameCells.Except(previewCellSet).ToHashSet();
            DrawCells(originCells, sourceGhostBrush, sourceGhostPen);
        }
        DrawCells(previewCellSet, selectionBrush, selectionPen);

        using (var transformPen = new Pen(EditingHighlightEdgeColor, Math.Max(1.5f, DeviceDpi / 72f))
        {
            DashStyle = DashStyle.Dash,
            DashOffset = _editingHighlightPhase * 12f
        })
        {
            graphics.DrawRectangle(
                transformPen,
                transformBounds.X,
                transformBounds.Y,
                Math.Max(0, transformBounds.Width - 1),
                Math.Max(0, transformBounds.Height - 1));
        }
        DrawFrameTransformHandles(graphics, transformBounds, selection);
    }

    private void DrawFrameTransformHandles(
        Graphics graphics,
        Rectangle bounds,
        TimelineFrameSelectionBounds selection)
    {
        var horizontalResizable = selection.FrameCount > 1;
        var verticalResizable = selection.TrackCount > 1;
        foreach (var mode in FrameTransformHandleModes)
        {
            var isHorizontal = mode is TimelineFrameTransformMode.ScaleLeft
                or TimelineFrameTransformMode.ScaleRight
                or TimelineFrameTransformMode.ScaleTopLeft
                or TimelineFrameTransformMode.ScaleTopRight
                or TimelineFrameTransformMode.ScaleBottomRight
                or TimelineFrameTransformMode.ScaleBottomLeft;
            var isVertical = mode is TimelineFrameTransformMode.ScaleTopLeft
                or TimelineFrameTransformMode.ScaleTopRight
                or TimelineFrameTransformMode.ScaleBottomRight
                or TimelineFrameTransformMode.ScaleBottomLeft;
            if (isHorizontal && !horizontalResizable || isVertical && !verticalResizable) continue;

            var handleBounds = FrameTransformHandleBounds(bounds, mode);
            var hovered = !_draggingFrameTransform && _hoveredFrameTransformHandle == mode;
            using var fill = new SolidBrush(hovered ? EditingHighlightColor : Theme.PanelStrong);
            using var border = new Pen(EditingHighlightEdgeColor, Math.Max(1f, DeviceDpi / 96f));
            graphics.FillRectangle(fill, handleBounds);
            graphics.DrawRectangle(border, handleBounds.X, handleBounds.Y, handleBounds.Width - 1, handleBounds.Height - 1);
        }
    }

    private void DrawSelectedTweenOverlay(
        Graphics graphics,
        TimelineLayout layout,
        IReadOnlyList<int> visibleTracks,
        int rowCount)
    {
        if (SelectedTween is not { } selection || rowCount == 0) return;
        var trackIndex = TrackIndexForId(selection.TrackId);
        var visiblePosition = VisibleTrackPosition(trackIndex);
        var visibleRow = visiblePosition - _firstVisibleTrack;
        if (visiblePosition < 0 || visibleRow < 0 || visibleRow >= rowCount) return;

        var firstFrame = Math.Max(selection.StartFrame, _firstVisibleFrame);
        var lastVisibleFrame = _firstVisibleFrame + VisibleFrameDrawCount(layout) - 1;
        var lastFrame = Math.Min(selection.EndFrame, lastVisibleFrame);
        if (lastFrame < firstFrame) return;

        var bounds = new Rectangle(
            layout.TrackLeft + (firstFrame - _firstVisibleFrame) * _frameCellWidth + 1,
            layout.RowTop + visibleRow * _rowHeight + 1,
            Math.Max(1, (lastFrame - firstFrame + 1) * _frameCellWidth - 2),
            Math.Max(1, _rowHeight - 2));

        if (IsSceneShotTrack(trackIndex))
        {
            var cameraColor = GetTrackColor(trackIndex);
            var bandTop = bounds.Top + Math.Max(3, bounds.Height / 3);
            var bandBottom = bounds.Bottom - Math.Max(3, bounds.Height / 4);
            var bandHeight = Math.Max(4, bandBottom - bandTop);
            using var cameraFill = new SolidBrush(Color.FromArgb(
                66,
                cameraColor.R,
                cameraColor.G,
                cameraColor.B));
            using var cameraEdge = new Pen(Color.FromArgb(
                238,
                cameraColor.R,
                cameraColor.G,
                cameraColor.B), Math.Max(1.35f, DeviceDpi / 72f));
            using var cameraCenter = new Pen(Color.FromArgb(
                188,
                cameraColor.R,
                cameraColor.G,
                cameraColor.B), 1f);
            graphics.FillRectangle(cameraFill, bounds.Left, bandTop, bounds.Width, bandHeight);
            graphics.DrawRectangle(
                cameraEdge,
                bounds.Left,
                bandTop,
                Math.Max(0, bounds.Width - 1),
                Math.Max(0, bandHeight - 1));
            graphics.DrawLine(
                cameraCenter,
                bounds.Left,
                bandTop + bandHeight / 2f,
                bounds.Right - 1,
                bandTop + bandHeight / 2f);
            return;
        }

        using var fill = new SolidBrush(Color.FromArgb(30, Theme.Accent));
        using var pen = new Pen(Color.FromArgb(235, Theme.AccentLabel), Math.Max(1.25f, DeviceDpi / 72f));
        graphics.FillRectangle(fill, bounds);
        graphics.DrawRectangle(pen, bounds.X, bounds.Y, Math.Max(0, bounds.Width - 1), Math.Max(0, bounds.Height - 1));
    }

    internal static IReadOnlyList<Rectangle> CoalesceFrameSelectionCells(IEnumerable<Point> cells)
    {
        var remaining = new HashSet<Point>(cells);
        var blocks = new List<Rectangle>();
        while (remaining.Count > 0)
        {
            var topLeft = default(Point);
            var hasTopLeft = false;
            foreach (var cell in remaining)
            {
                if (hasTopLeft && (cell.Y > topLeft.Y || cell.Y == topLeft.Y && cell.X >= topLeft.X)) continue;
                topLeft = cell;
                hasTopLeft = true;
            }

            var width = 1;
            while (remaining.Contains(new Point(topLeft.X + width, topLeft.Y))) width++;

            var height = 1;
            while (true)
            {
                var nextY = topLeft.Y + height;
                var completeRow = true;
                for (var x = topLeft.X; x < topLeft.X + width; x++)
                {
                    if (remaining.Contains(new Point(x, nextY))) continue;
                    completeRow = false;
                    break;
                }

                if (!completeRow) break;
                height++;
            }

            for (var y = topLeft.Y; y < topLeft.Y + height; y++)
            {
                for (var x = topLeft.X; x < topLeft.X + width; x++) remaining.Remove(new Point(x, y));
            }

            blocks.Add(new Rectangle(topLeft.X, topLeft.Y, width, height));
        }

        return blocks;
    }

    private void DrawKeyframeMarker(
        Graphics graphics,
        TimelineKeyframeKind kind,
        float centerX,
        float centerY,
        bool cameraTrack = false,
        Color? cameraColor = null,
        Color? rowInk = null)
    {
        const float radius = 3.25f;
        if (cameraTrack)
        {
            var markerColor = cameraColor is { } color
                ? Color.FromArgb(255, color.R, color.G, color.B)
                : ThemeNeutral(Color.FromArgb(240, 220, 228, 231), Theme.Text);
            var diamond = new[]
            {
                new PointF(centerX, centerY - radius - 0.5f),
                new PointF(centerX + radius + 0.5f, centerY),
                new PointF(centerX, centerY + radius + 0.5f),
                new PointF(centerX - radius - 0.5f, centerY)
            };
            using var outlinePen = new Pen(rowInk ?? Theme.ReadableUiColor(Theme.Panel, Theme.Text), 1.15f);
            using var fillBrush = new SolidBrush(
                kind == TimelineKeyframeKind.Populated
                    ? markerColor
                    : ThemeNeutral(Color.FromArgb(31, 35, 38), Theme.Panel));
            graphics.FillPolygon(fillBrush, diamond);
            graphics.DrawPolygon(outlinePen, diamond);
            return;
        }

        var markerWidth = Math.Max(4f, Math.Min(ScaleTimelineMetric(5), _frameCellWidth - ScaleTimelineMetric(3)));
        var markerHeight = Math.Max(4, _rowHeight - ScaleTimelineMetric(8));
        var bounds = new RectangleF(centerX - markerWidth / 2f, centerY - markerHeight / 2f, markerWidth, markerHeight);
        var keyMarkerColor = rowInk ?? (SystemInformation.HighContrast ? SystemColors.WindowText : Theme.Text);
        if (kind == TimelineKeyframeKind.Populated)
        {
            using var fillBrush = new SolidBrush(keyMarkerColor);
            graphics.FillRectangle(fillBrush, bounds);
        }
        else
        {
            var borderWidth = Math.Min(markerWidth / 3f, Math.Max(1.5f, DeviceDpi / 96f * 1.5f));
            using var outlinePen = new Pen(keyMarkerColor, borderWidth);
            graphics.DrawRectangle(outlinePen, bounds.X + borderWidth / 2f, bounds.Y + borderWidth / 2f,
                bounds.Width - borderWidth, bounds.Height - borderWidth);
        }
    }

    internal static bool ShouldDisplayKeyframeMarker(
        AnimationTimelineTrack track,
        TimelineExposure exposure,
        int frame)
    {
        if (!exposure.IsKeyframe || exposure.SourceKeyframeFrame != frame) return false;
        var tween = track.EvaluateTween(frame);
        return tween is not { } span || frame <= span.StartFrame || frame >= span.EndFrame;
    }

    internal static TimelineKeyframeKind ResolveDisplayedKeyframeKind(
        SceneDefinition? sceneDefinition,
        string targetId,
        TimelineKeyframeKind sourceKind,
        int frame = -1)
    {
        return sceneDefinition?.ResolveKeyframeKindForLayerContent(targetId, sourceKind, frame) ?? sourceKind;
    }

    internal void PlayCommandFeedback(TimelineCommand command, IEnumerable<TimelineFrameCell> cells)
    {
        var targets = cells
            .Where(cell => cell.Frame >= 0 && TrackIndexForId(cell.TrackId) >= 0)
            .Distinct()
            .Take(8192)
            .ToArray();
        if (targets.Length == 0) return;

        CancelCommandFeedback();
        _commandFeedback = command;
        _commandFeedbackCells = targets;
        _commandFeedbackStartedMilliseconds = Environment.TickCount64;
        _commandFeedbackTimer.Start();
        InvalidateCommandFeedbackBounds();
    }

    internal static TimelineFeedbackStyle ResolveCommandFeedbackStyle(TimelineCommand command)
    {
        return command switch
        {
            TimelineCommand.CopyFrames => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Outline,
                Color.FromArgb(112, 190, 236),
                240),
            TimelineCommand.PasteFrames => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Sweep,
                Color.FromArgb(79, 179, 162),
                320),
            TimelineCommand.ReverseFrames => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Reverse,
                Color.FromArgb(226, 168, 78),
                340),
            TimelineCommand.InsertFrames => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Expand,
                Color.FromArgb(94, 205, 190),
                300),
            TimelineCommand.DeleteFrames => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Contract,
                Color.FromArgb(232, 104, 104),
                280),
            TimelineCommand.InsertKeyframes => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Pulse,
                Color.FromArgb(112, 204, 255),
                360),
            TimelineCommand.InsertBlankKeyframes => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Ring,
                Color.FromArgb(232, 184, 92),
                420),
            TimelineCommand.ClearKeyframes => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Fade,
                Color.FromArgb(196, 207, 211),
                300),
            TimelineCommand.ClassicTween => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Flow,
                Color.FromArgb(126, 190, 236),
                420),
            TimelineCommand.ShapeTween => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Morph,
                Color.FromArgb(190, 150, 238),
                460),
            TimelineCommand.RemoveTween => new TimelineFeedbackStyle(
                TimelineFeedbackMotion.Dissolve,
                Color.FromArgb(232, 104, 104),
                300),
            _ => new TimelineFeedbackStyle(TimelineFeedbackMotion.Outline, Theme.Accent, 260)
        };
    }

    private void TickCommandFeedback()
    {
        if (_commandFeedback is not { } command)
        {
            _commandFeedbackTimer.Stop();
            return;
        }

        var style = ResolveCommandFeedbackStyle(command);
        if (Environment.TickCount64 - _commandFeedbackStartedMilliseconds >= style.DurationMilliseconds)
        {
            CancelCommandFeedback();
            return;
        }

        InvalidateCommandFeedbackBounds();
    }

    private void CancelCommandFeedback()
    {
        var dirtyBounds = CommandFeedbackBounds();
        _commandFeedbackTimer.Stop();
        _commandFeedback = null;
        _commandFeedbackCells = [];
        if (!dirtyBounds.IsEmpty && IsHandleCreated) Invalidate(dirtyBounds);
    }

    private void DrawCommandFeedback(Graphics graphics, TimelineLayout layout)
    {
        if (_commandFeedback is not { } command || _commandFeedbackCells.Length == 0) return;
        var style = ResolveCommandFeedbackStyle(command);
        var elapsed = Environment.TickCount64 - _commandFeedbackStartedMilliseconds;
        var progress = Math.Clamp(elapsed / (float)style.DurationMilliseconds, 0, 1);
        var eased = 1f - MathF.Pow(1f - progress, 3f);
        var fade = MathF.Pow(1f - progress, 1.35f);
        var pulse = MathF.Sin(progress * MathF.PI);
        var state = graphics.Save();
        graphics.SetClip(layout.GridBounds, CombineMode.Intersect);

        foreach (var cell in _commandFeedbackCells)
        {
            var bounds = CommandFeedbackCellBounds(layout, cell);
            if (bounds.IsEmpty || !graphics.IsVisible(bounds)) continue;
            DrawCommandFeedbackCell(graphics, bounds, style, eased, fade, pulse);
        }

        graphics.Restore(state);
    }

    private static void DrawCommandFeedbackCell(
        Graphics graphics,
        RectangleF bounds,
        TimelineFeedbackStyle style,
        float eased,
        float fade,
        float pulse)
    {
        var centerX = bounds.Left + bounds.Width * 0.5f;
        var centerY = bounds.Top + bounds.Height * 0.5f;
        switch (style.Motion)
        {
            case TimelineFeedbackMotion.Outline:
            {
                var inset = 1f + eased * 2f;
                using var pen = new Pen(WithOpacity(style.Color, fade), 1.4f) { DashStyle = DashStyle.Dash };
                graphics.DrawRectangle(pen, RectangleF.Inflate(bounds, -inset, -inset));
                break;
            }
            case TimelineFeedbackMotion.Sweep:
            {
                var width = Math.Max(1f, bounds.Width * eased);
                var sweep = new RectangleF(bounds.Left, bounds.Top + 1, width, Math.Max(1, bounds.Height - 2));
                using var fill = new SolidBrush(WithOpacity(style.Color, fade * 0.42f));
                using var edge = new Pen(WithOpacity(style.Color, fade), 1.4f);
                graphics.FillRectangle(fill, sweep);
                graphics.DrawLine(edge, sweep.Right, sweep.Top, sweep.Right, sweep.Bottom);
                break;
            }
            case TimelineFeedbackMotion.Reverse:
            {
                var halfWidth = Math.Max(2f, bounds.Width * (0.16f + eased * 0.34f));
                using var arrow = new Pen(WithOpacity(style.Color, fade), 1.45f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.ArrowAnchor
                };
                graphics.DrawLine(arrow, centerX - halfWidth, centerY - 2f, centerX + halfWidth, centerY - 2f);
                graphics.DrawLine(arrow, centerX + halfWidth, centerY + 2f, centerX - halfWidth, centerY + 2f);
                break;
            }
            case TimelineFeedbackMotion.Expand:
            {
                var width = Math.Max(1f, bounds.Width * (0.12f + eased * 0.88f));
                var expanded = new RectangleF(centerX - width * 0.5f, bounds.Top + 2, width, Math.Max(1, bounds.Height - 4));
                using var fill = new SolidBrush(WithOpacity(style.Color, fade * 0.36f));
                using var edge = new Pen(WithOpacity(style.Color, fade), 1.2f);
                graphics.FillRectangle(fill, expanded);
                graphics.DrawRectangle(edge, expanded);
                break;
            }
            case TimelineFeedbackMotion.Contract:
            {
                var width = Math.Max(1f, bounds.Width * (1f - eased * 0.88f));
                var contracted = new RectangleF(centerX - width * 0.5f, bounds.Top + 2, width, Math.Max(1, bounds.Height - 4));
                using var fill = new SolidBrush(WithOpacity(style.Color, fade * 0.44f));
                using var edge = new Pen(WithOpacity(style.Color, fade), 1.2f);
                graphics.FillRectangle(fill, contracted);
                graphics.DrawRectangle(edge, contracted);
                break;
            }
            case TimelineFeedbackMotion.Pulse:
            {
                var radius = 3.25f + pulse * Math.Min(6f, bounds.Height * 0.32f);
                var circle = new RectangleF(centerX - radius, centerY - radius, radius * 2, radius * 2);
                using var fill = new SolidBrush(WithOpacity(style.Color, fade * 0.32f));
                using var ring = new Pen(WithOpacity(style.Color, fade), 1.6f);
                graphics.FillEllipse(fill, circle);
                graphics.DrawEllipse(ring, circle);
                break;
            }
            case TimelineFeedbackMotion.Ring:
            {
                var radius = 3.25f + eased * Math.Min(8f, bounds.Height * 0.42f);
                using var ring = new Pen(WithOpacity(style.Color, fade), 1.6f);
                graphics.DrawEllipse(ring, centerX - radius, centerY - radius, radius * 2, radius * 2);
                break;
            }
            case TimelineFeedbackMotion.Fade:
            {
                var radius = 3.6f * (1f - eased * 0.32f);
                using var ghost = new Pen(WithOpacity(style.Color, fade), 1.3f);
                graphics.DrawEllipse(ghost, centerX - radius, centerY - radius, radius * 2, radius * 2);
                graphics.DrawLine(ghost, centerX - radius, centerY - radius, centerX + radius, centerY + radius);
                break;
            }
            case TimelineFeedbackMotion.Flow:
            {
                var startX = bounds.Left + 2;
                var endX = bounds.Left + Math.Max(2, (bounds.Width - 4) * eased + 2);
                using var line = new Pen(WithOpacity(style.Color, fade), 1.7f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.ArrowAnchor
                };
                graphics.DrawLine(line, startX, centerY, endX, centerY);
                break;
            }
            case TimelineFeedbackMotion.Morph:
            {
                var radius = 2.8f + pulse * Math.Min(5f, bounds.Height * 0.3f);
                var points = new[]
                {
                    new PointF(centerX, centerY - radius),
                    new PointF(centerX + radius, centerY),
                    new PointF(centerX, centerY + radius),
                    new PointF(centerX - radius, centerY)
                };
                using var fill = new SolidBrush(WithOpacity(style.Color, fade * 0.36f));
                using var edge = new Pen(WithOpacity(style.Color, fade), 1.4f);
                graphics.FillPolygon(fill, points);
                graphics.DrawPolygon(edge, points);
                break;
            }
            case TimelineFeedbackMotion.Dissolve:
            {
                var halfWidth = Math.Max(1f, bounds.Width * 0.5f * (1f - eased));
                using var line = new Pen(WithOpacity(style.Color, fade), 1.5f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                graphics.DrawLine(line, centerX - halfWidth, centerY, centerX + halfWidth, centerY);
                var offset = eased * Math.Min(5f, bounds.Height * 0.3f);
                graphics.DrawLine(line, centerX - 2, centerY - offset, centerX - 2, centerY - offset - 1);
                graphics.DrawLine(line, centerX + 2, centerY + offset, centerX + 2, centerY + offset + 1);
                break;
            }
        }
    }

    private RectangleF CommandFeedbackCellBounds(TimelineLayout layout, TimelineFrameCell cell)
    {
        var trackIndex = TrackIndexForId(cell.TrackId);
        var visiblePosition = VisibleTrackPosition(trackIndex);
        var visibleRow = visiblePosition - _firstVisibleTrack;
        var column = cell.Frame - _firstVisibleFrame;
        if (trackIndex < 0
            || visibleRow < 0
            || visibleRow >= VisibleTrackCapacity(layout)
            || column < 0
            || column >= VisibleFrameDrawCount(layout))
        {
            return RectangleF.Empty;
        }

        return new RectangleF(
            layout.TrackLeft + column * _frameCellWidth,
            layout.RowTop + visibleRow * _rowHeight,
            _frameCellWidth,
            _rowHeight);
    }

    private Rectangle CommandFeedbackBounds()
    {
        if (_commandFeedbackCells.Length == 0 || ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return Rectangle.Empty;
        }

        var layout = CreateLayout();
        var result = Rectangle.Empty;
        foreach (var cell in _commandFeedbackCells)
        {
            var cellBounds = Rectangle.Ceiling(CommandFeedbackCellBounds(layout, cell));
            if (cellBounds.IsEmpty) continue;
            result = result.IsEmpty ? cellBounds : Rectangle.Union(result, cellBounds);
        }

        if (result.IsEmpty) return result;
        result.Inflate(10, 10);
        return Rectangle.Intersect(result, layout.GridBounds);
    }

    private void InvalidateCommandFeedbackBounds()
    {
        var bounds = CommandFeedbackBounds();
        if (!bounds.IsEmpty) Invalidate(bounds);
    }

    private static Color WithOpacity(Color color, float opacity)
    {
        return Color.FromArgb((int)MathF.Round(255 * Math.Clamp(opacity, 0, 1)), color.R, color.G, color.B);
    }

    private static Color ThemeNeutral(Color darkColor, Color lightColor)
    {
        return Theme.IsLight ? lightColor : darkColor;
    }

    internal static TimelineLayerFeedbackStyle ResolveLayerFeedbackStyle(TimelineLayerFeedbackKind kind)
    {
        return kind switch
        {
            TimelineLayerFeedbackKind.Add => new TimelineLayerFeedbackStyle(Theme.AccentLabel, 360),
            TimelineLayerFeedbackKind.Remove => new TimelineLayerFeedbackStyle(Color.FromArgb(232, 104, 104), 320),
            _ => new TimelineLayerFeedbackStyle(Theme.Accent, 320)
        };
    }

    private TimelineLayerVisualSnapshot[] CaptureLayerVisualSnapshots()
    {
        if (_timeline is null) return [];
        var result = new List<TimelineLayerVisualSnapshot>();
        for (var trackIndex = 0; trackIndex < TrackCount; trackIndex++)
        {
            if (!IsTrackLayer(trackIndex)) continue;
            var visiblePosition = VisibleTrackPosition(trackIndex);
            if (visiblePosition < 0) continue;
            result.Add(new TimelineLayerVisualSnapshot(
                _timeline.Tracks[trackIndex].Id,
                visiblePosition,
                GetTrackName(trackIndex),
                GetLayerItemColor(trackIndex)));
        }

        return result.ToArray();
    }

    private void DetectLayerCollectionFeedback()
    {
        var current = CaptureLayerVisualSnapshots();
        if (_knownLayerVisuals.Length == 0)
        {
            _knownLayerVisuals = current;
            return;
        }

        var previousIds = _knownLayerVisuals
            .Select(item => item.TrackId)
            .ToHashSet(StringComparer.Ordinal);
        var currentIds = current
            .Select(item => item.TrackId)
            .ToHashSet(StringComparer.Ordinal);
        var targets = current
            .Where(item => !previousIds.Contains(item.TrackId))
            .Select(item => new TimelineLayerFeedbackTarget(TimelineLayerFeedbackKind.Add, item))
            .Concat(_knownLayerVisuals
                .Where(item => !currentIds.Contains(item.TrackId))
                .Select(item => new TimelineLayerFeedbackTarget(TimelineLayerFeedbackKind.Remove, item)))
            .ToArray();
        _knownLayerVisuals = current;
        if (targets.Length > 0) StartLayerFeedback(targets);
    }

    private void StartLayerFeedback(TimelineLayerFeedbackTarget[] targets)
    {
        if (targets.Length == 0) return;
        CancelLayerFeedback();
        _layerFeedbackTargets = targets;
        _layerFeedbackStartedMilliseconds = Environment.TickCount64;
        _layerFeedbackTimer.Start();
        InvalidateLayerFeedbackBounds();
    }

    private void TickLayerFeedback()
    {
        if (_layerFeedbackTargets.Length == 0)
        {
            _layerFeedbackTimer.Stop();
            return;
        }

        var duration = _layerFeedbackTargets.Max(target => ResolveLayerFeedbackStyle(target.Kind).DurationMilliseconds);
        if (Environment.TickCount64 - _layerFeedbackStartedMilliseconds >= duration)
        {
            CancelLayerFeedback();
            return;
        }

        InvalidateLayerFeedbackBounds();
    }

    private void CancelLayerFeedback()
    {
        var dirtyBounds = LayerFeedbackBounds();
        _layerFeedbackTimer.Stop();
        _layerFeedbackTargets = [];
        if (!dirtyBounds.IsEmpty && IsHandleCreated) Invalidate(dirtyBounds);
    }

    private void DrawLayerFeedback(Graphics graphics, TimelineLayout layout)
    {
        if (_layerFeedbackTargets.Length == 0) return;
        var elapsed = Environment.TickCount64 - _layerFeedbackStartedMilliseconds;
        var state = graphics.Save();
        graphics.SetClip(Rectangle.FromLTRB(0, layout.RowTop, layout.TrackRight, layout.RowBottom), CombineMode.Intersect);
        foreach (var target in _layerFeedbackTargets)
        {
            var bounds = LayerFeedbackTargetBounds(layout, target);
            if (bounds.IsEmpty || !graphics.IsVisible(bounds)) continue;
            var style = ResolveLayerFeedbackStyle(target.Kind);
            var progress = Math.Clamp(elapsed / (float)style.DurationMilliseconds, 0, 1);
            var eased = progress * progress * (3f - 2f * progress);
            var fade = MathF.Pow(1f - progress, 1.25f);
            if (target.Kind == TimelineLayerFeedbackKind.Add)
            {
                DrawLayerAddedFeedback(graphics, bounds, style, eased, fade);
            }
            else
            {
                DrawLayerRemovedFeedback(graphics, bounds, layout.TrackLeft, target.Snapshot, style, eased, fade);
            }
        }
        graphics.Restore(state);
    }

    private void DrawLayerAddedFeedback(
        Graphics graphics,
        RectangleF bounds,
        TimelineLayerFeedbackStyle style,
        float eased,
        float fade)
    {
        var revealHeight = Math.Max(1f, bounds.Height * eased);
        var hiddenHeight = Math.Max(0, (bounds.Height - revealHeight) * 0.5f);
        using var cover = new SolidBrush(ThemeNeutral(Color.FromArgb(29, 32, 35), Theme.Panel));
        if (hiddenHeight > 0.1f)
        {
            graphics.FillRectangle(cover, bounds.Left, bounds.Top, bounds.Width, hiddenHeight);
            graphics.FillRectangle(cover, bounds.Left, bounds.Bottom - hiddenHeight, bounds.Width, hiddenHeight);
        }

        var reveal = new RectangleF(bounds.Left, bounds.Top + hiddenHeight, bounds.Width, revealHeight);
        using var highlight = new SolidBrush(WithOpacity(style.Color, fade * 0.07f));
        using var edge = new Pen(WithOpacity(style.Color, fade * 0.32f), 1f);
        using var accent = new SolidBrush(WithOpacity(style.Color, fade));
        graphics.FillRectangle(highlight, reveal);
        graphics.DrawLine(edge, reveal.Left, reveal.Top, reveal.Right, reveal.Top);
        graphics.DrawLine(edge, reveal.Left, reveal.Bottom, reveal.Right, reveal.Bottom);
        graphics.FillRectangle(accent, bounds.Left, reveal.Top, 3, reveal.Height);
    }

    private void DrawLayerRemovedFeedback(
        Graphics graphics,
        RectangleF bounds,
        int trackLeft,
        TimelineLayerVisualSnapshot snapshot,
        TimelineLayerFeedbackStyle style,
        float eased,
        float fade)
    {
        var ghostHeight = Math.Max(2f, bounds.Height * (1f - eased * 0.88f));
        var ghost = new RectangleF(bounds.Left, bounds.Top + (bounds.Height - ghostHeight) * 0.5f, bounds.Width, ghostHeight);
        var feedbackBackground = ThemeNeutral(Color.FromArgb(38, 42, 46), Theme.PanelStrong);
        using var background = new SolidBrush(WithOpacity(feedbackBackground, fade * 0.92f));
        using var edge = new Pen(WithOpacity(style.Color, fade), 1.4f);
        using var layerColor = new SolidBrush(WithOpacity(snapshot.Color, fade));
        graphics.FillRectangle(background, ghost);
        graphics.DrawLine(edge, ghost.Left, ghost.Top, ghost.Right, ghost.Top);
        graphics.DrawLine(edge, ghost.Left, ghost.Bottom, ghost.Right, ghost.Bottom);
        graphics.FillRectangle(layerColor, ScaleTimelineMetric(7), ghost.Top + 2, 4, Math.Max(1, ghost.Height - 4));
        if (ghost.Height >= 9)
        {
            var readableText = Theme.ReadableText(feedbackBackground, Theme.Text);
            var textColor = Theme.Mix(feedbackBackground, readableText, fade);
            TextRenderer.DrawText(
                graphics,
                snapshot.Name,
                Font,
                Rectangle.Round(new RectangleF(
                    ScaleTimelineMetric(22),
                    ghost.Top,
                    Math.Max(16, LayerControlsLeft(trackLeft) - ScaleTimelineMetric(26)),
                    ghost.Height)),
                textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }
    }

    private RectangleF LayerFeedbackTargetBounds(TimelineLayout layout, TimelineLayerFeedbackTarget target)
    {
        var visiblePosition = target.Kind == TimelineLayerFeedbackKind.Add
            ? VisibleTrackPosition(TrackIndexForId(target.Snapshot.TrackId))
            : target.Snapshot.VisiblePosition;
        var visibleRow = visiblePosition - _firstVisibleTrack;
        if (visibleRow < 0 || visibleRow >= VisibleTrackCapacity(layout)) return RectangleF.Empty;
        return new RectangleF(0, layout.RowTop + visibleRow * _rowHeight, layout.TrackRight, _rowHeight);
    }

    private Rectangle LayerFeedbackBounds()
    {
        if (_layerFeedbackTargets.Length == 0 || ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return Rectangle.Empty;
        }

        var layout = CreateLayout();
        var result = Rectangle.Empty;
        foreach (var target in _layerFeedbackTargets)
        {
            var bounds = Rectangle.Ceiling(LayerFeedbackTargetBounds(layout, target));
            if (bounds.IsEmpty) continue;
            result = result.IsEmpty ? bounds : Rectangle.Union(result, bounds);
        }
        return result.IsEmpty
            ? result
            : Rectangle.Intersect(result, Rectangle.FromLTRB(0, layout.RowTop, layout.TrackRight, layout.RowBottom));
    }

    private void InvalidateLayerFeedbackBounds()
    {
        var bounds = LayerFeedbackBounds();
        if (!bounds.IsEmpty) Invalidate(bounds);
    }

    private void DrawPlayhead(Graphics graphics, TimelineLayout layout)
    {
        if (CurrentFrame < _firstVisibleFrame) return;
        var column = CurrentFrame - _firstVisibleFrame;
        if (column >= VisibleFrameDrawCount(layout)) return;

        var centerX = layout.TrackLeft + column * _frameCellWidth + _frameCellWidth / 2f;
        if (centerX < layout.TrackLeft || centerX >= layout.TrackRight) return;

        var pulse = EditingHighlightPulse;
        var playhead = PlayheadColor;
        var accent = PlayheadAccentColor;
        using var glowPen = new Pen(Color.FromArgb((int)Math.Round(30 + pulse * 48), playhead), 5f + pulse * 3f);
        using var playheadPen = new Pen(playhead, 1.5f + pulse * 0.35f);
        var rulerTop = layout.RulerBounds.Top;
        if (Enabled && !SystemInformation.HighContrast) graphics.DrawLine(glowPen, centerX, rulerTop, centerX, layout.RowBottom);
        graphics.DrawLine(playheadPen, centerX, rulerTop, centerX, layout.RowBottom);

        var tab = new RectangleF(centerX - ScaleTimelineMetric(5), rulerTop, ScaleTimelineMetric(10), ScaleTimelineMetric(8));
        _playheadHandlePoints[0] = new PointF(tab.Left, tab.Top);
        _playheadHandlePoints[1] = new PointF(tab.Right, tab.Top);
        _playheadHandlePoints[2] = new PointF(tab.Right, tab.Bottom - 1f);
        _playheadHandlePoints[3] = new PointF(centerX, tab.Bottom + ScaleTimelineMetric(5));
        _playheadHandlePoints[4] = new PointF(tab.Left, tab.Bottom - 1f);
        var smoothingMode = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var tipBrush = new SolidBrush(accent))
        {
            graphics.FillPolygon(tipBrush, _playheadHandlePoints);
            Theme.FillUiRectangle(graphics, tipBrush, tab);
        }
        graphics.SmoothingMode = smoothingMode;

        DrawPlayheadFrameLabel(graphics, layout, playhead, accent);
    }

    private RectangleF PlayheadFrameLabelBounds(TimelineLayout layout, int frame, Font font)
    {
        if (frame == 0) return RectangleF.Empty;
        if (layout.TrackRight - layout.TrackLeft < ScaleTimelineMetric(64)) return RectangleF.Empty;
        var column = frame - _firstVisibleFrame;
        if (column < 0 || column >= VisibleFrameDrawCount(layout)) return RectangleF.Empty;
        var centerX = layout.TrackLeft + column * _frameCellWidth + _frameCellWidth / 2f;
        if (centerX < layout.TrackLeft || centerX >= layout.TrackRight) return RectangleF.Empty;

        var textSize = TextRenderer.MeasureText(
            frame.ToString(CultureInfo.CurrentCulture),
            font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        var height = ScaleTimelineMetric(15);
        var bullet = ScaleTimelineMetric(4);
        var gap = ScaleTimelineMetric(4);
        var padding = ScaleTimelineMetric(4);
        var width = padding + bullet + gap + textSize.Width + padding;
        var top = layout.RulerBounds.Top;

        // Prefer the slot after the handle; flip to the left of the line when the label would leave the
        // track area, and skip it entirely rather than clip half a number against the gutter.
        var left = centerX + ScaleTimelineMetric(8);
        if (left + width > layout.TrackRight - ScaleTimelineMetric(2)) left = centerX - ScaleTimelineMetric(8) - width;
        if (left < layout.TrackLeft || left + width > layout.TrackRight) return RectangleF.Empty;

        return new RectangleF(left, top, width, height);
    }

    private void DrawPlayheadFrameLabel(Graphics graphics, TimelineLayout layout, Color playhead, Color accent)
    {
        using var font = Theme.UiFont(7.5f, FontStyle.Bold);
        var bounds = PlayheadFrameLabelBounds(layout, CurrentFrame, font);
        if (bounds.IsEmpty || !graphics.IsVisible(bounds)) return;
        var label = CurrentFrame.ToString(CultureInfo.CurrentCulture);
        var bullet = ScaleTimelineMetric(4);
        var gap = ScaleTimelineMetric(4);
        var padding = ScaleTimelineMetric(4);

        // A solid accent chip: the marker color itself carries the badge, so the counter stays the
        // strongest reading of the playhead frame while the number resolves to readable ink. Text and ink
        // are contrasted against the same color the chip is painted with.
        using var chip = new SolidBrush(playhead);
        Theme.FillUiRectangle(graphics, chip, bounds);
        using var border = new Pen(Color.FromArgb(150, accent), 1f);
        Theme.DrawUiRectangle(graphics, border, bounds);

        var dot = new RectangleF(bounds.Left + padding, bounds.Top + bounds.Height / 2f - bullet / 2f, bullet, bullet);
        var smoothingMode = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.FillUiRectangle(graphics, chip, dot);
        graphics.SmoothingMode = smoothingMode;
        using (var dotInk = new SolidBrush(Theme.ReadableText(playhead, accent)))
        {
            var dotInset = ScaleTimelineMetric(1);
            graphics.FillRectangle(dotInk, dot.Left + dotInset, dot.Top + dotInset, dot.Width - dotInset * 2, dot.Height - dotInset * 2);
        }

        var textBounds = Rectangle.Round(RectangleF.FromLTRB(
            dot.Right + gap,
            bounds.Top,
            bounds.Right - padding,
            bounds.Bottom));
        TextRenderer.DrawText(
            graphics,
            label,
            font,
            textBounds,
            Theme.ReadableText(playhead, accent),
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
    }

    private void DrawHorizontalScroll(Graphics graphics, TimelineLayout layout)
    {
        var graphicsState = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.None;
        var scroll = GetHorizontalScrollGeometry(layout);
        using var backgroundBrush = new SolidBrush(ThemeNeutral(Color.FromArgb(20, 23, 25), Theme.Top));
        using var buttonBrush = new SolidBrush(ThemeNeutral(Color.FromArgb(35, 40, 43), Theme.PanelStrong));
        using var thumbBrush = new SolidBrush(ThemeNeutral(Color.FromArgb(75, 85, 90), Theme.BorderHover));
        using var borderPen = new Pen(ThemeNeutral(Color.FromArgb(55, 63, 68), Theme.Border));
        using var arrowBrush = new SolidBrush(ThemeNeutral(Color.FromArgb(190, 202, 202), Theme.Muted));

        graphics.FillRectangle(backgroundBrush, scroll.Bounds);
        graphics.FillRectangle(buttonBrush, scroll.DecreaseButton);
        graphics.FillRectangle(buttonBrush, scroll.IncreaseButton);
        graphics.DrawRectangle(borderPen, scroll.Bounds.X, scroll.Bounds.Y, Math.Max(0, scroll.Bounds.Width - 1), Math.Max(0, scroll.Bounds.Height - 1));
        if (scroll.Thumb.Width > 0) graphics.FillRectangle(thumbBrush, scroll.Thumb);

        DrawHorizontalArrow(graphics, scroll.DecreaseButton, pointsLeft: true, arrowBrush);
        DrawHorizontalArrow(graphics, scroll.IncreaseButton, pointsLeft: false, arrowBrush);
        graphics.Restore(graphicsState);
    }

    private static void FillAlignedRectangle(Graphics graphics, Brush brush, Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var smoothingMode = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.None;
        graphics.FillRectangle(brush, bounds);
        graphics.SmoothingMode = smoothingMode;
    }

    private static void DrawHorizontalArrow(Graphics graphics, Rectangle bounds, bool pointsLeft, Brush brush)
    {
        var centerX = bounds.Left + bounds.Width / 2f;
        var centerY = bounds.Top + bounds.Height / 2f;
        var direction = pointsLeft ? 1 : -1;
        var points = new[]
        {
            new PointF(centerX + direction * 3, centerY - 4),
            new PointF(centerX + direction * 3, centerY + 4),
            new PointF(centerX - direction * 2, centerY)
        };
        graphics.FillPolygon(brush, points);
    }
}
