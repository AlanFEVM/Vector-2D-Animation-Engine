using Vortice.Direct2D1;
using Vortice.DXGI;

namespace VectorAnimationEngine;

// Each monitor window owns a swap chain on the Stage renderer's device.
internal sealed class ShotPreviewGpuOutput : IDisposable
{
    private readonly IDXGISwapChain1 _swapChain;
    private readonly ID2D1Bitmap1 _target;

    internal ShotPreviewGpuOutput(StageGpuDevice device, IntPtr window, Size size)
    {
        Window = window;
        Size = size;
        using var dxgi = device.Device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgi.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        var description = new SwapChainDescription1((uint)size.Width, (uint)size.Height,
            Format.B8G8R8A8_UNorm, false, Usage.RenderTargetOutput, 2, Scaling.Stretch,
            SwapEffect.FlipDiscard, Vortice.DXGI.AlphaMode.Ignore, SwapChainFlags.None);
        _swapChain = factory.CreateSwapChainForHwnd(device.Device, window, description, null, null!);
        try
        {
            using var surface = _swapChain.GetBuffer<IDXGISurface>(0);
            _target = device.Context.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore),
                96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw));
        }
        catch { _swapChain.Dispose(); throw; }
    }

    internal IntPtr Window { get; }
    internal Size Size { get; }
    internal ID2D1Bitmap1 Target => _target;

    internal void Present() => _swapChain.Present(0, PresentFlags.None).CheckError();

    public void Dispose()
    {
        _target.Dispose();
        _swapChain.Dispose();
    }
}
