using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace VectorAnimationEngine;

// Owned by one compositor, never shared between foreground/background renderers.
// The isolated group remains compatible with the existing mask/blend pipeline.
// Only its exact content ROI crosses the bus; all filter intermediates stay on GPU.
internal sealed class SymbolFilterGpuRasterizer : IDisposable
{
    private const int MaximumPixels = 4 * 1024 * 1024;
    private static readonly Lazy<byte[]>[] Bytecode =
    [
        new(() => Compile(ShaderSource, "Pixels")),
        new(() => Compile(ShaderSource, "Lines")),
        new(() => Compile("#define ALPHA_ONLY\n" + ShaderSource, "Pixels")),
        new(() => Compile("#define ALPHA_ONLY\n" + ShaderSource, "Lines"))
    ];
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private readonly ID3D11ComputeShader?[] _shaders = new ID3D11ComputeShader?[Bytecode.Length];
    private readonly ID3D11ShaderResourceView[] _views = new ID3D11ShaderResourceView[2];
    private ID3D11Buffer? _constants;
    private Texture? _input, _output;
    // Keep the original color intact while ping-ponging only its alpha. Allocate
    // on demand; even a mixed chain needs at most 2 * (16 + 4) bytes per pixel.
    private readonly Texture?[] _colors = new Texture?[2], _masks = new Texture?[2];
    private ID3D11Texture2D? _readback;
    private int _capacityWidth, _capacityHeight;
    private bool _failed, _disposed;
    // Exact, bounded LRU: alternating symbols must not evict each other every frame.
    private const int CacheByteBudget = 32 * 1024 * 1024;
    private readonly List<ResultEntry> _results = [];
    internal sealed class ResultEntry(int length)
    {
        internal readonly byte[] Input = new byte[length], Output = new byte[length];
        internal int Width, Height;
        internal SymbolFilters Filters;
        internal float Scale;
        internal bool Cpu;
    }
    internal long CompletedApplications { get; private set; }
    internal long CacheHits { get; private set; }
    internal string? AdapterName { get; private set; }
    internal string? LastFailure { get; private set; }
    internal bool CacheResults { get; set; } = true;
    internal bool DeferDeviceCreation { get; set; }

    // Keep CPU and shader rounding separate. A hit must match every source
    // pixel, including transparent padding at the edges of the scratch surface.
    internal bool TryRestoreRaster(byte[] bytes, int width, int height, SymbolFilters filters, float scale, bool cpu)
    {
        if (_disposed) return false;
        for (int i = _results.Count - 1; i >= 0; i--)
        {
            var cached = _results[i];
            if (cached.Cpu != cpu || cached.Width != width || cached.Height != height || cached.Scale != scale
                || cached.Filters != filters || !bytes.AsSpan(0, cached.Input.Length).SequenceEqual(cached.Input)) continue;
            cached.Output.CopyTo(bytes, 0);
            _results.RemoveAt(i);
            _results.Add(cached);
            CacheHits++;
            return true;
        }
        return false;
    }

    internal ResultEntry? BeginRaster(byte[] bytes, int width, int height, SymbolFilters filters, float scale, bool cpu)
    {
        int length = checked(width * height * 4);
        if (_disposed || !CacheResults || length * 2L > CacheByteBudget) return null;
        ResultEntry? entry = null;
        long used = _results.Sum(item => (long)item.Input.Length * 2);
        while (_results.Count > 0 && (_results.Count >= 128 || used + length * 2L > CacheByteBudget))
        {
            var oldest = _results[0];
            _results.RemoveAt(0);
            used -= oldest.Input.Length * 2L;
            if (oldest.Input.Length == length) entry = oldest;
        }
        entry ??= new ResultEntry(length);
        entry.Width = width;
        entry.Height = height;
        entry.Filters = filters;
        entry.Scale = scale;
        entry.Cpu = cpu;
        bytes.AsSpan(0, length).CopyTo(entry.Input);
        return entry;
    }

    internal void CommitRaster(ResultEntry? entry, byte[] bytes)
    {
        if (entry is null) return;
        bytes.AsSpan(0, entry.Output.Length).CopyTo(entry.Output);
        _results.Add(entry);
    }

