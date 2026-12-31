using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Blend = Vortice.Direct3D11.Blend;
using BlendDescription = Vortice.Direct3D11.BlendDescription;

namespace Vector2D.RenderCore;

/// <summary>Local position, fringe offset and the original slot within a geometry page.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct MeshVertex(Vector2 Position, Vector2 PixelOffset, int Style);
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct MeshStyle(uint Argb, int Paint, int ObjectId, Matrix3x2 Transform);

/// <summary>The radial case uses Start as its center and the segment length as its radius.</summary>
public readonly record struct MeshGradient(Vector2 Start, Vector2 End, bool Radial, int First, int Count);

[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshStop(float Position, uint Argb);

/// <summary>Absolute vertex range and world bounds (left, top, right, bottom) of an isolated group.</summary>
public readonly record struct MeshGroup(int Start, int Count, Vector4 Multiply, Vector3 Offset, Vector4 Bounds);

/// <summary>
/// Owns one ordered triangle stream for one D3D11 device generation. Call on the
/// owning render thread. The host supplies and retains both device contexts.
/// </summary>
public sealed class GpuTriangleStream : IDisposable
{
    private const Format SurfaceFormat = Format.B8G8R8A8_UNorm;
    private const uint Samples = 8;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _immediate;
    private readonly ID2D1DeviceContext _target;
    private readonly ID3D11DeviceContext _commands;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _ps;
    private readonly ID3D11Buffer _camera;
    private readonly ID3D11BlendState _over;
    private readonly ID3D11RasterizerState _rasterizer;
    private readonly ID3D11DepthStencilState _noDepth;
    private readonly Func<string, string, byte[]> _compile;
    private ID3D11VertexShader? _groupVs;
    private ID3D11PixelShader? _groupPs;
    private ID3D11Buffer? _groupParameters;
    private ID3D11RenderTargetView? _groupSurface;
    private ID3D11ShaderResourceView? _groupView;
    private GeometryPage[] _pages = [];
    private readonly List<GeometryPage> _stagedPages = [];
    private Placement[] _placements = [];
    private ID3D11Buffer? _slots;
    private readonly ID3D11InputLayout _layout;
    private ID3D11ShaderResourceView? _poses;
    private ID3D11ShaderResourceView? _styles;
    private long _poseBytes;

    /// <summary>Resident mesh, paint and pose buffer bytes, excluding transient render targets.</summary>
    public long UploadedBytes { get; private set; }

    public void UpdatePoses(Vector4[] transforms)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(transforms);
        var next = CreateView<Vector4>(transforms);
        _poses?.Dispose();
        _poses = next;
        UploadedBytes -= _poseBytes;
        _poseBytes = (long)transforms.Length * Marshal.SizeOf<Vector4>();
        UploadedBytes += _poseBytes;
    }
    private ID3D11ShaderResourceView? _gradients;
    private ID3D11ShaderResourceView? _stops;
    private int _indexCount;
    private Output? _mainOutput;
    private Output?[]? _filterOutputs;
    private bool _disposed;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Camera(Vector4 Basis, Vector4 Projection, float InverseScale, Vector3 Padding);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct GroupParameters(Vector4 ClipRect, Vector4 Multiply, Vector4 Offset);

    // Match HLSL explicitly. A managed bool does not have a portable structured-buffer layout.
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Gradient(Vector2 Start, Vector2 Axis, float ReciprocalLengthSquared,
        uint Radial, uint First, uint Count);

    public GpuTriangleStream(ID3D11Device device, ID3D11DeviceContext immediate, ID2D1DeviceContext target,
        Func<string, string, byte[]> compile)
    {
        _device = device;
        _immediate = immediate;
        _target = target;
        _compile = compile;
        if (device.CheckMultisampleQualityLevels(SurfaceFormat, Samples) == 0)
            throw new NotSupportedException("The vector surface requires BGRA8 with 8x MSAA.");
        try
        {
            _commands = device.CreateDeferredContext();
            var code = compile(VertexSource, "vs_5_0");
            _vs = device.CreateVertexShader(code);
            _layout = device.CreateInputLayout([
                new("SLOTDELTA", 0, Format.R32_UInt, 0, 0, InputClassification.PerInstanceData, 1)
            ], code);
            _ps = device.CreatePixelShader(compile(PixelSource, "ps_5_0"));
            _camera = device.CreateBuffer(new Camera[1], BindFlags.ConstantBuffer, ResourceUsage.Default,
                CpuAccessFlags.None, ResourceOptionFlags.None, 0, 0);
            _over = device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha,
                Blend.One, Blend.InverseSourceAlpha));
            _noDepth = device.CreateDepthStencilState(DepthStencilDescription.None);
            _rasterizer = device.CreateRasterizerState(new RasterizerDescription
            {
                FillMode = Vortice.Direct3D11.FillMode.Solid,
                CullMode = CullMode.None,
                DepthClipEnable = true,
                MultisampleEnable = true
            });
        }
        catch { Dispose(); throw; }
    }

    // Keep an independent lease until the validated placement list takes over.
    // If tessellation or creation of a later resource fails, Dispose releases
    // the partial build without publishing any page into the shared cache.
    internal void StagePage(GeometryPage page, ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_placements.Length != 0) throw new InvalidOperationException("Mesh already published.");
        if (indices.IsEmpty) return;
        if (indices.Length % 3 != 0) throw new ArgumentException("Incomplete triangle.", nameof(indices));
        _stagedPages.Add(page);
        page.Retain();
        UploadPage(page, vertices, indices);
    }

    private void UploadPage(GeometryPage page, ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices)
    {
        page.Indices = _device.CreateBuffer(indices, BindFlags.IndexBuffer, ResourceUsage.Immutable,
            CpuAccessFlags.None, ResourceOptionFlags.None, 0, 0);
        page.Vertices = CreateView(vertices);
        page.Bytes = (long)vertices.Length * Marshal.SizeOf<MeshVertex>() + (long)indices.Length * sizeof(uint);
    }

    private void ReleaseStagedPages()
    {
        foreach (var page in _stagedPages) page.Release();
        _stagedPages.Clear();
    }

    // Immutable after publication except for the separate pose stream.
    internal void UploadIndexed(List<PageUpload> uploads, Placement[] placements,
        ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshStyle> styles, ReadOnlySpan<MeshGradient> gradients, ReadOnlySpan<MeshStop> stops)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_placements.Length != 0 || placements.Length != styles.Length)
            throw new InvalidOperationException("Invalid instance publication.");
        var pages = placements.Select(p => p.Shape.Page).Distinct().ToArray();
        var deltas = new uint[placements.Length];
        // A placement and its style have the same ordinal. Subtraction modulo
        // 2^32 also remaps an older page to an earlier slot in the new frame.
        for (int i = 0; i < placements.Length; ++i)
            deltas[i] = unchecked((uint)(i - placements[i].Shape.Style));
        if (indices.Length % 3 != 0) throw new ArgumentException("Incomplete triangle.", nameof(indices));
        foreach (var style in styles)
        {
            if (style.Paint < -1 || style.Paint >= gradients.Length)
                throw new ArgumentException("Invalid triangle paint index.", nameof(vertices));
        }
        var packed = new Gradient[gradients.Length];
        for (var i = 0; i < gradients.Length; i++)
        {
            var g = gradients[i];
            var axis = g.End - g.Start;
            var lengthSquared = axis.LengthSquared();
            if (g.Count <= 0 || g.First < 0 || g.First > stops.Length - g.Count
                || !float.IsFinite(lengthSquared) || !float.IsFinite(1f / lengthSquared))
                throw new ArgumentException("Invalid gradient extent or stop range.", nameof(gradients));
            var previous = float.NegativeInfinity;
            for (var j = g.First; j < g.First + g.Count; j++)
            {
                var t = stops[j].Position;
                if (!float.IsFinite(t) || t < previous)
                    throw new ArgumentException("Gradient stops must be finite and ordered.", nameof(stops));
                previous = t;
            }
            packed[i] = new(g.Start, axis, 1f / lengthSquared, g.Radial ? 1u : 0u, (uint)g.First, (uint)g.Count);
        }
        // Lease reused pages before publishing new ones can evict cache entries.
        // If any allocation fails the caller can dispose the empty stream.
        foreach (var active in pages) active.Retain();
        ID3D11ShaderResourceView? paints = null, styleView = null, colors;
        ID3D11Buffer? slots = null;
        try
        {
            foreach (var upload in uploads)
            {
                if (upload.IndexCount == 0 || upload.Page.Indices is not null) continue;
                UploadPage(upload.Page, vertices.Slice(upload.VertexStart, upload.VertexCount),
                    indices.Slice(upload.IndexStart, upload.IndexCount));
            }
            if (deltas.Length != 0) slots = _device.CreateBuffer<uint>(deltas, BindFlags.VertexBuffer,
                ResourceUsage.Immutable, CpuAccessFlags.None, ResourceOptionFlags.None, 0, 0);
            styleView = CreateView(styles);
            paints = CreateView<Gradient>(packed);
            colors = CreateView(stops);
        }
        catch
        {
            slots?.Dispose();
            foreach (var active in pages) active.Release();
            styleView?.Dispose();
            paints?.Dispose();
            throw;
        }
        _pages = pages;
        ReleaseStagedPages();
        _placements = placements;
        _slots = slots;
        _styles = styleView;
        _gradients = paints;
        _stops = colors;
        _indexCount = placements.Length == 0 ? 0 : placements[^1].First + placements[^1].Shape.Count;
        UploadedBytes = pages.Sum(p => p.Bytes) + (long)styles.Length * (Marshal.SizeOf<MeshStyle>() + 4)
            + (long)packed.Length * Marshal.SizeOf<Gradient>() + (long)stops.Length * Marshal.SizeOf<MeshStop>();
    }

    private ID3D11ShaderResourceView? CreateView<T>(ReadOnlySpan<T> data) where T : unmanaged
    {
        if (data.Length == 0) return null;
        // The view owns a native reference to the immutable buffer.
        using var buffer = _device.CreateBuffer(data, BindFlags.ShaderResource, ResourceUsage.Immutable,
            CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, structureByteStride: (uint)Marshal.SizeOf<T>());
        return _device.CreateShaderResourceView(buffer);
    }

    /// <summary>
    /// Paint a contiguous index range using a uniform-scale world-to-screen transform.
    /// Consume the borrowed image immediately on the supplied D2D context before another Draw.
    /// </summary>
    public ID2D1Bitmap Draw(int start, int count, Matrix3x2 transform, int width, int height,
        ReadOnlySpan<MeshGroup> groups = default, bool filtered = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (start < 0 || start > _indexCount || start % 3 != 0) throw new ArgumentOutOfRangeException(nameof(start));
        if (count < 0 || count > _indexCount - start || count % 3 != 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        var scale = new Vector2(transform.M11, transform.M12).Length();
        if (!(scale > 0) || !float.IsFinite(scale) || !float.IsFinite(transform.M21) || !float.IsFinite(transform.M22)
            || !float.IsFinite(transform.M31) || !float.IsFinite(transform.M32))
            throw new ArgumentOutOfRangeException(nameof(transform));
        var cursor = start;
        foreach (ref readonly var group in groups)
        {
            var b = group.Bounds;
            if (group.Start < cursor || group.Start % 3 != 0 || group.Count < 0 || group.Count % 3 != 0
                || group.Start > start + count - group.Count
                || !(b.X <= b.Z && b.Y <= b.W) || !float.IsFinite(b.Z - b.X) || !float.IsFinite(b.W - b.Y))
                throw new ArgumentException("Invalid or overlapping isolated triangle group.", nameof(groups));
            cursor = group.Start + group.Count;
        }

        // Order any pending D2D reads before overwriting the resolved texture.
        if (_mainOutput != null || _filterOutputs != null) _target.Flush(out _, out _);
        if (filtered && !groups.IsEmpty) throw new InvalidOperationException("Nested filter isolation.");
        // D3D11 resolves the entire multisample resource. Keep two bounded
        // small tiers (at most 11.25 MiB combined with their resolved views)
        // so zooming back out doesn't resolve a viewport for every small light.
        int extent = Math.Max(width, height);
        int tier = extent <= 256 ? 0 : extent <= 512 ? 1 : 2;
        if (filtered) _filterOutputs ??= new Output?[3];
        ref var output = ref (filtered ? ref _filterOutputs![tier] : ref _mainOutput);
        if (output == null || width > output.Width || height > output.Height)
        {
            int w = filtered ? Math.Max(output?.Width ?? 0, (width + 127) & ~127) : width;
            int h = filtered ? Math.Max(output?.Height ?? 0, (height + 127) & ~127) : height;
            var next = new Output(_device, _target, w, h);
            output?.Dispose();
            output = next;
            if (!filtered) ClearIsolation();
        }
        if (!groups.IsEmpty) EnsureIsolation(output.Width, output.Height);
        var context = _commands;
        context.ClearRenderTargetView(output.Surface, new Color4(0, 0, 0, 0));
        if (count != 0)
        {
            var camera = new Camera(new(transform.M11, transform.M12, transform.M21, transform.M22),
                new(transform.M31, transform.M32, 2f / width, -2f / height), 1f / scale, default);
            context.UpdateSubresource(in camera, _camera, 0, 0, 0, null);
            context.OMSetRenderTargets(output.Surface);
            context.OMSetBlendState(_over);
            context.OMSetDepthStencilState(_noDepth);
            context.RSSetState(_rasterizer);
            context.RSSetViewport(new Viewport(0, 0, width, height));
            context.IASetInputLayout(_layout);
            context.IASetVertexBuffer(0, _slots!, 4);
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.VSSetShader(_vs);
            if (_poses is not null) context.VSSetShaderResource(1, _poses);
            context.VSSetShaderResource(2, _styles!);
            context.VSSetConstantBuffer(0, _camera);
            context.PSSetShader(_ps);
            if (_gradients is not null)
            {
                context.PSSetShaderResource(0, _gradients);
                context.PSSetShaderResource(1, _stops!);
            }
            if (groups.IsEmpty) DrawRange(start, count);
            else
            {
                cursor = start;
                foreach (ref readonly var group in groups)
                {
                    DrawRange(cursor, group.Start - cursor);
                    cursor = group.Start + group.Count;
                    if (group.Count == 0 || !TryGetClipRect(group.Bounds, transform, width, height, out var rect))
                        continue;
                    context.ClearRenderTargetView(_groupSurface!, new Color4(0, 0, 0, 0));
                    context.OMSetRenderTargets(_groupSurface!);
                    DrawRange(group.Start, group.Count);
                    context.OMSetRenderTargets(output.Surface);
                    var parameters = new GroupParameters(rect, group.Multiply, new Vector4(group.Offset, 0));
                    context.UpdateSubresource(in parameters, _groupParameters!, 0, 0, 0, null);
                    context.VSSetConstantBuffer(1, _groupParameters!);
                    context.PSSetConstantBuffer(1, _groupParameters!);
                    context.IASetInputLayout(null!);
                    context.VSSetShader(_groupVs!);
                    context.PSSetShader(_groupPs!);
                    context.PSSetShaderResource(2, _groupView!);
                    context.Draw(6, 0);
                    context.PSSetShaderResource(2, null!);
                    context.IASetInputLayout(_layout);
                    context.VSSetShader(_vs);
                    context.PSSetShader(_ps);
                }
                DrawRange(cursor, start + count - cursor);
            }
            context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
        }
        context.ResolveSubresource(output.Resolved, 0, output.Multisample, 0, SurfaceFormat);
        using var batch = context.FinishCommandList(false);
        // D2D expects its cached graphics pipeline bindings to survive this pass.
        _immediate.ExecuteCommandList(batch, true);
        return output.Bitmap;
    }

    private void DrawRange(int start, int count)
    {
        if (count == 0) return;
        int i = 0, hi = _placements.Length;
        while (i < hi)
        {
            int mid = (i + hi) / 2;
            if (_placements[mid].First < start) i = mid + 1;
            else hi = mid;
        }
        int stop = start + count;
        GeometryPage? bound = null;
        while (start < stop)
        {
            int slot = i;
            var item = _placements[i++];
            var shape = item.Shape;
            if (item.First != start || shape.Count > stop - start)
                throw new InvalidOperationException("Range splits a vector placement.");
            if (bound != shape.Page)
            {
                bound = shape.Page;
                _commands.VSSetShaderResource(0, bound.Vertices!);
                _commands.IASetIndexBuffer(bound.Indices!, Format.R32_UInt, 0);
            }
            int indices = shape.Count;
            int instances = 1;
            start += indices;
            // Merge only adjacent primitives. Never sort across a paint or isolation boundary.
            while (start < stop && i < _placements.Length)
            {
                var next = _placements[i].Shape;
                if (next.Count > stop - start || next.Page != bound) break;
                if (ReferenceEquals(next, shape) && indices == shape.Count) instances++;
                else if (instances == 1 && next.First == shape.First + indices
                    && next.Style - shape.Style == i - slot) indices += next.Count;
                else break;
                start += next.Count;
                i++;
            }
            _commands.DrawIndexedInstanced((uint)indices, (uint)instances, (uint)shape.First, 0, (uint)slot);
        }
    }

    private static bool TryGetClipRect(Vector4 bounds, Matrix3x2 transform, int width, int height, out Vector4 rect)
    {
        var a = Vector2.Transform(new(bounds.X, bounds.Y), transform);
        var b = Vector2.Transform(new(bounds.Z, bounds.Y), transform);
        var c = Vector2.Transform(new(bounds.X, bounds.W), transform);
        var d = Vector2.Transform(new(bounds.Z, bounds.W), transform);
        var min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        var max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        var left = MathF.Max(0, MathF.Floor(min.X) - 2);
        var top = MathF.Max(0, MathF.Floor(min.Y) - 2);
        var right = MathF.Min(width, MathF.Ceiling(max.X) + 2);
        var bottom = MathF.Min(height, MathF.Ceiling(max.Y) + 2);
        rect = new(2 * left / width - 1, 1 - 2 * top / height, 2 * right / width - 1, 1 - 2 * bottom / height);
        return left < right && top < bottom;
    }

    private void EnsureIsolation(int width, int height)
    {
        if (_groupView is not null) return;
        _groupVs ??= _device.CreateVertexShader(_compile(GroupVertexSource, "vs_5_0"));
        _groupPs ??= _device.CreatePixelShader(_compile(GroupPixelSource, "ps_5_0"));
        _groupParameters ??= _device.CreateBuffer(new GroupParameters[1], BindFlags.ConstantBuffer,
            ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0, 0);
        var desc = new Texture2DDescription(SurfaceFormat, (uint)width, (uint)height,
            1, 1, BindFlags.ShaderResource | BindFlags.RenderTarget)
        {
            SampleDescription = new SampleDescription(Samples, 0)
        };
        // Reuse the same scratch texture for non-overlapping ranges in painter order.
        using var scratch = _device.CreateTexture2D(desc);
        var surface = _device.CreateRenderTargetView(scratch);
        try { _groupView = _device.CreateShaderResourceView(scratch); }
        catch { surface.Dispose(); throw; }
        _groupSurface = surface;
    }

    internal sealed class Output : IDisposable
    {
        internal readonly ID3D11Texture2D Resolved, Multisample;
        internal readonly ID3D11RenderTargetView Surface;
        internal readonly ID2D1Bitmap1 Bitmap;
        internal readonly int Width, Height;

        internal Output(ID3D11Device device, ID2D1DeviceContext target, int width, int height,
            bool outlineCoverage = false)
        {
            Width = width;
            Height = height;
            try
            {
                var desc = new Texture2DDescription(SurfaceFormat, (uint)width, (uint)height,
                    1, 1, BindFlags.ShaderResource | BindFlags.RenderTarget);
                Resolved = device.CreateTexture2D(desc);
                using var dxgi = Resolved.QueryInterface<IDXGISurface>();
                Bitmap = target.CreateBitmapFromDxgiSurface(dxgi, new BitmapProperties1(
                    new Vortice.DCommon.PixelFormat(SurfaceFormat, Vortice.DCommon.AlphaMode.Premultiplied),
                    96, 96, BitmapOptions.None));
                desc.BindFlags = BindFlags.RenderTarget;
                if (outlineCoverage)
                {
                    desc.Format = Format.R16_Float;
                    desc.BindFlags |= BindFlags.ShaderResource;
                }
                desc.SampleDescription = new SampleDescription(Samples, 0);
                Multisample = device.CreateTexture2D(desc);
                Surface = device.CreateRenderTargetView(Multisample);
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            Surface?.Dispose();
            Multisample?.Dispose();
            Bitmap?.Dispose();
            Resolved?.Dispose();
        }
    }

    private void ClearIsolation()
    {
        _groupView?.Dispose(); _groupView = null;
        _groupSurface?.Dispose(); _groupSurface = null;
    }

    /// <summary>Drop scratch surfaces after the host has consumed the last Draw result.</summary>
    public void ReleaseOutputs()
    {
        ClearIsolation();
        _mainOutput?.Dispose(); _mainOutput = null;
        if (_filterOutputs is not null)
        {
            foreach (var output in _filterOutputs) output?.Dispose();
            _filterOutputs = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseOutputs();
        UploadedBytes = 0;
        _poseBytes = 0;
        ReleaseStagedPages();
        foreach (var page in _pages) page.Release();
        _pages = [];
        _placements = [];
        _slots?.Dispose();
        _layout?.Dispose();
        _poses?.Dispose();
        _styles?.Dispose();
        _gradients?.Dispose();
        _stops?.Dispose();
        _commands?.Dispose();
        _groupParameters?.Dispose();
        _groupPs?.Dispose();
        _groupVs?.Dispose();
        _rasterizer?.Dispose();
        _noDepth?.Dispose();
        _over?.Dispose();
        _camera?.Dispose();
        _ps?.Dispose();
        _vs?.Dispose();
    }

    private const string GroupSource = """
        cbuffer Isolation : register(b1) {
            float4 clipRect;
            float4 multiplier;
            float4 colorOffset;
        };
        """;

    private const string GroupVertexSource = GroupSource + "\n" + """
        float4 main(uint id : SV_VertexID) : SV_Position {
            float x = id == 1 || id == 3 || id == 4 ? clipRect.z : clipRect.x;
            float y = id == 2 || id >= 4 ? clipRect.w : clipRect.y;
            return float4(x, y, 0, 1);
        }
        """;

    private const string GroupPixelSource = GroupSource + "\n" + """
        Texture2DMS<float4, 8> source : register(t2);
        float4 main(float4 position : SV_Position, uint index : SV_SampleIndex) : SV_Target {
            float4 s = source.Load(int2(position.xy), index);
            // Clamp the transformed straight color while staying in premultiplied space.
            float3 rgb = clamp(s.rgb * multiplier.rgb + s.a * colorOffset.rgb, 0, s.a);
            return float4(rgb, s.a) * multiplier.a;
        }
        """;

    private const string SharedSource = """
        struct OutputVertex {
            float4 position : SV_Position;
            float4 color : COLOR0;
            float2 world : TEXCOORD0;
            nointerpolation int paint : TEXCOORD1;
        };
        float4 premultiply(uint argb) {
            float a = (argb >> 24) / 255.0;
            uint3 rgb = uint3(argb >> 16, argb >> 8, argb) & 255u;
            return float4(float3(rgb) * (a / 255.0), a);
        }
        """;

    private const string VertexSource = SharedSource + "\n" + """
        struct InputVertex { float2 position; float2 offset; uint style; };
        struct Style { uint argb; int paint; uint objectId; float2 axisX; float2 axisY; float2 origin; };
        StructuredBuffer<Style> styles : register(t2);
        StructuredBuffer<InputVertex> vertices : register(t0);
        StructuredBuffer<float4> poses : register(t1);
        cbuffer Camera : register(b0) {
            float4 basis;
            float4 projection;
            float inverseScale;
            float3 padding;
        };
        OutputVertex main(uint id : SV_VertexID, uint slotDelta : SLOTDELTA) {
            InputVertex v = vertices[id];
            // An unbound SRV reads zero. Poses store the delta from identity.
            Style style = styles[v.style + slotDelta];
            float4 pose = poses[style.objectId];
            float2 local = v.position + v.offset * inverseScale;
            float2 world = local.x * style.axisX + local.y * style.axisY + style.origin;
            float2 p = world;
            p += p.x * pose.xy + p.y * float2(-pose.y, pose.x) + pose.zw;
            float2 pixels = p.x * basis.xy + p.y * basis.zw + projection.xy;
            OutputVertex o;
            o.position = float4(pixels * projection.zw + float2(-1, 1), 0, 1);
            o.color = premultiply(style.argb);
            o.world = world;
            o.paint = style.paint;
            return o;
        }
        """;

    private const string PixelSource = SharedSource + "\n" + """
        struct Gradient {
            float2 start;
            float2 axis;
            float reciprocalLengthSquared;
            uint radial;
            uint first;
            uint count;
        };
        struct Stop { float position; uint argb; };
        StructuredBuffer<Gradient> paints : register(t0);
        StructuredBuffer<Stop> stops : register(t1);
        float4 main(OutputVertex v) : SV_Target {
            [branch] if (v.paint < 0) return v.color;
            Gradient g = paints[v.paint];
            float2 d = v.world - g.start;
            float t = g.radial != 0
                ? sqrt(dot(d, d) * g.reciprocalLengthSquared)
                : dot(d, g.axis) * g.reciprocalLengthSquared;
            t = saturate(t);
            Stop a = stops[g.first];
            if (t < a.position) return premultiply(a.argb);
            [loop] for (uint j = 1; j < g.count; ++j) {
                Stop b = stops[g.first + j];
                if (t < b.position) {
                    float w = (t - a.position) / (b.position - a.position);
                    return lerp(premultiply(a.argb), premultiply(b.argb), w);
                }
                a = b;
            }
            return premultiply(a.argb);
        }
        """;
}
