using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace VectorAnimationEngine;

// Coverage, filter settings and ordering are rebuilt for the actual zoom
// on every frame, including the settled frame. No raster is reused as input.
internal sealed class StageGpuGlow(StageGpuDevice host) : IDisposable
{
    internal const int MaximumSupport = 256;
    private const int AtlasWidth = 4096;
    private const int MaximumMaskRows = 8192;
    // Two compact input textures plus the expanded mask, at most 192 MiB.
    private const int RowBudget = 3 * AtlasWidth;
    private const int Tile = 16;
    private static readonly Lazy<byte[]> Horizontal = Shader("HORIZONTAL");
    private static readonly Lazy<byte[]> Vertical = Shader("VERTICAL");
    private static readonly Lazy<byte[]> Blend = Shader("COMPOSITE");

    private static Lazy<byte[]> Shader(string pass) => new(() =>
    {
        var assembly = typeof(StageGpuGlow).Assembly;
        using var compiled = assembly.GetManifestResourceStream($"SymbolFilters.Glow.{pass}.cso");
        if (compiled is not null)
        {
            var bytes = new byte[compiled.Length];
            compiled.ReadExactly(bytes);
            return bytes;
        }
        using var source = new StreamReader(assembly.GetManifestResourceStream("StageGpuGlow.hlsl")!);
        return StageGpuOpticalShader.CompileComputeShader($"#define {pass}\n" + source.ReadToEnd());
    });
    internal readonly record struct Group(int Start, int End, Rectangle Bounds, Point Offset, Rectangle Clip);
    private readonly record struct Emitter(Vector4 Bounds, Vector4 Cell, Vector4 Kernel, Vector4 Tint, Vector4 Effect);
    internal readonly List<Group> Groups = [];
    internal readonly List<(VectorScene Scene, IReadOnlyList<int> Objects, ID2D1CommandList? Vectors)> Draws = [];
    internal readonly LayerTree HostTree = new(), UnderlayTree = new();
    private readonly Dictionary<(double Radius, int Passes, bool Additive), int> _kernels = [];
    private readonly Upload<Emitter> _emitters = new();
    private readonly Upload<float> _weights = new();
    private readonly Upload<int> _tiles = new();
    private int[] _cursor = [];
    private int _x, _y, _rowHeight, _sourceY, _sourceRowHeight, _width, _height, _lines;
    private Surface? _atlas, _horizontal, _mask, _backdrop, _output;
    private ID3D11DeviceContext? _commands;
    private ID3D11ComputeShader? _blurX, _blurY, _blend;
    internal ID2D1Bitmap1 Atlas => _atlas!.Image!;
    internal ID2D1Bitmap1 Backdrop => _backdrop!.Image!;

    // Building hundreds of child lists every wheel tick causes periodic GC.
    // These are the full inputs to BuildLayerTree, including direct array edits.
    internal sealed class LayerTree
    {
        private string[] _ids = [], _parents = [];
        private DrawingLayerKind[] _kinds = [];
        private IReadOnlyList<int>[] _children = [];

        internal IReadOnlyList<int>[] Get(VectorScene scene)
        {
            if (_children.Length == scene.LayerCount + 1 && scene.LayerIds.AsSpan().SequenceEqual(_ids)
                && scene.LayerParentIds.AsSpan().SequenceEqual(_parents)
                && scene.LayerKinds.AsSpan().SequenceEqual(_kinds, EqualityComparer<DrawingLayerKind>.Default))
                return _children;
            _ids = [.. scene.LayerIds];
            _parents = [.. scene.LayerParentIds];
            _kinds = [.. scene.LayerKinds];
            return _children = LayerBlendCompositor.BuildLayerTree(scene);
        }
    }

    internal void EndFrame()
    {
        Draws.Clear();
        Groups.Clear();
        _kernels.Clear();
        _weights.Count = _emitters.Count = 0;
        _x = _y = _rowHeight = _sourceY = _sourceRowHeight = _width = _height = _lines = 0;
    }

