namespace VectorAnimationEngine;

/// <summary>
/// Symbol entry in the Basic Drawing header. The mode caption and the edited symbol name share
/// one fixed-width container so a long name never widens the toolbar: the name is shown first
/// (ping-pong scrolling while it does not fit), then a short breathing crossfade reveals the
/// mode caption, and both states hold for two seconds in turn.
/// </summary>
internal sealed class DrawingScopeButton : Button
{
    private const int HoldMilliseconds = 2000;
    private const int BreathMilliseconds = 320;
    private const int FrameIntervalMilliseconds = 16;
    private const double MarqueePauseMilliseconds = 700;
    // Logical pixels per second while a name that does not fit scrolls back and forth.
    private const double MarqueeSpeed = 26;
    // Text room reserved for the symbol name even when the localized mode caption is narrower.
    private const int MinimumNamePreview = 72;
    private const int PreviewDrift = 2;

    private const TextFormatFlags ScopeFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter
        | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
        | TextFormatFlags.EndEllipsis;
    private const TextFormatFlags NameFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter
        | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    private const TextFormatFlags MeasureFlags = TextFormatFlags.NoPadding
        | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    private readonly System.Windows.Forms.Timer _cycleTimer = new() { Interval = FrameIntervalMilliseconds };
    private readonly Font _nameFont;
    private bool _current = true;
    private bool _hover;
    private bool _pressed;
    private long _cycleStarted;
    private long _nameScrollStarted;
    private long _previousElapsed = -1;
    private string _measuredName = string.Empty;
    private int _measuredNameWidth = -1;
    private Bitmap? _textSurface;
    private float _paintedNameAlpha = -1f;
    private float _paintedScopeAlpha = -1f;
    private double _paintedNameScroll = -1d;

