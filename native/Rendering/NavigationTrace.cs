using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace VectorAnimationEngine;

// Synchronous UI-thread scopes only. No trace is active while the message pump runs.
internal sealed class NavigationTrace(string name)
{
    [ThreadStatic] private static NavigationTrace? _current;
    private readonly Dictionary<string, NavigationTrace> _children = new();

    internal string Name => name;
    internal IEnumerable<NavigationTrace> Children => _children.Values.OrderByDescending(node => node.Ticks);
    internal long Ticks { get; private set; }
    internal int Calls { get; private set; }
    internal double Milliseconds => Ticks * 1000d / Stopwatch.Frequency;
    internal double SelfMilliseconds => (Ticks - _children.Values.Sum(child => child.Ticks)) * 1000d / Stopwatch.Frequency;

    private NavigationTrace Child(string key)
    {
        if (!_children.TryGetValue(key, out var node)) _children.Add(key, node = new(key));
        return node;
    }

    internal void Add(NavigationTrace other)
    {
        Ticks += other.Ticks;
        Calls += other.Calls;
        foreach (var node in other._children.Values) Child(node.Name).Add(node);
    }

    internal Scope Begin() => new(this, _current);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Scope Measure([CallerMemberName] string method = "") =>
        _current is { } parent ? new Scope(parent.Child(method), parent) : default;

    internal readonly struct Scope : IDisposable
    {
        private readonly NavigationTrace? _parent;
        private readonly NavigationTrace? _node;
        private readonly long _start;

        internal Scope(NavigationTrace node, NavigationTrace? parent)
        {
            _parent = parent;
            _current = _node = node;
            _start = Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (_node is null) return;
            _node.Ticks += Stopwatch.GetTimestamp() - _start;
            _node.Calls++;
            _current = _parent;
        }
    }
}

internal sealed record NavigationFrame(NavigationTrace Trace, int Drawn, string Backend);
