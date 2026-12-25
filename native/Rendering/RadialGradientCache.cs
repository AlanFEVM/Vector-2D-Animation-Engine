using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Vector2D.RenderCore;

namespace VectorAnimationEngine;

// Each translucent ring is composited on the previous one. Replaying a gradient
// drawn on transparent black would change rounding and edge coverage. Retain the
// exact destination pixels before AND after the original GDI operations instead.
internal sealed class RadialGradientCache
{
    private readonly SurfaceCache<int[], int> _cache = new(32, 48 * 1024 * 1024);
    private readonly List<int> _key = [];
    private int[] _inputs = [];
    internal int Hits { get; private set; }

    internal bool TryDraw(Bitmap surface, Graphics g, int index, GraphicsPath path, PointF center,
        float radius, IReadOnlyList<GradientStop> stops, Action draw)
    {
        if (radius < 16) return false;
        return TryReplay(surface, g, index, path, center, radius, stops, 0, draw);
    }

    // Dense solid fills also pay for antialiasing and edge reinforcement.
    // Use the same bounded storage and require an identical backdrop.
    internal bool TryDrawSolid(Bitmap surface, Graphics g, int index, GraphicsPath path, SolidBrush brush)
    {
        return TryReplay(surface, g, index, path, default, 0, null, brush.Color.ToArgb(),
            () => StageControl.FillPathAntialiased(g, path, brush));
    }

    private bool TryReplay(Bitmap surface, Graphics g, int index, GraphicsPath path, PointF center,
        float radius, IReadOnlyList<GradientStop>? stops, int solidArgb, Action draw)
    {
        if (path.PointCount > 131072) return false;
        using var clip = g.Clip;
        if (!clip.IsInfinite(g)) return false;
        using var transform = g.Transform;
        var box = path.GetBounds(transform);
        box.Inflate(4, 4);
        box.Intersect(new RectangleF(0, 0, surface.Width, surface.Height));
        if (box.IsEmpty || !float.IsFinite(box.Left + box.Top + box.Right + box.Bottom)) return false;
        var area = Rectangle.FromLTRB((int)Math.Floor(box.Left), (int)Math.Floor(box.Top),
            (int)Math.Ceiling(box.Right), (int)Math.Ceiling(box.Bottom));
        var count = (long)area.Width * area.Height;
        if (count is < 1024 or > 2097152) return false;

        _key.Clear();
        _key.Add((int)g.SmoothingMode);
        _key.Add((int)g.PixelOffsetMode);
        _key.Add((int)g.CompositingQuality);
        _key.Add((int)g.CompositingMode);
        _key.Add((int)path.FillMode);
        foreach (var value in transform.Elements) Add(value);
        if (stops is null)
        {
            _key.Add(-1);
            _key.Add(solidArgb);
        }
        else
        {
            _key.Add(stops.Count);
            Add(center.X);
            Add(center.Y);
            Add(radius);
            foreach (var stop in stops) { Add(stop.Position); _key.Add(stop.Argb); }
        }
        _key.Add(path.PointCount);
        _key.AddRange(MemoryMarshal.Cast<PointF, int>(path.PathPoints.AsSpan()));
        foreach (var type in path.PathTypes) _key.Add(type);

        g.Flush(FlushIntention.Sync);
        var offset = _key.Count;
        var length = offset + (int)count;
        if (_inputs.Length < length) _inputs = new int[length];
        _key.CopyTo(_inputs);
        Transfer(surface, area, _inputs, offset, write: false);
        var key = _inputs.AsSpan(0, length);
        var pixels = _cache.Find(index, area, 0, key);
        if (pixels is not null)
        {
            Transfer(surface, area, pixels, 0, write: true);
            Hits++;
            return true;
        }

        draw();
        g.Flush(FlushIntention.Sync);
        _cache.Store(index, area, 0, key, (int)count * sizeof(int), () =>
        {
            var result = new int[(int)count];
            Transfer(surface, area, result, 0, write: false);
            return result;
        });
        return true;

        void Add(float value) => _key.Add(BitConverter.SingleToInt32Bits(value));
    }

    private static void Transfer(Bitmap surface, Rectangle area, int[] pixels, int offset, bool write)
    {
        var data = surface.LockBits(area, write ? ImageLockMode.WriteOnly : ImageLockMode.ReadOnly,
            PixelFormat.Format32bppPArgb);
        try
        {
            for (var y = 0; y < area.Height; y++)
            {
                var row = offset + y * area.Width;
                var address = data.Scan0 + y * data.Stride;
                if (write) Marshal.Copy(pixels, row, address, area.Width);
                else Marshal.Copy(address, pixels, row, area.Width);
            }
        }
        finally { surface.UnlockBits(data); }
    }

    internal void Clear()
    {
        _cache.Clear();
        _inputs = [];
        _key.Clear();
        if (_key.Capacity > 65536) _key.TrimExcess();
    }
}
