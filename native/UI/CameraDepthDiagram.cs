using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed class CameraDepthDiagram : Control
{
    private string? _cameraId;
    private CameraParallaxLayer[] _layers = [];
    private float _cameraZ;
    private (float Minimum, float Maximum) _depthRange = (0, 1000);
    private bool _dragging;
    private float _dragValue;
    private int _lastY;
    private readonly ToolTip _help = new();
    internal string SelectedLayerId { get; private set; } = "";
    internal bool IsDragging => _dragging;
    internal event EventHandler? EditStarted;
    internal event EventHandler? EditCompleted;
    internal event EventHandler? EditCanceled;
    internal event EventHandler? SelectionChanged;
    internal event EventHandler<CameraParallaxLayerEventArgs>? DepthChanged;

    public CameraDepthDiagram()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.PanelStrong;
        ForeColor = Theme.Text;
        Font = Theme.UiFont();
        TabStop = true;
        AccessibleName = "Layer depth diagram";
        AccessibleDescription = "Drag depth lines · Shift: precise · Esc: cancel. Click overlapping lines again to cycle; Left/Right selects a layer.";
        Cursor = Cursors.SizeNS;
        Theme.StyleToolTip(_help);
    }

    internal void Bind(string cameraId, float cameraZ, CameraParallaxLayer[] layers)
    {
        _cameraZ = cameraZ;
        _layers = layers;
        if (_cameraId != cameraId)
        {
            _cameraId = cameraId;
            _depthRange = InitialDepthRange();
        }
        if (SelectedLayerId.Length > 0 && !layers.Any(layer => layer.Id == SelectedLayerId))
        {
            CancelGesture();
            SelectLayer("");
        }
        Invalidate();
    }

    internal void SelectLayer(string layerId)
    {
        if (SelectedLayerId == layerId) return;
        CancelGesture();
        SelectedLayerId = layerId;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    private (float Minimum, float Maximum) InitialDepthRange()
    {
        var minimum = Math.Min(_cameraZ, _layers.Select(layer => layer.Depth).DefaultIfEmpty(0).Min());
        var maximum = Math.Max(_cameraZ + 1000, _layers.Select(layer => layer.Depth).DefaultIfEmpty(1000).Max());
        var margin = Math.Max(100, (maximum - minimum) * 0.1f);
        return (minimum - margin, maximum + margin);
    }

    private float PlotTop => 20f * DeviceDpi / 96f;
    private float PlotHeight => Math.Max(1, Height - 48f * DeviceDpi / 96f);
    private float DepthY(float depth) =>
        PlotTop + (Math.Clamp(depth, _depthRange.Minimum, _depthRange.Maximum) - _depthRange.Minimum)
            / (_depthRange.Maximum - _depthRange.Minimum) * PlotHeight;

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        base.OnPaint(eventArgs);
        var graphics = eventArgs.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var dpi = DeviceDpi / 96f;
        var center = Width * 0.5f;
        var cameraY = DepthY(_cameraZ);
        var bottom = PlotTop + PlotHeight;
        using var guides = new Pen(Theme.ControlOutline, dpi);
        for (var index = 0; index < 4; index++)
        {
            var lineY = PlotTop + index * PlotHeight / 3;
            graphics.DrawLine(guides, 10 * dpi, lineY, Width - 10 * dpi, lineY);
        }
        using var frustum = new Pen(Enabled ? Theme.Accent : Theme.Muted, dpi) { DashStyle = DashStyle.Dash };
        graphics.DrawLine(frustum, center, cameraY, 18 * dpi, bottom);
        graphics.DrawLine(frustum, center, cameraY, Width - 18 * dpi, bottom);
        using var cameraBrush = new SolidBrush(Theme.Accent);
        graphics.FillEllipse(cameraBrush, center - 4 * dpi, cameraY - 4 * dpi, 8 * dpi, 8 * dpi);
        TextRenderer.DrawText(graphics, UiLocalization.T("Camera"), Font,
            new Rectangle((int)(center + 8 * dpi), (int)(cameraY - 10 * dpi), Math.Max(1, (int)(center - 14 * dpi)), (int)(20 * dpi)),
            Enabled ? ForeColor : Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        var lines = _layers.Select(layer => (Layer: layer, Y: DepthY(layer.Depth))).ToArray();
        var orderedY = lines.Select(line => line.Y).Order().ToArray();
        foreach (var (layer, lineY) in lines.OrderBy(line => line.Layer.Id == SelectedLayerId))
        {
            var fraction = Math.Clamp((lineY - cameraY) / Math.Max(1, bottom - cameraY), 0.08f, 1);
            var halfWidth = Math.Max(18 * dpi, (center - 18 * dpi) * fraction);
            var selected = layer.Id == SelectedLayerId;
            using var line = new Pen(layer.Enabled && Enabled ? Color.FromArgb(layer.ColorArgb) : Theme.Muted,
                (selected ? 3 : 2) * dpi) { DashStyle = layer.Enabled ? DashStyle.Solid : DashStyle.Dot };
            graphics.DrawLine(line, center - halfWidth, lineY, center + halfWidth, lineY);
            if (selected)
            {
                using var dot = new SolidBrush(line.Color);
                graphics.FillEllipse(dot, center - 4 * dpi, lineY - 4 * dpi, 8 * dpi, 8 * dpi);
            }
            var slot = Array.BinarySearch(orderedY, lineY);
            var overlaps = slot > 0 && lineY - orderedY[slot - 1] < 18 * dpi
                || slot + 1 < orderedY.Length && orderedY[slot + 1] - lineY < 18 * dpi;
            if (selected || !overlaps)
                TextRenderer.DrawText(graphics, layer.Name, Font,
                    new Rectangle((int)(8 * dpi), (int)(lineY - 21 * dpi), Math.Max(1, (int)(center - 16 * dpi)), (int)(19 * dpi)),
                    line.Color, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        }
        var selectedLayer = _layers.FirstOrDefault(layer => layer.Id == SelectedLayerId);
        var caption = selectedLayer is null ? $"{UiLocalization.T("Camera Z")}: {_cameraZ:0.#}"
            : $"{selectedLayer.Name} · Z {selectedLayer.Depth:0.#}";
        TextRenderer.DrawText(graphics, caption, Font,
            new Rectangle((int)(8 * dpi), Height - (int)(25 * dpi), Math.Max(1, Width - (int)(16 * dpi)), (int)(22 * dpi)),
            Enabled ? ForeColor : Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        if (Focused) ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(ClientRectangle, -2, -2));
    }

    protected override void OnMouseDown(MouseEventArgs eventArgs)
    {
        base.OnMouseDown(eventArgs);
        if (eventArgs.Button != MouseButtons.Left || !Enabled) return;
        Focus();
        var hits = HitCandidates(eventArgs.Y);
        if (hits.Length == 0) return;
        var current = Array.IndexOf(hits, SelectedLayerId);
        SelectLayer(hits[(current + 1) % hits.Length]);
        _dragValue = SelectedLayerId.Length == 0 ? _cameraZ : _layers.First(layer => layer.Id == SelectedLayerId).Depth;
        _lastY = eventArgs.Y;
        _dragging = true;
        Capture = true;
        EditStarted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseMove(MouseEventArgs eventArgs)
    {
        base.OnMouseMove(eventArgs);
        if (!_dragging)
        {
            var names = HitCandidates(eventArgs.Y).Select(id => id.Length == 0 ? UiLocalization.T("Camera")
                : _layers.First(layer => layer.Id == id).Name).ToArray();
            var text = string.Join(Environment.NewLine, names);
            if (names.Length > 1) text += Environment.NewLine + UiLocalization.T("Click again to select the next overlapping line.");
            if (_help.GetToolTip(this) != text) _help.SetToolTip(this, text);
            return;
        }
        UpdateDragDepth(eventArgs.Y);
    }

    private void UpdateDragDepth(int y)
    {
        if (y == _lastY) return;
        var precision = (ModifierKeys & Keys.Shift) != 0 ? 0.1f : 1f;
        _dragValue += (y - _lastY) * (_depthRange.Maximum - _depthRange.Minimum) / PlotHeight * precision;
        _lastY = y;
        DepthChanged?.Invoke(this, new CameraParallaxLayerEventArgs(SelectedLayerId, _dragValue, true));
        _dragValue = SelectedLayerId.Length == 0 ? _cameraZ
            : _layers.FirstOrDefault(layer => layer.Id == SelectedLayerId)?.Depth ?? _dragValue;
    }

    protected override void OnMouseUp(MouseEventArgs eventArgs)
    {
        base.OnMouseUp(eventArgs);
        if (!_dragging || eventArgs.Button != MouseButtons.Left) return;
        UpdateDragDepth(eventArgs.Y);
        if (!_dragging) return;
        _dragging = false;
        Capture = false;
        EditCompleted?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    internal void CancelGesture()
    {
        if (!_dragging) return;
        _dragging = false;
        Capture = false;
        EditCanceled?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs eventArgs)
    {
        base.OnMouseCaptureChanged(eventArgs);
        if (!Capture) CancelGesture();
    }

    protected override void OnLostFocus(EventArgs eventArgs)
    {
        CancelGesture();
        base.OnLostFocus(eventArgs);
    }

    private string[] HitCandidates(int y)
    {
        var hits = _layers.Select(layer => (layer.Id, Distance: Math.Abs(DepthY(layer.Depth) - y)))
            .Append((Id: "", Distance: Math.Abs(DepthY(_cameraZ) - y)))
            .OrderBy(hit => hit.Distance).ToArray();
        var dpi = DeviceDpi / 96f;
        if (hits.Length == 0 || hits[0].Distance > 12 * dpi) return [];
        var nearest = hits[0].Distance;
        return hits.Where(hit => hit.Distance <= nearest + 2 * dpi).Select(hit => hit.Id).ToArray();
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & Keys.KeyCode) == Keys.Escape && _dragging) { CancelGesture(); return true; }
        if ((keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right)
        {
            if (!_dragging) OnKeyDown(new KeyEventArgs(keyData));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyDown(KeyEventArgs eventArgs)
    {
        base.OnKeyDown(eventArgs);
        if (Enabled && !_dragging && eventArgs.KeyCode is Keys.Left or Keys.Right)
        {
            var choices = _layers.Select(layer => layer.Id).Prepend("").ToArray();
            var index = Array.IndexOf(choices, SelectedLayerId);
            SelectLayer(choices[(index + (eventArgs.KeyCode == Keys.Right ? 1 : choices.Length - 1)) % choices.Length]);
            eventArgs.Handled = true;
            eventArgs.SuppressKeyPress = true;
            return;
        }
        if (!Enabled || eventArgs.KeyCode is not (Keys.Up or Keys.Down) || _dragging) return;
        var value = SelectedLayerId.Length == 0 ? _cameraZ : _layers.FirstOrDefault(layer => layer.Id == SelectedLayerId)?.Depth ?? 0;
        EditStarted?.Invoke(this, EventArgs.Empty);
        DepthChanged?.Invoke(this, new CameraParallaxLayerEventArgs(SelectedLayerId,
            value + (eventArgs.KeyCode == Keys.Up ? -1 : 1) * (eventArgs.Shift ? 10 : 100), true));
        EditCompleted?.Invoke(this, EventArgs.Empty);
        eventArgs.Handled = true;
        eventArgs.SuppressKeyPress = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelGesture();
            _help.Dispose();
        }
        base.Dispose(disposing);
    }
}