    internal bool Add(int first, RectangleF bounds, SymbolFilters filters, float opacity, StageControl stage)
    {
        var glow = filters.Glow;
        float zoom = stage.ActiveViewZoom;
        var pad = SymbolFilterRasterizer.GetPadding(filters, zoom);
        int rx = pad.Left, ry = pad.Top;
        if (rx > MaximumSupport || ry > MaximumSupport) return false;
        var original = bounds;
        bounds.Intersect(Rectangle.Inflate(stage.ClientRectangle, rx, ry));
        if (bounds.Width <= 0 || bounds.Height <= 0) return true;
        var box = Rectangle.FromLTRB((int)MathF.Floor(bounds.Left) - rx, (int)MathF.Floor(bounds.Top) - ry,
            (int)MathF.Ceiling(bounds.Right) + rx, (int)MathF.Ceiling(bounds.Bottom) + ry);
        if (box.Width > AtlasWidth || Groups.Count >= 4096) return false;
        if (_x + box.Width > AtlasWidth)
        {
            _x = 0;
            _y += _rowHeight;
            _sourceY += _sourceRowHeight;
            _rowHeight = _sourceRowHeight = 0;
        }
        // Only the vertical pass generates rows above and below the source.
        // Omit those empty rows from both the D2D atlas and the horizontal pass.
        int sourceHeight = box.Height - 2 * ry;
        _rowHeight = Math.Max(_rowHeight, box.Height);
        _sourceRowHeight = Math.Max(_sourceRowHeight, sourceHeight);
        int maskRows = _y + _rowHeight;
        if (maskRows > MaximumMaskRows || maskRows + 2 * (_sourceY + _sourceRowHeight) > RowBudget)
            return false;
        var source = new Rectangle(box.Left, box.Top + ry, box.Width, sourceHeight);
        var offset = new Point(_x - source.Left, _sourceY - source.Top);
        // The uncropped bounds already include strokes, joins and AA. Only
        // cropped cells can spill into another group during rasterization.
        var clip = ((RectangleF)source).Contains(original) ? Rectangle.Empty
            : new Rectangle(_x, _sourceY, box.Width, sourceHeight);
        Groups.Add(new(first, Draws.Count, box, offset, clip));
        // A full-screen background must not set the dispatch size of every
        // small light. Ordinary layers participate only in ordered blending.
        if (glow.Enabled && glow.Strength > 0)
        {
            _width = Math.Max(_width, box.Width);
            _height = Math.Max(_height, box.Height);
            _lines = Math.Max(_lines, sourceHeight);
        }

        var spread = glow.EffectiveSpread;
        int passes = SymbolFilterValidation.Passes(glow.Quality);
        int kx = Kernel(rx == 0 ? 0 : spread.X, zoom, passes, glow.Additive);
        int ky = Kernel(ry == 0 ? 0 : spread.Y, zoom, passes, glow.Additive);
        float Channel(int shift)
        {
            var c = (glow.ColorArgb >> shift & 255) / 255f;
            return glow.Additive ? SymbolGradientStops.Decode(c) : c;
        }
        _emitters.Add(new Emitter(new(box.X, box.Y, box.Width, box.Height), new(_x, _y, rx, ry),
            new(kx, ky, glow.Enabled ? glow.Strength : 0, 1 / glow.EffectiveGamma),
            new(Channel(16), Channel(8), Channel(0), (glow.ColorArgb >>> 24) / 255f * glow.Opacity),
            new(opacity, glow.Additive ? 1 : 0, _sourceY, 0)));
        _x += box.Width;
        return true;
    }

    // Convolve the exact fractional box kernels once per distinct axis. A
    // separable, positive kernel has the same support and normalization as
    // the repeated float passes. Flash's byte rounding is NOT separable this way.
    private int Kernel(float spread, float zoom, int passes, bool additive)
    {
        double radius = (double)spread * zoom / SymbolFilterRasterizer.BoxPasses;
        var key = (radius, passes, additive);
        if (_kernels.TryGetValue(key, out int offset)) return offset;
        offset = _weights.Count;
        _kernels.Add(key, offset);
        var (a, b) = additive ? SymbolFilterRasterizer.LightRadii(radius) : (radius, 0d);
        Span<double> values = stackalloc double[MaximumSupport * 2 + 1];
        Span<double> temp = stackalloc double[MaximumSupport * 2 + 1];
        values[0] = 1;
        int length = 1;
        for (int pass = 0; pass < passes; pass++)
        {
            length = Convolve(values, temp, length, a);
            length = Convolve(temp, values, length, b);
        }
        for (int i = 0; i < length; i++) _weights.Add((float)values[i]);
        return offset;

        static int Convolve(Span<double> input, Span<double> output, int length, double r)
        {
            int edge = (int)Math.Ceiling(r);
            double outer = r - edge + 1, scale = 1 / (2 * r + 1);
            int next = length + 2 * edge;
            output[..next].Clear();
            for (int i = 0; i < length; ++i)
            {
                double v = input[i] * scale;
                for (int j = 0; j <= 2 * edge; ++j)
                    output[i + j] += j == 0 || j == 2 * edge ? v * outer : v;
            }
            return next;
        }
    }

