using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed class AnimatedToolTip : Control
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly System.Windows.Forms.Timer _hoverTimer = new() { Interval = Theme.ToolTipHoverDelay };
    private (Control Anchor, string Message)? _pendingHover;
    private float _progress;
    private bool _targetVisible;
    private Point _targetLocation;
    private string _message = "";
    private bool _compact;
    private bool _frameLabel;

    public AnimatedToolTip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Visible = false;
        Enabled = false;
        Font = Theme.UiFont(9.5f, FontStyle.Bold);
        _timer.Tick += (_, _) => TickAnimation();
        _hoverTimer.Tick += (_, _) => ShowPendingHover();
    }

    public void ShowFor(Control anchor, string message)
    {
        HideTip();
        if (MouseButtons != MouseButtons.None) return;

        _pendingHover = (anchor, message);
        anchor.MouseDown += CancelHoverOnMouseDown;
        _hoverTimer.Start();
    }

    private void ShowPendingHover()
    {
        var pending = _pendingHover;
        CancelPendingHover();
        if (pending is not { } hover) return;

        var (anchor, message) = hover;
        if (anchor.IsDisposed || !anchor.IsHandleCreated || !anchor.Visible || !anchor.Enabled
            || MouseButtons != MouseButtons.None || anchor.FindForm() is not { } form
            || Form.ActiveForm != form || !anchor.RectangleToScreen(anchor.ClientRectangle).Contains(MousePosition)) return;

        ShowAnchoredTip(anchor, form, message);
    }

    private void CancelHoverOnMouseDown(object? sender, MouseEventArgs e) => CancelPendingHover();

    private void CancelPendingHover()
    {
        _hoverTimer.Stop();
        if (_pendingHover is { } hover) hover.Anchor.MouseDown -= CancelHoverOnMouseDown;
        _pendingHover = null;
    }

    private void ShowAnchoredTip(Control anchor, Form form, string message)
    {
        _frameLabel = false;
        _compact = false;
        Font = Theme.UiFont(9.5f, FontStyle.Bold);
        if (Parent != form) Parent = form;

        _message = UiLocalization.T(message);
        using var g = CreateGraphics();
        var textSize = TextRenderer.MeasureText(g, _message, Font, Size.Empty, TextFormatFlags.NoPadding);
        Size = new Size(Math.Max(92, textSize.Width + 28), 34);
        var screen = anchor.PointToScreen(new Point(anchor.Width + 12, (anchor.Height - Height) / 2));
        var location = form.PointToClient(screen);
        if (anchor.Parent is FlowLayoutPanel { AccessibleRole: AccessibleRole.ToolBar })
        {
            location = form.PointToClient(anchor.PointToScreen(new Point((anchor.Width - Width) / 2, -Height - 8)));
        }
        else if (location.X + Width > form.ClientSize.Width - 8)
        {
            screen = anchor.PointToScreen(new Point(-Width - 12, (anchor.Height - Height) / 2));
            location = form.PointToClient(screen);
        }

        _targetLocation = new Point(
            Math.Clamp(location.X, 8, Math.Max(8, form.ClientSize.Width - Width - 8)),
            Math.Clamp(location.Y, 8, Math.Max(8, form.ClientSize.Height - Height - 8)));
        Location = new Point(_targetLocation.X - 10, _targetLocation.Y);

        _targetVisible = true;
        Visible = true;
        BringToFront();
        if (!_timer.Enabled) _timer.Start();
    }

    public void HideTip()
    {
        CancelPendingHover();
        _targetVisible = false;
        if (_progress > 0f && !_timer.Enabled) _timer.Start();
    }

    /// <summary>Shows a multiline canvas hint near the pointer without restarting its animation.</summary>
    public void ShowAt(Control anchor, Point point, string message)
    {
        CancelPendingHover();
        _frameLabel = false;
        _compact = false;
        Font = Theme.UiFont(9.5f, FontStyle.Bold);
        if (anchor.FindForm() is not { } form) return;
        if (Parent != form) Parent = form;
        var scale = Math.Max(1f, anchor.DeviceDpi / 96f);
        var maxWidth = Math.Max(40, Math.Min((int)(440 * scale), anchor.ClientSize.Width - 24));
        var textChanged = _message != message;
        _message = message;
        var textSize = TextRenderer.MeasureText(message, Font, new Size(maxWidth - 24, 0),
            TextFormatFlags.NoPadding | TextFormatFlags.WordBreak);
        Size = new Size(Math.Min(maxWidth, Math.Max(92, textSize.Width + 28)), textSize.Height + 20);
        var location = form.PointToClient(anchor.PointToScreen(
            new Point(point.X + (int)(20 * scale), point.Y + (int)(24 * scale))));
        var viewport = form.RectangleToClient(anchor.RectangleToScreen(anchor.ClientRectangle));
        if (location.X + Width > viewport.Right - 8) location.X -= Width + (int)(40 * scale);
        if (location.Y + Height > viewport.Bottom - 8) location.Y -= Height + (int)(48 * scale);
        _targetLocation = new Point(
            Math.Clamp(location.X, viewport.Left + 8, Math.Max(viewport.Left + 8, viewport.Right - Width - 8)),
            Math.Clamp(location.Y, viewport.Top + 8, Math.Max(viewport.Top + 8, viewport.Bottom - Height - 8)));
        Location = _targetLocation;
        _targetVisible = true;
        Visible = true;
        AccessibleName = message;
        BringToFront();
        if (textChanged) Invalidate();
        if (_progress < 1f && !_timer.Enabled) _timer.Start();
    }

    public void ShowCompactAt(Control anchor, Point point, string message)
    {
        CancelPendingHover();
        if (anchor.FindForm() is not { } form) return;
        if (Parent != form) Parent = form;
        _frameLabel = false;
        _compact = true;

        var scale = Math.Max(1f, anchor.DeviceDpi / 96f);
        var textFont = Theme.UiFont(8.5f, FontStyle.Bold);
        var textSize = TextRenderer.MeasureText(message, textFont, Size.Empty, TextFormatFlags.NoPadding);
        Font = textFont;
        Size = new Size(textSize.Width + (int)(12 * scale) + 6, Math.Max((int)(22 * scale), textSize.Height + (int)(6 * scale)));

        var location = form.PointToClient(anchor.PointToScreen(
            new Point(point.X + (int)(12 * scale), point.Y + (int)(12 * scale))));
        var viewport = form.RectangleToClient(anchor.RectangleToScreen(anchor.ClientRectangle));
        if (location.X + Width > viewport.Right - 6) location.X -= Width + (int)(24 * scale);
        if (location.Y + Height > viewport.Bottom - 6) location.Y -= Height + (int)(24 * scale);
        _targetLocation = new Point(
            Math.Clamp(location.X, viewport.Left + 6, Math.Max(viewport.Left + 6, viewport.Right - Width - 6)),
            Math.Clamp(location.Y, viewport.Top + 6, Math.Max(viewport.Top + 6, viewport.Bottom - Height - 6)));
        Location = _targetLocation;
        _message = message;
        _targetVisible = true;
        Visible = true;
        AccessibleName = message;
        BringToFront();
        Invalidate();
        if (_progress < 1f && !_timer.Enabled) _timer.Start();
    }

    public void ShowFrameAt(Control anchor, Point point, int frame)
    {
        // Keep the original tooltip size, placement and animation; only replace its frame content.
        var description = $"{UiLocalization.T("Frame")} {frame}";
        ShowCompactAt(anchor, point, description);
        _message = frame.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _frameLabel = true;
        AccessibleName = description;
        Invalidate();
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        // Clip the control to the rounded shape so the square corners of the
        // underlying control never leak out around the painted rounded fill.
        Region?.Dispose();
        Region = new Region(RoundedRect(new RectangleF(0, 0, Width, Height), _compact ? 3 : 7));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_progress <= 0.01f || string.IsNullOrWhiteSpace(_message)) return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var alpha = (int)Math.Clamp(235 * EaseOut(_progress), 0, 235);
        var parentBackground = Theme.EffectiveBackground(this);
        var tooltipBackground = Theme.Mix(parentBackground, Theme.PanelStrong, alpha / 255f);
        var textAlpha = (int)Math.Clamp(255 * _progress, 0, 255);
        using var bg = new SolidBrush(Color.FromArgb(alpha, Theme.PanelStrong));
        using var path = RoundedRect(new RectangleF(0, 0, Width, Height), _compact ? 3 : 7);
        g.FillPath(bg, path);
        // TextRenderer matches the MeasureText sizing calls exactly; DrawString
        // renders CJK text wider and wraps short labels like "文本工具".
        var padding = _compact ? 6 : 12;
        var textRect = new Rectangle(padding, 0, Math.Max(1, Width - padding * 2), Height);
        if (_frameLabel)
        {
            // Match the timeline's small square and number without changing the tooltip surface.
            var scale = DeviceDpi / 96f;
            var dotSize = Math.Max(1, (int)Math.Round(2f * scale));
            var gap = Math.Max(1, (int)Math.Round(4f * scale));
            var ink = Color.FromArgb(textAlpha, Theme.ReadableText(tooltipBackground, Theme.Text));
            using var dotBrush = new SolidBrush(ink);
            g.FillRectangle(dotBrush, textRect.Left, (Height - dotSize) / 2f, dotSize, dotSize);
            textRect.X += dotSize + gap;
            textRect.Width = Math.Max(1, textRect.Width - dotSize - gap);
            using var frameFont = Theme.UiFont(7.5f, FontStyle.Bold);
            TextRenderer.DrawText(g, _message, frameFont, textRect, ink,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
                | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            return;
        }
        TextRenderer.DrawText(
            g, _message, Font, textRect,
            Color.FromArgb(textAlpha, Theme.ReadableText(tooltipBackground, Theme.Text)),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
            | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelPendingHover();
            _hoverTimer.Dispose();
            _timer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void TickAnimation()
    {
        var target = _targetVisible ? 1f : 0f;
        _progress += (target - _progress) * 0.24f;
        if (Math.Abs(target - _progress) < 0.015f) _progress = target;

        var eased = EaseOut(_progress);
        Location = new Point(_targetLocation.X - (int)Math.Round((1f - eased) * 10), _targetLocation.Y);
        Invalidate();

        if (_progress <= 0f && !_targetVisible)
        {
            Visible = false;
            _timer.Stop();
        }
        else if (_progress >= 1f && _targetVisible)
        {
            _timer.Stop();
        }
    }

    private static float EaseOut(float value)
    {
        value = Math.Clamp(value, 0f, 1f);
        return 1f - MathF.Pow(1f - value, 3f);
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
