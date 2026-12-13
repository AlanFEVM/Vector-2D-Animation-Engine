using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace VectorAnimationEngine;

// Object indices stay identical to the packed geometry arrays. An undo state owns a
// page table, so changing one placement only detaches its page from earlier states.
internal sealed class BitmapObjectStore : IReadOnlyDictionary<int, BitmapObjectData>
{
    private const int PageSize = 256;
    private readonly Dictionary<int, Page> _pages = new();
    private long _payloadBytes;

    private sealed class Page
    {
        public readonly BitmapObjectData?[] Entries = new BitmapObjectData?[PageSize];
        public int Count;
        public int ClippedCount;
        public bool Shared;

        public Page Copy()
        {
            var copy = new Page { Count = Count, ClippedCount = ClippedCount };
            if (ClippedCount == 0) Entries.CopyTo(copy.Entries, 0);
            else
            {
                for (var slot = 0; slot < PageSize; slot++)
                    copy.Entries[slot] = Entries[slot]?.ForNewOwner();
            }
            return copy;
        }

        public Page Share()
        {
            if (ClippedCount != 0) return Copy();
            Shared = true;
            return this;
        }
    }

    public int Count { get; private set; }
    public IEnumerable<int> Keys => this.Select(pair => pair.Key);
    public IEnumerable<BitmapObjectData> Values => this.Select(pair => pair.Value);
    internal long EstimatedBytes => _payloadBytes + (64L + PageSize * IntPtr.Size) * _pages.Count;

    public BitmapObjectData this[int index]
    {
        get => TryGetValue(index, out var data) ? data : throw new KeyNotFoundException();
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            var key = index / PageSize;
            var slot = index % PageSize;
            if (!_pages.TryGetValue(key, out var page))
            {
                page = new Page();
                _pages.Add(key, page);
            }
            var prior = page.Entries[slot];
            if (ReferenceEquals(prior, value)) return;
            if (page.Shared) page = _pages[key] = page.Copy();
            if (prior is null)
            {
                Count++;
                page.Count++;
            }
            else
            {
                _payloadBytes -= prior.EstimateMemoryBytes();
                if (prior.VisibleContours is not null) page.ClippedCount--;
            }
            page.Entries[slot] = value.ForNewOwner();
            if (value.VisibleContours is not null) page.ClippedCount++;
            _payloadBytes += value.EstimateMemoryBytes();
        }
    }

    public bool ContainsKey(int key) => TryGetValue(key, out _);

    public bool TryGetValue(int key, [MaybeNullWhen(false)] out BitmapObjectData value)
    {
        value = key >= 0 && _pages.TryGetValue(key / PageSize, out var page)
            ? page.Entries[key % PageSize]
            : null;
        return value is not null;
    }

    internal void Remove(int index)
    {
        var key = index / PageSize;
        if (index < 0 || !_pages.TryGetValue(key, out var page)
            || page.Entries[index % PageSize] is not { } prior) return;
        Count--;
        _payloadBytes -= prior.EstimateMemoryBytes();
        if (page.Count == 1)
        {
            _pages.Remove(key);
            return;
        }
        if (page.Shared) page = _pages[key] = page.Copy();
        page.Entries[index % PageSize] = null;
        page.Count--;
        if (prior.VisibleContours is not null) page.ClippedCount--;
    }

    internal void Trim(int objectCount)
    {
        // Deleting a single object only touches the last page after compaction.
        var firstPage = objectCount / PageSize;
        foreach (var key in _pages.Keys.Where(key => key >= firstPage).ToArray())
        {
            var page = _pages[key];
            var offset = key * PageSize;
            for (var slot = Math.Max(0, objectCount - offset); slot < PageSize; slot++)
                if (page.Entries[slot] is not null) Remove(offset + slot);
        }
    }

    internal void Clear()
    {
        _pages.Clear();
        _payloadBytes = 0;
        Count = 0;
    }

    internal BitmapObjectStore Fork()
    {
        var copy = new BitmapObjectStore { Count = Count, _payloadBytes = _payloadBytes };
        copy._pages.EnsureCapacity(_pages.Count);
        foreach (var (key, page) in _pages) copy._pages.Add(key, page.Share());
        return copy;
    }

    public IEnumerator<KeyValuePair<int, BitmapObjectData>> GetEnumerator()
    {
        foreach (var (key, page) in _pages)
            for (var slot = 0; slot < PageSize; slot++)
                if (page.Entries[slot] is { } data)
                    yield return new KeyValuePair<int, BitmapObjectData>(key * PageSize + slot, data);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
