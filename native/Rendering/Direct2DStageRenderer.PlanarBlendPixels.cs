using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private ID2D1Bitmap1? _planarBlendReadback;
    private int[] _planarBlendBackdrop = [];
    private int[] _planarBlendForeground = [];

    private void ClearPlanarBlendReadback()
    {
        _planarBlendReadback?.Dispose();
        _planarBlendReadback = null;
        _planarBlendBackdrop = [];
        _planarBlendForeground = [];
    }

    private void CompositePlanarBlendPixels(ID2D1DeviceContext context, ID2D1Bitmap1 foreground,
        SymbolFlashColorTransform color, float opacity, LayerBlendMode mode, uint dissolveSeed)
    {
        if (opacity <= 0f) return;
        var backdrop = _planarGroupTarget ?? throw new InvalidOperationException("Planar blend requires an isolated parent.");
        var result = RentPlanarSurface(context);
        var width = _targetSize.Width;
        var height = _targetSize.Height;
        try
        {
            // Direct2D's corresponding modes have different alpha or color formulas.
            // Rasterize the groups on Direct2D and use the shared PArgb operation.
            context.Target = result;
            if (color.Enabled)
            {
                context.Clear(new Color4(0, 0, 0, 0));
                using var effect = CreatePlanarColorMatrix(context, foreground, color, 1f);
                using var output = effect.Output;
                context.DrawImage(output, InterpolationMode.NearestNeighbor);
            }
            var ended = context.EndDraw();
            try
            {
                ended.CheckError();
                _planarBlendReadback ??= context.CreateBitmap(_targetSize, IntPtr.Zero, 0,
                    new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                        Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
                if (_planarBlendBackdrop.Length != width * height)
                {
                    _planarBlendBackdrop = new int[width * height];
                    _planarBlendForeground = new int[width * height];
                }
                Read(backdrop, _planarBlendBackdrop);
                Read(color.Enabled ? result : foreground, _planarBlendForeground);
                Parallel.For(0, height, y =>
                {
                    var offset = y * width;
                    for (var x = 0; x < width; x++)
                    {
                        var index = offset + x;
                        var source = _planarBlendForeground[index];
                        if ((uint)source >> 24 == 0) continue;
                        _planarBlendBackdrop[index] = LayerBlendCompositor.CompositePixel(
                            _planarBlendBackdrop[index], source, mode, opacity, dissolveSeed, x, y);
                    }
                });
                var pin = GCHandle.Alloc(_planarBlendBackdrop, GCHandleType.Pinned);
                try { result.CopyFromMemory(pin.AddrOfPinnedObject(), (uint)(width * 4)).CheckError(); }
                finally { pin.Free(); }
            }
            finally { context.BeginDraw(); }
            _planarGroupTarget = result;
        }
        catch
        {
            context.Target = backdrop;
            ReturnPlanarSurface(result);
            throw;
        }
        ReturnPlanarSurface(backdrop);

        void Read(ID2D1Bitmap1 bitmap, int[] pixels)
        {
            var readback = _planarBlendReadback!;
            readback.CopyFromBitmap(bitmap).CheckError();
            var mapped = readback.Map(MapOptions.Read);
            try
            {
                if (mapped.Pitch == width * 4) Marshal.Copy(mapped.Bits, pixels, 0, pixels.Length);
                else for (var y = 0; y < height; y++)
                    Marshal.Copy(mapped.Bits + (int)mapped.Pitch * y, pixels, width * y, width);
            }
            finally { readback.Unmap(); }
        }
    }
}
