using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;

namespace Vector2D.RenderCore;

// Render-thread only. The cache and every live stream own independent leases.
internal sealed class GeometryPage
{
    private int _references;
    internal ID3D11ShaderResourceView? Vertices;
    internal ID3D11Buffer? Indices;
    internal long Bytes;

    internal void Retain() => _references++;
    internal void Release()
    {
        if (--_references != 0) return;
        Vertices?.Dispose();
        Indices?.Dispose();
        Vertices = null;
        Indices = null;
    }
}

internal sealed record PageUpload(GeometryPage Page, int VertexStart, int IndexStart)
{
    internal int VertexCount, IndexCount;
    internal readonly List<TriangleCache.Key> Keys = [];
}

internal sealed record LocalMesh(GeometryPage Page, int First, int Count, int VertexCount, int Style, Vector4 Bounds);
internal readonly record struct Placement(int First, LocalMesh Shape);

public sealed class TriangleCache : IDisposable
{
    // A borrowed probe can use the renderer's scratch storage. Only a cache
    // miss needs a durable copy. Never publish a borrowed span into a bucket.
    public sealed class Key : IEquatable<Key>
    {
        private readonly int[] _words;
        private readonly int _hash;
        internal Key(ReadOnlySpan<int> words)
        {
            _words = words.ToArray();
            _hash = Hash(words);
        }
        internal long Cost => 96L + 4L * _words.Length;
        internal static int Hash(ReadOnlySpan<int> data)
        {
            var hash = new HashCode();
            hash.AddBytes(MemoryMarshal.AsBytes(data));
            return hash.ToHashCode();
        }
        internal bool Matches(ReadOnlySpan<int> words) => words.SequenceEqual(_words);
        public bool Equals(Key? other) => other != null && _hash == other._hash
            && _words.AsSpan().SequenceEqual(other._words);
        public override bool Equals(object? other) => other is Key key && Equals(key);
        public override int GetHashCode() => _hash;
    }

    private sealed record Bucket(GeometryPage Page, List<Key> Keys, long Bytes)
    {
        internal long LastBuild;
    }
    private sealed record Entry(Key Key, LocalMesh Shape, LinkedListNode<Bucket> Bucket);
    private readonly Dictionary<int, List<Entry>> _lookup = [];
    private readonly LinkedList<Bucket> _pages = new();
    private int _entries;
    private long _build;
    internal void BeginBuild() => ++_build;
    private const int MaxEntries = 32768;
    private const long MaxBytes = 64L * 1024 * 1024;
    public long Bytes { get; private set; }
    public long Hits { get; private set; }
    public long Builds { get; internal set; }
    public long GeometryBytesUploaded { get; private set; }

    // A speculative CPU job must not touch the page LRU or count as a placement.
    internal bool Contains(ReadOnlySpan<int> words)
    {
        if (_lookup.TryGetValue(Key.Hash(words), out var matches))
            foreach (var entry in matches)
                if (entry.Key.Matches(words)) return true;
        return false;
    }

    internal LocalMesh? Find(int hash, ReadOnlySpan<int> words)
    {
        if (_lookup.TryGetValue(hash, out var matches))
            foreach (var entry in matches)
            {
                if (!entry.Key.Matches(words)) continue;
                entry.Bucket.Value.LastBuild = _build;
                _pages.Remove(entry.Bucket);
                _pages.AddFirst(entry.Bucket);
                Hits++;
                return entry.Shape;
            }
        return null;
    }

    internal void Publish(PageUpload upload, Dictionary<Key, LocalMesh> shapes)
    {
        var page = upload.Page;
        var keys = upload.Keys;
        GeometryBytesUploaded += page.Bytes;
        if (keys.Count == 0) return;
        long cost = page.Bytes + keys.Sum(k => k.Cost);
        if (cost > MaxBytes || keys.Count > MaxEntries) return;
        while (Bytes + cost > MaxBytes || _entries + keys.Count > MaxEntries)
        {
            // A sequential scan larger than the cache must not evict its own working set.
            if (_pages.Last!.Value.LastBuild == _build) return;
            Evict();
        }
        var node = _pages.AddFirst(new Bucket(page, keys, cost) { LastBuild = _build });
        page.Retain();
        Bytes += cost;
        _entries += keys.Count;
        foreach (var key in keys)
        {
            var hash = key.GetHashCode();
            if (!_lookup.TryGetValue(hash, out var matches)) _lookup.Add(hash, matches = []);
            matches.Add(new(key, shapes[key], node));
        }
    }

    private void Evict()
    {
        var bucket = _pages.Last!.Value;
        _pages.RemoveLast();
        foreach (var key in bucket.Keys)
        {
            int hash = key.GetHashCode();
            var matches = _lookup[hash];
            if (matches.Count == 1) _lookup.Remove(hash);
            else matches.RemoveAll(entry => ReferenceEquals(entry.Key, key));
        }
        _entries -= bucket.Keys.Count;
        Bytes -= bucket.Bytes;
        bucket.Page.Release();
    }

    public void Clear()
    {
        while (_pages.Count != 0) Evict();
    }
    public void Dispose() => Clear();
}
