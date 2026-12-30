using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Vector2D.RenderCore;
using DrawingRect = System.Drawing.Rectangle;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private MeshFilterPass? _meshFilterPass;
    private ID2D1DeviceContext6? _meshBlendContext;
    private ID2D1Bitmap1? _meshIsolation;
    internal long IsolatedMeshDraws { get; private set; }

    private void ClearMeshFilters()
    {
        _meshIsolation?.Dispose();
        _meshIsolation = null;
        _meshBlendContext?.Dispose();
        _meshBlendContext = null;
        _meshFilterPass?.Dispose();
        _meshFilterPass = null;
    }

    // Flash commonly puts blurred, additive children above masked paths in
    // an isolated symbol. A mask on the filtered folder must clip its result,
    // so only bake masks on the source geometry into the triangle stream.
    private bool CanDrawIsolatedMesh(VectorScene scene, IReadOnlyList<int>[] tree,
        SceneCompositionMaskPlan plan, int root)
    {
        if (scene.GetLayerSymbolFilters(root).HasEnabled || scene.LayerOpacity[root] != 1
            || plan.ContainersByLayer.Count != 0 || plan.ClipsByLayer.ContainsKey(root)) return false;
        bool filtered = false;
        foreach (var child in tree[root])
        {
            if (scene.LayerOpacity[child] != 1) return false;
            var effect = scene.GetLayerSymbolFilters(child);
            if (!effect.HasEnabled)
            {
                if (scene.GetLayerKind(child) == DrawingLayerKind.Folder
                    || scene.LayerBlendModes[child] != LayerBlendMode.Normal) return false;
                continue;
            }
            if (!SpatialFilter(effect) || !CanDrawMeshFilter(effect) || plan.ClipsByLayer.ContainsKey(child)
                || scene.LayerBlendModes[child] is not (LayerBlendMode.Normal or LayerBlendMode.Isolate or LayerBlendMode.LinearDodge)
                || scene.GetLayerKind(child) != DrawingLayerKind.Folder || tree[child].Count != 1) return false;
            int leaf = tree[child][0];
            if (scene.GetLayerKind(leaf) != DrawingLayerKind.Drawing || scene.LayerOpacity[leaf] != 1
                || scene.LayerBlendModes[leaf] != LayerBlendMode.Normal || scene.GetLayerSymbolFilters(leaf).HasEnabled)
                return false;
            filtered = true;
        }
        return filtered && (_meshBlendContext ??= _gpuDevice!.Context.QueryInterfaceOrNull<ID2D1DeviceContext6>()) is not null;
    }

    // Validation excludes any filtered ancestor here. Sibling kernels need
    // only their union, without resolving the entire parent chain per layer.
    private static SymbolFilterPadding IsolatedMeshPadding(VectorScene scene, float zoom)
    {
        int x = 0, y = 0;
        for (int i = 0; i < scene.LayerCount; ++i)
        {
            var filters = scene.GetLayerSymbolFilters(i);
            if (!filters.HasEnabled) continue;
            var p = SymbolFilterRasterizer.GetPadding(filters, zoom);
            x = Math.Max(x, Math.Max(p.Left, p.Right));
            y = Math.Max(y, Math.Max(p.Top, p.Bottom));
        }
        return new(x, y, x, y);
    }

    // The isolated software source paints concentric translucent disks in
    // source-over order. Plain interpolation of their alpha loses most of the
    // light. Accumulate that profile once, retaining the original outer color.
    private static MeshStop[] IsolatedGradientStops(IReadOnlyList<GradientStop> stops)
    {
        const int rings = StageControl.GradientRingCount;
        var result = new MeshStop[rings + 1];
        result[rings] = new(1, (uint)stops[^1].Argb);
        var accumulated = Vector4.Zero;
        Add(System.Drawing.Color.FromArgb(stops[^1].Argb));
        for (int j = rings - 1; j >= 0; --j)
        {
            Add(StageControl.GradientColorAt(stops, j / (float)(rings - 1)));
            var factor = accumulated.W > 0 ? 255 / accumulated.W : 0;
            uint color = Byte(accumulated.W * 255) << 24 | Byte(accumulated.X * factor) << 16
                | Byte(accumulated.Y * factor) << 8 | Byte(accumulated.Z * factor);
            result[j] = new(Math.Max(0, (j - .5f) / (rings - 1)), color);
        }
        // Keep both ends of each constant interval. Transparent radial
        // lights often saturate over most of their disk.
        int count = 1;
        for (int j = 1; j < rings; ++j)
            if (result[j].Argb != result[count - 1].Argb || result[j].Argb != result[j + 1].Argb)
                result[count++] = result[j];
        result[count++] = result[rings];
        return result[..count];

        static uint Byte(float v) => (uint)Math.Clamp(MathF.Round(v), 0, 255);
        void Add(System.Drawing.Color color)
        {
            var alpha = color.A / 255f;
            accumulated = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, 1) * alpha
                + accumulated * (1 - alpha);
        }
    }

    private DrawingRect MeshRunBounds(MeshRun run, Matrix3x2 camera, float zoom)
    {
        var b = run.Bounds;
        if (_mesh.FilterAnchors.TryGetValue(run.First, out var anchor))
            b = TransformMeshBounds(b, _mesh.Poses[anchor]);
        var center = Vector2.Transform(new Vector2(b.X + b.Z, b.Y + b.W) * .5f, camera);
        var extent = Vector2.Abs(new Vector2(camera.M11, camera.M12)) * ((b.Z - b.X) * .5f)
            + Vector2.Abs(new Vector2(camera.M21, camera.M22)) * ((b.W - b.Y) * .5f);
        var p = run.Filter.HasEnabled ? SymbolFilterRasterizer.GetPadding(run.Filter, zoom) : default;
        extent += new Vector2(Math.Max(p.Left, p.Right) + 4, Math.Max(p.Top, p.Bottom) + 4);
        return DrawingRect.FromLTRB((int)MathF.Floor(center.X - extent.X), (int)MathF.Floor(center.Y - extent.Y),
            (int)MathF.Ceiling(center.X + extent.X), (int)MathF.Ceiling(center.Y + extent.Y));
    }

    private void DrawIsolatedMesh(StageControl stage, Matrix3x2 camera, List<MeshRun> runs,
        int first, int end, DrawingRect viewport, GpuTriangleStream stream)
    {
        using var trace = NavigationTrace.Measure();
        var bounds = DrawingRect.Empty;
        for (int j = first; j < end; j++)
        {
            var part = DrawingRect.Intersect(viewport, MeshRunBounds(runs[j], camera, stage.Zoom));
            if (part.Width > 0 && part.Height > 0) bounds = bounds.IsEmpty ? part : DrawingRect.Union(bounds, part);
        }
        if (bounds.IsEmpty) return;

        var context = _meshBlendContext!;
        var size = _meshIsolation?.PixelSize ?? default;
        if (size.Width < bounds.Width || size.Height < bounds.Height)
        {
            var next = context.CreateBitmap(new SizeI(Math.Max(size.Width, (bounds.Width + 127) & ~127),
                Math.Max(size.Height, (bounds.Height + 127) & ~127)), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                    Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));
            _meshIsolation?.Dispose();
            _meshIsolation = next;
        }
        using var previous = context.Target;
        try
        {
            context.Target = _meshIsolation;
            context.Clear(new Color4(0, 0, 0, 0));
            for (int j = first; j < end; j++)
            {
                var run = runs[j];
                var area = MeshRunBounds(run, camera, stage.Zoom);
                if (!area.IntersectsWith(bounds)) continue;
                // Include source texels outside the viewport needed by a
                // visible halo. Never feed an already zoomed tile into a blur.
                var limit = bounds;
                if (run.Filter.HasEnabled) limit.Inflate(_meshPadding, _meshPadding);
                area.Intersect(limit);
                var local = camera;
                local.Translation -= new Vector2(area.X, area.Y);
                var image = stream.Draw(run.First, run.Count, local, area.Width, area.Height, filtered: true);
                if (run.Filter.HasEnabled)
                {
                    _meshFilterPass ??= new MeshFilterPass(_gpuDevice!);
                    image = _meshFilterPass.Apply((ID2D1Bitmap1)image, run.Filter, stage.Zoom, area.Width, area.Height,
                        isolated: true);
                    FilterRasterBuilds++;
                }
                var at = new Vector2(area.X - bounds.X, area.Y - bounds.Y);
                if (run.Dodge)
                    context.BlendImage(image, BlendMode.LinearDodge, at,
                        new Vortice.RawRectF(0, 0, area.Width, area.Height), Vortice.Direct2D1.InterpolationMode.NearestNeighbor);
                else context.DrawBitmap(image, Rect(at.X, at.Y, area.Width, area.Height),
                    1, BitmapInterpolationMode.NearestNeighbor, Rect(0, 0, area.Width, area.Height));
                MeshDraws++;
            }
        }
        finally { context.Target = previous; }
        context.DrawBitmap(_meshIsolation!, Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
            1, BitmapInterpolationMode.NearestNeighbor, Rect(0, 0, bounds.Width, bounds.Height));
        IsolatedMeshDraws++;
        LastSceneDrawPath = "isolated-mesh";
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
        private ID3D11ComputeShader? _wideBlur;
        private readonly ID3D11Buffer _constants;
        private readonly Surface?[] _colors = new Surface?[2], _masks = new Surface?[2];
        private readonly Surface?[] _wideColors = new Surface?[2];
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
            internal readonly ID3D11RenderTargetView? Target;
            internal readonly ID3D11UnorderedAccessView? Write;
            internal readonly ID3D11ShaderResourceView View;
            internal readonly ID2D1Bitmap1? Image;

            internal Surface(StageGpuDevice host, int width, int height, bool alphaOnly, bool compute = false)
            {
                try
                {
                    // D3D11 typed UAV writes use RGBA. Retained tiles copied
                    // to the BGRA cache continue to use the pixel shader.
                    var format = compute ? Format.R8G8B8A8_UNorm : alphaOnly ? Format.R8_UNorm : Format.B8G8R8A8_UNorm;
                    var usage = compute ? BindFlags.UnorderedAccess : BindFlags.RenderTarget;
                    using var texture = host.Device.CreateTexture2D(new Texture2DDescription(format,
                        (uint)width, (uint)height, 1, 1, usage | BindFlags.ShaderResource));
                    if (compute) Write = host.Device.CreateUnorderedAccessView(texture);
                    else Target = host.Device.CreateRenderTargetView(texture);
                    View = host.Device.CreateShaderResourceView(texture);
                    if (alphaOnly) return;
                    using var dxgi = texture.QueryInterface<IDXGISurface>();
                    Image = host.Context.CreateBitmapFromDxgiSurface(dxgi, new BitmapProperties1(
                        new Vortice.DCommon.PixelFormat(format, Vortice.DCommon.AlphaMode.Premultiplied),
                        96, 96, BitmapOptions.None));
                }
                catch { Dispose(); throw; }
            }

            public void Dispose()
            {
                Image?.Dispose();
                View?.Dispose();
                Write?.Dispose();
                Target?.Dispose();
            }
        }

        internal ID2D1Bitmap Apply(ID2D1Bitmap1 input, SymbolFilters filters, float zoom, int width, int height,
            bool isolated = false)
        {
            // Compile on the first isolated paint, before crossing the wide-kernel threshold.
            if (isolated) _wideBlur ??= _host.Device.CreateComputeShader(
                StageGpuOpticalShader.CompileComputeShader(WideBlur), null);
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
                bool wide = isolated && !alphaOnly && kernel.X < 2 && kernel.W >= 32;
                var pair = wide ? _wideColors : alphaOnly ? _masks : _colors;
                var dest = pair[from is not null && from == pair[0] ? 1 : 0] ??= new Surface(_host, _width, _height, alphaOnly, wide);
                // Fuse the color operation into the first read. A separate UNorm
                // round trip here could change the quantized glow's source alpha.
                var parameters = new Parameters(kernel, tint, from is null ? multiply : Vector4.One,
                    from is null ? new Vector4(offset, color.Enabled ? 1 : 0) : default);
                c.UpdateSubresource(in parameters, _constants, 0, 0, 0, null);
                if (wide)
                {
                    c.CSSetShader(_wideBlur!);
                    c.CSSetConstantBuffer(0, _constants);
                    c.CSSetShaderResource(0, from?.View ?? source);
                    c.CSSetUnorderedAccessView(0, dest.Write!, 0);
                    bool vertical = kernel.X == 1;
                    c.Dispatch((uint)(((vertical ? height : width) + 255) / 256), (uint)(vertical ? width : height), 1);
                    c.CSSetUnorderedAccessView(0, null!, 0);
                    c.CSSetShaderResource(0, null!);
                    return dest;
                }
                c.OMSetRenderTargets(dest.Target!);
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
            foreach (var item in _wideColors) item?.Dispose();
            foreach (var item in _masks) item?.Dispose();
            Array.Clear(_colors);
            Array.Clear(_wideColors);
            Array.Clear(_masks);
        }

        public void Dispose()
        {
            ReleaseSurfaces();
            _wideBlur?.Dispose();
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
        private const string FilterInput = """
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
            """;

        // Flash kernels are at most 255 texels wide. Scan 512 source texels
        // per 256 outputs, including both halos. Integer sums up to 512 * 255
        // are exact in float; retain the fractional end taps and per-axis floor.
        private const string WideBlur = FilterInput + """
            RWTexture2D<unorm float4> outputColor : register(u0);
            groupshared float4 sums[2][256];
            float4 prefix(uint i) { return sums[1 - (i & 1)][i >> 1]; }
            [numthreads(256, 1, 1)]
            void main(uint3 group : SV_GroupID, uint lane : SV_GroupIndex) {
                int2 axis = kernel.x == 0 ? int2(1,0) : int2(0,1);
                int2 origin = int(group.x * 256) * axis + int(group.y) * axis.yx;
                int2 p = origin + (int(lane * 2) - 128) * axis;
                float4 b = bytesAt(p + axis);
                sums[0][lane] = bytesAt(p) + b;
                [unroll] for (uint j = 0; j < 8; ++j) {
                    GroupMemoryBarrierWithGroupSync();
                    uint stepSize = 1u << j;
                    float4 value = sums[j & 1][lane];
                    if (lane >= stepSize) value += sums[j & 1][lane - stepSize];
                    sums[1 - (j & 1)][lane] = value;
                }
                GroupMemoryBarrierWithGroupSync();
                sums[1][lane] = sums[0][lane] - b;
                GroupMemoryBarrierWithGroupSync();
                int2 dst = origin + int(lane) * axis;
                if (any(dst >= int2(tint.xy))) return;
                uint first = lane + 128 - uint(kernel.y);
                uint last = lane + 128 + uint(kernel.y);
                float4 sum = prefix(last) - prefix(first - 1);
                float4 edge = prefix(last + 1) - prefix(first - 2) - sum;
                outputColor[dst] = saturate(floor((sum * 255 + kernel.z * edge) / (255 * kernel.w)) / 255);
            }
            """;

        private const string Filter = FilterInput + """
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
