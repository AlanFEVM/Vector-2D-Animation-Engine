using System.Drawing;

namespace Vector2D.RenderCore;

/// <summary>Pixel regions for an isolated, finite-support effect in viewport coordinates.
/// Only the result may be cropped to the viewport. The source may be outside it.</summary>
public readonly record struct IsolatedPass(Rectangle Source, Rectangle Scratch, Rectangle Output)
{
    public static IsolatedPass Plan(Rectangle source, Rectangle surface, Rectangle? output,
        int left, int top, int right, int bottom)
    {
        source.Intersect(surface);
        if (source.Width <= 0 || source.Height <= 0) return default;
        var scratch = Rectangle.FromLTRB(
            (int)Math.Max(surface.Left, (long)source.Left - left),
            (int)Math.Max(surface.Top, (long)source.Top - top),
            (int)Math.Min(surface.Right, (long)source.Right + right),
            (int)Math.Min(surface.Bottom, (long)source.Bottom + bottom));
        return new(source, scratch, output is { } clip ? Rectangle.Intersect(scratch, clip) : scratch);
    }
}
