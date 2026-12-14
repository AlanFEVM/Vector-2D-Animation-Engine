using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace VectorAnimationEngine;

internal static class UiMotion
{
    internal const float HoverScale = 1.05f;
    private static readonly ConditionalWeakTable<ButtonBase, ButtonMotionState> ButtonStates = new();
    private static readonly List<ButtonMotionState> RunningStates = [];
    private static readonly System.Windows.Forms.Timer Timer = new() { Interval = 16 };
    private static bool _ticking;

    static UiMotion()
    {
        Timer.Tick += (_, _) => Tick(Stopwatch.GetTimestamp());
    }

    public static bool AnimationsEnabled =>
        SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast;

    // Preserve one timestamp per tick and the existing elapsed-time limits across controls.
    internal static float GetTimeScale(ref long lastTimestamp, int intervalMilliseconds)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsedMilliseconds = lastTimestamp == 0
            ? intervalMilliseconds
            : Math.Clamp(Stopwatch.GetElapsedTime(lastTimestamp, now).TotalMilliseconds, 1d, 64d);
        lastTimestamp = now;
        return (float)(elapsedMilliseconds / intervalMilliseconds);
    }

    public static void ConfigureButton(Button button, Color normal, Color hover, Color pressed, bool active)
    {
        ArgumentNullException.ThrowIfNull(button);
        var state = ButtonStates.GetValue(button, static control => new ButtonMotionState(control));
        state.Configure(normal, hover, pressed, active);
    }

    public static bool IsActive(Button button)
    {
        return ButtonStates.TryGetValue(button, out var state) && state.Active;
    }

    public static void ConfigureToggle(SvgToggleButton button) =>
        ButtonStates.GetValue(button, static control => new ButtonMotionState(control));

    public static float HoverProgress(ButtonBase button) =>
        ButtonStates.TryGetValue(button, out var state) ? state.Current.Hover : 0f;

    public static float IconScale(ButtonBase button) =>
        ButtonStates.TryGetValue(button, out var state) ? state.Current.Scale : 1f;

    private static void Tick(long now)
    {
        // BackColorChanged can synchronously hide, dispose or retarget other buttons.
        if (_ticking) return;
        _ticking = true;
        try
        {
            var enabled = AnimationsEnabled;
            for (var i = RunningStates.Count - 1; i >= 0; i--)
                RunningStates[i].Step(now, enabled);
        }
        finally
        {
            _ticking = false;
            RunningStates.RemoveAll(static state => !state.Running);
            if (RunningStates.Count == 0) Timer.Stop();
        }
    }

    private readonly record struct ButtonFrame(Color Surface, float Hover, float Scale);

    private sealed class ButtonMotionState
    {
        private const float PressedScale = 0.88f;
        private readonly ButtonBase _button;
        private readonly bool _hasIcon;
        private Color _normal;
        private Color _hover;
        private Color _pressed;
        private bool _hovered;
        private bool _mouseDown;
        private bool _spaceDown;
        private ButtonFrame _start;
        private ButtonFrame _target;
        private long _startedAt;
        private int _durationMs;
        private bool _rebound;

        public ButtonMotionState(ButtonBase button)
        {
            _button = button;
            _hasIcon = button is SvgIconButton or SvgToggleButton;
            _target = Current;
            button.MouseEnter += (_, _) =>
            {
                _hovered = true;
                Retarget();
            };
            button.MouseLeave += (_, _) =>
            {
                _hovered = _mouseDown = false;
                Retarget();
            };
            button.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Left || !button.Enabled) return;
                _mouseDown = true;
                Retarget();
            };
            button.MouseUp += (_, e) =>
            {
                if (e.Button != MouseButtons.Left || !_mouseDown) return;
                _mouseDown = false;
                _hovered = button.ClientRectangle.Contains(e.Location);
                Retarget(rebound: _hovered);
            };
            button.MouseCaptureChanged += (_, _) =>
            {
                if (button.Capture || !_mouseDown) return;
                _mouseDown = false;
                Retarget();
            };
            button.KeyDown += (_, e) =>
            {
                if (e.KeyData != Keys.Space || _spaceDown || !button.Enabled) return;
                _spaceDown = true;
                Retarget();
            };
            button.KeyUp += (_, e) =>
            {
                if (e.KeyCode != Keys.Space || !_spaceDown) return;
                _spaceDown = false;
                Retarget(rebound: true);
            };
            button.LostFocus += (_, _) =>
            {
                if (!_spaceDown) return;
                _spaceDown = false;
                Retarget();
            };
            button.EnabledChanged += (_, _) => Reset();
            button.VisibleChanged += (_, _) => { if (!button.Visible) Reset(); };
            button.HandleDestroyed += (_, _) => Reset();
            button.Disposed += (_, _) => Stop();
        }

        public bool Active { get; private set; }
        public ButtonFrame Current { get; private set; } = new(Color.Empty, 0f, 1f);
        public bool Running => _startedAt != 0;

        public void Configure(Color normal, Color hover, Color pressed, bool active)
        {
            if (_normal == normal && _hover == hover && _pressed == pressed && Active == active) return;
            var initial = _normal.IsEmpty;
            _normal = normal;
            _hover = hover;
            _pressed = pressed;
            Active = active;
            Retarget(immediate: initial);
        }

        private void Reset()
        {
            _hovered = _mouseDown = _spaceDown = false;
            Retarget(immediate: true);
        }

        private void Retarget(bool rebound = false, bool immediate = false)
        {
            if (_button.IsDisposed || _button.Disposing)
            {
                Stop();
                return;
            }

            var down = _mouseDown || _spaceDown;
            var surface = _button is not Button ? Color.Empty
                : !_button.Enabled ? Theme.DisabledSurface
                : down ? _pressed : _hovered ? _hover : _normal;
            var animate = !immediate && _button.IsHandleCreated && _button.Visible && _button.Enabled && AnimationsEnabled;
            var scale = !animate || !_hasIcon ? 1f : down ? PressedScale : _hovered ? HoverScale : 1f;
            var target = new ButtonFrame(surface, _hasIcon && _hovered ? 1f : 0f, scale);
            if (animate && target == _target) return;
            _target = target;
            if (!animate || Current == target)
            {
                Stop();
                Apply(target);
                return;
            }

            _rebound = rebound && !down;
            _durationMs = down ? 65 : _rebound ? 240 : 135;
            // Show pressure on the first paint even for a click shorter than a timer tick.
            _start = down ? new ButtonFrame(surface, target.Hover, _hasIcon ? 0.93f : 1f) : Current;
            if (_start == target)
            {
                Stop();
            }
            else
            {
                _startedAt = Stopwatch.GetTimestamp();
                if (!RunningStates.Contains(this)) RunningStates.Add(this);
                if (!Timer.Enabled) Timer.Start();
            }
            Apply(_start);
        }

        public void Step(long now, bool enabled)
        {
            if (!Running) return;
            var t = Math.Clamp((float)Stopwatch.GetElapsedTime(_startedAt, now).TotalMilliseconds / _durationMs, 0f, 1f);
            if (!enabled || t >= 1f)
            {
                Stop();
                if (!enabled) _target = _target with { Scale = 1f };
                Apply(_target);
                return;
            }

            // Ease out from the original frame. A single overshoot on release cannot
            // accumulate across clicks. Never feed rounded RGB channels back into the curve.
            var remaining = 1f - t;
            var ease = 1f - remaining * remaining * remaining;
            var spring = _rebound ? ease + 2.6f * t * remaining * remaining : ease;
            var surface = _target.Surface;
            if (!surface.IsEmpty)
            {
                surface = spring <= 1f ? Theme.Mix(_start.Surface, surface, spring)
                    : Theme.Mix(surface, Theme.Text, (spring - 1f) * 0.22f);
            }
            Apply(new ButtonFrame(surface,
                _start.Hover + (_target.Hover - _start.Hover) * ease,
                _start.Scale + (_target.Scale - _start.Scale) * spring));
        }

        private void Apply(ButtonFrame frame)
        {
            if (Current == frame) return;
            Current = frame;
            if (!frame.Surface.IsEmpty && _button.BackColor != frame.Surface)
                _button.BackColor = frame.Surface;
            else if (_hasIcon && _button.IsHandleCreated && _button.Visible)
                _button.Invalidate();
        }

        private void Stop()
        {
            if (!Running) return;
            _startedAt = 0;
            if (_ticking) return;
            RunningStates.Remove(this);
            if (RunningStates.Count == 0) Timer.Stop();
        }
    }
}
