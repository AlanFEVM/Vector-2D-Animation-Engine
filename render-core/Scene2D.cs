using System.Numerics;

namespace Vector2D.RenderCore;

/// <summary>Camera coordinates and drawing inputs are independent of the editor and its document units.</summary>
public readonly record struct Camera2D(Vector2 Center, Vector2 HalfViewport, float UnitsPerPixel, float Zoom, float Angle)
{
    public float Scale => (1f / UnitsPerPixel) * Zoom;

    public Vector2 Project(Vector2 world)
    {
        var x = (float)(HalfViewport.X + ((double)world.X - Center.X) / UnitsPerPixel * Zoom);
        var y = (float)(HalfViewport.Y + ((double)world.Y - Center.Y) / UnitsPerPixel * Zoom);
        if (Angle == 0) return new(x, y);
        var cos = MathF.Cos(Angle);
        var sin = MathF.Sin(Angle);
        var dx = x - HalfViewport.X;
        var dy = y - HalfViewport.Y;
        return new(HalfViewport.X + dx * cos - dy * sin, HalfViewport.Y + dx * sin + dy * cos);
    }

    public Matrix3x2 Transform(Vector2 position, float rotation) =>
        Matrix3x2.CreateScale(Scale) * Matrix3x2.CreateRotation(rotation + Angle)
        * Matrix3x2.CreateTranslation(Project(position));
}

public readonly record struct PathInstance(Vector2 Position, float Angle, float StrokeWidth);
public readonly record struct SpriteInstance(Vector2 Origin, Vector2 AxisX, Vector2 AxisY);

/// <summary>Conservative broad phase. Any possible overlap requires the original ordered masks.</summary>
public sealed class CoverageIndex
{
    private readonly List<Box> _boxes = [];
    private readonly List<Box> _active = [];
    private readonly record struct Box(float Left, float Top, float Right, float Bottom);

    public void Reset() => _boxes.Clear();
    public void Add(float left, float top, float right, float bottom) =>
        _boxes.Add(new(left, top, right, bottom));

    public bool AreSeparated(float padding)
    {
        _boxes.Sort(static (a, b) => a.Left.CompareTo(b.Left));
        _active.Clear();
        foreach (var box in _boxes)
        {
            if (!(box.Left <= box.Right && box.Top <= box.Bottom)) return false;
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var previous = _active[i];
                if (previous.Right + padding < box.Left)
                {
                    _active[i] = _active[^1];
                    _active.RemoveAt(_active.Count - 1);
                }
                else if (previous.Bottom + padding >= box.Top && box.Bottom + padding >= previous.Top)
                    return false;
            }
            _active.Add(box);
        }
        return true;
    }
}
