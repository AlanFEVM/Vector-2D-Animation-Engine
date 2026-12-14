namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private void LayoutToolPalette()
    {
        var tools = _toolPalette;
        if (tools.Parent is not Control host || !tools.Visible || host.ClientSize.Width <= 0) return;
        var bottom = host.ClientSize.Height - host.Padding.Bottom;
        if (TimelineHeightResizeActive)
        {
            // Follow the moving divider without laying out or refreshing every button.
            tools.Top = Math.Max(0, bottom - tools.Height);
            return;
        }

        int Scale(int pixels) => ScaleResponsive(pixels, tools.DeviceDpi / 96d);
        var buttons = tools.Controls.Cast<Control>().Where(control => control.Visible).ToArray();
        if (buttons.Length == 0) return;
        var separators = buttons.Count(EndsToolCategory);
        var available = Math.Max(1, host.ClientSize.Width - host.Padding.Horizontal);
        var padding = new Padding(Scale(8), Scale(4), Scale(8), Scale(4));
        var innerWidth = Math.Max(1, available - padding.Horizontal);
        var height = Scale(Theme.IconButtonSize);
        // Reduce spacing before narrowing hit areas. Even the extension controls stay on one row.
        var extra = Math.Max(0, innerWidth - buttons.Length * height);
        var categoryGap = separators == 0 ? 0 : Math.Min(Scale(10), extra / separators);
        var gap = Math.Min(Scale(8), (extra - categoryGap * separators) / Math.Max(1, buttons.Length - 1));
        var spacing = categoryGap * separators + gap * (buttons.Length - 1);
        var buttonWidth = Math.Clamp((innerWidth - spacing) / buttons.Length, 1, Scale(60));
        var width = padding.Horizontal + buttonWidth * buttons.Length + spacing;
        var bounds = new Rectangle(host.Padding.Left + (available - width) / 2,
            Math.Max(0, bottom - height - padding.Vertical), width, height + padding.Vertical);
        var previous = tools.Bounds;
        tools.SuspendLayout();
        try
        {
            tools.Padding = padding;
            foreach (var button in buttons)
            {
                var after = button == buttons[^1] ? 0 : gap;
                if (EndsToolCategory(button)) after += categoryGap;
                button.Margin = new Padding(0, 0, after, 0);
                button.Size = new Size(buttonWidth, height);
            }
            tools.Bounds = bounds;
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
        if (flyout.Parent is not Control host || _toolPalette.Parent is not Control stagePanel) return;
        var count = flyout.Controls.Cast<Control>()
            .Count(control => control.Tag is ToolMode tool && IsToolVisibleForCurrentContext(tool));
        if (count == 0) return;

        int Scale(int pixels) => ScaleResponsive(pixels, flyout.DeviceDpi / 96d);
        var gap = Scale(Theme.GapXs);
        var padding = new Padding(gap);
        var bottom = host.PointToClient(_toolPalette.PointToScreen(Point.Empty)).Y - 1;
        var left = host.PointToClient(stagePanel.PointToScreen(Point.Empty)).X;
        var center = host.PointToClient(button.PointToScreen(new Point(button.Width / 2, 0))).X;
        var cellHeight = Scale(Theme.IconButtonSize);
        // Keep the view controls clear unless the Stage is too short for readable columns.
        var stageTop = host.PointToClient(_stage.PointToScreen(Point.Empty)).Y;
        var columnsThatFit = Math.Max(1, (stagePanel.ClientSize.Width - padding.Horizontal + gap)
            / (Scale(Theme.ToolFlyoutButtonWidth) + gap));
        var minRows = (count + columnsThatFit - 1) / columnsThatFit;
        int RowsIn(int space) => Math.Clamp((space - padding.Vertical + gap) / (cellHeight + gap), 1, count);
        var rows = Math.Min(RowsIn(bottom), Math.Max(minRows, RowsIn(bottom - stageTop)));
        var columns = (count + rows - 1) / rows;
        var cellWidth = Math.Clamp((stagePanel.ClientSize.Width - padding.Horizontal + gap) / columns - gap,
            1, Scale(Theme.ToolFlyoutButtonWidth));
        var width = padding.Horizontal + columns * (cellWidth + gap) - gap;
        var height = padding.Vertical + rows * (cellHeight + gap) - gap;
        var x = Math.Clamp(center - width / 2, left, left + Math.Max(0, stagePanel.ClientSize.Width - width));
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
            flyout.SetBounds(x, Math.Max(0, bottom - height), width, height);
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
