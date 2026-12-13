namespace VectorAnimationEngine;

internal readonly record struct ResponsiveWindowMetrics(
    Size InitialSize,
    Size MinimumSize,
    int InspectorWidth,
    int VaultWidth,
    int TimelineHeight);

internal sealed partial class MainForm
{
    private const int ResponsiveReferenceDpi = 96;
    private const int ResponsiveMinimumLogicalWidth = 760;
    private const int ResponsiveMinimumLogicalHeight = 520;
    private const int ResponsiveInitialLogicalWidth = 1480;
    private const int ResponsiveInitialLogicalHeight = 920;

    private bool _applyingResponsiveWorkbenchLayout;
    private bool _resolutionRefreshQueued;
    private bool _resizingWorkbenchWindow;
    private int _responsiveLayoutDpi = ResponsiveReferenceDpi;
    private string _responsiveScreenDeviceName = "";
    private Rectangle _responsiveScreenWorkingArea;

    internal static ResponsiveWindowMetrics CalculateResponsiveWindowMetrics(
        Rectangle workingArea,
        int dpi,
        Size clientSize,
        int preferredTimelineHeight)
    {
        dpi = Math.Max(ResponsiveReferenceDpi, dpi);
        var scale = dpi / (double)ResponsiveReferenceDpi;
        var logicalClientWidth = Math.Max(1, (int)Math.Floor(clientSize.Width / scale));

        // A minimum derived from the whole monitor prevents a half-screen window on larger
        // desktops. Keep the workbench's logical lower bound independent of monitor size.
        var minimumSize = new Size(
            Math.Max(1, Math.Min(workingArea.Width, ScaleResponsive(ResponsiveMinimumLogicalWidth, scale))),
            Math.Max(1, Math.Min(workingArea.Height, ScaleResponsive(ResponsiveMinimumLogicalHeight, scale))));

        var outerMargin = ScaleResponsive(24, scale);
        var availableWidth = Math.Max(1, workingArea.Width - outerMargin * 2);
        var availableHeight = Math.Max(1, workingArea.Height - outerMargin * 2);
        var initialSize = new Size(
            Math.Clamp(
                ScaleResponsive(ResponsiveInitialLogicalWidth, scale),
                minimumSize.Width,
                Math.Max(minimumSize.Width, availableWidth)),
            Math.Clamp(
                ScaleResponsive(ResponsiveInitialLogicalHeight, scale),
                minimumSize.Height,
                Math.Max(minimumSize.Height, availableHeight)));

        var inspectorLogicalWidth = Math.Clamp(
            (int)Math.Round(logicalClientWidth * 0.25) + InspectorRailWidth,
            272,
            InspectorPanelExpandedWidth);
        var vaultLogicalWidth = Math.Clamp(
            (int)Math.Round(logicalClientWidth * 0.21),
            232,
            VaultDrawerExpandedWidth);
        var minimumTimelineHeight = TimelineStrip.MinimumExpandedHeightFor(dpi);
        var responsiveTimelineCap = Math.Max(
            minimumTimelineHeight,
            (int)Math.Round(clientSize.Height * 0.28));
        var stagePreservingTimelineCap = Math.Max(
            minimumTimelineHeight,
            clientSize.Height - ScaleResponsive(320, scale));
        var timelineHeight = Math.Clamp(
            Math.Min(preferredTimelineHeight, Math.Min(responsiveTimelineCap, stagePreservingTimelineCap)),
            minimumTimelineHeight,
            Math.Max(minimumTimelineHeight, clientSize.Height));

        return new ResponsiveWindowMetrics(
            initialSize,
            minimumSize,
            ScaleResponsive(inspectorLogicalWidth, scale),
            ScaleResponsive(vaultLogicalWidth, scale),
            timelineHeight);
    }

    private static int ScaleResponsive(int logicalPixels, double scale)
        => Math.Max(1, (int)Math.Round(logicalPixels * scale));

