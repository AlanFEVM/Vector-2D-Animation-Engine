namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private readonly FlaDiagnosticsPanel _flaDiagnostics = new();
    private NavigationRun? _navigationRun;

    private void RunFlaDiagnostics(object? sender, EventArgs e)
    {
        if (_navigationRun is { } running)
        {
            running.Cancel();
            return;
        }

        if (_playing || _syncingFrame || _flashImportCancellation is not null || CodexEditorBusy()
            || !_stage.Visible || _stage.SmoothZoomActive || _stage.RendersReferenceProjection
            || _stage.ShotWorkspacePreviewActive || IsShotDirectorContext() || IsSymbolEditing)
        {
            _flaDiagnostics.Finish(FlaDiagnosticsPanel.L(
                "Stop playback and finish editing in a 2D view first.", "请先暂停播放、结束编辑并切回二维画布。"));
            return;
        }

        _navigationRun = new NavigationRun(this);
        _navigationRun.Start();
    }

    // Each tick owns exactly one synchronous camera update + paint. Restore before
    // dispatching unrelated user input so tab switches cannot save a temporary view.
    private sealed class NavigationRun(MainForm host) : IMessageFilter
    {
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 10 };
        private readonly StageViewState _original = host._stage.CaptureViewState();
        private readonly VectorProject _project = host._project;
        private readonly VectorScene _scene = host._stage.Scene;
        private readonly int _frame = host._frame;
        private readonly Size _size = host._stage.ClientSize;
        private int _step;
        private bool _painting;
        private bool _moved;
        private bool _cancel;

        public void Start()
        {
            host._flaDiagnostics.Start(_size);
            host.Deactivate += Interrupt;
            host.FormClosing += Interrupt;
            host.Disposed += Interrupt;
            host._flaDiagnostics.VisibleChanged += Interrupt;
            Application.AddMessageFilter(this);
            _timer.Tick += Tick;
            _timer.Start();
        }

        public bool PreFilterMessage(ref Message m)
        {
            // Keyboard, pointer down, non-client drag, wheel or pen input.
            if (m.Msg is 0x100 or 0x104 or 0x201 or 0x204 or 0x207 or 0x20A or 0x20E or 0xA1 or 0x246)
            {
                if (host._flaDiagnostics.IsCancelInput(m)) return false;
                Cancel();
                return m.Msg == 0x100 && (Keys)m.WParam == Keys.Escape;
            }
            return false;
        }

        private void Interrupt(object? sender, EventArgs e) => Cancel();

        public void Cancel()
        {
            _cancel = true;
            if (!_painting) Finish(FlaDiagnosticsPanel.L("Canceled", "已取消诊断"));
        }

        private bool SameView => !host.IsDisposed && !host.Disposing && !host._stage.IsDisposed
            && ReferenceEquals(_project, host._project) && ReferenceEquals(_scene, host._stage.Scene)
            && !host._stage.RendersReferenceProjection && !host._stage.ShotWorkspacePreviewActive;

        private void Tick(object? sender, EventArgs e)
        {
            if (_painting || host._navigationRun != this) return;
            var stage = host._stage;
            if (!SameView || host._playing || _frame != host._frame || !stage.Visible || stage.ClientSize != _size)
            {
                Cancel();
                return;
            }

            _painting = true;
            string? error = null;
            try
            {
                const int count = FlaDiagnosticsPanel.Steps;
                var action = _step / count;
                var anchor = new Point(_size.Width / 2, _size.Height / 2);
                var before = stage.RenderedFrameCount;
                var root = new NavigationTrace("Frame");
                host.BeginTransientViewNavigation();
                _moved = true;
                using (root.Begin())
                {
                    if (action == 0)
                    {
                        var direction = _step < count / 2 ? 1 : -1;
                        stage.Pan(direction * 8, direction * 2);
                    }
                    else
                    {
                        // At the upper limit, run the same sweep in reverse order.
                        var zoomIn = (_original.Zoom <= StageControl.MaximumZoom / 2) == (action == 1);
                        stage.ZoomAt(anchor, zoomIn ? 1.025f : 1f / 1.025f, interactivePreview: true);
                    }
                    stage.Update();
                    if (before == stage.RenderedFrameCount) stage.Refresh();
                }
                if (stage.RenderedFrameCount != before + 1)
                    throw new InvalidOperationException("Expected one Stage paint per navigation step.");

                var index = action != 0 && _original.Zoom > StageControl.MaximumZoom / 2 ? 3 - action : action;
                host._flaDiagnostics.Record(index, new(root, stage.LastStats.DrawnObjects,
                    stage.LastFrameUsedDirect2D ? stage.GpuAccelerationActive ? "D2D GPU" : "D2D" : "GDI"));
                _step++;
            }
            catch (Exception ex)
            {
                AppLog.Error("FLA navigation diagnostics", ex);
                error = FlaDiagnosticsPanel.L("Diagnostic failed. See the log.", "诊断失败，请查看日志。");
            }
            finally { _painting = false; }

            if (_cancel) Cancel();
            else if (error != null || _step == 3 * FlaDiagnosticsPanel.Steps) Finish(error);
        }

        private void Finish(string? message)
        {
            if (host._navigationRun != this) return;
            host._navigationRun = null;
            _timer.Dispose();
            Application.RemoveMessageFilter(this);
            host.Deactivate -= Interrupt;
            host.FormClosing -= Interrupt;
            host.Disposed -= Interrupt;
            host._flaDiagnostics.VisibleChanged -= Interrupt;
            if (host.IsDisposed || host.Disposing) return;
            if (SameView && _moved) host._stage.RestoreViewState(_original);
            host.EndTransientViewNavigation(restoreFeedback: true);
            if (!host._flaDiagnostics.IsDisposed) host._flaDiagnostics.Finish(message);
        }
    }
}