    internal bool TryApply(byte[] bytes, int width, int height, SymbolFilters filters, float scale)
    {
        // Tiny groups are cheaper on CPU; never call a software D3D driver an accelerator.
        if (_disposed || _failed || DeferDeviceCreation && _device is null || (long)width * height < 4096
            || width > 8192 || height > 8192 || (long)width * height > MaximumPixels
            || Environment.GetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS") == "1"
            || Environment.GetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU") == "1") return false;
        try
        {
            if (TryRestoreRaster(bytes, width, height, filters, scale, cpu: false)) return true;
            EnsureDevice();
            EnsureSurfaces(width, height);
            var entry = BeginRaster(bytes, width, height, filters, scale, cpu: false);
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                _context!.UpdateSubresource(_input!.Resource, 0,
                    new Box(0, 0, 0, width, height, 1), pin.AddrOfPinnedObject(), (uint)(width * 4), 0);
            }
            finally { pin.Free(); }
            Texture current = _input!;
            if (filters.ColorTransform is { Enabled: true } transform)
            {
                var target = Available(current);
                Dispatch(current, null, target, new(new(width, height, 8, 0), default,
                    new(transform.BlueMultiplier, transform.GreenMultiplier, transform.RedMultiplier, transform.AlphaMultiplier ?? 1),
                    new(transform.BlueOffset, transform.GreenOffset, transform.RedOffset, 0)));
                current = target;
            }
            var order = filters.Order ?? SymbolFilterOrder.Default;
            // An isolated glow can write the final bytes directly. Keep the
            // float color target whenever another effect may consume its tails.
            bool directGlow = filters.Glow.Enabled && !filters.Blur.Enabled && !filters.Shadow.Enabled
                && !filters.HasEdgeEffects && filters.AdditionalBlurs?.HasEnabled != true
                && filters.FlashFilters?.HasEnabled != true;
            for (var orderIndex = 0; orderIndex < 6; orderIndex++)
            {
            var kind = order[orderIndex];
            if (kind == SymbolFilterKind.Blur && filters.Blur.Enabled) current = Blur(current, filters.Blur.BlurX, filters.Blur.BlurY, filters.Blur.Quality, filters.Blur.FlashCompatible);
            if (kind == SymbolFilterKind.Blur && filters.AdditionalBlurs is { } chain)
                for (int i = 0; i < chain.Count; i++)
                {
                    var item = chain[i];
                    if (item.Enabled) current = Blur(current, item.BlurX, item.BlurY, item.Quality, item.FlashCompatible);
                }
            if (kind == SymbolFilterKind.Glow && filters.Glow is { Enabled: true, QuantizedBlur: true })
                ApplyQuantized(filters.Glow.QuantizedEffect, directGlow);
            else if (kind == SymbolFilterKind.Glow && Visible(filters.Glow.Enabled, filters.Glow.Strength, filters.Glow.Opacity, filters.Glow.ColorArgb))
                Behind(filters.Glow.BlurX, filters.Glow.BlurY, filters.Glow.ColorArgb, filters.Glow.Strength, filters.Glow.Opacity, 0, 0, filters.Glow.Quality, directGlow);
            if (kind == SymbolFilterKind.Shadow && filters.Shadow is { Enabled: true, QuantizedBlur: true })
                ApplyQuantized(filters.Shadow.QuantizedEffect);
            else if (kind == SymbolFilterKind.Shadow && Visible(filters.Shadow.Enabled, filters.Shadow.Strength, filters.Shadow.Opacity, filters.Shadow.ColorArgb))
            {
                var angle = filters.Shadow.Angle * (Math.PI / 180);
                var distance = (double)filters.Shadow.Distance * scale;
                Behind(filters.Shadow.BlurX, filters.Shadow.BlurY, filters.Shadow.ColorArgb, filters.Shadow.Strength, filters.Shadow.Opacity,
                    (float)(Math.Cos(angle) * distance), (float)(Math.Sin(angle) * distance), filters.Shadow.Quality);
            }
            if (kind == SymbolFilterKind.Bevel) Edge(filters.Bevel, 3);
            if (kind == SymbolFilterKind.GradientBevel) Edge(filters.GradientBevel, 4);
            if (kind == SymbolFilterKind.GradientGlow) Edge(filters.GradientGlow, 5);
            }
            if (filters.FlashFilters is { } flash)
                for (int i = 0; i < flash.Count; i++)
                {
                    var item = flash[i];
                    if (!item.Enabled) continue;
                    if (item.Kind == SymbolFlashFilterKind.AdjustColor)
                    {
                        var (blue, green, red) = SymbolFilterRasterizer.FlashAdjustmentRows(item);
                        var adjusted = Available(current);
                        Dispatch(current, null, adjusted, new(new(width, height, 9, 0), blue, green, red));
                        current = adjusted;
                        continue;
                    }
                    if (item.Kind == SymbolFlashFilterKind.Blur)
                    {
                        current = Blur(current, item.BlurX, item.BlurY, item.Quality, true);
                        continue;
                    }
                    ApplyQuantized(item, i == flash.Count - 1);
                }

                void ApplyQuantized(SymbolFlashFilter item, bool final = false)
                {
                    var mask = Blur(current, item.BlurX, item.BlurY, item.Quality, flash: true, alphaOnly: true);
                    // Flash already rounds after each composite, including the last.
                    var target = final ? _output! : Available(current);
                    double angle = item.Angle * Math.PI / 180;
                    double distance = item.Kind == SymbolFlashFilterKind.Shadow ? item.Distance * (double)scale : 0;
                    int options = (item.Inner ? 1 : 0) | (item.Knockout ? 2 : 0) | (item.HideObject ? 4 : 0);
                    var tint = ColorVector(item.ColorArgb); tint.W *= item.Opacity;
                    Dispatch(current, mask, target, new(new(width, height, 7, options), default, tint,
                        new((float)(Math.Cos(angle) * distance), (float)(Math.Sin(angle) * distance), item.Strength, mask == current ? 1 : 0)));
                    current = target;
                }
            if (current != _output)
                Dispatch(current, null, _output!, new(new(width, height, 2, 0), default, default, default));
            _context!.CopySubresourceRegion(_readback!, 0, 0, 0, 0, _output!.Resource, 0, new Box(0, 0, 0, width, height, 1));
            var mapped = _context.Map(_readback!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                // Commit only after every dispatch/readback succeeds. The CPU fallback
                // rereads the bitmap if any part of the readback fails.
                for (int y = 0; y < height; y++)
                    Marshal.Copy(mapped.DataPointer + checked((int)mapped.RowPitch * y), bytes, y * width * 4, width * 4);
            }
            finally { _context.Unmap(_readback!, 0); }
            CompletedApplications++;
            CommitRaster(entry, bytes);
            return true;

            Texture Blur(Texture source, float x, float y, int? quality, bool flash = false, bool alphaOnly = false)
            {
                double widthX = flash ? SymbolFilterRasterizer.FlashKernelWidth(x, scale) : 0;
                double widthY = flash ? SymbolFilterRasterizer.FlashKernelWidth(y, scale) : 0;
                for (int pass = 0; pass < SymbolFilterValidation.Passes(quality); pass++)
                {
                    if (flash ? widthX > 1 : x > 0) Axis(flash ? (float)((widthX - 1) / 2) : (float)((double)x * scale / 3), false);
                    if (flash ? widthY > 1 : y > 0) Axis(flash ? (float)((widthY - 1) / 2) : (float)((double)y * scale / 3), true);
                }
                return source;
                void Axis(float radius, bool vertical)
                {
                    var target = Available(source, alphaOnly);
                    int whole = flash ? (int)Math.Ceiling(radius) - 1 : (int)Math.Floor(radius);
                    float fraction = flash ? (float)Math.Floor((radius - whole) * 255) : radius - whole;
                    Dispatch(source, null, target, new(new(width, height, flash ? 6 : 0, vertical ? 1 : 0),
                        new(radius, whole, fraction, 2 * radius + 1), new(0, 0, 0, source.SingleChannel ? 1 : 0), default), radius > 32);
                    source = target;
                }
            }
            void Edge(SymbolEdgeFilter filter, int mode)
            {
                if (!filter.Enabled || filter.Strength == 0 || filter.Opacity == 0) return;
                var mask = Blur(current, filter.BlurX, filter.BlurY, filter.Quality, alphaOnly: true);
                var target = Available(current);
                double angle = filter.Angle * Math.PI / 180;
                double distance = (double)filter.Distance * scale;
                var stops = mode != 3 ? filter.GradientStops : null;
                Dispatch(current, mask, target, new(new(width, height, mode, 0),
                    new(filter.Opacity, stops?.Count ?? 0, 0, 0), ColorVector(filter.StartColorArgb),
                    new((float)(Math.Cos(angle) * distance), (float)(Math.Sin(angle) * distance), filter.Strength, mask == current ? 1 : 0),
                    ColorVector(filter.EndColorArgb), GradientConstants.Create(stops)));
                current = target;
            }
            void Behind(float x, float y, int argb, float strength, float opacity, float dx, float dy, int? quality, bool final = false)
            {
                var mask = Blur(current, x, y, quality, alphaOnly: true);
                var target = final ? _output! : Available(current);
                uint color = (uint)argb;
                // Texture channels deliberately hold BGRA, matching the PArgb bytes.
                var tint = new Vector4((color & 255) / 255f, ((color >> 8) & 255) / 255f, ((color >> 16) & 255) / 255f, opacity * (color >> 24) / 255f);
                Dispatch(current, mask, target, new(new(width, height, 1, final ? 1 : 0), default, tint, new(dx, dy, strength, mask == current ? 1 : 0)));
                current = target;
            }
        }
        catch (Exception exception)
        {
            LastFailure = exception.Message;
            AppLog.Warn($"GPU symbol filters unavailable; using CPU filters: {exception.Message}");
            _failed = true;
            ReleaseResources();
            return false;
        }
    }

