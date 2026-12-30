using System.Buffers;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed partial class LayerBlendCompositor
{
    private Graphics? _backdropGraphics;
    private Bitmap? _backdrop;

    // Let the canvas paint into the same root as the artwork. Copying an
    // isolated, translucent red halo over a white canvas would darken it.
    internal RenderStats DrawWithBackdrop(Graphics destination, Func<Graphics, RenderStats> draw)
    {
        var root = RentSurface();
        try
        {
            RenderStats stats;
            using (var graphics = Graphics.FromImage(root))
            {
                graphics.TranslateTransform(Padding.Left, Padding.Top);
                graphics.PixelOffsetMode = destination.PixelOffsetMode;
                graphics.SmoothingMode = destination.SmoothingMode;
                _backdrop = root;
                _backdropGraphics = graphics;
                try { stats = draw(graphics); }
                finally { _backdropGraphics = null; _backdrop = null; }
            }
            destination.DrawImageUnscaled(root, -Padding.Left, -Padding.Top);
            return stats;
        }
        finally { ReturnSurface(root); }
    }

    private Bitmap? CurrentBackdrop(Graphics graphics)
    {
        if (graphics != _backdropGraphics) return null;
        graphics.Flush(FlushIntention.Sync);
        return _backdrop;
    }

    // Keep the emitter and its light separate until the actual backing pixels
    // are available. Taking the difference of the two ordered chains also keeps
    // later filters (e.g. blur after glow) on the correct side of the light.
    private void CompositeGlow(Bitmap destination, Bitmap source, VectorScene scene, int layer,
        SymbolFilters filters, Rectangle? scan, Rectangle? output, Region? boundary, Region? clip)
    {
        var opacity = OpacityFor(scene, layer);
        if (opacity <= 0) return;
        var unlit = filters with { Glow = default };
        // With only a glow, the tint is used solely at blend time. Keep the
        // alpha in the cache key so dragging the color does not rerun blur.
        var maskFilters = unlit.HasEnabled ? filters : filters with
        {
            Glow = filters.Glow with { ColorArgb = filters.Glow.ColorArgb & unchecked((int)0xff000000) }
        };
        SymbolFilterRasterizer.Apply(source, maskFilters, FilterPixelScale, _filterAccelerator, scan, Blend,
            glowLayerId: unlit.HasEnabled ? null : scene.LayerIds[layer]);

        void Blend(Rectangle raster, byte[] pixels)
        {
            var bounds = raster;
            if (output is { } visible)
            {
                visible.Offset(Padding.Left, Padding.Top);
                bounds.Intersect(visible);
                if (bounds.Width <= 0 || bounds.Height <= 0) return;
            }
            if (unlit.HasEnabled)
                SymbolFilterRasterizer.Apply(source, unlit, FilterPixelScale, _filterAccelerator, scan);

            if (boundary is not null || clip is not null)
                ClipLight(pixels, raster, boundary, clip);
            BlendLight(destination, source, BlendModeFor(scene, layer), opacity, StableSeed(DissolveKey(scene, layer)),
                bounds, pixels, raster, Light.Tint(filters.Glow.ColorArgb), SymbolFilterRasterizer.EncodeLightCoverage(filters));
        }
    }

    private static void BlendLight(Bitmap destination, Bitmap source, LayerBlendMode mode, float opacity,
        uint seed, Rectangle bounds, byte[] pixels, Rectangle raster, Rgb tint, bool encoded)
    {
        var opaqueCopy = opacity == 1 && mode is LayerBlendMode.Normal or LayerBlendMode.Isolate;
        var width = bounds.Width;
        var first = (bounds.Top - raster.Top) * raster.Width + bounds.Left - raster.Left;
        var dst = destination.LockBits(bounds, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        try
        {
            var src = source.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                if (width * bounds.Height < 16384) Rows(0, bounds.Height);
                else Parallel.For(0, (bounds.Height + 15) / 16, block => Rows(block * 16, Math.Min(bounds.Height, (block + 1) * 16)));
            }
            finally { source.UnlockBits(src); }

            void Rows(int begin, int end)
            {
                // Two reusable rows per worker, even during continuous radius changes.
                var row = ArrayPool<int>.Shared.Rent(width * 2);
                try
                {
                    for (int y = begin; y < end; y++)
                    {
                        var mask = MemoryMarshal.Cast<byte, int>(pixels.AsSpan((first + y * raster.Width) * 4, width * 4));
                        int left = mask.IndexOfAnyExcept(0);
                        if (left < 0) continue;
                        int right = mask.LastIndexOfAnyExcept(0) + 1;
                        var target = dst.Scan0 + y * dst.Stride + left * 4;
                        Marshal.Copy(target, row, left, right - left);
                        Marshal.Copy(src.Scan0 + y * src.Stride + left * 4, row, width + left, right - left);
                        for (int x = left; x < right; x++)
                        {
                            int alpha = mask[x] >>> 24;
                            if (alpha == 0) continue;
                            int emitter = row[width + x];
                            if (opaqueCopy && (emitter >>> 24) == 255)
                            {
                                row[x] = emitter;
                                continue;
                            }
                            var lit = Light.Add(row[x], tint, Light.Energy(alpha, emitter, encoded, opacity));
                            row[x] = (emitter >>> 24) == 0 ? lit :
                                CompositePixel(lit, emitter, mode, opacity, seed, bounds.X + x, bounds.Y + y);
                        }
                        Marshal.Copy(row, left, target, right - left);
                    }
                }
                finally { ArrayPool<int>.Shared.Return(row); }
            }
        }
        finally { destination.UnlockBits(dst); }
    }

    // Clip only the temporary coverage. A zero alpha suppresses both body
    // and light. The raster cache already owns its own unmasked copy.
    private void ClipLight(byte[] pixels, Rectangle raster, Region? boundary, Region? clip)
    {
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var view = new Bitmap(raster.Width, raster.Height, raster.Width * 4,
                PixelFormat.Format32bppPArgb, pin.AddrOfPinnedObject());
            using var g = Graphics.FromImage(view);
            ConfigureLayerGraphics(g, Padding.Left - raster.Left, Padding.Top - raster.Top);
            g.CompositingMode = CompositingMode.SourceCopy;
            ClearOutside(boundary);
            ClearOutside(clip);
            void ClearOutside(Region? mask)
            {
                if (mask is null || mask.IsInfinite(g)) return;
                g.ResetClip();
                g.SetClip(mask, CombineMode.Exclude);
                g.FillRectangle(Brushes.Transparent, raster.Left - Padding.Left, raster.Top - Padding.Top,
                    raster.Width, raster.Height);
            }
        }
        finally { pin.Free(); }
    }

    // Decode the displayed channels over black, then add the visible light in
    // linear space. On a transparent surface use the smallest covering alpha
    // that preserves both the existing coverage and the new premultiplied RGB.
    private static class Light
    {
        private static readonly float[] Linear = Enumerable.Range(0, 256)
            .Select(i => SymbolGradientStops.Decode(i / 255f)).ToArray();
        private static readonly byte[] Srgb = Enumerable.Range(0, 65536)
            .Select(i => (byte)MathF.Round(255 * SymbolGradientStops.Encode(i / 65535f))).ToArray();

        internal static Rgb Tint(int color) => new(Linear[(color >> 16) & 255], Linear[(color >> 8) & 255], Linear[color & 255]);

        internal static float Energy(int filteredAlpha, int body, bool encoded, float opacity)
        {
            int alpha = body >>> 24, delta = filteredAlpha - alpha;
            if (delta <= 0) return 0;
            if (alpha == 0) return (encoded ? Linear[delta] : delta / 255f) * opacity;
            // Recover the light *behind* an antialiased edge before the body
            // covers it. Applying it over a partially covered pixel leaves a
            // dark seam even when the light and emitter are the same color.
            float coverage = delta / (255f - alpha);
            if (encoded) coverage = SymbolGradientStops.Decode(coverage);
            return opacity == 1 ? coverage : coverage * (255 - alpha) * opacity / (255 - alpha * opacity);
        }

        internal static int Add(int pixel, Rgb tint, float energy)
        {
            if (energy <= 0) return pixel;
            var r = Channel((pixel >> 16) & 255, tint.R * energy);
            var g = Channel((pixel >> 8) & 255, tint.G * energy);
            var b = Channel(pixel & 255, tint.B * energy);
            var a = Math.Max(pixel >>> 24, Math.Max(r, Math.Max(g, b)));
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        private static int Channel(int value, float light) => light <= 0 ? value
            : Srgb[Math.Min(65535, (int)((Linear[value] + light) * 65535 + 0.5f))];
    }
}
