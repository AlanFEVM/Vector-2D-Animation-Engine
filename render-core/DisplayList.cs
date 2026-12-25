using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Vector2D.RenderCore;

/// <summary>A figure with optional cubic controls. The builder snapshots all vertices on submission.</summary>
public readonly record struct Vertex(Vector2 Anchor, Vector2 In, Vector2 Out);
public readonly record struct Figure(Vertex[] Points, bool Closed, bool Cubic, bool Hollow = false);
public enum PaintPass { Fill, Stroke, Outline }

/// <summary>Ordered, device-independent display list. Instance transforms and paint are separate from the paths.</summary>
public sealed class DisplayList
{
    internal readonly List<Figure[]> Paths = [];
    internal readonly List<Command> Commands = [];
    internal readonly record struct Command(int Path, PathInstance Instance, PaintPass Pass, int Argb, int Style);
    private readonly Dictionary<Figure[], int> _ids = new(new PathComparer());
    public int PathCount => Paths.Count;
    public int CommandCount => Commands.Count;

    public int Define(params Figure[] figures)
    {
        if (_ids.TryGetValue(figures, out var id)) return id;
        if (figures.Length == 0 || figures.Any(f => f.Points.Length < 2)) throw new ArgumentException("Empty path");
        var copy = Array.ConvertAll(figures, f => f with { Points = (Vertex[])f.Points.Clone() });
        id = Paths.Count;
        Paths.Add(copy);
        _ids.Add(copy, id);
        return id;
    }

    public void Add(int path, PathInstance instance, PaintPass pass, int argb, int style = -1)
    {
        if ((uint)path >= Paths.Count) throw new ArgumentOutOfRangeException(nameof(path));
        Commands.Add(new(path, instance, pass, argb, style));
    }

    private sealed class PathComparer : IEqualityComparer<Figure[]>
    {
        public bool Equals(Figure[]? x, Figure[]? y)
        {
            if (x == y) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++)
                if (x[i].Closed != y[i].Closed || x[i].Cubic != y[i].Cubic || x[i].Hollow != y[i].Hollow ||
                    !x[i].Points.AsSpan().SequenceEqual(y[i].Points)) return false;
            return true;
        }

        public int GetHashCode(Figure[] figures)
        {
            var hash = new HashCode();
            foreach (var f in figures)
            {
                hash.Add(f.Closed);
                hash.Add(f.Cubic);
                hash.Add(f.Hollow);
                hash.Add(f.Points.Length);
                foreach (var p in f.Points) hash.Add(p);
            }
            return hash.ToHashCode();
        }
    }
}

/// <summary>One device generation. Styles are borrowed only for Draw. Paths and brushes are owned here.</summary>
public sealed class Direct2DList : IDisposable
{
    private readonly ID2D1PathGeometry[] _paths;
    private readonly DisplayList.Command[] _commands;
    private readonly Dictionary<int, ID2D1SolidColorBrush> _brushes = [];
    private readonly float _edgePixels;
    private bool _disposed;
    public int PathCount => _paths.Length;
    public int CommandCount => _commands.Length;

    public Direct2DList(ID2D1Factory factory, ID2D1DeviceContext target, DisplayList list, float edgePixels)
    {
        _paths = new ID2D1PathGeometry[list.PathCount];
        _commands = list.Commands.ToArray();
        _edgePixels = edgePixels;
        try
        {
            for (int i = 0; i < _paths.Length; i++)
            {
                var path = _paths[i] = factory.CreatePathGeometry();
                using var sink = path.Open();
                sink.SetFillMode(FillMode.Alternate);
                foreach (var figure in list.Paths[i])
                {
                    var points = figure.Points;
                    sink.BeginFigure(points[0].Anchor, figure.Hollow ? FigureBegin.Hollow : FigureBegin.Filled);
                    if (figure.Cubic)
                    {
                        var segments = new BezierSegment[figure.Closed ? points.Length : points.Length - 1];
                        for (int j = 0; j < segments.Length; j++)
                        {
                            var next = points[(j + 1) % points.Length];
                            segments[j] = new BezierSegment(points[j].Out, next.In, next.Anchor);
                        }
                        sink.AddBeziers(segments);
                    }
                    else for (int j = 1; j < points.Length; j++) sink.AddLine(points[j].Anchor);
                    sink.EndFigure(figure.Closed ? FigureEnd.Closed : FigureEnd.Open);
                }
                sink.Close();
            }
            foreach (var command in _commands)
            {
                if (command.Pass == PaintPass.Outline)
                {
                    Brush((command.Argb & 0xffffff) | (48 << 24));
                    Brush((command.Argb & 0xffffff) | (220 << 24));
                }
                else Brush(command.Argb);
            }
        }
        catch { Dispose(); throw; }

        void Brush(int argb)
        {
            if (_brushes.ContainsKey(argb)) return;
            var color = new Color(((argb >> 16) & 255) / 255f, ((argb >> 8) & 255) / 255f,
                (argb & 255) / 255f, (argb >>> 24) / 255f);
            _brushes.Add(argb, target.CreateSolidColorBrush(in color, null));
        }
    }

    public void Draw(ID2D1DeviceContext target, in Camera2D camera, ReadOnlySpan<ID2D1StrokeStyle?> styles)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var saved = target.Transform;
        var units = camera.UnitsPerPixel;
        try
        {
            foreach (ref readonly var command in _commands.AsSpan())
            {
                var path = _paths[command.Path];
                var instance = command.Instance;
                target.Transform = camera.Transform(instance.Position, instance.Angle);
                var style = command.Style < 0 ? null : styles[command.Style];
                switch (command.Pass)
                {
                    case PaintPass.Outline:
                        var rgb = command.Argb & 0xffffff;
                        target.DrawGeometry(path, _brushes[rgb | (48 << 24)], 5 / camera.Zoom * units, style);
                        target.DrawGeometry(path, _brushes[rgb | (220 << 24)], 1.4f / camera.Zoom * units, style);
                        break;
                    case PaintPass.Fill:
                        var brush = _brushes[command.Argb];
                        target.DrawGeometry(path, brush, _edgePixels / camera.Zoom * units);
                        target.FillGeometry(path, brush);
                        break;
                    case PaintPass.Stroke:
                        target.DrawGeometry(path, _brushes[command.Argb], instance.StrokeWidth, style);
                        break;
                }
            }
        }
        finally { target.Transform = saved; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var path in _paths) path?.Dispose();
        foreach (var brush in _brushes.Values) brush.Dispose();
        _brushes.Clear();
    }
}

/// <summary>Submit a run sharing a single sampled texture. DrawBitmap retains
/// fractional edge coverage that aliased Direct2D sprite batches discard.</summary>
public static class SpriteStream
{
    public static void Draw(ID2D1DeviceContext context, ID2D1Bitmap texture, int width, int height,
        ReadOnlySpan<SpriteInstance> sprites)
    {
        var saved = context.Transform;
        var bounds = new Rect(0, 0, width, height);
        try
        {
            foreach (ref readonly var s in sprites)
            {
                context.Transform = new(s.AxisX.X / width, s.AxisX.Y / width, s.AxisY.X / height, s.AxisY.Y / height,
                    s.Origin.X, s.Origin.Y);
                context.DrawBitmap(texture, bounds, 1f, BitmapInterpolationMode.Linear, bounds);
            }
        }
        finally { context.Transform = saved; }
    }
}