    internal bool Prepare(Size size)
    {
        if (Groups.Count == 0 || (long)size.Width * size.Height > LayerFilterBounds.MaximumCompositeSurfacePixels)
            return false;
        BuildTiles(size);
        var device = host.Device;
        _commands ??= device.CreateDeferredContext();
        _blurX ??= device.CreateComputeShader(Horizontal.Value, null);
        _blurY ??= device.CreateComputeShader(Vertical.Value, null);
        _blend ??= device.CreateComputeShader(Blend.Value, null);
        if (_backdrop?.Size != size)
        {
            _backdrop?.Dispose();
            _output?.Dispose();
            _backdrop = new Surface(host, size, Format.B8G8R8A8_UNorm);
            _output = new Surface(host, size, Format.R8G8B8A8_UNorm);
        }
        int rows = _sourceY + _sourceRowHeight;
        int maskRows = _y + _rowHeight;
        int columns = _y == 0 ? _x : AtlasWidth;
        if (_atlas is null || _atlas.Size.Height < rows || _atlas.Size.Width < columns || _mask!.Size.Height < maskRows)
        {
            _atlas?.Dispose();
            _horizontal?.Dispose();
            _mask?.Dispose();
            int growth = _y == 0 ? 2 : 5;
            int maskShare = maskRows * RowBudget / (maskRows + 2 * rows);
            int maskCapacity = Math.Min(Math.Min(MaximumMaskRows, maskShare),
                (maskRows * growth + 255) & ~255);
            int sourceCapacity = Math.Min((RowBudget - maskCapacity) / 2, (rows * growth + 255) & ~255);
            var capacity = new Size(Math.Min(AtlasWidth, (columns * 2 + 255) & ~255), sourceCapacity);
            _atlas = new Surface(host, capacity, Format.B8G8R8A8_UNorm);
            _horizontal = new Surface(host, capacity, Format.R32_Float);
            _mask = new Surface(host, new Size(capacity.Width, maskCapacity), Format.R32_Float);
        }
        return true;
    }

    // Compact lists preserve painter order without visiting every light at
    // every output pixel. The first tileCount + 1 entries are start offsets.
    private void BuildTiles(Size size)
    {
        int columns = (size.Width + Tile - 1) / Tile;
        int rows = (size.Height + Tile - 1) / Tile;
        int count = columns * rows;
        if (_cursor.Length < count) _cursor = new int[count];
        Array.Clear(_cursor, 0, count);
        Visit(false);
        _tiles.Count = 0;
        int end = count + 1;
        for (int i = 0; i < count; i++)
        {
            _tiles.Add(end);
            var n = _cursor[i];
            _cursor[i] = end;
            end += n;
        }
        _tiles.Add(end);
        _tiles.Reserve(end);
        _tiles.Count = end;
        Visit(true);

        void Visit(bool write)
        {
            for (int i = 0; i < Groups.Count; i++)
            {
                var rect = Groups[i].Bounds;
                int right = Math.Min(columns, (rect.Right + Tile - 1) / Tile);
                int bottom = Math.Min(rows, (rect.Bottom + Tile - 1) / Tile);
                for (int y = Math.Max(0, rect.Top / Tile); y < bottom; y++)
                for (int x = Math.Max(0, rect.Left / Tile); x < right; x++)
                {
                    int slot = _cursor[y * columns + x]++;
                    if (write) _tiles.Values[slot] = i;
                }
            }
        }
    }

