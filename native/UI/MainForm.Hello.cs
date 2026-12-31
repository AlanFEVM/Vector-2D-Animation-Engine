namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private HelloPage? _helloPage;
    private Control[] _welcomeDisabledControls = [];

    internal void ShowHelloPage()
    {
        var page = new HelloPage(_applicationSettings, CreateApplicationMark(_applicationIcon));
        _helloPage = page;
        page.NewRequested += DismissHelloPage;
        page.OpenRequested += OpenProjectFromDialog;
        page.RecentRequested += path => OpenStartupProject(path);
        page.NotesRequested += ShowReleaseNotes;
        page.CloseRequested += DismissHelloPage;

        // Keep the workspace visible and its window controls usable behind the welcome dialog.
        KeyPreview = false;
        _welcomeDisabledControls = _topBar!.Controls.Cast<Control>()
            .Where(control => control != _minimizeWindowButton && control != _maximizeButton && control != _closeWindowButton)
            .Append(_inspectorHost.Parent!).Append(_statusBar)
            .Where(control => control.Enabled).ToArray();
        foreach (var control in _welcomeDisabledControls) control.Enabled = false;
        Controls.Add(page);
        page.BringToFront();
        ClientSizeChanged += PositionHelloPage;
        DpiChanged += PositionHelloPage;
        Shown += FocusHelloPage;
        PositionHelloPage(this, EventArgs.Empty);
    }

    private void FocusHelloPage(object? sender, EventArgs e)
    {
        PositionHelloPage(sender, e);
        _helloPage?.SelectNewProject();
    }

    private void PositionHelloPage(object? sender, EventArgs e)
    {
        if (_helloPage is not { } page || WindowState == FormWindowState.Minimized) return;
        int Px(int units) => ScaleResponsive(units, DeviceDpi / 96d);
        var top = _topBar!.Bottom;
        var area = Math.Max(1, ClientSize.Height - top - _statusBar.Height);
        var width = Math.Clamp(ClientSize.Width - Px(56), 1, Px(1000));
        var height = Math.Clamp(area - Px(24), 1, Px(548));
        page.SetBounds((ClientSize.Width - width) / 2, top + (area - height) / 2, width, height);
    }

    private void DismissHelloPage()
    {
        if (_helloPage is not { } page) return;
        _helloPage = null;
        ClientSizeChanged -= PositionHelloPage;
        DpiChanged -= PositionHelloPage;
        Shown -= FocusHelloPage;
        page.Dispose();
        foreach (var control in _welcomeDisabledControls) control.Enabled = true;
        _welcomeDisabledControls = [];
        KeyPreview = true;
        _stage.Focus();
        ScheduleCanvasSetupPrompt();
    }

    private void RememberProject(string path)
    {
        var recent = _applicationSettings.RecentProjectPaths;
        if (string.Equals(recent.FirstOrDefault(), path, StringComparison.OrdinalIgnoreCase)) return;
        _applicationSettings = _applicationSettings with
        {
            RecentProjectPaths = recent.Prepend(path).Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(ApplicationSettings.RecentProjectLimit).ToArray()
        };
        if (!ApplicationSettingsStore.TrySave(_applicationSettings))
            AppLog.Warn("Unable to save the recent project list.");
    }
}
