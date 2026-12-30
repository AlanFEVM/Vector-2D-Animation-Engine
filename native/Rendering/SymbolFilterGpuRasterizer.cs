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
    private enum ComputePass { Pixels, Lines, FlashTiles }
    // Each entry point has both a full-color and an alpha-only target.
    private static readonly Lazy<byte[]>[] Bytecode = Enum.GetValues<ComputePass>()
        .SelectMany(pass => new[] { LoadShader(pass, false), LoadShader(pass, true) }).ToArray();

    private static Lazy<byte[]> LoadShader(ComputePass pass, bool alphaOnly) => new(() =>
    {
        var assembly = typeof(SymbolFilterGpuRasterizer).Assembly;
        var variant = alphaOnly ? "Alpha" : "Color";
        using var compiled = assembly.GetManifestResourceStream($"SymbolFilters.{pass}.{variant}.cso");
        if (compiled is not null)
        {
            var bytes = new byte[checked((int)compiled.Length)];
            compiled.ReadExactly(bytes);
            return bytes;
        }

        // SDK-less builds retain the same HLSL and compile only on first use.
        using var stream = assembly.GetManifestResourceStream("SymbolFilters.hlsl")
            ?? throw new InvalidOperationException("Missing symbol filter shader.");
        using var reader = new StreamReader(stream);
        return Compile((alphaOnly ? "#define ALPHA_ONLY\n" : "") + reader.ReadToEnd(), pass.ToString());
    });

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private readonly ID3D11ComputeShader?[] _shaders = new ID3D11ComputeShader?[Bytecode.Length];
    private int _boundShader = -1;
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
    internal sealed class ResultEntry(int capacity)
    {
        internal readonly byte[] Input = GC.AllocateUninitializedArray<byte>(capacity),
            Output = GC.AllocateUninitializedArray<byte>(capacity);
        internal int Width, Height;
        internal int Length => Width * Height * 4;
        internal string? GlowLayerId;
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
                || cached.Filters != filters || !bytes.AsSpan(0, cached.Length).SequenceEqual(cached.Input.AsSpan(0, cached.Length))) continue;
            cached.Output.AsSpan(0, cached.Length).CopyTo(bytes);
            _results.RemoveAt(i);
            _results.Add(cached);
            CacheHits++;
            return true;
        }
        return false;
    }

    internal ResultEntry? BeginRaster(byte[] bytes, int width, int height, SymbolFilters filters, float scale, bool cpu,
        string? glowLayerId = null)
    {
        int length = checked(width * height * 4);
        if (_disposed || !CacheResults || length * 2L > CacheByteBudget) return null;
        // A spread drag changes the ROI by a few pixels each step. Give large
        // lights reusable buffer sizes, accounting for the full allocation in
        // the same LRU budget. Only the exact active rectangle is compared.
        int capacity = length;
        if (glowLayerId is not null && length >= 4096)
        {
            int step = 1 << (BitOperations.Log2((uint)length) - 2);
            capacity = (length + step - 1) & -step;
        }
        ResultEntry? entry = null;
        // While scrubbing a single light, recycle its previous radius instead
        // of retaining every intermediate value. The layer ID is an eviction
        // hint only. Raster hits still require the complete byte comparison.
        if (glowLayerId is not null)
        {
            for (int i = _results.Count - 1; i >= 0; i--)
            {
                var previous = _results[i];
                if (previous.Cpu != cpu || previous.Scale != scale || previous.GlowLayerId != glowLayerId
                    || previous.Input.Length != capacity || previous.Filters.Glow == filters.Glow) continue;
                _results.RemoveAt(i);
                entry = previous;
                break;
            }
        }
        long used = _results.Sum(item => (long)item.Input.Length * 2);
        while (_results.Count > 0 && (_results.Count >= 128 || used + capacity * 2L > CacheByteBudget))
        {
            var oldest = _results[0];
            _results.RemoveAt(0);
            used -= oldest.Input.Length * 2L;
            if (oldest.Input.Length == capacity) entry = oldest;
        }
        entry ??= new ResultEntry(capacity);
        entry.Width = width;
        entry.Height = height;
        entry.GlowLayerId = glowLayerId;
        entry.Filters = filters;
        entry.Scale = scale;
        entry.Cpu = cpu;
        bytes.AsSpan(0, length).CopyTo(entry.Input);
        return entry;
    }

    internal void CommitRaster(ResultEntry? entry, byte[] bytes)
    {
        if (entry is null) return;
        bytes.AsSpan(0, entry.Length).CopyTo(entry.Output);
        _results.Add(entry);
    }

    internal bool TryApply(byte[] bytes, int width, int height, SymbolFilters filters, float scale,
        string? glowLayerId = null)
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
            var entry = BeginRaster(bytes, width, height, filters, scale, cpu: false, glowLayerId);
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
            // Preserve very faint alpha through the blur passes feeding the
            // glow. An exponent below one also amplifies sliding-sum drift.
            bool protectGlowTails = filters.Glow is { Enabled: true, QuantizedBlur: false, EffectiveGamma: > 1 };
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
                ApplyQuantized(filters.Glow.QuantizedEffect, directGlow, 1f / filters.Glow.EffectiveGamma);
            else if (kind == SymbolFilterKind.Glow && Visible(filters.Glow.Enabled, filters.Glow.Strength, filters.Glow.Opacity, filters.Glow.ColorArgb))
            {
                var spread = filters.Glow.EffectiveSpread;
                Behind(spread.X, spread.Y, filters.Glow.ColorArgb, filters.Glow.Strength,
                    filters.Glow.Opacity, 0, 0, filters.Glow.Quality, directGlow, 1f / filters.Glow.EffectiveGamma,
                    filters.UsesAdditiveGlow);
            }
            if (kind == SymbolFilterKind.Glow) protectGlowTails = false;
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

                void ApplyQuantized(SymbolFlashFilter item, bool final = false, float inverseGamma = 1)
                {
                    var mask = Blur(current, item.BlurX, item.BlurY, item.Quality, flash: true, alphaOnly: true);
                    // Flash already rounds after each composite, including the last.
                    var target = final ? _output! : Available(current);
                    double angle = item.Angle * Math.PI / 180;
                    double distance = item.Kind == SymbolFlashFilterKind.Shadow ? item.Distance * (double)scale : 0;
                    int options = (item.Inner ? 1 : 0) | (item.Knockout ? 2 : 0) | (item.HideObject ? 4 : 0);
                    var tint = ColorVector(item.ColorArgb); tint.W *= item.Opacity;
                    Dispatch(current, mask, target, new(new(width, height, 7, options), new(inverseGamma, 0, 0, 0), tint,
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
                if (mapped.RowPitch == width * 4)
                    Marshal.Copy(mapped.DataPointer, bytes, 0, width * height * 4);
                else for (int y = 0; y < height; y++)
                    Marshal.Copy(mapped.DataPointer + checked((int)mapped.RowPitch * y), bytes, y * width * 4, width * 4);
            }
            finally { _context.Unmap(_readback!, 0); }
            CompletedApplications++;
            CommitRaster(entry, bytes);
            return true;

            Texture Blur(Texture source, float x, float y, int? quality, bool flash = false, bool alphaOnly = false,
                bool light = false)
            {
                double widthX = flash ? SymbolFilterRasterizer.FlashKernelWidth(x, scale) : 0;
                double widthY = flash ? SymbolFilterRasterizer.FlashKernelWidth(y, scale) : 0;
                var radiusX = flash ? (widthX - 1) / 2 : (double)x * scale / 3;
                var radiusY = flash ? (widthY - 1) / 2 : (double)y * scale / 3;
                var (x1, x2) = light ? SymbolFilterRasterizer.LightRadii(radiusX) : (radiusX, 0d);
                var (y1, y2) = light ? SymbolFilterRasterizer.LightRadii(radiusY) : (radiusY, 0d);
                for (int pass = 0; pass < SymbolFilterValidation.Passes(quality); pass++)
                {
                    if (x1 > 0) Axis((float)x1, false);
                    if (x2 > 0) Axis((float)x2, false);
                    if (y1 > 0) Axis((float)y1, true);
                    if (y2 > 0) Axis((float)y2, true);
                }
                return source;
                void Axis(float radius, bool vertical)
                {
                    var target = Available(source, alphaOnly);
                    int whole = flash ? (int)Math.Ceiling(radius) - 1 : (int)Math.Floor(radius);
                    float fraction = flash ? (float)Math.Floor((radius - whole) * 255) : radius - whole;
                    // Flash rounds every tap to a byte, so integer prefix sums are exact.
                    // Keep the original accumulation order for unquantized float images.
                    var dispatchPass = flash && radius >= 8 ? ComputePass.FlashTiles
                        : radius > 32 ? ComputePass.Lines : ComputePass.Pixels;
                    Dispatch(source, null, target, new(new(width, height, flash ? 6 : 0, vertical ? 1 : 0),
                        new(radius, whole, fraction, 2 * radius + 1),
                        new(0, 0, protectGlowTails ? 1 : 0, source.SingleChannel ? 1 : 0), default), dispatchPass);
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
            void Behind(float x, float y, int argb, float strength, float opacity, float dx, float dy, int? quality,
                bool final = false, float inverseGamma = 1, bool light = false)
            {
                var mask = Blur(current, x, y, quality, alphaOnly: true, light: light);
                var target = final ? _output! : Available(current);
                uint color = (uint)argb;
                // Texture channels deliberately hold BGRA, matching the PArgb bytes.
                var tint = new Vector4((color & 255) / 255f, ((color >> 8) & 255) / 255f, ((color >> 16) & 255) / 255f, opacity * (color >> 24) / 255f);
                Dispatch(current, mask, target, new(new(width, height, 1, final ? 1 : 0),
                    new(inverseGamma, light && SymbolFilterRasterizer.EncodeLightCoverage(filters) ? 1 : 0, 0, 0),
                    tint, new(dx, dy, strength, mask == current ? 1 : 0)));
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
        // This context is private to the filter accelerator. Keep the constant
        // buffer and current shader bound until a switch or ClearState on release.
        _context!.CSSetConstantBuffer(0, _constants);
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

    private void Dispatch(Texture source, Texture? mask, Texture target, Constants constants, ComputePass pass = ComputePass.Pixels)
    {
        int index = 2 * (int)pass + (target.SingleChannel ? 1 : 0);
        if (_boundShader != index)
        {
            var shader = _shaders[index] ??= _device!.CreateComputeShader(Bytecode[index].Value, null);
            _context!.CSSetShader(shader);
            _boundShader = index;
        }
        _context!.UpdateSubresource(in constants, _constants!, 0, 0, 0, null);
        try
        {
            _views[0] = source.View;
            _views[1] = mask?.View!;
            _context.CSSetShaderResources(0, _views);
            _context.CSSetUnorderedAccessView(0, target.Write!, 0);
            uint width = (uint)constants.Bounds.X, height = (uint)constants.Bounds.Y;
            if (pass == ComputePass.Pixels)
                _context.Dispatch((width + 15) / 16, (height + 15) / 16, 1);
            else
            {
                bool vertical = constants.Bounds.W != 0;
                uint length = vertical ? height : width, count = vertical ? width : height;
                if (pass == ComputePass.FlashTiles) _context.Dispatch((length + 255) / 256, count, 1);
                else _context.Dispatch((count + 63) / 64, 1, 1);
            }
        }
        finally
        {
            _views[0] = _views[1] = null!;
            _context.CSSetShaderResources(0, _views);
            _context.CSSetUnorderedAccessView(0, null!, 0);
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
        _boundShader = -1;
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
}