    public DrawingScopeButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.UiFont(8.5f, FontStyle.Bold);
        _nameFont = Theme.UiFont(9f, FontStyle.Bold);
        AccessibleRole = AccessibleRole.ButtonDropDown;
        RestartCycle();
        MouseEnter += (_, _) => { _hover = true; Invalidate(); };
        MouseLeave += (_, _) => { _hover = false; Invalidate(); };
        MouseDown += (_, eventArgs) => { _pressed = eventArgs.Button == MouseButtons.Left; Invalidate(); };
        MouseUp += (_, _) => { _pressed = false; Invalidate(); };
        MouseCaptureChanged += (_, _) => { _pressed = false; Invalidate(); };
        EnabledChanged += (_, _) => Invalidate();
        _cycleTimer.Tick += (_, _) => StepCycle();
        VisibleChanged += (_, _) => UpdateCycleTimer();
        Disposed += (_, _) =>
        {
            _cycleTimer.Stop();
            _cycleTimer.Dispose();
            _nameFont.Dispose();
            _textSurface?.Dispose();
            _textSurface = null;
        };
    }

    public int PreferredScopeWidth
    {
        get
        {
            var scale = DeviceDpi / 96f;
            var textWidth = new[] { UiLocalization.T("Symbol Canvas"), UiLocalization.T("Free Canvas") }
                .Max(label => TextRenderer.MeasureText(label, Font, Size.Empty, MeasureFlags).Width);
            var preview = Math.Max(textWidth, (int)Math.Ceiling(MinimumNamePreview * scale));
            return preview + (int)Math.Ceiling(54 * scale);
        }
    }

    public bool CurrentScope
    {
        get => _current;
        set
        {
            if (_current == value) return;
            _current = value;
            AccessibleName = UiLocalization.T(_current ? "Symbol Canvas" : "Free Canvas");
            RestartCycle();
            Invalidate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down)
        {
            PerformClick();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        RestartCycle();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _measuredNameWidth = -1;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RestartCycle();
        UpdateCycleTimer();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _cycleTimer.Stop();
        base.OnHandleDestroyed(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var scale = DeviceDpi / 96f;
        var background = Parent?.BackColor ?? Theme.Top;
        e.Graphics.Clear(background);
        var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var surface = SystemInformation.HighContrast ? SystemColors.Control
            : _pressed ? Theme.AccentSurface : _hover && Enabled ? Theme.PanelHover : background;
        var foreground = !Enabled ? Theme.DisabledText
            : SystemInformation.HighContrast ? SystemColors.ControlText
            : Theme.ReadableText(surface, _hover ? Theme.Text : Theme.SecondaryText);
        using (var fill = new SolidBrush(surface))
            Theme.FillUiRectangle(e.Graphics, fill, bounds);
        if (SystemInformation.HighContrast)
        {
            using var border = new Pen(SystemColors.ControlText, Math.Max(1, scale));
            Theme.DrawUiRectangle(e.Graphics, border, bounds);
        }
        var iconSize = (int)Math.Round(20 * scale);
        var iconColor = Enabled && !SystemInformation.HighContrast ? Theme.ReadableUiColor(surface, Theme.Accent) : foreground;
        SvgIcons.Draw(e.Graphics, _current ? SvgIconKind.Objects : SvgIconKind.Pencil,
            new Rectangle((int)(5 * scale), (Height - iconSize) / 2, iconSize, iconSize), iconColor);

        var now = Environment.TickCount64;
        ResolveFrame(now, out var nameAlpha, out var scopeAlpha, out var nameLift, out var scopeLift);
        var textBounds = TextBounds(scale);
        var name = CurrentScope ? Text : string.Empty;
        if (textBounds.Width > 0)
        {
            var drift = (int)Math.Round(PreviewDrift * scale);
            var animate = UiMotion.AnimationsEnabled;
            if (!string.IsNullOrEmpty(name) && nameAlpha > 0.004f)
            {
                var nameWidth = MeasuredNameWidth(name);
                // Without motion the name stays still and falls back to an ellipsis.
                var scroll = animate ? NameScroll(now, nameWidth, textBounds.Width, scale) : 0d;
                var destination = new Rectangle(
                    textBounds.X - (int)Math.Round(scroll),
                    textBounds.Y - (int)Math.Round(nameLift * drift),
                    animate ? Math.Max(textBounds.Width, nameWidth + 2) : textBounds.Width,
                    textBounds.Height);
                DrawCaption(e.Graphics, name, _nameFont, destination, textBounds,
                    Fade(foreground, surface, nameAlpha), surface,
                    animate ? NameFlags : NameFlags | TextFormatFlags.EndEllipsis,
                    buffered: nameAlpha < 0.999f || (animate && nameWidth > textBounds.Width));
                _paintedNameScroll = scroll;
            }
            if (scopeAlpha > 0.004f)
            {
                var destination = new Rectangle(
                    textBounds.X,
                    textBounds.Y - (int)Math.Round(scopeLift * drift),
                    textBounds.Width,
                    textBounds.Height);
                DrawCaption(e.Graphics, UiLocalization.T(_current ? "Symbol Canvas" : "Free Canvas"),
                    Font, destination, textBounds, Fade(foreground, surface, scopeAlpha), surface,
                    ScopeFlags, buffered: scopeAlpha < 0.999f);
            }
            _paintedNameAlpha = nameAlpha;
            _paintedScopeAlpha = scopeAlpha;
        }

        using var arrow = new Pen(foreground, Math.Max(1, scale));
        var centerX = Width - 12 * scale;
        var centerY = Height / 2f;
        e.Graphics.DrawLines(arrow, new[] {
            new PointF(centerX - 3 * scale, centerY - scale),
            new PointF(centerX, centerY + 2 * scale),
            new PointF(centerX + 3 * scale, centerY - scale) });
        if (Focused && ShowFocusCues) Theme.DrawKeyboardFocus(e.Graphics, Rectangle.Inflate(bounds, -3, -3));
    }

    private Rectangle TextBounds(float scale) =>
        Rectangle.FromLTRB((int)(30 * scale), 0, Width - (int)(22 * scale), Height);

    /// <summary>
    /// Scrolling or fading captions are composed on a small reused bitmap so the text is clipped
    /// to the caption area regardless of how the text renderer treats device clips.
    /// </summary>
    private void DrawCaption(Graphics graphics, string text, Font font, Rectangle destination,
        Rectangle area, Color color, Color surface, TextFormatFlags flags, bool buffered)
    {
        if (area.Width <= 0 || area.Height <= 0) return;
        if (!buffered)
        {
            TextRenderer.DrawText(graphics, text, font, destination, color, flags);
            return;
        }
        if (_textSurface is null || _textSurface.Width < area.Width || _textSurface.Height < area.Height)
        {
            _textSurface?.Dispose();
            _textSurface = new Bitmap(Math.Max(1, area.Width), Math.Max(1, area.Height));
        }
        using (var buffer = Graphics.FromImage(_textSurface))
        {
            buffer.Clear(surface);
            TextRenderer.DrawText(buffer, text, font,
                new Rectangle(destination.X - area.X, destination.Y - area.Y,
                    destination.Width, destination.Height), color, flags);
        }
        graphics.DrawImageUnscaled(_textSurface, area.X, area.Y, area.Width, area.Height);
    }

    /// <summary>
    /// Simulates alpha by fading the glyph color toward the painted surface; TextRenderer has no
    /// alpha channel, and blending keeps the same text engine used for measuring.
    /// </summary>
    private static Color Fade(Color color, Color surface, float alpha) =>
        alpha >= 0.999f ? color : Theme.Mix(surface, color, Math.Clamp(alpha, 0f, 1f));

    private void RestartCycle()
    {
        _cycleStarted = Environment.TickCount64;
        _nameScrollStarted = _cycleStarted;
        _previousElapsed = -1;
        _measuredNameWidth = -1;
    }

    private void UpdateCycleTimer()
    {
        var wanted = IsHandleCreated && Visible && !IsDisposed && UiMotion.AnimationsEnabled;
        if (wanted == _cycleTimer.Enabled) return;
        if (wanted) _cycleTimer.Start();
        else _cycleTimer.Stop();
        Invalidate();
    }

    private void StepCycle()
    {
        if (IsDisposed) return;
        if (!IsHandleCreated || !Visible || !UiMotion.AnimationsEnabled)
        {
            _cycleTimer.Stop();
            return;
        }

        var now = Environment.TickCount64;
        var cycle = HoldMilliseconds * 2L + BreathMilliseconds * 2L;
        var elapsed = (now - _cycleStarted) % cycle;
        // A new cycle starts with the name, so restart its scroll instead of resuming mid-way.
        if (_previousElapsed < 0 || elapsed < _previousElapsed) _nameScrollStarted = now;
        _previousElapsed = elapsed;

        ResolveFrame(now, out var nameAlpha, out var scopeAlpha, out _, out _);
        var scale = DeviceDpi / 96f;
        var textBounds = TextBounds(scale);
        var name = CurrentScope ? Text : string.Empty;
        var scroll = string.IsNullOrEmpty(name) || textBounds.Width <= 0
            ? 0d
            : NameScroll(now, MeasuredNameWidth(name), textBounds.Width, scale);
        if (Math.Abs(nameAlpha - _paintedNameAlpha) < 0.004f
            && Math.Abs(scopeAlpha - _paintedScopeAlpha) < 0.004f
            && Math.Abs(scroll - _paintedNameScroll) < 0.5)
            return;
        Invalidate();
    }

    /// <summary>
    /// Alternates the two captions: the name holds for two seconds, then a breathing crossfade
    /// swaps in the mode caption, which holds for two seconds before fading back.
    /// </summary>
    private void ResolveFrame(long now, out float nameAlpha, out float scopeAlpha,
        out float nameLift, out float scopeLift)
    {
        nameAlpha = 0f;
        scopeAlpha = 1f;
        nameLift = 0f;
        scopeLift = 0f;
        var name = CurrentScope ? Text : string.Empty;
        if (string.IsNullOrEmpty(name)) return;
        if (!UiMotion.AnimationsEnabled)
        {
            nameAlpha = 1f;
            scopeAlpha = 0f;
            return;
        }

        var cycle = HoldMilliseconds * 2L + BreathMilliseconds * 2L;
        var elapsed = (now - _cycleStarted) % cycle;
        if (elapsed < HoldMilliseconds)
        {
            nameAlpha = 1f;
            scopeAlpha = 0f;
            return;
        }
        // Breathe out the current caption first, then breathe in the next one; fading both at
        // once would overlap two texts in the narrow container.
        var half = BreathMilliseconds / 2d;
        if (elapsed < HoldMilliseconds + BreathMilliseconds)
        {
            var local = elapsed - HoldMilliseconds;
            if (local < half)
            {
                var fadeOut = (float)Smooth(local / half);
                nameAlpha = 1f - fadeOut;
                scopeAlpha = 0f;
                nameLift = fadeOut;
                scopeLift = 1f;
            }
            else
            {
                var fadeIn = (float)Smooth((local - half) / half);
                nameAlpha = 0f;
                scopeAlpha = fadeIn;
                nameLift = 1f;
                scopeLift = 1f - fadeIn;
            }
            return;
        }
        if (elapsed < HoldMilliseconds * 2L + BreathMilliseconds)
        {
            nameAlpha = 0f;
            scopeAlpha = 1f;
            return;
        }
        var back = elapsed - HoldMilliseconds * 2L - BreathMilliseconds;
        if (back < half)
        {
            var fadeOut = (float)Smooth(back / half);
            nameAlpha = 0f;
            scopeAlpha = 1f - fadeOut;
            scopeLift = fadeOut;
            nameLift = 1f;
        }
        else
        {
            var fadeIn = (float)Smooth((back - half) / half);
            nameAlpha = fadeIn;
            scopeAlpha = 0f;
            nameLift = 1f - fadeIn;
            scopeLift = 1f;
        }
    }

    private int MeasuredNameWidth(string name)
    {
        if (_measuredNameWidth >= 0 && _measuredName == name) return _measuredNameWidth;
        _measuredName = name;
        _measuredNameWidth = string.IsNullOrEmpty(name) ? 0
            : TextRenderer.MeasureText(name, _nameFont, Size.Empty, MeasureFlags).Width;
        return _measuredNameWidth;
    }

    private double NameScroll(long now, int nameWidth, int availableWidth, float scale)
    {
        var overflow = nameWidth - availableWidth;
        if (overflow <= 0) return 0d;
        var travel = Math.Max(600d, overflow / (MarqueeSpeed * scale) * 1000d);
        var cycle = 2 * (MarqueePauseMilliseconds + travel);
        var elapsed = (now - _nameScrollStarted) % cycle;
        if (elapsed < MarqueePauseMilliseconds) return 0d;
        if (elapsed < MarqueePauseMilliseconds + travel)
            return overflow * Smooth((elapsed - MarqueePauseMilliseconds) / travel);
        if (elapsed < 2 * MarqueePauseMilliseconds + travel) return overflow;
        return overflow * (1d - Smooth((elapsed - 2 * MarqueePauseMilliseconds - travel) / travel));
    }

    private static double Smooth(double progress)
    {
        progress = Math.Clamp(progress, 0d, 1d);
        return progress * progress * (3d - 2d * progress);
    }
}
