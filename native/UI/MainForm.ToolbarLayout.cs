namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private bool ToolPaletteOnLeft => _toolPalette.FlowDirection == FlowDirection.TopDown;

    private int VerticalPaletteLeft(Control host) => host.Padding.Left
        + ScaleResponsive(8, _toolPalette.DeviceDpi / 96d)
        + Math.Min(_vaultDrawerVisibleWidth, _vaultDrawer?.Width ?? 0);

    private void LayoutToolPalette()
    {
        var tools = _toolPalette;
        if (tools.Parent is not Control host || !tools.Visible || host.ClientSize.Width <= 0) return;
        var bottom = host.ClientSize.Height - host.Padding.Bottom;
        var vertical = WindowState == FormWindowState.Maximized;
        if (TimelineHeightResizeActive && !vertical)
        {
            // Follow the moving divider without laying out or refreshing every button.
            tools.Top = Math.Max(0, bottom - tools.Height);
            return;
        }

        int Scale(int pixels) => ScaleResponsive(pixels, tools.DeviceDpi / 96d);
        var buttons = tools.Controls.Cast<Control>().Where(control => control.Visible).ToArray();
        if (buttons.Length == 0) return;
        var separators = buttons.Count(EndsToolCategory);
        var available = Math.Max(1, vertical ? bottom - _stage.Top : host.ClientSize.Width - host.Padding.Horizontal);
        var spareHeight = Math.Max(0, available - buttons.Length * Scale(Theme.IconButtonSize));
        var verticalPad = Math.Min(Scale(7), spareHeight / 2);
        var floatInset = vertical ? Math.Min(Scale(10), spareHeight / 2 - verticalPad) : 0;
        available -= floatInset * 2;
        var padding = vertical ? new Padding(Scale(6), verticalPad, Scale(6), verticalPad)
            : new Padding(Scale(8), Scale(4), Scale(8), Scale(4));
        var innerLength = Math.Max(1, available - (vertical ? padding.Vertical : padding.Horizontal));
        var thickness = Scale(Theme.IconButtonSize);
        // Reduce spacing before shrinking buttons along the row or column.
        var extra = Math.Max(0, innerLength - buttons.Length * thickness);
        var categoryGap = separators == 0 ? 0 : Math.Min(Scale(10), extra / separators);
        var gap = Math.Min(Scale(vertical ? 4 : 8), (extra - categoryGap * separators) / Math.Max(1, buttons.Length - 1));
        var spacing = categoryGap * separators + gap * (buttons.Length - 1);
        var buttonLength = Math.Clamp((innerLength - spacing) / buttons.Length, 1, vertical ? thickness : Scale(60));
        var length = buttonLength * buttons.Length + spacing;
        var size = vertical ? new Size(thickness, buttonLength) : new Size(buttonLength, thickness);
        var width = padding.Horizontal + (vertical ? thickness : length);
        var height = padding.Vertical + (vertical ? length : thickness);
        var bounds = vertical
            ? new Rectangle(VerticalPaletteLeft(host), _stage.Top + floatInset, width, height)
            : new Rectangle(host.Padding.Left + (available - width) / 2, Math.Max(0, bottom - height), width, height);
        var previous = tools.Bounds;
        tools.SuspendLayout();
        try
        {
            tools.FlowDirection = vertical ? FlowDirection.TopDown : FlowDirection.LeftToRight;
            tools.Padding = padding;
            foreach (var button in buttons)
            {
                var after = button == buttons[^1] ? 0 : gap;
                if (EndsToolCategory(button)) after += categoryGap;
                button.Margin = vertical ? new Padding(0, 0, 0, after) : new Padding(0, 0, after, 0);
                if (button is SvgIconButton icon && icon.IsHeaderAction != vertical)
                {
                    icon.IsHeaderAction = vertical;
                    icon.Invalidate();
                }
                button.Size = size;
            }
            tools.Bounds = bounds;
            if (vertical && Theme.UsesRoundedCorners)
            {
                if (previous.Size != bounds.Size || tools.Region is null)
                {
                    using var outline = Theme.CreateUiOutline(tools.ClientRectangle, tools.DeviceDpi);
                    tools.Region = new Region(outline);
                }
            }
            else if (tools.Region is not null) tools.Region = null;
        }
        finally { tools.ResumeLayout(true); }

        tools.BringToFront();
        if (previous != bounds)
        {
            LayoutVaultDrawer();
            // Let Windows coalesce the paints while a divider is moving.
            if (!_workspacePanelAnimationTimer.Enabled && !_resizingWorkbenchWindow)
                RepaintToolPaletteLayout(previous);
        }
        LayoutVisibleToolFlyouts();
    }

    private bool EndsToolCategory(Control button) =>
        ReferenceEquals(button, _transformToolGroup?.ParentButton)
        || button.Tag is ToolMode.Text or ToolMode.Eraser;

    private void PaintToolPalette(object? sender, PaintEventArgs e)
    {
        var tools = _toolPalette;
        if (ToolPaletteOnLeft)
        {
            var contrast = SystemInformation.HighContrast;
            var ink = contrast ? SystemColors.ControlText : Theme.Mix(tools.BackColor, Theme.Text, 0.16f);
            using var edge = new Pen(ink);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Theme.DrawUiRectangle(e.Graphics, edge, new Rectangle(0, 0, tools.Width - 1, tools.Height - 1));
            var center = tools.Width / 2;
            var halfWidth = tools.Width / 4;
            using var divider = new Pen(contrast ? SystemColors.ControlText : Theme.Mix(tools.BackColor, Theme.Text, 0.13f));
            foreach (Control button in tools.Controls)
            {
                if (!button.Visible || !EndsToolCategory(button) || button.Margin.Bottom < ScaleResponsive(6, tools.DeviceDpi / 96d)) continue;
                var y = button.Bottom + button.Margin.Bottom / 2;
                e.Graphics.DrawLine(divider, center - halfWidth, y, center + halfWidth, y);
            }
            return;
        }
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, tools.Width - 1, tools.Height - 1);
        var inset = ScaleResponsive(10, tools.DeviceDpi / 96d);
        foreach (Control button in tools.Controls)
        {
            if (!button.Visible || !EndsToolCategory(button) || button.Margin.Right < 4) continue;
            var x = button.Right + button.Margin.Right / 2;
            e.Graphics.DrawLine(pen, x, inset, x, tools.Height - inset);
        }
    }

    private void BindToolGroupFlyoutTrigger(SvgIconButton button, Action showFlyout)
    {
        button.MouseEnter += (_, _) =>
        {
            _toolTip.HideTip();
            showFlyout();
        };
        button.MouseUp += (_, mouse) =>
        {
            if (mouse.Button == MouseButtons.Right) showFlyout();
        };
    }

    private void LayoutToolFlyout(FlowLayoutPanel flyout, Control button)
    {
        if (flyout.Parent is not Control host || _toolPalette.Parent is null) return;
        var count = flyout.Controls.Cast<Control>()
            .Count(control => control.Tag is ToolMode tool && IsToolVisibleForCurrentContext(tool));
        if (count == 0) return;

        int Scale(int pixels) => ScaleResponsive(pixels, flyout.DeviceDpi / 96d);
        var gap = Scale(Theme.GapXs);
        var padding = new Padding(gap);
        var vertical = ToolPaletteOnLeft;
        var stage = host.RectangleToClient(_stage.RectangleToScreen(_stage.ClientRectangle));
        var palette = host.RectangleToClient(_toolPalette.RectangleToScreen(_toolPalette.ClientRectangle));
        var center = host.PointToClient(button.PointToScreen(new Point(button.Width / 2, button.Height / 2)));
        var bottom = vertical ? stage.Bottom : palette.Top - 1;
        var left = vertical ? palette.Right + 1 : stage.Left;
        var availableWidth = stage.Right - left;
        var cellHeight = Scale(Theme.IconButtonSize);
        var columnsThatFit = Math.Max(1, (availableWidth - padding.Horizontal + gap)
            / (Scale(Theme.ToolFlyoutButtonWidth) + gap));
        var minRows = (count + columnsThatFit - 1) / columnsThatFit;
        int RowsIn(int space) => Math.Clamp((space - padding.Vertical + gap) / (cellHeight + gap), 1, count);
        var rows = Math.Min(RowsIn(bottom), Math.Max(minRows, RowsIn(bottom - stage.Top)));
        var columns = (count + rows - 1) / rows;
        var cellWidth = Math.Clamp((availableWidth - padding.Horizontal + gap) / columns - gap,
            1, Scale(Theme.ToolFlyoutButtonWidth));
        var width = padding.Horizontal + columns * (cellWidth + gap) - gap;
        var height = padding.Vertical + rows * (cellHeight + gap) - gap;
        var x = vertical ? left : Math.Clamp(center.X - width / 2, left, Math.Max(left, stage.Right - width));
        var y = vertical ? Math.Clamp(center.Y - height / 2, Math.Max(0, Math.Min(stage.Top, bottom - height)),
            Math.Max(0, bottom - height)) : Math.Max(0, bottom - height);
        flyout.SuspendLayout();
        try
        {
            flyout.AutoSize = false;
            flyout.FlowDirection = FlowDirection.TopDown;
            flyout.WrapContents = true;
            flyout.Padding = padding;
            var index = 0;
            foreach (Control control in flyout.Controls)
            {
                // The parent is still hidden on first open, so use the workspace rules here.
                if (control.Tag is not ToolMode tool || !IsToolVisibleForCurrentContext(tool)) continue;
                control.Size = new Size(cellWidth, cellHeight);
                control.Margin = new Padding(0, 0, index / rows == columns - 1 ? 0 : gap,
                    index % rows == rows - 1 ? 0 : gap);
                index++;
            }
            flyout.SetBounds(x, y, width, height);
        }
        finally { flyout.ResumeLayout(true); }
    }

    private void LayoutVisibleToolFlyouts()
    {
        LayoutVisibleToolFlyout(_selectionToolGroup.Flyout, _selectionToolGroup.ParentButton);
        LayoutVisibleToolFlyout(_lassoToolGroup.Flyout, _lassoToolGroup.ParentButton);
        LayoutVisibleToolFlyout(_transformToolGroup.Flyout, _transformToolGroup.ParentButton);
        LayoutVisibleToolFlyout(_paintToolGroup.Flyout, _paintToolGroup.ParentButton);
        LayoutVisibleToolFlyout(_shapeToolFlyout, _shapeToolButton);
        LayoutVisibleToolFlyout(_lineToolFlyout, _lineToolButton);
        LayoutVisibleToolFlyout(_brushToolFlyout, _brushToolButton);
    }

    private void LayoutVisibleToolFlyout(FlowLayoutPanel? flyout, Control? button)
    {
        if (flyout is not { Visible: true } || button is null) return;
        LayoutToolFlyout(flyout, button);
        flyout.BringToFront();
    }
}
