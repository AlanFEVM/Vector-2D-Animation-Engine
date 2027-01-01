using System.Numerics;
using Vector2D.RenderCore;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Color4 = Vortice.Mathematics.Color4;
using SizeI = Vortice.Mathematics.SizeI;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    // Cache only contiguous source-over runs. Host art and live outlines stay in
    // painter order. The mesh key owns the lifetime of every entry, including poses.
    private sealed record MeshPanSurface(ID2D1Bitmap1 Image, Vector2 Origin);
    private readonly Dictionary<int, MeshPanSurface> _meshPanSurfaces = [];
    private (float Zoom, Size Size, float Rotation) _meshPanView;
    internal long MeshPanReuses { get; private set; }

    private void ClearMeshPanSurfaces()
    {
        foreach (var surface in _meshPanSurfaces.Values) surface.Image.Dispose();
        _meshPanSurfaces.Clear();
        _meshPanView = default;
    }

    private void ClearMeshPanPartition(bool host)
    {
        foreach (int id in _meshPanSurfaces.Keys.Where(id => (id < 0) == host).ToArray())
        {
            _meshPanSurfaces[id].Image.Dispose();
            _meshPanSurfaces.Remove(id);
        }
    }

    private bool TryDrawMeshPanSurface(StageControl stage, Matrix3x2 camera,
        List<MeshRun> runs, int start, int end, GpuTriangleStream stream, int key)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var context = _gpuDevice!.Context;
        // A turned symbol fixes the parent's rotation for the gesture. Reuse
        // only exact integer translations with the same camera basis.
        var reference = ReferenceEquals(stage, _compositedSymbolReference);
        if (stage.PlaybackActive || stage.SmoothZoomActive || stage.PlanarCanvasRotation != 0 && !reference
            || reference && _zoomingSymbolReference
            || (_isolatedMeshFrame && stage.VectorZoomFrame)
            || (key >= 0 && stage.VectorTransformPreviewActive && stage.Capture)
            || context.Transform != Matrix3x2.Identity || stage.SymbolEditingReference is not null) return false;
        var view = (stage.Zoom, stage.ClientSize, stage.PlanarCanvasRotation);
        if (_meshPanView != view)
        {
            ClearMeshPanSurfaces();
            _meshPanView = view;
        }
        int margin = Math.Clamp(stage.Width / 6, 64, 256);
        int width = stage.Width + 2 * margin, height = stage.Height + 2 * margin;
        if (_meshPanSurfaces.TryGetValue(key, out var cached))
        {
            var delta = camera.Translation - cached.Origin;
            float x = MathF.Round(delta.X), y = MathF.Round(delta.Y);
            // Repeated world-space float updates accumulate rounding even when each
            // mouse delta is integral. Stay below half a D3D11 subpixel (1/256 px).
            const float tolerance = 1f / 1024;
            if (MathF.Abs(delta.X - x) > tolerance || MathF.Abs(delta.Y - y) > tolerance) return false;
            if (MathF.Abs(x) <= margin && MathF.Abs(y) <= margin)
            {
                Present(cached.Image, margin - x, margin - y);
                MeshPanReuses++;
                return true;
            }
        }
        // Do not grow the working set for a transient wheel zoom or a large target.
        if ((long)width * height * 4 * (_meshPanSurfaces.Count + (cached is null ? 1 : 0)) > MaxIntegerPanBitmapBytes
            || (long)(width + 2 * _meshPadding) * (height + 2 * _meshPadding) > 5_000_000
            || width > MaxIntegerPanBitmapExtent || height > MaxIntegerPanBitmapExtent) return false;
        using var previous = context.Target;
        var image = cached?.Image ?? context.CreateBitmap(new SizeI(width, height), IntPtr.Zero, 0,
            new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));
        _meshPanSurfaces.Remove(key);
        try
        {
            context.Target = image;
            context.Clear(new Color4(0, 0, 0, 0));
            var local = camera;
            local.Translation += new Vector2(margin);
            DrawMeshRuns(stage, local, runs, start, end, new Rectangle(0, 0, width, height), stream);
            _meshPanSurfaces.Add(key, new(image, camera.Translation));
        }
        catch
        {
            image.Dispose();
            throw;
        }
        finally { context.Target = previous; }
        Present(image, margin, margin);
        return true;

        void Present(ID2D1Bitmap1 source, float x, float y) =>
            context.DrawBitmap(source, Rect(0, 0, stage.Width, stage.Height), 1,
                BitmapInterpolationMode.NearestNeighbor, Rect(x, y, stage.Width, stage.Height));
    }
}
