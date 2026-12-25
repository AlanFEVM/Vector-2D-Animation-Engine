using System.Numerics;
using Vortice.Direct2D1;

namespace Vector2D.RenderCore;

/// <summary>Projected outline vertices retain pixel-space widths. A whole-pixel
/// translation preserves coverage. Scale and rotation require new projections.</summary>
public sealed class OutlineList(ID2D1Factory factory, ID2D1DeviceContext target, DisplayList list,
    Camera2D recorded) : IDisposable
{
    private readonly Direct2DList _geometry = new(factory, target, list, 0);

    private Vector2 Offset(Camera2D camera) => camera.Project(recorded.Center) - recorded.HalfViewport;

    public bool CanTranslate(Camera2D camera)
    {
        if (recorded.Zoom != camera.Zoom || recorded.Angle != camera.Angle ||
            recorded.UnitsPerPixel != camera.UnitsPerPixel || recorded.HalfViewport != camera.HalfViewport) return false;
        var offset = Offset(camera);
        return offset.X == MathF.Round(offset.X) && offset.Y == MathF.Round(offset.Y);
    }

    public void Draw(ID2D1DeviceContext context, Camera2D camera, ReadOnlySpan<ID2D1StrokeStyle?> styles)
    {
        if (!CanTranslate(camera)) throw new InvalidOperationException("Outline projection needs rebuilding.");
        _geometry.Draw(context, new Camera2D(Vector2.Zero, Offset(camera), 1, 1, 0), styles);
    }

    public void Dispose() => _geometry.Dispose();
}
