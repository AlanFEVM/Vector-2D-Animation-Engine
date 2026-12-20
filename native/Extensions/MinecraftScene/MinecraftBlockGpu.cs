using System.Numerics;
using System.Runtime.CompilerServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Color4 = Vortice.Mathematics.Color4;
using D2D = Vortice.Direct2D1;
using Viewport = Vortice.Mathematics.Viewport;

namespace VectorAnimationEngine;

// Owns the temporary editor's swap chain. No terrain buffers or state are shared with playback.
internal sealed class MinecraftBlockGpu : IDisposable
{
    private static readonly uint Stride = (uint)Unsafe.SizeOf<MinecraftBlockVertex>();
    private readonly StageGpuDevice _host;
    private readonly ID3D11InputLayout _layout;
    private readonly ID3D11VertexShader _vertexShader;
    private readonly ID3D11PixelShader _solidShader;
    private readonly ID3D11PixelShader _transparentShader;
    private readonly ID3D11PixelShader _lineShader;
    private readonly ID3D11SamplerState _sampler;
    private readonly ID3D11RasterizerState _rasterizer;
    private readonly ID3D11DepthStencilState _depthWrite;
    private readonly ID3D11DepthStencilState _depthRead;
    private readonly ID3D11DepthStencilState _depthOff;
    private readonly ID3D11BlendState _blend;
    private readonly ID3D11BlendState _opaque;
    private readonly ID3D11Buffer _camera;
    private readonly uint _samples;
    private ID3D11Texture2D? _backBuffer;
    private ID3D11Texture2D? _multisample;
    private ID3D11Texture2D? _resolved;
    private ID3D11RenderTargetView? _target;
    private ID3D11DepthStencilView? _depth;
    private Size _size;
    private ID3D11Buffer? _mesh;
    private ID3D11ShaderResourceView? _atlas;
    private byte[]? _atlasPixels;
    private int _atlasTileSize;
    private int _solidCount;
    private TransparentTriangles? _transparent;
    private ID3D11Buffer? _lines;
    private int _lineCapacity;
    private bool _disposed;

