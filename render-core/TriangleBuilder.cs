using System.Numerics;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct2D1;

namespace Vector2D.RenderCore;

// The logical index cursor follows paint order. Physical indices belong to
// immutable pages and may be referenced by many different placements.
public sealed class TriangleBuilder : CallbackBase, ID2D1TessellationSink
{
    public sealed class MeshBudgetExceededException()
        : NotSupportedException("Vector mesh memory budget exceeded.") { }

    private readonly List<MeshVertex> _vertices = [];
    private readonly List<uint> _indices = [];
    private readonly Dictionary<Vector2, uint> _shared = [];
    private readonly List<MeshGradient> _gradients = [];
    private readonly List<MeshStop> _stops = [];
    private readonly List<MeshStyle> _styles = [];
    private readonly List<Placement> _placements = [];
    private readonly Dictionary<TriangleCache.Key, LocalMesh> _pending = [];
    private readonly TriangleCache? _cache;
    private readonly GpuTriangleStream? _stream;
    private long _stagedBytes;
    private readonly List<PageUpload> _uploads = [];
    private PageUpload? _page;
    private bool _published;
    public TriangleBuilder() { }
    public TriangleBuilder(TriangleCache cache)
    {
        _cache = cache;
        cache.BeginBuild();
    }
    public TriangleBuilder(TriangleCache cache, GpuTriangleStream stream) : this(cache) => _stream = stream;
    public int ObjectId { get; set; }
    public int Count { get; private set; }
    public int VertexCount { get; private set; }
    private uint PageVertex => (uint)(_vertices.Count - _page!.VertexStart);
    private bool _overflow;
    private long Available => 6_000_000 * 24 - _stagedBytes - 20L * _vertices.Count - 4L * _indices.Count
        - 64L * _styles.Count - 32L * _gradients.Count - 8L * _stops.Count;

    public void Upload(GpuTriangleStream stream)
    {
        if (_published) throw new InvalidOperationException("Mesh already published.");
        if (_stream is not null && !ReferenceEquals(_stream, stream))
            throw new InvalidOperationException("Staged geometry belongs to another stream.");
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
        float tolerance, float edgePixels, TriangleCache.Key? key = null)
    {
        BeginShape();
        if (edgePixels > 0)
        {
            using var outline = new EdgeSink(this, edgePixels * .5f);
            if (!outline.Simplify(path, tolerance)) throw new InvalidDataException("Unsupported curve output.");
        }
        Tessellate(path, tolerance, this);
        EndShape(transform, ink, paint, key);
    }

    internal void Fill(EdgeContour[] edges, IndexedTriangles triangles, Matrix3x2 transform, uint ink, int paint,
        float edgePixels, TriangleCache.Key key)
    {
        BeginShape();
        foreach (ref readonly var edge in edges.AsSpan())
            EdgeSink.Append(this, edgePixels * .5f, edge.Points, edge.Closed);
        AddTriangles(triangles);
        EndShape(transform, ink, paint, key);
    }

    public void Stroke(ID2D1Factory factory, ID2D1Geometry path, Matrix3x2 transform,
        uint ink, int paint, float tolerance, float width, ID2D1StrokeStyle? style, TriangleCache.Key? key = null)
    {
        BeginShape();
        using var widened = factory.CreatePathGeometry();
        Widen(path, widened, tolerance, width, style);
        Tessellate(widened, tolerance, this);
        EndShape(transform, ink, paint, key);
    }

    internal void Stroke(IndexedTriangles triangles, Matrix3x2 transform, uint ink, int paint, TriangleCache.Key key)
    {
        BeginShape();
        AddTriangles(triangles);
        EndShape(transform, ink, paint, key);
    }

    // Resolve shared vertices on the tessellating worker. Only page offsets
    // and style indices depend on the submission order on the render thread.
    internal readonly record struct IndexedTriangles(Vector2[] Points, ushort[] Indices, int LastVertexStart);

    internal sealed class IndexSink : CallbackBase, ID2D1TessellationSink
    {
        private readonly Dictionary<Vector2, ushort> _shared = [];
        private readonly List<Vector2> _points = [];
        private readonly List<ushort> _indices = [];
        private int _lastVertexStart;
        private bool _overflow;
        internal int CapturedBytes => 48 + _points.Count * 8 + _indices.Count * 2;

