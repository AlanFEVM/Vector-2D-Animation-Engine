using System.Numerics;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct2D1;

namespace Vector2D.RenderCore;

// The logical index cursor follows paint order. Physical indices belong to
// immutable pages and may be referenced by many different placements.
public sealed class TriangleBuilder : CallbackBase, ID2D1TessellationSink
{
    private readonly List<MeshVertex> _vertices = [];
    private readonly List<uint> _indices = [];
    private readonly Dictionary<Vector2, uint> _shared = [];
    private readonly List<MeshGradient> _gradients = [];
    private readonly List<MeshStop> _stops = [];
    private readonly List<MeshStyle> _styles = [];
    private readonly List<Placement> _placements = [];
    private readonly Dictionary<TriangleCache.Key, LocalMesh> _pending = [];
    private readonly TriangleCache? _cache;
    private readonly List<PageUpload> _uploads = [];
    private PageUpload? _page;
    private bool _published;
    public TriangleBuilder() { }
    public TriangleBuilder(TriangleCache cache)
    {
        _cache = cache;
        cache.BeginBuild();
    }
    public int ObjectId { get; set; }
    public int Count { get; private set; }
    public int VertexCount { get; private set; }
    private uint PageVertex => (uint)(_vertices.Count - _page!.VertexStart);
    private bool _overflow;
    private long Available => 6_000_000 * 24 - 20L * _vertices.Count - 4L * _indices.Count
        - 64L * _styles.Count - 32L * _gradients.Count - 8L * _stops.Count;

    public void Upload(GpuTriangleStream stream)
    {
        if (_published) throw new InvalidOperationException("Mesh already published.");
        _published = true;
        stream.UploadIndexed(_uploads, _placements.ToArray(), CollectionsMarshal.AsSpan(_vertices),
            CollectionsMarshal.AsSpan(_indices), CollectionsMarshal.AsSpan(_styles),
            CollectionsMarshal.AsSpan(_gradients), CollectionsMarshal.AsSpan(_stops));
        foreach (var upload in _uploads) _cache?.Publish(upload, _pending);
    }

    // The borrowed description includes precision, contour closure, fringe and
    // pen geometry. A miss belongs to this draw only, even if it is skipped.
    public bool TryPlace(ReadOnlySpan<int> description, Matrix3x2 transform, uint ink, int paint,
        out TriangleCache.Key? missing)
    {
        missing = null;
        if (_cache == null) return false;
        var shape = _cache.Find(TriangleCache.Key.Hash(description), description);
        if (shape is null)
        {
            var key = new TriangleCache.Key(description);
            if (!_pending.TryGetValue(key, out shape))
            {
                missing = key;
                return false;
            }
        }
        Place(shape, transform, ink, paint);
        return true;
    }

    private void Place(LocalMesh shape, Matrix3x2 transform, uint ink, int paint)
    {
        if (shape.Count == 0) return;
        if (Available < 64 || Count > int.MaxValue - shape.Count || VertexCount > int.MaxValue - shape.VertexCount)
            throw new NotSupportedException("Vector command budget exceeded.");
        _placements.Add(new(Count, shape));
        _styles.Add(new(ink, paint, ObjectId, transform));
        Count += shape.Count;
        VertexCount += shape.VertexCount;
    }

    public int AddGradient(Vector2 start, Vector2 end, bool radial, MeshStop[] stops)
    {
        _gradients.Add(new(start, end, radial, _stops.Count, stops.Length));
        _stops.AddRange(stops);
        return _gradients.Count - 1;
    }

    public Vector4 Bounds(int start)
    {
        var lo = new Vector2(float.PositiveInfinity);
        var hi = new Vector2(float.NegativeInfinity);
        for (int i = _placements.Count - 1; i >= 0 && _placements[i].First >= start; --i)
        {
            var item = _placements[i];
            var b = item.Shape.Bounds;
            var m = _styles[i].Transform;
            Include(new(b.X, b.Y)); Include(new(b.X, b.W));
            Include(new(b.Z, b.Y)); Include(new(b.Z, b.W));
            void Include(Vector2 point)
            {
                var world = Vector2.Transform(point, m);
                lo = Vector2.Min(lo, world);
                hi = Vector2.Max(hi, world);
            }
        }
        return new(lo.X, lo.Y, hi.X, hi.Y);
    }

    public void Fill(ID2D1Geometry path, Matrix3x2 transform, uint ink, int paint,
        float tolerance, float edgePixels, TriangleCache.Key? key = null) =>
        Emit(path, transform, ink, paint, tolerance, edgePixels, key, null, 0, null);

    public void Stroke(ID2D1Factory factory, ID2D1Geometry path, Matrix3x2 transform,
        uint ink, int paint, float tolerance, float width, ID2D1StrokeStyle? style, TriangleCache.Key? key = null) =>
        Emit(path, transform, ink, paint, tolerance, 0, key, factory, width, style);