    internal MinecraftBlockGpu(IntPtr hwnd, Size size)
    {
        using var factory = D2D.D2D1.D2D1CreateFactory<D2D.ID2D1Factory1>(D2D.FactoryType.SingleThreaded, D2D.DebugLevel.None);
        _host = StageGpuDevice.TryCreate(hwnd, size, factory)
            ?? throw new InvalidOperationException("No hardware graphics device is available for the block editor.");
        try
        {
            var device = _host.Device;
            if (device.FeatureLevel < FeatureLevel.Level_10_0)
                throw new InvalidOperationException("The block editor requires Direct3D feature level 10.0 or higher.");
            _samples = 1;
            foreach (var samples in new uint[] { 4, 2 })
            {
                if (device.CheckMultisampleQualityLevels(Format.B8G8R8A8_UNorm_SRgb, samples) == 0
                    || device.CheckMultisampleQualityLevels(Format.D32_Float, samples) == 0
                    || !device.CheckFormatSupport(Format.B8G8R8A8_UNorm_SRgb).HasFlag(FormatSupport.MultisampleResolve)) continue;
                _samples = samples;
                break;
            }
            var vertexCode = StageGpuOpticalShader.CompileComputeShader(VertexSource, "vs_4_0");
            _vertexShader = device.CreateVertexShader(vertexCode);
            _layout = device.CreateInputLayout([
                new("POSITION", 0, Format.R32G32B32_Float, 0, 0),
                new("TEXCOORD", 0, Format.R32G32_Float, 12, 0),
                new("COLOR", 0, Format.R32G32B32A32_Float, 20, 0),
                new("TEXCOORD", 1, Format.R32G32B32A32_Float, 36, 0)
            ], vertexCode);
            var solid = TextureSource + (_samples > 1 ? CoverageSource : SolidSource);
            _solidShader = device.CreatePixelShader(StageGpuOpticalShader.CompileComputeShader(solid, "ps_4_0"));
            _transparentShader = device.CreatePixelShader(StageGpuOpticalShader.CompileComputeShader(TextureSource + TransparentSource, "ps_4_0"));
            _lineShader = device.CreatePixelShader(StageGpuOpticalShader.CompileComputeShader(LineSource, "ps_4_0"));
            _camera = device.CreateBuffer(64, BindFlags.ConstantBuffer);
            _sampler = device.CreateSamplerState(new SamplerDescription(Filter.MinMagPointMipLinear, TextureAddressMode.Clamp));
            _rasterizer = device.CreateRasterizerState(new RasterizerDescription
            {
                FillMode = FillMode.Solid, CullMode = CullMode.None, DepthClipEnable = true, MultisampleEnable = _samples > 1
            });
            // LessEqual preserves coplanar overlays such as the tinted grass side.
            _depthWrite = device.CreateDepthStencilState(DepthStencilDescription.Default);
            _depthRead = device.CreateDepthStencilState(DepthStencilDescription.DepthRead);
            _depthOff = device.CreateDepthStencilState(DepthStencilDescription.None);
            _blend = device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha));
            var opaque = BlendDescription.Opaque;
            opaque.AlphaToCoverageEnable = _samples > 1;
            opaque.RenderTarget[0].RenderTargetWriteMask = ColorWriteEnable.Red | ColorWriteEnable.Green | ColorWriteEnable.Blue;
            _opaque = device.CreateBlendState(opaque);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void SetMesh(MinecraftBlockVertex[] vertices, int solidCount, byte[] pixels, int width, int tileSize)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)solidCount > vertices.Length || solidCount % 3 != 0 || vertices.Length % 3 != 0)
            throw new ArgumentException("Block geometry must contain complete triangles.", nameof(vertices));

        ID3D11Buffer? mesh = null;
        ID3D11ShaderResourceView? view = null;
        var reuseAtlas = _atlas is not null && _atlasTileSize == tileSize && pixels.AsSpan().SequenceEqual(_atlasPixels);
        TransparentTriangles? transparent = null;
        try
        {
            if (vertices.Length != 0)
            {
                mesh = _host.Device.CreateBuffer(vertices, BindFlags.VertexBuffer, ResourceUsage.Immutable);
                if (!reuseAtlas) view = UploadAtlas(pixels, width, tileSize);
                if (vertices.Length > solidCount)
                    transparent = new TransparentTriangles(_host.Device, vertices.AsSpan(solidCount));
            }
        }
        catch
        {
            transparent?.Dispose();
            view?.Dispose();
            mesh?.Dispose();
            throw;
        }

        _mesh?.Dispose();
        if (!reuseAtlas)
        {
            _atlas?.Dispose();
            _atlas = view;
            _atlasTileSize = tileSize;
            _atlasPixels = pixels.Length <= 4 * 1024 * 1024 ? pixels : null;
        }
        _transparent?.Dispose();
        _mesh = mesh;
        _transparent = transparent;
        _solidCount = solidCount;
    }

    private ID3D11ShaderResourceView UploadAtlas(byte[] pixels, int width, int tileSize)
    {
        var device = _host.Device;
        const Format format = Format.B8G8R8A8_UNorm_SRgb;
        // Every mip must start on an exact tile boundary, even for non-power-of-two packs.
        uint levels = device.CheckFormatSupport(format).HasFlag(FormatSupport.MipAutogen)
            ? 1u + (uint)BitOperations.TrailingZeroCount((uint)tileSize) : 1;
        var description = new Texture2DDescription(format, (uint)width, (uint)width, 1, levels, BindFlags.ShaderResource);
        if (levels > 1)
        {
            description.BindFlags |= BindFlags.RenderTarget;
            description.MiscFlags = ResourceOptionFlags.GenerateMips;
        }
        using var texture = device.CreateTexture2D(description);
        _host.ImmediateContext.UpdateSubresource(pixels, texture, 0, (uint)width * 4, 0, null);
        var view = device.CreateShaderResourceView(texture);
        try
        {
            if (levels > 1) _host.ImmediateContext.GenerateMips(view);
            return view;
        }
        catch
        {
            view.Dispose();
            throw;
        }
    }

    private void Resize(Size size)
    {
        if (_size == size) return;
        _size = default;
        _target?.Dispose();
        _target = null;
        _depth?.Dispose();
        _depth = null;
        _multisample?.Dispose();
        _multisample = null;
        _resolved?.Dispose();
        _resolved = null;
        _backBuffer?.Dispose();
        _backBuffer = null;
        _host.Resize(size);
        using var surface = _host.TargetBitmap!.Surface;
        _backBuffer = surface.QueryInterface<ID3D11Texture2D>();
        if (_samples > 1)
        {
            // Resolve in linear light before copying the encoded result into the UNorm swap chain.
            _resolved = _host.Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm_SRgb,
                (uint)size.Width, (uint)size.Height, 1, 1, BindFlags.None));
            _multisample = _host.Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm_SRgb,
                (uint)size.Width, (uint)size.Height, 1, 1, BindFlags.RenderTarget)
                { SampleDescription = new(_samples, 0) });
        }
        var dimension = _samples > 1 ? RenderTargetViewDimension.Texture2DMultisampled : RenderTargetViewDimension.Texture2D;
        _target = _host.Device.CreateRenderTargetView(_multisample ?? _backBuffer,
            new RenderTargetViewDescription(dimension, Format.B8G8R8A8_UNorm_SRgb));
        using var depth = _host.Device.CreateTexture2D(new Texture2DDescription(Format.D32_Float,
            (uint)size.Width, (uint)size.Height, 1, 1, BindFlags.DepthStencil)
            { SampleDescription = new(_samples, 0) });
        _depth = _host.Device.CreateDepthStencilView(depth);
        _size = size;
    }

    internal void Draw(Size size, Matrix4x4 viewProjection, Color background, ReadOnlySpan<MinecraftBlockVertex> lines,
        int floorCount, bool multiCellStroke)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)floorCount > lines.Length || floorCount % 2 != 0 || lines.Length % 2 != 0)
            throw new ArgumentException("Grid and selection overlays must contain complete line segments.", nameof(lines));
        if (size.Width <= 0 || size.Height <= 0) return;
        Resize(size);
        var context = _host.ImmediateContext;
        context.UpdateSubresource(in viewProjection, _camera);
        context.ClearRenderTargetView(_target!, new Color4(Linear(background.R), Linear(background.G), Linear(background.B), 1));
        context.ClearDepthStencilView(_depth!, DepthStencilClearFlags.Depth, 1, 0);
        context.OMSetRenderTargets(_target!, _depth);
        context.RSSetViewport(new Viewport(0, 0, size.Width, size.Height));
        context.RSSetState(_rasterizer);
        context.IASetInputLayout(_layout);
        context.VSSetShader(_vertexShader);
        context.VSSetConstantBuffer(0, _camera);
        if (_mesh is not null)
        {
            context.OMSetBlendState(_opaque);
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.IASetVertexBuffer(0, _mesh, Stride);
            context.PSSetSampler(0, _sampler);
            context.PSSetShaderResource(0, _atlas!);
            context.OMSetDepthStencilState(_depthWrite);
            context.PSSetShader(_solidShader);
            context.Draw((uint)_solidCount, 0);
        }
        context.OMSetBlendState(_blend);
        var hover = !multiCellStroke && lines.Length > floorCount;
        var requiredVertices = hover ? Math.Max(floorCount, (lines.Length - floorCount) * 3) : lines.Length;
        if (requiredVertices > _lineCapacity)
        {
            var capacity = BitOperations.RoundUpToPowerOf2((uint)requiredVertices);
            var replacement = _host.Device.CreateBuffer(capacity * Stride, BindFlags.VertexBuffer);
            _lines?.Dispose();
            _lines = replacement;
            _lineCapacity = (int)capacity;
        }
        var thinLines = hover ? lines[..floorCount] : lines;
        if (!thinLines.IsEmpty)
        {
            var region = new Vortice.Mathematics.Box(0, 0, 0, thinLines.Length * (int)Stride, 1, 1);
            context.UpdateSubresource(thinLines, _lines!, 0, 0, 0, region);
        }
        // Draw the floor below translucent materials and the outline above them.
        if (floorCount != 0) DrawLines(0, floorCount, _depthRead);
        if (_transparent is not null)
        {
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.IASetVertexBuffer(0, _mesh!, Stride);
            context.OMSetDepthStencilState(_depthRead);
            context.PSSetShader(_transparentShader);
            _transparent.Draw(context, viewProjection, _solidCount);
        }
        if (hover)
            DrawHoverOutline(lines[floorCount..], viewProjection, size);
        else if (floorCount < lines.Length)
            DrawLines(floorCount, lines.Length - floorCount, _depthOff);
        if (_multisample is not null)
        {
            context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
            context.ResolveSubresource(_resolved!, 0, _multisample, 0, Format.B8G8R8A8_UNorm_SRgb);
            context.CopyResource(_backBuffer!, _resolved!);
        }
        _host.Present();

        void DrawLines(int first, int count, ID3D11DepthStencilState depthState)
        {
            context.IASetVertexBuffer(0, _lines!, Stride);
            context.IASetPrimitiveTopology(PrimitiveTopology.LineList);
            context.PSSetShader(_lineShader);
            context.OMSetDepthStencilState(depthState);
            context.Draw((uint)count, (uint)first);
        }
    }

    private void DrawHoverOutline(ReadOnlySpan<MinecraftBlockVertex> edges, Matrix4x4 camera, Size size)
    {
        // Expand the 12 edges in screen space so zooming doesn't change the stroke width.
        const float halfWidth = 1.25f;
        var pixels = new Vector2(size.Width, size.Height) * .5f;
        // Allow for the change in surface depth across the stroke on inclined faces.
        // The perspective camera's W axis is unit length. Remove pan from the focal length.
        var forward = new Vector3(camera.M14, camera.M24, camera.M34);
        var horizontal = new Vector3(camera.M11, camera.M21, camera.M31);
        var depth = new Vector3(camera.M13, camera.M23, camera.M33);
        var focalPixels = Vector3.Cross(horizontal, forward).Length() * pixels.X;
        var depthScale = MathF.Abs(camera.M43 - camera.M44 * Vector3.Dot(depth, forward));
        var bias = 2 * halfWidth * depthScale / focalPixels;
        Span<MinecraftBlockVertex> triangles = stackalloc MinecraftBlockVertex[12 * 6];
        var count = 0;
        for (var i = 0; i < edges.Length; i += 2)
        {
            var start = Vector4.Transform(new Vector4(edges[i].Position, 1), camera);
            var end = Vector4.Transform(new Vector4(edges[i + 1].Position, 1), camera);
            if (start.W <= 0 || end.W <= 0) continue;
            var a = new Vector3(start.X, start.Y, start.Z) / start.W;
            var b = new Vector3(end.X, end.Y, end.Z) / end.W;
            a.Z -= Math.Min(bias / start.W, .0015f);
            b.Z -= Math.Min(bias / end.W, .0015f);
            var delta = new Vector2(b.X - a.X, b.Y - a.Y) * pixels;
            if (delta.LengthSquared() < .0001f) continue;
            var tangent = Vector2.Normalize(delta) * halfWidth;
            var normal = new Vector3(new Vector2(-tangent.Y, tangent.X) / pixels, 0);
            var cap = new Vector3(tangent / pixels, 0);
            a -= cap;
            b += cap;
            var color = edges[i].Color;
            triangles[count++] = new(a - normal, default, color);
            triangles[count++] = new(a + normal, default, color);
            triangles[count++] = new(b - normal, default, color);
            triangles[count++] = new(b - normal, default, color);
            triangles[count++] = new(a + normal, default, color);
            triangles[count++] = new(b + normal, default, color);
        }
        if (count == 0) return;
        var context = _host.ImmediateContext;
        var identity = Matrix4x4.Identity;
        context.UpdateSubresource(in identity, _camera);
        var region = new Vortice.Mathematics.Box(0, 0, 0, count * (int)Stride, 1, 1);
        context.UpdateSubresource((ReadOnlySpan<MinecraftBlockVertex>)triangles[..count], _lines!, 0, 0, 0, region);
        context.IASetVertexBuffer(0, _lines!, Stride);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.PSSetShader(_lineShader);
        context.OMSetDepthStencilState(_depthRead);
        context.Draw((uint)count, 0);
    }

    private static float Linear(byte value)
    {
        var channel = value / 255f;
        return channel <= 0.04045f ? channel / 12.92f : MathF.Pow((channel + 0.055f) / 1.055f, 2.4f);
    }

    // Reuse the vertex buffer for both passes. Only the translucent index order depends on the camera.
    private sealed class TransparentTriangles : IDisposable
    {
        private readonly ID3D11Buffer _buffer;
        private readonly Vector3[] _centers;
        private readonly float[] _depths;
        private readonly int[] _order;
        private readonly int[] _indices;
        private Vector3? _lastAxis;

        internal TransparentTriangles(ID3D11Device device, ReadOnlySpan<MinecraftBlockVertex> vertices)
        {
            _centers = new Vector3[vertices.Length / 3];
            _depths = new float[_centers.Length];
            _order = new int[_centers.Length];
            _indices = new int[vertices.Length];
            for (var i = 0; i < _centers.Length; i++)
            {
                var triangle = vertices.Slice(i * 3, 3);
                _centers[i] = (triangle[0].Position + triangle[1].Position + triangle[2].Position) / 3;
            }
            _buffer = device.CreateBuffer((uint)_indices.Length * sizeof(int), BindFlags.IndexBuffer);
        }

        internal void Draw(ID3D11DeviceContext context, Matrix4x4 camera, int baseVertex)
        {
            var axis = new Vector3(camera.M13, camera.M23, camera.M33);
            if (_lastAxis != axis)
            {
                for (var i = 0; i < _centers.Length; i++)
                {
                    _depths[i] = -Vector3.Dot(_centers[i], axis);
                    _order[i] = i;
                }
                Array.Sort(_depths, _order);
                for (var i = 0; i < _order.Length; i++)
                {
                    var start = 3 * _order[i];
                    _indices[3 * i] = start;
                    _indices[3 * i + 1] = start + 1;
                    _indices[3 * i + 2] = start + 2;
                }
                context.UpdateSubresource(_indices, _buffer);
                _lastAxis = axis;
            }
            context.IASetIndexBuffer(_buffer, Format.R32_UInt, 0);
            context.DrawIndexed((uint)_indices.Length, 0, baseVertex);
        }

        public void Dispose() => _buffer.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _transparent?.Dispose();
        _mesh?.Dispose();
        _atlas?.Dispose();
        _lines?.Dispose();
        _target?.Dispose();
        _multisample?.Dispose();
        _resolved?.Dispose();
        _backBuffer?.Dispose();
        _depth?.Dispose();
        _camera?.Dispose();
        _blend?.Dispose();
        _opaque?.Dispose();
        _depthOff?.Dispose();
        _depthRead?.Dispose();
        _depthWrite?.Dispose();
        _rasterizer?.Dispose();
        _sampler?.Dispose();
        _lineShader?.Dispose();
        _transparentShader?.Dispose();
        _solidShader?.Dispose();
        _vertexShader?.Dispose();
        _layout?.Dispose();
        _host.Dispose();
    }

    private const string VertexSource = """
        cbuffer Camera : register(b0) { row_major float4x4 viewProjection; };
        struct Vertex {
            float4 position : SV_Position;
            centroid float2 uv : TEXCOORD0;
            float4 color : COLOR0;
            nointerpolation float4 tile : TEXCOORD1;
        };
        Vertex main(float3 position : POSITION, float2 uv : TEXCOORD0, float4 color : COLOR0, float4 tile : TEXCOORD1) {
            Vertex result;
            result.position = mul(float4(position, 1), viewProjection);
            result.uv = uv;
            result.color = color;
            result.tile = tile;
            return result;
        }
        """;

    private const string TextureSource = """
        Texture2D atlas : register(t0);
        SamplerState tileSampler : register(s0);
        struct Fragment {
            float4 position : SV_Position;
            centroid float2 uv : TEXCOORD0;
            float4 color : COLOR0;
            nointerpolation float4 tile : TEXCOORD1;
        };
        float4 material(Fragment input) {
            uint width, height, levels;
            atlas.GetDimensions(0, width, height, levels);
            float2 size = float2(width, height);
            float4 tile = input.tile;
            float2 texel = input.uv * tile.zw;
            float2 dx = ddx(texel), dy = ddy(texel);
            // A smaller image inside an atlas slot may have fewer aligned mips.
            uint dimensions = (uint)tile.z | (uint)tile.w;
            float last = min(float(levels - 1), log2(float(dimensions & (0u - dimensions))));
            float lod = min(last, 0.5 * log2(max(1.0, max(dot(dx, dx), dot(dy, dy)))));
            // Point filtering preserves the original pixels. Blend only between
            // mip levels when multiple texels project onto the same screen pixel.
            float2 location = tile.xy + clamp(texel, 0.5, tile.zw - 0.5);
            return atlas.SampleLevel(tileSampler, location / size, lod) * input.color;
        }

        """;

    private const string SolidSource = """
        float4 main(Fragment input) : SV_Target {
            float4 pixel = material(input);
            clip(pixel.a - 0.5);
            return float4(pixel.rgb / pixel.a, 1);
        }
        """;

    private const string CoverageSource = """
        float4 main(Fragment input) : SV_Target {
            float4 pixel = material(input);
            return float4(pixel.rgb / max(pixel.a, 0.0001), pixel.a);
        }
        """;

    private const string TransparentSource = """
        float4 main(Fragment input) : SV_Target {
            return material(input);
        }
        """;

    private const string LineSource = """
        float4 main(float4 position : SV_Position, centroid float2 uv : TEXCOORD0, float4 color : COLOR0) : SV_Target {
            return float4(color.rgb * color.a, color.a);
        }
        """;
}