        internal bool Collect(ID2D1Geometry path, float tolerance)
        {
            _shared.Clear();
            _points.Clear();
            _indices.Clear();
            _overflow = false;
            Tessellate(path, tolerance, this);
            return !_overflow && _indices.Count != 0;
        }

        internal IndexedTriangles Copy() => new(_points.ToArray(), _indices.ToArray(), _lastVertexStart);

        public void AddTriangles(Triangle[] triangles)
        {
            // At most 24,576 distinct vertices. Leave larger paths to the
            // original render-thread sink, which uses full 32-bit indices.
            if (_overflow || triangles.Length > 8192 - _indices.Count / 3)
            {
                _overflow = true;
                return;
            }
            foreach (ref readonly var t in triangles.AsSpan())
            {
                _lastVertexStart = _points.Count;
                Add(t.Point1); Add(t.Point2); Add(t.Point3);
            }
        }

        private void Add(Vector2 p)
        {
            ref ushort index = ref CollectionsMarshal.GetValueRefOrAddDefault(_shared, p, out bool exists);
            if (!exists)
            {
                index = (ushort)_points.Count;
                _points.Add(p);
            }
            _indices.Add(index);
        }

        public void Close() { }
    }

    private void AddTriangles(IndexedTriangles triangles)
    {
        // The serial sink requires room for three new vertices before each
        // triangle. Its tightest check is just before the last triangle.
        if (_overflow || Available < 20L * triangles.LastVertexStart + 4L * (triangles.Indices.Length - 3) + 72)
        {
            _overflow = true;
            return;
        }
        var first = PageVertex;
        var style = _styles.Count;
        var vertices = AppendSpace(_vertices, triangles.Points.Length);
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new(triangles.Points[i], default, style);
        var indices = AppendSpace(_indices, triangles.Indices.Length);
        for (int i = 0; i < indices.Length; i++) indices[i] = first + triangles.Indices[i];
    }

    private void BeginShape()
    {
        if (_published) throw new InvalidOperationException("Mesh already published.");
        if (_page is null || _page.VertexCount * 20L + _page.IndexCount * 4L >= 2 * 1024 * 1024
            || _page.Keys.Count >= 1024)
        {
            // Page indices are already local. Flush completed pages before
            // growing another large managed array, keeping the full mesh budget.
            if (_stream is not null && _page is not null)
            {
                _stream.StagePage(_page.Page, CollectionsMarshal.AsSpan(_vertices), CollectionsMarshal.AsSpan(_indices));
                _stagedBytes += 20L * _vertices.Count + 4L * _indices.Count;
                _vertices.Clear();
                _indices.Clear();
            }
            _page = new(new GeometryPage(), _vertices.Count, _indices.Count);
            _uploads.Add(_page);
        }
        if (_cache != null) _cache.Builds++;
        _shared.Clear();
    }

