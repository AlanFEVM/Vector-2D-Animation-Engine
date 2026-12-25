using System.Drawing;

namespace Vector2D.RenderCore;

/// <summary>One renderer's retained surfaces. A slot only locates a candidate.
/// The ordered input words, effect state and pixel extent must all match.</summary>
public sealed class SurfaceCache<TSurface, TEffect>(int maxEntries, int maxBytes) : IDisposable
    where TSurface : class
    where TEffect : struct, IEquatable<TEffect>
{
    private sealed record Entry(Rectangle Area, TEffect Effect, int[] Inputs, TSurface Pixels, int Bytes);
    private readonly Dictionary<int, Entry> _entries = [];
    public int Bytes { get; private set; }

    public TSurface? Find(int slot, Rectangle area, TEffect effect, ReadOnlySpan<int> inputs)
    {
        if (!_entries.TryGetValue(slot, out var item) || item.Area != area || !item.Effect.Equals(effect)
            || !inputs.SequenceEqual(item.Inputs)) return null;
        return item.Pixels;
    }

    public void Store(int slot, Rectangle area, TEffect effect, ReadOnlySpan<int> inputs,
        int pixelBytes, Func<TSurface> copy)
    {
        if (_entries.Remove(slot, out var old))
        {
            Bytes -= old.Bytes;
            (old.Pixels as IDisposable)?.Dispose();
        }
        var bytes = (long)pixelBytes + (long)inputs.Length * sizeof(int);
        if (pixelBytes < 0 || _entries.Count >= maxEntries || bytes > maxBytes - Bytes) return;
        _entries.Add(slot, new(area, effect, inputs.ToArray(), copy(), (int)bytes));
        Bytes += (int)bytes;
    }

    public void Clear()
    {
        foreach (var item in _entries.Values) (item.Pixels as IDisposable)?.Dispose();
        _entries.Clear();
        Bytes = 0;
    }

    public void Dispose() => Clear();
}