    private void InitializeResolutionAwareWindow()
    {
        if (!IsHandleCreated) return;

        SynchronizeResponsiveDpiMetrics(DeviceDpi);
        var screen = Screen.FromHandle(Handle);
        RememberResponsiveScreen(screen);
        var metrics = CalculateResponsiveWindowMetrics(
            screen.WorkingArea,
            DeviceDpi,
            ClientSize,
            Math.Max(_timelinePanelMinimumSize.Height, _timelinePanelPreferredHeight));
        MinimumSize = metrics.MinimumSize;

        if (!_restoredSession && WindowState == FormWindowState.Normal)
        {
            StartPosition = FormStartPosition.Manual;
            var x = screen.WorkingArea.Left + Math.Max(0, (screen.WorkingArea.Width - metrics.InitialSize.Width) / 2);
            var y = screen.WorkingArea.Top + Math.Max(0, (screen.WorkingArea.Height - metrics.InitialSize.Height) / 2);
            Bounds = new Rectangle(new Point(x, y), metrics.InitialSize);
            metrics = CalculateResponsiveWindowMetrics(
                screen.WorkingArea,
                DeviceDpi,
                ClientSize,
                Math.Max(_timelinePanelMinimumSize.Height, _timelinePanelPreferredHeight));
        }

        ApplyResponsiveWorkbenchLayout(metrics);
        AppLog.Info(
            $"Resolution-aware UI initialized for {screen.DeviceName}: work={screen.WorkingArea}, " +
            $"dpi={DeviceDpi}, window={Bounds}, minimum={MinimumSize}, inspector={metrics.InspectorWidth}, " +
            $"vault={metrics.VaultWidth}, timeline={metrics.TimelineHeight}.");
    }

