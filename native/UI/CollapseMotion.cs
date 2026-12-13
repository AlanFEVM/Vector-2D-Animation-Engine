using System.Diagnostics;

namespace VectorAnimationEngine;

/// <summary>
/// Animates collapsible sections the way a CSS height transition does: the owner's layout
/// reads <see cref="Progress"/> and multiplies every collapsible block by it, so rows are
/// revealed in order and the content below slides instead of jumping when a header is clicked.
/// </summary>
internal sealed class CollapseMotion : IDisposable
{
    private const int FrameIntervalMilliseconds = 15;
    private const double SettleThreshold = 0.002;
    // Exponential ease-out: roughly 150 ms to reach 95% of the new height.
    private const double TimeConstantMilliseconds = 48;
    private static readonly List<CollapseMotion> Running = [];
    private static readonly System.Windows.Forms.Timer Timer = new() { Interval = FrameIntervalMilliseconds };

    private readonly Control _host;
    private readonly Action _layout;
    private readonly Dictionary<object, Node> _nodes = [];
    private readonly List<Node> _active = [];
    private long _lastFrame;
    private bool _disposed;

    static CollapseMotion()
    {
        Timer.Tick += (_, _) => StepRunning();
    }

    public CollapseMotion(Control host, Action layout)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(layout);
        _host = host;
        _layout = layout;
    }

    public bool IsAnimating => _active.Count > 0;

    /// <summary>Current reveal of a block, from 0 (collapsed) to 1 (expanded).</summary>
    public float Progress(object key) => _nodes.TryGetValue(key, out var node) ? node.Current : 1f;

    /// <summary>Height a block contributes to the layout while it is opening or closing.</summary>
    public float BlockHeight(object key, float expandedHeight) => expandedHeight * Progress(key);

    /// <summary>True while any part of the block is revealed; hidden rows keep their TabStop off.</summary>
    public bool ShowsContent(object key) => Progress(key) > 0.0005f;

    /// <summary>
    /// Rows are revealed as the animated height reaches their bottom edge, mirroring the
    /// overflow clipping of a CSS height transition. A settled block always shows every row,
    /// so a slightly under-measured block height can never hide trailing content.
    /// </summary>
    public bool ShowsRow(object key, float rowBottom, float expandedHeight)
    {
        if (expandedHeight <= 0) return false;
        var progress = Progress(key);
        return progress >= 0.9995f || rowBottom <= expandedHeight * progress + 0.5f;
    }

    /// <summary>Sets a state without animating; used for the initial binding pass.</summary>
    public void SetExpanded(object key, bool expanded)
    {
        var node = Ensure(key);
        node.Current = node.Target = expanded ? 1f : 0f;
        _active.Remove(node);
        StopTimerIfIdle();
    }

    /// <summary>Starts (or retargets) the transition for one block.</summary>
    public void Toggle(object key, bool expanded)
    {
        if (_disposed) return;
        var node = Ensure(key);
        node.Target = expanded ? 1f : 0f;
        if (!UiMotion.AnimationsEnabled || !_host.Visible || !_host.IsHandleCreated)
        {
            Snap(node);
            return;
        }
        if (Math.Abs(node.Current - node.Target) <= SettleThreshold)
        {
            Snap(node);
            return;
        }

        if (!_active.Contains(node)) _active.Add(node);
        _lastFrame = Stopwatch.GetTimestamp();
        if (!Running.Contains(this)) Running.Add(this);
        if (!Timer.Enabled) Timer.Start();
    }

    /// <summary>Finishes every transition immediately, for rebinds that replace the section state.</summary>
    public void SnapAll()
    {
        if (_active.Count == 0) return;
        foreach (var node in _active) node.Current = node.Target;
        _active.Clear();
        StopTimerIfIdle();
        if (!_disposed && !_host.IsDisposed) _layout();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _active.Clear();
        _nodes.Clear();
        Running.Remove(this);
        StopTimerIfIdle();
    }

    private void Snap(Node node)
    {
        node.Current = node.Target;
        _active.Remove(node);
        StopTimerIfIdle();
        _layout();
    }

    private Node Ensure(object key)
    {
        if (_nodes.TryGetValue(key, out var existing)) return existing;
        var node = new Node();
        _nodes[key] = node;
        return node;
    }

    private void StopTimerIfIdle()
    {
        if (Running.Count != 0) return;
        Timer.Stop();
    }

    private static void StepRunning()
    {
        for (var index = Running.Count - 1; index >= 0; index--)
            if (!Running[index].Step()) Running.RemoveAt(index);
        if (Running.Count == 0) Timer.Stop();
    }

    private bool Step()
    {
        if (_disposed || _host.IsDisposed || _active.Count == 0) return false;
        if (!UiMotion.AnimationsEnabled || !_host.Visible)
        {
            foreach (var node in _active) node.Current = node.Target;
            _active.Clear();
            _layout();
            return false;
        }

        var now = Stopwatch.GetTimestamp();
        var elapsed = _lastFrame == 0
            ? FrameIntervalMilliseconds
            : Stopwatch.GetElapsedTime(_lastFrame, now).TotalMilliseconds;
        _lastFrame = now;
        var blend = 1 - Math.Exp(-Math.Clamp(elapsed, 1d, 64d) / TimeConstantMilliseconds);
        for (var index = _active.Count - 1; index >= 0; index--)
        {
            var node = _active[index];
            node.Current += (float)((node.Target - node.Current) * blend);
            if (Math.Abs(node.Target - node.Current) > SettleThreshold) continue;
            node.Current = node.Target;
            _active.RemoveAt(index);
        }

        _layout();
        return _active.Count > 0;
    }

    private sealed class Node
    {
        public float Current = 1f;
        public float Target = 1f;
    }
}