    private void Emit(ID2D1Geometry path, Matrix3x2 transform, uint ink, int paint,
        float tolerance, float edgePixels, TriangleCache.Key? key, ID2D1Factory? factory, float width, ID2D1StrokeStyle? style)
    {
        if (_published) throw new InvalidOperationException("Mesh already published.");
        int firstVertex = _vertices.Count, firstIndex = _indices.Count;
        if (_page is null || _page.VertexCount * 20L + _page.IndexCount * 4L >= 2 * 1024 * 1024
            || _page.Keys.Count >= 1024)
        {
            _page = new(new GeometryPage(), firstVertex, firstIndex);
            _uploads.Add(_page);
        }
        if (_cache != null) _cache.Builds++;
        using var widened = factory?.CreatePathGeometry();
        if (widened is not null)
        {
            using var sink = widened.Open();
            if (style is null) path.Widen(width, tolerance, sink);
            else path.Widen(width, style, tolerance, sink);
            sink.Close();
            path = widened;
        }
        _shared.Clear();
        if (edgePixels > 0)
        {
            using var outline = new EdgeSink(this, edgePixels * .5f);
            path.Simplify(GeometrySimplificationOption.Lines, Matrix3x2.Identity, tolerance, outline);
            if (outline.Invalid) throw new InvalidDataException("Unsupported curve output.");
        }
        path.Tessellate(Matrix3x2.Identity, tolerance, this);
        if (_overflow) throw new NotSupportedException("Vector mesh memory budget exceeded.");
        var lo = new Vector2(float.PositiveInfinity);
        var hi = new Vector2(float.NegativeInfinity);
        for (int i = firstVertex; i < _vertices.Count; i++)
        {
            lo = Vector2.Min(lo, _vertices[i].Position);
            hi = Vector2.Max(hi, _vertices[i].Position);
        }
        _page.VertexCount = _vertices.Count - _page.VertexStart;
        _page.IndexCount = _indices.Count - _page.IndexStart;
        var shape = new LocalMesh(_page.Page, firstIndex - _page.IndexStart, _indices.Count - firstIndex,
            _vertices.Count - firstVertex, _styles.Count, new Vector4(lo.X, lo.Y, hi.X, hi.Y));
        if (key != null && shape.Count > 0)
        {
            _pending.Add(key, shape);
            _page.Keys.Add(key);
        }
        Place(shape, transform, ink, paint);
    }

    private static Span<T> AppendSpace<T>(List<T> list, int count)
    {
        int first = list.Count;
        CollectionsMarshal.SetCount(list, first + count);
        return CollectionsMarshal.AsSpan(list)[first..];
    }

    public void AddTriangles(Triangle[] triangles)
    {
        if (_overflow || triangles.Length > Available / 72) { _overflow = true; return; }
        foreach (ref readonly var t in triangles.AsSpan())
        {
            Add(t.Point1); Add(t.Point2); Add(t.Point3);
        }
        void Add(Vector2 p)
        {
            ref uint index = ref CollectionsMarshal.GetValueRefOrAddDefault(_shared, p, out bool exists);
            if (!exists)
            {
                index = PageVertex;
                _vertices.Add(new(p, default, _styles.Count));
            }
            _indices.Add(index);
        }
    }

    public void Close() { }

    private sealed class EdgeSink(TriangleBuilder owner, float half) : CallbackBase, ID2D1SimplifiedGeometrySink
    {
        private readonly List<Vector2> _line = [];
        public bool Invalid { get; private set; }
        public void BeginFigure(Vector2 start, FigureBegin begin) { _line.Clear(); _line.Add(start); }
        public void AddLines(Vector2[] points)
        {
            foreach (var p in points)
                if (p != _line[^1]) _line.Add(p);
        }
        public void EndFigure(FigureEnd end)
        {
            bool closed = end == FigureEnd.Closed;
            if (closed && _line.Count > 1 && _line[0] == _line[^1]) _line.RemoveAt(_line.Count - 1);
            int n = _line.Count;
            if (n < 2) return;
            if (owner._overflow || n > owner.Available / 64) { owner._overflow = true; return; }
            Vector2 Normal(int from, int to)
            {
                var d = Vector2.Normalize(_line[to] - _line[from]);
                return new(-d.Y, d.X);
            }
            var first = owner.PageVertex;
            var style = owner._styles.Count;
            var vertices = AppendSpace(owner._vertices, 2 * n);
            var indices = AppendSpace(owner._indices, 6 * (closed ? n : n - 1));
            var closing = closed ? Normal(n - 1, 0) : default;
            var previous = closing;
            for (int i = 0; i < n; ++i)
            {
                var next = i + 1 < n ? Normal(i, i + 1) : closing;
                var d = !closed && i == 0 ? half * next
                    : !closed && i == n - 1 ? half * previous
                    : (previous + next) * (half / Math.Max(.08f, 1 + Vector2.Dot(previous, next)));
                previous = next;
                vertices[i * 2] = new(_line[i], d, style);
                vertices[i * 2 + 1] = new(_line[i], -d, style);
                if (!closed && i == n - 1) break;
                uint a = first + (uint)i * 2, b = i + 1 < n ? a + 2 : first;
                int k = i * 6;
                indices[k] = a; indices[k + 1] = b; indices[k + 2] = b + 1;
                indices[k + 3] = a; indices[k + 4] = b + 1; indices[k + 5] = a + 1;
            }
        }
        public void SetFillMode(FillMode mode) { }
        public void SetSegmentFlags(PathSegment flags) { }
        public void AddBeziers(BezierSegment[] segments) => Invalid = true;
        public void Close() { }
    }
}