    private void EndShape(Matrix3x2 transform, uint ink, int paint, TriangleCache.Key? key)
    {
        if (_overflow) throw new MeshBudgetExceededException();
        int firstVertex = _page!.VertexStart + _page.VertexCount;
        int firstIndex = _page.IndexStart + _page.IndexCount;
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

    private static readonly nint BatchTessellate = FilterKernels.Export("v2d_tessellate_v1");

    internal static unsafe void Tessellate(ID2D1Geometry path, float tolerance, ID2D1TessellationSink sink)
    {
        if (BatchTessellate == 0)
        {
            path.Tessellate(Matrix3x2.Identity, tolerance, sink);
            return;
        }
        var call = (delegate* unmanaged[Cdecl]<nint, float, nint, int>)BatchTessellate;
        var hr = call(path.NativePointer, tolerance, MarshallingHelpers.ToCallbackPtr<ID2D1TessellationSink>(sink));
        GC.KeepAlive(path);
        GC.KeepAlive(sink);
        new Result(hr).CheckError();
    }

    internal static void Widen(ID2D1Geometry path, ID2D1PathGeometry target, float tolerance,
        float width, ID2D1StrokeStyle? style)
    {
        using var sink = target.Open();
        if (style is null) path.Widen(width, tolerance, sink);
        else path.Widen(width, style, tolerance, sink);
        sink.Close();
    }

    private static Span<T> AppendSpace<T>(List<T> list, int count)
    {
        int first = list.Count;
        CollectionsMarshal.SetCount(list, first + count);
        return CollectionsMarshal.AsSpan(list)[first..];
    }

    public void AddTriangles(Triangle[] triangles)
    {
        if (_overflow) return;
        // D2D can submit one triangle at a time. Near the budget, use the
        // same checks for a batch, accounting for shared vertices as we go.
        bool nearLimit = triangles.Length > Available / 72;
        foreach (ref readonly var t in triangles.AsSpan())
        {
            if (nearLimit && Available < 72) { _overflow = true; return; }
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

    internal readonly record struct EdgeContour(Vector2[] Points, bool Closed);

    // Worker sinks retain only simplified contours. Emit fringe vertices on
    // the render thread with the same page, style and budget as a serial fill.
    internal sealed class EdgeSink(TriangleBuilder? owner = null, float half = 0) : CallbackBase, ID2D1SimplifiedGeometrySink
    {
        private readonly List<Vector2> _line = [];
        private readonly List<EdgeContour>? _capture = owner is null ? [] : null;
        private bool _invalid;
        internal int CapturedBytes { get; private set; }
        internal EdgeContour[] TakeContours() => _capture!.ToArray();

        internal bool Simplify(ID2D1Geometry path, float tolerance)
        {
            _capture?.Clear();
            CapturedBytes = 24;
            _invalid = false;
            path.Simplify(GeometrySimplificationOption.Lines, Matrix3x2.Identity, tolerance, this);
            return !_invalid;
        }

        public void BeginFigure(Vector2 start, FigureBegin begin) { _line.Clear(); _line.Add(start); }
        public void AddLines(Vector2[] points)
        {
            if (_invalid || owner is null && points.Length > 8192 - _line.Count) { _invalid = true; return; }
            foreach (var p in points)
                if (p != _line[^1]) _line.Add(p);
        }
        public void EndFigure(FigureEnd end)
        {
            if (_invalid) return;
            bool closed = end == FigureEnd.Closed;
            if (closed && _line.Count > 1 && _line[0] == _line[^1]) _line.RemoveAt(_line.Count - 1);
            if (_line.Count < 2) return;
            if (owner is null)
            {
                CapturedBytes += 40 + _line.Count * 8;
                if (CapturedBytes > 64 * 1024) { _invalid = true; return; }
                _capture!.Add(new(_line.ToArray(), closed));
                return;
            }
            Append(owner, half, CollectionsMarshal.AsSpan(_line), closed);
        }

        internal static void Append(TriangleBuilder owner, float half, ReadOnlySpan<Vector2> line, bool closed)
        {
            int n = line.Length;
            if (owner._overflow || n > owner.Available / 64) { owner._overflow = true; return; }
            static Vector2 Normal(Vector2 from, Vector2 to)
            {
                var d = Vector2.Normalize(to - from);
                return new(-d.Y, d.X);
            }
            var first = owner.PageVertex;
            var style = owner._styles.Count;
            var vertices = AppendSpace(owner._vertices, 2 * n);
            var indices = AppendSpace(owner._indices, 6 * (closed ? n : n - 1));
            var closing = closed ? Normal(line[n - 1], line[0]) : default;
            var previous = closing;
            for (int i = 0; i < n; ++i)
            {
                var next = i + 1 < n ? Normal(line[i], line[i + 1]) : closing;
                var d = !closed && i == 0 ? half * next
                    : !closed && i == n - 1 ? half * previous
                    : (previous + next) * (half / Math.Max(.08f, 1 + Vector2.Dot(previous, next)));
                previous = next;
                vertices[i * 2] = new(line[i], d, style);
                vertices[i * 2 + 1] = new(line[i], -d, style);
                if (!closed && i == n - 1) break;
                uint a = first + (uint)i * 2, b = i + 1 < n ? a + 2 : first;
                int k = i * 6;
                indices[k] = a; indices[k + 1] = b; indices[k + 2] = b + 1;
                indices[k + 3] = a; indices[k + 4] = b + 1; indices[k + 5] = a + 1;
            }
        }
        public void SetFillMode(FillMode mode) { }
        public void SetSegmentFlags(PathSegment flags) { }
        public void AddBeziers(BezierSegment[] segments) => _invalid = true;
        public void Close() { }
    }
}