    private static Vector4 ColorVector(int argb)
    {
        uint color = (uint)argb;
        return new((color & 255) / 255f, ((color >> 8) & 255) / 255f,
            ((color >> 16) & 255) / 255f, (color >> 24) / 255f);
    }

    private static bool Visible(bool enabled, float strength, float opacity, int argb)
        => enabled && strength > 0 && opacity > 0 && ((uint)argb >> 24) != 0;
    private Texture Available(Texture source, bool alphaOnly = false)
    {
        var pair = alphaOnly ? _masks : _colors;
        return pair[source == pair[0] ? 1 : 0] ??= new Texture(_device!, _capacityWidth, _capacityHeight,
            alphaOnly ? Format.R32_Float : Format.R32G32B32A32_Float, true);
    }

    private void EnsureDevice()
    {
        if (_device is not null) return;
        // Match the Stage preference on hybrid laptops; default D3D creation
        // often selects the integrated adapter even when a faster GPU exists.
        using (var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>())
        {
            using var preference = factory.QueryInterfaceOrNull<IDXGIFactory6>();
            for (uint index = 0; ; index++)
            {
                IDXGIAdapter1? adapter;
                var result = preference is not null
                    ? preference.EnumAdapterByGpuPreference(index, GpuPreference.HighPerformance, out adapter)
                    : factory.EnumAdapters1(index, out adapter);
                if (result.Failure || adapter is null) break;
                using (adapter)
                {
                    if ((adapter.Description1.Flags & AdapterFlags.Software) != 0) continue;
                    result = D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None,
                        new[] { FeatureLevel.Level_11_0 }, out _device, out _, out _context);
                    if (result.Success) break;
                    _context?.Dispose(); _context = null;
                    _device?.Dispose(); _device = null;
                }
            }
        }
        if (_device is null)
            D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.None,
                new[] { FeatureLevel.Level_11_0 }, out _device, out _, out _context).CheckError();
        using (var dxgi = _device!.QueryInterface<IDXGIDevice>())
        using (var adapter = dxgi.GetAdapter()) AdapterName = adapter.Description.Description;
        _constants = _device.CreateBuffer(new Constants[1], BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0, 0);
    }

    private void EnsureSurfaces(int width, int height)
    {
        if (_input is not null && width <= _capacityWidth && height <= _capacityHeight
            && (long)_capacityWidth * _capacityHeight <= Math.Max(65536L, (long)width * height * 4)) return;
        ReleaseSurfaces();
        _capacityWidth = (width + 63) / 64 * 64;
        _capacityHeight = (height + 63) / 64 * 64;
        if ((long)_capacityWidth * _capacityHeight > MaximumPixels)
        { _capacityWidth = width; _capacityHeight = height; }
        _input = new Texture(_device!, _capacityWidth, _capacityHeight, Format.R8G8B8A8_UNorm, false);
        _output = new Texture(_device!, _capacityWidth, _capacityHeight, Format.R8G8B8A8_UNorm, true);
        _readback = _device!.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm,
            (uint)_capacityWidth, (uint)_capacityHeight, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read, 1, 0, ResourceOptionFlags.None));
    }

    private void Dispatch(Texture source, Texture? mask, Texture target, Constants constants, bool lines = false)
    {
        int index = (target.SingleChannel ? 2 : 0) + (lines ? 1 : 0);
        var shader = _shaders[index] ??= _device!.CreateComputeShader(Bytecode[index].Value, null);
        _context!.UpdateSubresource(in constants, _constants!, 0, 0, 0, null);
        _context.CSSetShader(shader);
        _context.CSSetConstantBuffer(0, _constants!);
        try
        {
            _views[0] = source.View;
            _views[1] = mask?.View!;
            _context.CSSetShaderResources(0, _views);
            _context.CSSetUnorderedAccessView(0, target.Write!, 0);
            if (lines) _context.Dispatch((uint)(((constants.Bounds.W == 0 ? constants.Bounds.Y : constants.Bounds.X) + 63) / 64), 1, 1);
            else _context.Dispatch((uint)((constants.Bounds.X + 15) / 16), (uint)((constants.Bounds.Y + 15) / 16), 1);
        }
        finally
        {
            _views[0] = _views[1] = null!;
            _context.CSSetShaderResources(0, _views);
            _context.CSSetUnorderedAccessView(0, null!, 0);
            _context.CSSetConstantBuffer(0, null!);
            _context.CSSetShader(null!);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Constants(Vector4 Bounds, Vector4 Kernel, Vector4 Color, Vector4 Effect, Vector4 EndColor = default, GradientConstants Gradient = default);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct GradientConstants(Vector4 Color0, Vector4 Color1, Vector4 Color2, Vector4 Color3, Vector4 Color4, Vector4 Color5, Vector4 Color6, Vector4 Color7, Vector4 Color8, Vector4 Color9, Vector4 Color10, Vector4 Color11, Vector4 Color12, Vector4 Color13, Vector4 Color14, Vector4 Color15, Vector4 Offset0, Vector4 Offset1, Vector4 Offset2, Vector4 Offset3)
    {
        internal static GradientConstants Create(SymbolGradientStops? stops)
        {
            Vector4 Color(int i) => stops is not null && i < stops.Count ? SymbolGradientStops.LinearPremultiplied(stops[i].ColorArgb) : default;
            float Offset(int i) => stops is not null && i < stops.Count ? stops[i].Offset : 1;
            return new(Color(0),
                Color(1),
                Color(2),
                Color(3),
                Color(4),
                Color(5),
                Color(6),
                Color(7),
                Color(8),
                Color(9),
                Color(10),
                Color(11),
                Color(12),
                Color(13),
                Color(14),
                Color(15),
                new(Offset(0), Offset(1), Offset(2), Offset(3)),
                new(Offset(4), Offset(5), Offset(6), Offset(7)),
                new(Offset(8), Offset(9), Offset(10), Offset(11)),
                new(Offset(12), Offset(13), Offset(14), Offset(15)));
        }
    }

    private sealed class Texture : IDisposable
    {
        internal readonly ID3D11Texture2D Resource;
        internal readonly ID3D11ShaderResourceView View;
        internal readonly ID3D11UnorderedAccessView? Write;
        internal readonly bool SingleChannel;
        internal Texture(ID3D11Device device, int width, int height, Format format, bool writable)
        {
            SingleChannel = format == Format.R32_Float;
            Resource = device.CreateTexture2D(new Texture2DDescription(format, (uint)width, (uint)height, 1, 1,
                BindFlags.ShaderResource | (writable ? BindFlags.UnorderedAccess : BindFlags.None), ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None));
            try
            {
                View = device.CreateShaderResourceView(Resource, null);
                try { if (writable) Write = device.CreateUnorderedAccessView(Resource, null); }
                catch { View.Dispose(); throw; }
            }
            catch { Resource.Dispose(); throw; }
        }
        public void Dispose() { Write?.Dispose(); View.Dispose(); Resource.Dispose(); }
    }
    private void ReleaseSurfaces()
    {
        _readback?.Dispose(); _readback = null;
        _input?.Dispose(); _input = null;
        _output?.Dispose(); _output = null;
        foreach (var item in _colors) item?.Dispose();
        foreach (var item in _masks) item?.Dispose();
        Array.Clear(_colors);
        Array.Clear(_masks);
    }
    private void ReleaseResources()
    {
        _results.Clear();
        _context?.ClearState();
        ReleaseSurfaces();
        _constants?.Dispose(); _constants = null;
        foreach (var item in _shaders) item?.Dispose();
        Array.Clear(_shaders);
        _context?.Dispose(); _context = null;
        _device?.Dispose(); _device = null;
    }
    public void Dispose() { if (_disposed) return; _disposed = true; ReleaseResources(); }

    private static byte[] Compile(string source, string entry)
    {
        var sourceBytes = Encoding.UTF8.GetBytes(source);
        IntPtr code = IntPtr.Zero;
        IntPtr errors = IntPtr.Zero;
        try
        {
            var hr = D3DCompile(
                sourceBytes,
                (UIntPtr)sourceBytes.Length,
                "SymbolFilters.hlsl",
                IntPtr.Zero,
                IntPtr.Zero,
                entry,
                "cs_5_0",
                (1u << 11) | (3u << 14),
                0,
                out code,
                out errors);
            if (hr < 0)
            {
                var message = errors == IntPtr.Zero
                    ? $"HRESULT 0x{hr:X8}"
                    : Marshal.PtrToStringAnsi(BlobPointer(errors)) ?? $"HRESULT 0x{hr:X8}";
                throw new InvalidOperationException(
                    $"The GPU filter compute shader failed to compile: {message}");
            }

            var pointer = BlobPointer(code);
            var length = checked((int)BlobSize(code));
            var bytecode = new byte[length];
            Marshal.Copy(pointer, bytecode, 0, length);
            return bytecode;
        }
        finally
        {
            ReleaseBlob(code);
            ReleaseBlob(errors);
        }
    }

    private static IntPtr BlobPointer(IntPtr blob)
    {
        if (blob == IntPtr.Zero) return IntPtr.Zero;
        var vtable = Marshal.ReadIntPtr(blob);
        var address = Marshal.ReadIntPtr(vtable, 3 * IntPtr.Size);
        var getPointer = Marshal.GetDelegateForFunctionPointer<GetBlobPointer>(address);
        return getPointer(blob);
    }

    private static UIntPtr BlobSize(IntPtr blob)
    {
        if (blob == IntPtr.Zero) return UIntPtr.Zero;
        var vtable = Marshal.ReadIntPtr(blob);
        var address = Marshal.ReadIntPtr(vtable, 4 * IntPtr.Size);
        var getSize = Marshal.GetDelegateForFunctionPointer<GetBlobSize>(address);
        return getSize(blob);
    }

    private static void ReleaseBlob(IntPtr blob)
    {
        if (blob == IntPtr.Zero) return;
        var vtable = Marshal.ReadIntPtr(blob);
        var address = Marshal.ReadIntPtr(vtable, 2 * IntPtr.Size);
        var release = Marshal.GetDelegateForFunctionPointer<ReleaseComObject>(address);
        _ = release(blob);
    }


    [DllImport("d3dcompiler_47.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int D3DCompile(
        byte[] sourceData,
        UIntPtr sourceDataSize,
        [MarshalAs(UnmanagedType.LPStr)] string sourceName,
        IntPtr defines,
        IntPtr include,
        [MarshalAs(UnmanagedType.LPStr)] string entryPoint,
        [MarshalAs(UnmanagedType.LPStr)] string target,
        uint flags1,
        uint flags2,
        out IntPtr code,
        out IntPtr errorMessages);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr GetBlobPointer(IntPtr blob);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate UIntPtr GetBlobSize(IntPtr blob);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ReleaseComObject(IntPtr blob);


    private const string ShaderSource = """
        cbuffer Settings : register(b0) { float4 bounds; float4 kernel; float4 tint; float4 effect; float4 endTint; float4 stopColors[16]; float4 stopOffsets[4]; };
        Texture2D<float4> source : register(t0);
        Texture2D<float4> mask : register(t1);
        #ifdef ALPHA_ONLY
        #define TEXEL float
        #else
        #define TEXEL float4
        #endif
        RWTexture2D<TEXEL> target : register(u0);
        TEXEL Read(int2 p) {
            if (any(p < 0) || any(p >= (int2)bounds.xy)) return 0;
            float4 v = source.Load(int3(p, 0));
            #ifdef ALPHA_ONLY
            // First axis reads the original alpha. Later axes read R32_FLOAT.
            return tint.w != 0 ? v.x : v.w;
            #else
            return float4(min(v.xyz, v.www), v.w);
            #endif
        }
        float Alpha(int2 p) {
            if (any(p < 0) || any(p >= (int2)bounds.xy)) return 0;
            // When neither axis ran, the original RGBA image is still the mask.
            float4 v = mask.Load(int3(p, 0));
            return effect.w != 0 ? v.w : v.x;
        }
        float SampleAlpha(float2 q) {
            int2 a = (int2)floor(q); float2 f = q - a;
            return lerp(lerp(Alpha(a), Alpha(a+int2(1,0)), f.x), lerp(Alpha(a+int2(0,1)), Alpha(a+1), f.x), f.y);
        }
        float PlacedAlpha(int2 p) {
            float alpha = 0;
            [branch] if (all(effect.xy == 0)) alpha = Alpha(p);
            else alpha = SampleAlpha((float2)p - effect.xy);
            return alpha;
        }
        float4 PackColor(float4 value) {
            // Match CPU half-up rounding, including premultiplied channel bounds.
            value = floor(saturate(value) * 255 + 0.5) / 255;
            return float4(min(value.xyz, value.www), value.w);
        }
        float Offset(uint i) { return stopOffsets[i / 4u][i % 4u]; }
        float3 EncodeLinear(float3 v) {
            float3 encoded = 1.055 * pow(max(v, 0), 1.0 / 2.4) - 0.055;
            return v <= 0.0031308 ? v * 12.92 : encoded;
        }
        float4 Gradient(float t) {
            int count = (int)kernel.y;
            float4 color = stopColors[count - 1];
            if (t < Offset(0)) color = stopColors[0];
            else for (int i = 1; i < count; i++) {
                if (t >= Offset(i)) continue;
                color = lerp(stopColors[i - 1], stopColors[i], saturate((t - Offset(i - 1)) / max(1e-10, Offset(i) - Offset(i - 1))));
                break;
            }
            return float4(color.w > 0 ? EncodeLinear(color.xyz / max(color.w, 1e-10)) : 0, color.w);
        }
        [numthreads(16,16,1)]
        void Pixels(uint3 id : SV_DispatchThreadID) {
            int2 p = id.xy;
            if (any(p >= (int2)bounds.xy)) return;
            if (bounds.z == 0 || bounds.z == 6) {
                int2 axis = bounds.w == 0 ? int2(1,0) : int2(0,1);
                bool flash = bounds.z == 6;
                int radius = flash ? (int)kernel.y : (int)floor(kernel.x);
                float fraction = flash ? kernel.z : kernel.x - radius;
                TEXEL value = 0;
                for (int i = -radius; i <= radius; i++)
                    value += flash ? floor(Read(p + axis * i) * 255 + 0.5) : Read(p + axis * i);
                TEXEL edge = Read(p - axis * (radius + 1));
                TEXEL other = Read(p + axis * (radius + 1));
                if (flash) value = saturate(floor((value * 255 + fraction * (floor(edge * 255 + 0.5) + floor(other * 255 + 0.5))) / (255 * kernel.w)) / 255);
                else value = saturate((value + fraction * (edge + other)) / (2 * kernel.x + 1));
                target[p] = value;
                return;
            }
            #ifndef ALPHA_ONLY
            float4 value = Read(p);
            if (bounds.z == 1) {
                float alpha = PlacedAlpha(p);
                float behind = saturate(alpha * effect.z) * tint.w * (1 - value.w);
                value += float4(tint.xyz, 1) * behind;
                if (bounds.w != 0) value = PackColor(value);
            } else if (bounds.z == 7) {
                int options = (int)bounds.w;
                bool inner = (options & 1) != 0;
                bool knockout = (options & 2) != 0;
                bool hide = (options & 4) != 0;
                float alpha = PlacedAlpha(p);
                float coverage = saturate((inner ? 1 - alpha : alpha) * effect.z * tint.w);
                float added = coverage * (inner ? value.w : hide ? 1 : 1 - value.w);
                float keep = knockout || hide ? 0 : inner ? 1 - coverage : 1;
                value = PackColor(value * keep + float4(tint.xyz, 1) * added);
            } else if (bounds.z == 8) {
                value.xyz = value.w > 0 ? saturate(value.xyz / value.w * tint.xyz + effect.xyz) * value.w : 0;
                value *= tint.w;
            } else if (bounds.z == 9) {
                value.xyz = clamp(float3(dot(kernel, value), dot(tint, value), dot(effect, value)), 0, value.www);
            } else if (bounds.z >= 3) {
                bool glow = bounds.z == 5;
                float signal = glow ? Alpha(p) : SampleAlpha((float2)p + effect.xy) - SampleAlpha((float2)p - effect.xy);
                float t = glow ? saturate(signal) : bounds.z == 4 ? (signal + 1) * 0.5 : signal >= 0 ? 1 : 0;
                float4 color = kernel.y >= 2 ? Gradient(t) : lerp(tint, endTint, t);
                float alpha = saturate(abs(signal) * effect.z) * kernel.x * color.w;
                alpha *= glow ? 1 - value.w : value.w;
                float keep = glow ? 1 : 1 - alpha / max(value.w, 1e-10);
                value.xyz = value.xyz * keep + color.xyz * alpha;
                if (glow) value.w += alpha;
            } else {
                value = PackColor(value);
            }
            target[p] = value;
            #endif
        }
        // Large radii use sliding sums, so cost stays O(area), not O(area*radius).
        [numthreads(64,1,1)]
        void Lines(uint3 id : SV_DispatchThreadID) {
            bool vertical = bounds.w != 0;
            int length = vertical ? bounds.y : bounds.x;
            int count = vertical ? bounds.x : bounds.y;
            if (id.x >= (uint)count) return;
            int2 axis = vertical ? int2(0,1) : int2(1,0);
            int2 start = vertical ? int2(id.x,0) : int2(0,id.x);
            bool flash = bounds.z == 6;
            int radius = flash ? (int)kernel.y : (int)floor(kernel.x);
            float fraction = flash ? kernel.z : kernel.x - radius;
            TEXEL sum = 0;
            for (int i=0; i<=min(radius,length-1); i++)
                sum += flash ? floor(Read(start+axis*i) * 255 + 0.5) : Read(start+axis*i);
            for (int pos=0; pos<length; pos++) {
                TEXEL edge = Read(start+axis*(pos-radius-1));
                TEXEL other = Read(start+axis*(pos+radius+1));
                TEXEL value = flash
                    ? floor((sum * 255 + fraction * (floor(edge * 255 + 0.5) + floor(other * 255 + 0.5))) / (255 * kernel.w)) / 255
                    : (sum + fraction * (edge + other)) / (2*kernel.x+1);
                target[start+axis*pos] = saturate(value);
                TEXEL leaving = Read(start+axis*(pos-radius));
                sum -= flash ? floor(leaving * 255 + 0.5) : leaving;
                sum += flash ? floor(other * 255 + 0.5) : other;
            }
        }
        """;
}