    private void ApplyResponsiveWorkbenchLayout()
    {
        if (_applyingResponsiveWorkbenchLayout || !IsHandleCreated || _topBar is null) return;
        _applyingResponsiveWorkbenchLayout = true;
        var screen = Screen.FromHandle(Handle);
        try
        {
            var metrics = CalculateResponsiveWindowMetrics(
                screen.WorkingArea,
                DeviceDpi,
                ClientSize,
                Math.Max(_timelinePanelMinimumSize.Height, _timelinePanelPreferredHeight));
            if (MinimumSize != metrics.MinimumSize) MinimumSize = metrics.MinimumSize;
            if (!_workspacePanelAnimationTimer.Enabled && !_vaultDrawerTimer.Enabled
                && _inspectorPanelExpandedWidth == metrics.InspectorWidth
                && _vaultDrawerExpandedWidth == metrics.VaultWidth
                && _timelinePanelExpandedHeight == metrics.TimelineHeight)
            {
                RefreshWorkspaceNavigationLayout();
                return;
            }
            ApplyResponsiveWorkbenchLayoutCore(metrics);
        }
        finally
        {
            _applyingResponsiveWorkbenchLayout = false;
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        _timeline?.EndHeightResize(canceled: true);
        base.OnDpiChanged(e);
        SynchronizeResponsiveDpiMetrics(e.DeviceDpiNew);
        QueueResolutionAwareLayoutRefresh();
    }

    protected override void OnResize(EventArgs e)
    {
        if (!IsHandleCreated || _inspectorHost?.Parent is not { } body)
        {
            base.OnResize(e);
            return;
        }

        // Dock once with the final chrome and panel sizes. The stage can paint
        // synchronously when its size changes during a taskbar restore.
        _timeline?.EndHeightResize(canceled: true);
        var minimized = WindowState == FormWindowState.Minimized;
        SuspendLayout();
        body.SuspendLayout();
        try
        {
            if (!minimized)
            {
                UpdateWindowChromeState();
                ApplyResponsiveWorkbenchLayout();
            }
            base.OnResize(e);
        }
        finally
        {
            ResumeLayout(performLayout: !minimized);
            body.ResumeLayout(performLayout: !minimized);
        }
    }

    protected override void OnResizeBegin(EventArgs e)
    {
        _resizingWorkbenchWindow = true;
        base.OnResizeBegin(e);
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        _resizingWorkbenchWindow = false;
        base.OnResizeEnd(e);
        RefreshShotPreview();
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (IsDisposed || !IsHandleCreated || !Visible) return;
        var screen = Screen.FromHandle(Handle);
        if (!string.Equals(_responsiveScreenDeviceName, screen.DeviceName, StringComparison.OrdinalIgnoreCase)
            || _responsiveScreenWorkingArea != screen.WorkingArea)
        {
            QueueResolutionAwareLayoutRefresh();
        }
    }

    private void SynchronizeResponsiveDpiMetrics(int dpi)
    {
        dpi = Math.Max(ResponsiveReferenceDpi, dpi);
        if (_responsiveLayoutDpi == dpi && _timelinePanelMinimumSize.Height > 0) return;
        var previousDpi = Math.Max(ResponsiveReferenceDpi, _responsiveLayoutDpi);
        _timelinePanelPreferredHeight = Math.Max(
            TimelineStrip.MinimumExpandedHeightFor(dpi),
            (int)Math.Round(_timelinePanelPreferredHeight * dpi / (double)previousDpi));
        _responsiveLayoutDpi = dpi;
        var scale = dpi / (double)ResponsiveReferenceDpi;
        _timelinePanelMinimumSize = new Size(
            ScaleResponsive(360, scale),
            TimelineStrip.MinimumExpandedHeightFor(dpi));
        _timeline.SetDockMinimumSize(_timelinePanelMinimumSize);
    }

    private void ApplyResponsiveWorkbenchLayout(ResponsiveWindowMetrics metrics)
    {
        if (_applyingResponsiveWorkbenchLayout || _topBar is null) return;
        _applyingResponsiveWorkbenchLayout = true;
        try
        {
            ApplyResponsiveWorkbenchLayoutCore(metrics);
        }
        finally
        {
            _applyingResponsiveWorkbenchLayout = false;
        }
    }

    private void ApplyResponsiveWorkbenchLayoutCore(ResponsiveWindowMetrics metrics)
    {
        if (_topBar is null) return;
        SuspendLayout();
        _inspectorHost.Parent?.SuspendLayout();
        try
        {
            _workspacePanelAnimationTimer.Stop();
            _vaultDrawerTimer.Stop();
            _inspectorPanelExpandedWidth = metrics.InspectorWidth;
            _vaultDrawerExpandedWidth = metrics.VaultWidth;
            _timelinePanelExpandedHeight = metrics.TimelineHeight;
            _inspectorPanelAnimationToWidth = _inspectorPanelOpen ? metrics.InspectorWidth : 0;
            _timelinePanelAnimationToHeight = _timelinePanelOpen ? metrics.TimelineHeight : 0;

            _inspectorHost.Width = _inspectorPanelOpen ? metrics.InspectorWidth : 0;
            _inspectorHost.Visible = _inspectorPanelOpen;
            UpdateWorkspaceHeaderHeight();
            if (_timelinePanelOpen)
            {
                _timeline.SetDockMinimumSize(_timelinePanelMinimumSize);
                SetTimelinePanelHeight(metrics.TimelineHeight);
                _timeline.Visible = true;
            }
            else
            {
                _timeline.SetDockMinimumSize(new Size(_timelinePanelMinimumSize.Width, 0));
                SetTimelinePanelHeight(0);
                _timeline.Visible = false;
            }

            if (_vaultDrawer is { } vaultDrawer)
            {
                vaultDrawer.Width = metrics.VaultWidth;
                _vaultDrawerVisibleWidth = _vaultDrawerOpen ? metrics.VaultWidth : 0;
                ApplyVaultDrawerClip();
                PositionVaultToolStrip();
            }

            RefreshShotDirectorWidth();

            LayoutTopBar();
        }
        finally
        {
            _inspectorHost.Parent?.ResumeLayout(performLayout: true);
            ResumeLayout(performLayout: true);
            LayoutToolPalette();
        }
    }

    private void LayoutTopBar()
    {
        if (_layingOutTopBar || _topBar is null
            || _settingsWindowButton is null
            || _minimizeWindowButton is null
            || _maximizeButton is null
            || _closeWindowButton is null
            || _topPlaybackFpsLabel is null)
        {
            return;
        }

        _layingOutTopBar = true;
        try
        {
            PositionWindowChromeButtons(
                _topBar,
                _settingsWindowButton,
                _minimizeWindowButton,
                _maximizeButton,
                _closeWindowButton);

            var scale = DeviceDpi / 96d;
            var gap = ScaleResponsive(8, scale);
            // Reserve the window controls first; MenuStrip otherwise docks over this entire row.
            var contentRight = _settingsWindowButton.Left - gap;
            // A language change can move items out of overflow and update their preferred widths.
            // Measure once more after layout so the final category is visible when space allows.
            for (var pass = 0; pass < 2; pass++)
            {
                var menuWidth = _menuBar.Padding.Horizontal + _menuBar.Items.Cast<ToolStripItem>()
                    .Where(item => item.Available)
                    .Sum(item => item.GetPreferredSize(Size.Empty).Width + item.Margin.Horizontal);
                var availableWidth = Math.Max(1, contentRight - gap);
                _menuBar.CanOverflow = menuWidth > availableWidth;
                _menuBar.SetBounds(gap, Math.Max(0, (_topBar.Height - _menuBar.Height) / 2),
                    Math.Min(menuWidth, availableWidth), _menuBar.Height);
                _menuBar.PerformLayout();
            }
            var titleLeft = _menuBar.Right + gap;
            if (_applicationMark is { } mark)
            {
                mark.Visible = contentRight - titleLeft >= ScaleResponsive(150, scale);
                if (mark.Visible)
                {
                    mark.Left = titleLeft;
                    mark.Top = Math.Max(0, (_topBar.Height - mark.Height) / 2);
                    titleLeft = mark.Right + gap;
                }
            }

            if (_projectTitleLabel is { } title && _projectTitleEditor is { } editor)
            {
                var titleWidth = Math.Max(0, Math.Min(ScaleResponsive(180, scale), contentRight - titleLeft));
                title.Left = editor.Left = titleLeft;
                title.Width = editor.Width = titleWidth;
                title.Visible = !editor.Visible && titleWidth >= ScaleResponsive(60, scale);
                var titleHeight = Math.Max(
                    ScaleResponsive(24, DeviceDpi / 96d),
                    title.PreferredHeight);
                title.Height = titleHeight;
                title.Top = Math.Max(0, (_topBar.ClientSize.Height - titleHeight) / 2);
                editor.Top = Math.Max(0, (_topBar.ClientSize.Height - editor.PreferredHeight) / 2);
            }

            var fpsFits = (_projectTitleLabel?.Right ?? _menuBar.Right) + gap
                <= _settingsWindowButton.Left - _topPlaybackFps.Width - _topPlaybackFpsLabel.Width - 18;
            _topPlaybackFps.Visible = fpsFits;
            _topPlaybackFpsLabel.Visible = fpsFits;
            if (fpsFits)
            {
                PositionTopPlaybackFpsControls(
                    _topBar,
                    _settingsWindowButton,
                    _topPlaybackFpsLabel,
                    _topPlaybackFps);
            }
            _settingsWindowButton.BringToFront();
            _minimizeWindowButton.BringToFront();
            _maximizeButton.BringToFront();
            _closeWindowButton.BringToFront();
        }
        finally { _layingOutTopBar = false; }
    }

    private void QueueResolutionAwareLayoutRefresh()
    {
        if (_resolutionRefreshQueued || IsDisposed || !IsHandleCreated) return;
        _resolutionRefreshQueued = true;
        try
        {
            BeginInvoke((Action)(() =>
            {
                _resolutionRefreshQueued = false;
                if (IsDisposed || !IsHandleCreated) return;
                if (WindowState == FormWindowState.Minimized)
                {
                    // Re-evaluate the display on restore using the restored window location.
                    _responsiveScreenDeviceName = "";
                    return;
                }
                var screen = Screen.FromHandle(Handle);
                RememberResponsiveScreen(screen);
                SynchronizeResponsiveDpiMetrics(DeviceDpi);
                var metrics = CalculateResponsiveWindowMetrics(
                    screen.WorkingArea,
                    DeviceDpi,
                    ClientSize,
                    Math.Max(_timelinePanelMinimumSize.Height, _timelinePanelPreferredHeight));
                MinimumSize = metrics.MinimumSize;
                if (WindowState == FormWindowState.Normal)
                {
                    Bounds = NormalizeRestartWindowBounds(Bounds, [screen.WorkingArea], MinimumSize);
                }
                ApplyMaximizedBounds();
                // Normalizing a restored or cross-monitor window can change ClientSize.
                // Size the panels from the resulting window rather than the previous bounds.
                metrics = CalculateResponsiveWindowMetrics(
                    screen.WorkingArea,
                    DeviceDpi,
                    ClientSize,
                    Math.Max(_timelinePanelMinimumSize.Height, _timelinePanelPreferredHeight));
                ApplyResponsiveWorkbenchLayout(metrics);
            }));
        }
        catch (InvalidOperationException)
        {
            _resolutionRefreshQueued = false;
        }
    }

    private void RememberResponsiveScreen(Screen screen)
    {
        _responsiveScreenDeviceName = screen.DeviceName;
        _responsiveScreenWorkingArea = screen.WorkingArea;
    }
}
