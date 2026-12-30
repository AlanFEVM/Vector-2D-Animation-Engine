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

/// <summary>Screen-width round strokes. Each contour contributes at most once
/// per sample per pass, even at joins, retraced edges and self-intersections.</summary>
public sealed class GpuOutlineStream : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Segment(Vector2 A, Vector2 B, uint Contour);
    private readonly record struct Parameters(Vector4 Basis, Vector4 Screen, Vector4 Color, Vector4 Radius);
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _immediate, _commands;
    private readonly ID2D1DeviceContext _target;
    private readonly ID3D11Buffer _parameters;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _ps;
    private readonly ID3D11VertexShader _resolveVs;
    private readonly ID3D11PixelShader _resolvePs;
    private ID3D11ShaderResourceView? _samples;
    private ID3D11RenderTargetView? _resolved;
    private readonly ID3D11DepthStencilState _depth;
    private readonly ID3D11RasterizerState _raster;
    private readonly ID3D11BlendState _over;
    private ID3D11ShaderResourceView? _segments;
    private GpuTriangleStream.Output? _output;
    private ID3D11DepthStencilView? _coverage;
    private int _count;
    private (Camera2D Camera, int Width, int Height, int Color)? _rendered;

    public static (byte[] Vertex, byte[] Pixel, byte[] ResolveVertex, byte[] ResolvePixel) Compile(Func<string, string, byte[]> compile) =>
        (compile(Shared + Vertex, "vs_5_0"), compile(Shared + Pixel, "ps_5_0"),
            compile(ResolveVertex, "vs_5_0"), compile(ResolvePixel, "ps_5_0"));

    public GpuOutlineStream(ID3D11Device device, ID3D11DeviceContext immediate, ID2D1DeviceContext target,
        (byte[] Vertex, byte[] Pixel, byte[] ResolveVertex, byte[] ResolvePixel) shaders)
    {
        _device = device;
        _immediate = immediate;
        _target = target;
        try
        {
            if (device.CheckMultisampleQualityLevels(Format.D32_Float, 8) == 0 ||
                device.CheckMultisampleQualityLevels(Format.R16_Float, 8) == 0)
                throw new NotSupportedException("8x outline coverage unavailable.");
            _commands = device.CreateDeferredContext();
            _vs = device.CreateVertexShader(shaders.Vertex);
            _ps = device.CreatePixelShader(shaders.Pixel);
            _resolveVs = device.CreateVertexShader(shaders.ResolveVertex);
            _resolvePs = device.CreatePixelShader(shaders.ResolvePixel);
            _parameters = device.CreateBuffer(new Parameters[1], BindFlags.ConstantBuffer, ResourceUsage.Default,
                CpuAccessFlags.None, ResourceOptionFlags.None, 0, 0);
            _depth = device.CreateDepthStencilState(new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.Greater));
            _over = device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha,
                Blend.One, Blend.InverseSourceAlpha));
            _raster = device.CreateRasterizerState(new RasterizerDescription
            {
                FillMode = Vortice.Direct3D11.FillMode.Solid, CullMode = CullMode.None,
                DepthClipEnable = true, MultisampleEnable = true
            });
        }
        catch { Dispose(); throw; }
    }

    public void ClearSegments()
    {
        _rendered = null;
        _segments?.Dispose();
        _segments = null;
        _count = 0;
    }

    public bool TryUpload(System.Drawing.PointF[][] contours)
    {
        int capacity = 0;
        foreach (var contour in contours)
        {
            if (contour.Length < 2) return false;
            int count = contour.Length == 2 ? 1 : contour.Length;
            if (count > 2_000_000 - capacity) return false;
            capacity += count;
        }
        if (capacity == 0) return false;
        var segments = new Segment[capacity];
        int n = 0;
        for (int i = 0; i < contours.Length; i++)
        {
            var points = contours[i];
            var a = points.Length > 2 ? points[^1] : points[0];
            for (int j = points.Length > 2 ? 0 : 1; j < points.Length; ++j)
            {
                var b = points[j];
                segments[n++] = new(new(a.X, a.Y), new(b.X, b.Y), (uint)i + 1);
                a = b;
            }
        }
        using var buffer = _device.CreateBuffer(segments, BindFlags.ShaderResource, ResourceUsage.Immutable,
            CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, structureByteStride: (uint)Marshal.SizeOf<Segment>());
        var view = _device.CreateShaderResourceView(buffer);
        _segments?.Dispose();
        _segments = view;
        _count = n;
        _rendered = null;
        return true;
    }

    public ID2D1Bitmap Draw(Camera2D camera, int width, int height, int argb)
    {
        if (_segments is null) throw new InvalidOperationException("No outline data.");
        var view = (camera, width, height, argb);
        if (_rendered == view && _output is not null) return _output.Bitmap;
        _rendered = null;
        if (_output != null) _target.Flush(out _, out _);
        if (_output == null || width != _output.Width || height != _output.Height)
        {
            var desc = new Texture2DDescription(Format.D32_Float, (uint)width, (uint)height,
                1, 1, BindFlags.DepthStencil) { SampleDescription = new SampleDescription(8, 0) };
            using var texture = _device.CreateTexture2D(desc);
            _coverage?.Dispose();
            _coverage = _device.CreateDepthStencilView(texture);
            _samples?.Dispose();
            _resolved?.Dispose();
            _output?.Dispose();
            _output = new(_device, _target, width, height, outlineCoverage: true);
            _samples = _device.CreateShaderResourceView(_output.Multisample);
            _resolved = _device.CreateRenderTargetView(_output.Resolved);
        }
        var m = camera.Transform(default, 0);
        var c = _commands;
        c.ClearRenderTargetView(_output.Surface, new Color4(0, 0, 0, 0));
        c.OMSetRenderTargets(_output.Surface, _coverage);
        c.OMSetDepthStencilState(_depth);
        c.OMSetBlendState(_over);
        c.RSSetState(_raster);
        c.RSSetViewport(new Viewport(0, 0, width, height));
        c.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        c.VSSetShader(_vs);
        c.VSSetShaderResource(0, _segments);
        c.VSSetConstantBuffer(0, _parameters);
        c.PSSetShader(_ps);
        c.PSSetConstantBuffer(0, _parameters);
        // Both passes use the same RGB, so their source-over operations commute.
        Stroke(2.5f, 48);
        Stroke(.7f, 220);
        // All strokes share one color. Keep only coverage in the MSAA surface
        // and quantize once after resolving, avoiding repeated UNORM blends.
        c.OMSetRenderTargets(_resolved!);
        c.OMSetBlendState(null!);
        c.VSSetShader(_resolveVs);
        c.PSSetShader(_resolvePs);
        c.PSSetShaderResource(0, _samples!);
        c.Draw(3, 0);
        c.PSSetShaderResource(0, null!);
        c.OMSetRenderTargets((ID3D11RenderTargetView)null!);
        using var batch = c.FinishCommandList(false);
        _immediate.ExecuteCommandList(batch, true);
        _rendered = view;
        return _output.Bitmap;

        void Stroke(float radius, float alpha)
        {
            var color = new Vector4(argb >> 16 & 255, argb >> 8 & 255, argb & 255, alpha) / 255;
            var p = new Parameters(new(m.M11, m.M12, m.M21, m.M22), new(m.M31, m.M32, 2f / width, -2f / height),
                color, new(radius, 0, 0, 0));
            c.ClearDepthStencilView(_coverage!, DepthStencilClearFlags.Depth, 0, 0);
            c.UpdateSubresource(in p, _parameters, 0, 0, 0, null);
            c.Draw((uint)_count * 6, 0);
        }
    }

    public void Dispose()
    {
        _samples?.Dispose(); _resolved?.Dispose();
        _resolveVs?.Dispose(); _resolvePs?.Dispose();
        _coverage?.Dispose(); _output?.Dispose(); _segments?.Dispose();
        _over?.Dispose(); _raster?.Dispose(); _depth?.Dispose();
        _parameters?.Dispose(); _vs?.Dispose(); _ps?.Dispose(); _commands?.Dispose();
    }

    private const string ResolveVertex = """
        float4 main(uint id : SV_VertexID) : SV_Position {
            return float4(id == 1 ? 3 : -1, id == 2 ? 3 : -1, 0, 1);
        }
        """;
    private const string ResolvePixel = """
        cbuffer Params : register(b0) { float4 basis, screen, color, radius; };
        Texture2DMS<float, 8> coverage : register(t0);
        float4 main(float4 position : SV_Position) : SV_Target {
            float sum = 0;
            [unroll] for (int i = 0; i < 8; ++i)
                sum += coverage.Load(int2(position.xy), i);
            return float4(color.rgb, 1) * (sum / 8);
        }
        """;

    private const string Shared = """
        cbuffer Params : register(b0) { float4 basis, screen, color, radius; };
        struct V { float4 pos : SV_Position; sample float2 uv : TEXCOORD0; nointerpolation float len : TEXCOORD1; };
        """;
    private const string Vertex = """
        struct Segment { float2 a, b; uint contour; };
        StructuredBuffer<Segment> lines : register(t0);
        float2 project(float2 p) { return p.x * basis.xy + p.y * basis.zw; }
        V main(uint vertex : SV_VertexID) {
            Segment s = lines[vertex / 6];
            uint i = vertex % 6;
            float2 d = project(s.b - s.a);
            float len = length(d);
            float2 axis = len > 0 ? d / len : float2(1,0);
            V o;
            o.len = len;
            o.uv = float2((i == 1 || i == 3 || i == 4) ? len + radius.x : -radius.x,
                          (i == 2 || i == 4 || i == 5) ? radius.x : -radius.x);
            float2 p = project(s.a) + screen.xy + axis * o.uv.x + float2(-axis.y,axis.x) * o.uv.y;
            o.pos = float4(p * screen.zw + float2(-1,1), s.contour / 16777216.0, 1);
            return o;
        }
        """;
    private const string Pixel = """
        float4 main(V v) : SV_Target {
            float2 d = float2(v.uv.x - clamp(v.uv.x, 0, v.len), v.uv.y);
            clip(radius.x * radius.x - dot(d,d));
            return color.aaaa;
        }
        """;
}