    internal ID2D1Bitmap1 Composite()
    {
        using var trace = NavigationTrace.Measure();
        var c = _commands!;
        c.CSSetShaderResource(0, _emitters.Send(host.Device, c));
        c.CSSetShaderResource(1, _weights.Send(host.Device, c));
        c.CSSetShaderResource(2, _atlas!.View!);
        if (_width != 0)
        {
            // Each group convolves four parallel lines with the same weights.
            Dispatch(_blurX!, _horizontal!, (_width + 127) / 128, (_lines + 3) / 4, Groups.Count);
            c.CSSetShaderResource(3, _horizontal!.View!);
            Dispatch(_blurY!, _mask!, (_height + 127) / 128, (_width + 3) / 4, Groups.Count);
        }
        c.CSSetShaderResource(3, _mask!.View!);
        c.CSSetShaderResource(4, _backdrop!.View!);
        c.CSSetShaderResource(5, _tiles.Send(host.Device, c));
        var size = _backdrop.Size;
        Dispatch(_blend!, _output!, (size.Width + Tile - 1) / Tile, (size.Height + Tile - 1) / Tile, 1);
        using var list = c.FinishCommandList(false);
        host.ImmediateContext.ExecuteCommandList(list, true);
        return _output!.Image!;

        void Dispatch(ID3D11ComputeShader shader, Surface target, int x, int y, int z)
        {
            c.CSSetShader(shader);
            c.CSSetUnorderedAccessView(0, target.Write!, 0);
            c.Dispatch((uint)x, (uint)y, (uint)z);
            c.CSSetUnorderedAccessView(0, null!, 0);
        }
    }

    private sealed class Upload<T> : IDisposable where T : unmanaged
    {
        internal T[] Values = [];
        internal int Count;
        private ID3D11Buffer? _buffer;
        private ID3D11ShaderResourceView? _view;

        internal void Reserve(int length)
        {
            if (Values.Length >= length) return;
            Array.Resize(ref Values, Math.Max(256, (int)BitOperations.RoundUpToPowerOf2((uint)length)));
            Dispose();
        }

        internal void Add(T value)
        {
            Reserve(Count + 1);
            Values[Count++] = value;
        }

        internal ID3D11ShaderResourceView Send(ID3D11Device device, ID3D11DeviceContext commands)
        {
            _buffer ??= device.CreateBuffer(Values, BindFlags.ShaderResource, ResourceUsage.Default,
                CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, structureByteStride: (uint)Marshal.SizeOf<T>());
            _view ??= device.CreateShaderResourceView(_buffer);
            commands.UpdateSubresource(Values, _buffer, 0, 0, 0, null);
            return _view;
        }

        public void Dispose()
        {
            _view?.Dispose();
            _view = null;
            _buffer?.Dispose();
            _buffer = null;
        }
    }

    private sealed class Surface : IDisposable
    {
        internal readonly Size Size;
        internal readonly ID2D1Bitmap1? Image;
        internal readonly ID3D11ShaderResourceView? View;
        internal readonly ID3D11UnorderedAccessView? Write;

        internal Surface(StageGpuDevice host, Size size, Format format)
        {
            Size = size;
            var input = format == Format.B8G8R8A8_UNorm;
            var flags = BindFlags.ShaderResource | (input ? BindFlags.RenderTarget : BindFlags.UnorderedAccess);
            using var texture = host.Device.CreateTexture2D(new Texture2DDescription(format,
                (uint)size.Width, (uint)size.Height, 1, 1, flags));
            try
            {
                if (!input) Write = host.Device.CreateUnorderedAccessView(texture);
                if (format != Format.R8G8B8A8_UNorm) View = host.Device.CreateShaderResourceView(texture);
                if (format == Format.R32_Float) return;
                using var surface = texture.QueryInterface<IDXGISurface>();
                Image = host.Context.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(
                    new Vortice.DCommon.PixelFormat(format, Vortice.DCommon.AlphaMode.Premultiplied),
                    96, 96, input ? BitmapOptions.Target : BitmapOptions.None));
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            Image?.Dispose();
            View?.Dispose();
            Write?.Dispose();
        }
    }

    public void Dispose()
    {
        _atlas?.Dispose();
        _horizontal?.Dispose();
        _mask?.Dispose();
        _backdrop?.Dispose();
        _output?.Dispose();
        _tiles.Dispose();
        _weights.Dispose();
        _emitters.Dispose();
        _blurX?.Dispose();
        _blurY?.Dispose();
        _blend?.Dispose();
        _commands?.Dispose();
    }
}
