using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private MeshFilterPass? _meshFilterPass;

    private void ClearMeshFilters()
    {
        _meshFilterPass?.Dispose();
        _meshFilterPass = null;
    }

    private bool CanDrawMeshFilter(SymbolFilters filters) =>
        _gpuDevice is not null && filters.IsValid && filters.HasEnabled
        && !filters.Shadow.Enabled && !filters.HasEdgeEffects && !filters.UsesAdditiveGlow
        && filters.FlashFilters?.HasEnabled != true && filters.AdditionalBlurs?.HasEnabled != true
        && (!filters.Blur.Enabled || filters.Blur.FlashCompatible)
        && (!filters.Glow.Enabled || filters.Glow is { QuantizedBlur: true, Inner: false, Knockout: false })
        && Environment.GetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS") != "1";

    private bool TryReplayMeshFilter(ID2D1DeviceContext context, MeshRun run, Matrix3x2 local,
        float zoom, System.Drawing.Rectangle area)
    {
        for (var node = _filterTiles.First; node is not null; node = node.Next)
        {
            if (node.Value is not MeshTile tile || !ReferenceEquals(tile.Run, run)
                || tile.Pose != run.PoseRevision || tile.Local != local || tile.Zoom != zoom
                || tile.Area.Size != area.Size || tile.Pixels is null) continue;
            context.DrawBitmap(tile.Pixels, Rect(area.X, area.Y, area.Width, area.Height), 1,
                BitmapInterpolationMode.NearestNeighbor, Rect(0, 0, area.Width, area.Height));
            TouchFilterTile(node);
            return true;
        }
        return false;
    }

    private void DrawMeshFilter(ID2D1DeviceContext context, ID2D1Bitmap bitmap,
        MeshRun run, Matrix3x2 local, float zoom, System.Drawing.Rectangle area)
    {
        var filters = run.Filter;
        if (!CanDrawMeshFilter(filters) || bitmap is not ID2D1Bitmap1 source)
            throw new NotSupportedException("Unsupported retained filter or input surface.");
        _meshFilterPass ??= new MeshFilterPass(_gpuDevice!);
        // A previous group can still be queued for D2D sampling from our scratch targets.
        context.Flush(out _, out _);
        FilterRasterBuilds++;
        var result = _meshFilterPass.Apply(source, filters, zoom, area.Width, area.Height);
        // Apply returns a reusable scratch surface. Retain only its active pixels
        // on the same device, without a synchronous GPU-to-CPU readback.
        var bytes = 4L * area.Width * area.Height;
        if (bytes <= FilterTileBudget)
        {
            var copy = context.CreateBitmap(new SizeI(area.Width, area.Height), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                    Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.None));
            try
            {
                var status = copy.CopyFromBitmap(System.Drawing.Point.Empty, result,
                    new System.Drawing.Rectangle(System.Drawing.Point.Empty, area.Size));
                if (status.Success)
                {
                    StoreFilterTile(new MeshTile(run, run.PoseRevision, local, area, copy, bytes, zoom));
                    result = copy;
                }
                else copy.Dispose();
            }
            catch { copy.Dispose(); throw; }
        }
        context.DrawBitmap(result, Rect(area.X, area.Y, area.Width, area.Height), 1,
            BitmapInterpolationMode.NearestNeighbor, Rect(0, 0, area.Width, area.Height));
    }

    // Quantized filters use the same discrete box kernels and pass order as
    // SymbolFilterGpuRasterizer. A DXGI BGRA texture exposes logical RGBA channels.
    private sealed class MeshFilterPass : IDisposable
    {
        private readonly StageGpuDevice _host;
        private readonly ID3D11DeviceContext _commands;
        private readonly ID3D11VertexShader _vs;
        private readonly ID3D11PixelShader _ps;
        private readonly ID3D11Buffer _constants;
        private readonly Surface?[] _colors = new Surface?[2], _masks = new Surface?[2];
        private int _width, _height;
        private readonly record struct Parameters(Vector4 Kernel, Vector4 Tint, Vector4 Multiply, Vector4 Offset);

        internal MeshFilterPass(StageGpuDevice host)
        {
            _host = host;
            try
            {
                _commands = host.Device.CreateDeferredContext();
                _vs = host.Device.CreateVertexShader(StageGpuOpticalShader.CompileComputeShader(Quad, "vs_5_0"));
                _ps = host.Device.CreatePixelShader(StageGpuOpticalShader.CompileComputeShader(Filter, "ps_5_0"));
                _constants = host.Device.CreateBuffer(new Parameters[1], BindFlags.ConstantBuffer,
                    ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0, 0);
            }
            catch { Dispose(); throw; }
        }

        private sealed class Surface : IDisposable
        {
            internal readonly ID3D11RenderTargetView Target;
            internal readonly ID3D11ShaderResourceView View;
            internal readonly ID2D1Bitmap1? Image;

            internal Surface(StageGpuDevice host, int width, int height, bool alphaOnly)
            {
                try
                {
                    // This path rounds every Flash axis to a byte. Only the color
                    // targets leave D3D and need a Direct2D-compatible BGRA image.
                    using var texture = host.Device.CreateTexture2D(new Texture2DDescription(
                        alphaOnly ? Format.R8_UNorm : Format.B8G8R8A8_UNorm,
                        (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
                    Target = host.Device.CreateRenderTargetView(texture);
                    View = host.Device.CreateShaderResourceView(texture);
                    if (alphaOnly) return;
                    using var dxgi = texture.QueryInterface<IDXGISurface>();
                    Image = host.Context.CreateBitmapFromDxgiSurface(dxgi, new BitmapProperties1(
                        new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                        96, 96, BitmapOptions.None));
                }
                catch { Dispose(); throw; }
            }

            public void Dispose()
            {
                Image?.Dispose();
                View?.Dispose();
                Target?.Dispose();
            }
        }

        internal ID2D1Bitmap Apply(ID2D1Bitmap1 input, SymbolFilters filters, float zoom, int width, int height)
        {
            if (_width < width || _height < height)
            {
                ReleaseSurfaces();
                _width = Math.Max(_width, (width + 127) & ~127);
                _height = Math.Max(_height, (height + 127) & ~127);
            }
            using var surface = input.Surface;
            using var texture = surface.QueryInterface<ID3D11Texture2D>();
            using var source = _host.Device.CreateShaderResourceView(texture);
            var c = _commands;
            c.RSSetViewport(new Viewport(0, 0, width, height));
            c.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            c.VSSetShader(_vs);
            c.PSSetShader(_ps);
            c.PSSetConstantBuffer(0, _constants);
            var color = filters.ColorTransform;
            var multiply = color.Enabled ? new Vector4(color.RedMultiplier, color.GreenMultiplier,
                color.BlueMultiplier, color.AlphaMultiplier ?? 1) : Vector4.One;
            var offset = color.Enabled ? new Vector3(color.RedOffset, color.GreenOffset, color.BlueOffset) : default;
            Surface? current = null;
            var order = filters.Order ?? SymbolFilterOrder.Default;
            for (var i = 0; i < 6; i++)
            {
                if (order[i] == SymbolFilterKind.Blur && filters.Blur is { Enabled: true } blur)
                    current = Blur(current, blur.BlurX, blur.BlurY, blur.Quality, alphaOnly: false);
                if (order[i] == SymbolFilterKind.Glow && filters.Glow is { Enabled: true } glow)
                {
                    var spread = glow.EffectiveSpread;
                    var mask = Blur(current, spread.X, spread.Y, glow.Quality, alphaOnly: true);
                    uint argb = (uint)glow.ColorArgb;
                    var tint = new Vector4((argb >> 16 & 255) / 255f, (argb >> 8 & 255) / 255f,
                        (argb & 255) / 255f, (argb >> 24) / 255f * glow.Opacity * glow.Strength);
                    current = Draw(current, mask, new(2, 1f / glow.EffectiveGamma, 0, mask == current ? 1 : 0), tint);
                }
            }
            if (current is null && color.Enabled) current = Draw(null, null, new(3, width, height, 0), default);
            using var batch = c.FinishCommandList(false);
            _host.ImmediateContext.ExecuteCommandList(batch, true);
            return current is null ? input : current.Image!;

            Surface? Blur(Surface? from, float x, float y, int? quality, bool alphaOnly)
            {
                var original = from;
                for (int pass = 0; pass < SymbolFilterValidation.Passes(quality); pass++)
                {
                    Axis(x, 0);
                    Axis(y, 1);
                }
                return from;

                void Axis(float blur, int axis)
                {
                    var span = SymbolFilterRasterizer.FlashKernelWidth(blur, zoom);
                    if (span <= 1) return;
                    var radius = (float)((span - 1) / 2);
                    var whole = MathF.Ceiling(radius) - 1;
                    from = Draw(from, null, new(axis, whole, MathF.Floor((radius - whole) * 255),
                        2 * radius + 1), new(width, height, alphaOnly ? 1 : 0, from == original ? 1 : 0), alphaOnly);
                }
            }

            Surface Draw(Surface? from, Surface? other, Vector4 kernel, Vector4 tint, bool alphaOnly = false)
            {
                var pair = alphaOnly ? _masks : _colors;
                var dest = pair[from is not null && from == pair[0] ? 1 : 0] ??= new Surface(_host, _width, _height, alphaOnly);
                // Fuse the color operation into the first read. A separate UNorm
                // round trip here could change the quantized glow's source alpha.
                var parameters = new Parameters(kernel, tint, from is null ? multiply : Vector4.One,
                    from is null ? new Vector4(offset, color.Enabled ? 1 : 0) : default);
                c.UpdateSubresource(in parameters, _constants, 0, 0, 0, null);
                c.OMSetRenderTargets(dest.Target);
                c.PSSetShaderResource(0, from?.View ?? source);
                if (kernel.X == 2) c.PSSetShaderResource(1, other?.View ?? source);
                c.Draw(3, 0);
                c.PSSetShaderResource(0, null!);
                c.PSSetShaderResource(1, null!);
                c.OMSetRenderTargets((ID3D11RenderTargetView)null!);
                return dest;
            }
        }

        private void ReleaseSurfaces()
        {
            foreach (var item in _colors) item?.Dispose();
            foreach (var item in _masks) item?.Dispose();
            Array.Clear(_colors);
            Array.Clear(_masks);
        }

        public void Dispose()
        {
            ReleaseSurfaces();
            _constants?.Dispose();
            _ps?.Dispose();
            _vs?.Dispose();
            _commands?.Dispose();
        }

        private const string Quad = """
            float4 main(uint id : SV_VertexID) : SV_Position {
                return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1);
            }
            """;
        private const string Filter = """
            cbuffer Parameters : register(b0) { float4 kernel, tint, multiplier, channelOffset; };
            Texture2D<float4> source : register(t0);
            Texture2D<float4> mask : register(t1);
            float4 readColor(int2 p) {
                float4 s = source.Load(int3(p, 0));
                if (channelOffset.w != 0) {
                    s.rgb = s.a > 0 ? saturate(s.rgb / s.a * multiplier.rgb + channelOffset.rgb) * s.a : 0;
                    s *= multiplier.a;
                }
                return s;
            }
            float4 bytesAt(int2 p) {
                if (any(p < 0) || any(p >= int2(tint.xy))) return 0;
                return floor(readColor(p) * 255 + 0.5);
            }
            float alphaByteAt(int2 p) {
                if (any(p < 0) || any(p >= int2(tint.xy))) return 0;
                float4 s = source.Load(int3(p, 0));
                // First axis reads input alpha, with the color transform's
                // alpha multiplier. Remaining passes read an R8 mask.
                return floor((tint.w != 0 ? s.a * multiplier.a : s.r) * 255 + 0.5);
            }
            float4 main(float4 position : SV_Position) : SV_Target {
                int2 p = int2(position.xy);
                if (kernel.x == 3) return readColor(p);
                if (kernel.x == 2) {
                    float4 s = readColor(p);
                    float a = kernel.w != 0 ? s.a : mask.Load(int3(p, 0)).r;
                    [branch] if (kernel.y != 1) a = pow(saturate(a), kernel.y);
                    float behind = saturate(a * tint.w) * (1 - s.a);
                    return floor(saturate(s + float4(tint.rgb, 1) * behind) * 255 + 0.5) / 255;
                }
                int2 axis = kernel.x == 0 ? int2(1, 0) : int2(0, 1);
                int r = (int)kernel.y;
                [branch] if (tint.z != 0) {
                    float coverage = 0;
                    [loop] for (int j = -r; j <= r; ++j) coverage += alphaByteAt(p + j * axis);
                    float edge = alphaByteAt(p - (r+1) * axis) + alphaByteAt(p + (r+1) * axis);
                    return float4(saturate(floor((coverage * 255 + kernel.z * edge) / (255 * kernel.w)) / 255), 0, 0, 0);
                }
                float4 sum = 0;
                [loop] for (int i = -r; i <= r; ++i) sum += bytesAt(p + i * axis);
                float4 ends = bytesAt(p - (r+1) * axis) + bytesAt(p + (r+1) * axis);
                return saturate(floor((sum * 255 + kernel.z * ends) / (255 * kernel.w)) / 255);
            }
            """;
    }
}
