using System.Buffers;
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Vector2D.RenderCore;

namespace VectorAnimationEngine;

internal readonly record struct SymbolFilterPadding(int Left, int Top, int Right, int Bottom);

// The caller draws the isolated symbol into a padded, transparent PArgb surface.
// All work is local to this invocation; no bitmap, device, or Stage state is retained.
internal static class SymbolFilterRasterizer
{
    internal const int BoxPasses = 3;

    // Preserve the original per-pass kernel (radius BlurX/Y * pixelScale / 3).
    // Quality controls repetitions; missing legacy fields retain three passes.
    // Padding covers every pass, including fractional kernels and effect chains.
    internal static SymbolFilterPadding GetPadding(SymbolFilters filters, float pixelScale = 1f)
    {
        Validate(filters, pixelScale);
        int horizontal = filters.Blur.Enabled ? BlurSupport(filters.Blur, filters.Blur.BlurX, pixelScale) : 0;
        int vertical = filters.Blur.Enabled ? BlurSupport(filters.Blur, filters.Blur.BlurY, pixelScale) : 0;
        if (filters.AdditionalBlurs is { } stack)
            for (int i = 0; i < stack.Count; i++)
            {
                var item = stack[i];
                if (!item.Enabled) continue;
                horizontal = checked(horizontal + BlurSupport(item, item.BlurX, pixelScale));
                vertical = checked(vertical + BlurSupport(item, item.BlurY, pixelScale));
            }
        if (!filters.Glow.QuantizedBlur && Visible(filters.Glow.Enabled, filters.Glow.Strength, filters.Glow.Opacity, filters.Glow.ColorArgb))
        {
            var spread = filters.Glow.EffectiveSpread;
            horizontal = checked(horizontal + Support(spread.X, pixelScale, filters.Glow.Quality));
            vertical = checked(vertical + Support(spread.Y, pixelScale, filters.Glow.Quality));
        }

        int left = horizontal, right = horizontal, top = vertical, bottom = vertical;
        if (!filters.Shadow.QuantizedBlur && Visible(filters.Shadow.Enabled, filters.Shadow.Strength, filters.Shadow.Opacity, filters.Shadow.ColorArgb))
        {
            (double dx, double dy) = ShadowOffset(filters.Shadow, pixelScale);
            int spreadX = Support(filters.Shadow.BlurX, pixelScale, filters.Shadow.Quality);
            int spreadY = Support(filters.Shadow.BlurY, pixelScale, filters.Shadow.Quality);
            // Cover the unshifted blurred mask as well as its final translation:
            // cropping an intermediate tail would also remove that tail after
            // it moves back inside the image. Bilinear translation reaches both
            // floor(offset) and ceil(offset).
            left = checked(left + spreadX + (int)Math.Max(0, -Math.Floor(dx)));
            right = checked(right + spreadX + (int)Math.Max(0, Math.Ceiling(dx)));
            top = checked(top + spreadY + (int)Math.Max(0, -Math.Floor(dy)));
            bottom = checked(bottom + spreadY + (int)Math.Max(0, Math.Ceiling(dy)));
        }
        AddEdgePadding(filters.Bevel);
        AddEdgePadding(filters.GradientBevel);
        AddEdgePadding(filters.GradientGlow);
        if (filters.Glow.QuantizedBlur) AddPadding(filters.Glow.QuantizedEffect);
        if (filters.Shadow.QuantizedBlur) AddPadding(filters.Shadow.QuantizedEffect);
        if (filters.FlashFilters is { } flash)
            for (int i = 0; i < flash.Count; i++) AddPadding(flash[i]);
        return new(left, top, right, bottom);

        void AddEdgePadding(SymbolEdgeFilter edge)
        {
            if (!edge.Enabled) return;
            int offset = checked((int)Math.Ceiling((double)edge.Distance * pixelScale));
            int x = checked(Support(edge.BlurX, pixelScale, edge.Quality) + offset);
            int y = checked(Support(edge.BlurY, pixelScale, edge.Quality) + offset);
            left = checked(left + x); right = checked(right + x);
            top = checked(top + y); bottom = checked(bottom + y);
        }

        void AddPadding(SymbolFlashFilter item)
        {
                if (!item.Enabled || item.Kind == SymbolFlashFilterKind.AdjustColor) return;
                int x = BlurSupport(item.Blur, item.BlurX, pixelScale);
                int y = BlurSupport(item.Blur, item.BlurY, pixelScale);
                double angle = item.Angle * Math.PI / 180;
                double dx = item.Kind == SymbolFlashFilterKind.Shadow ? Math.Cos(angle) * item.Distance * pixelScale : 0;
                double dy = item.Kind == SymbolFlashFilterKind.Shadow ? Math.Sin(angle) * item.Distance * pixelScale : 0;
                left = checked(left + x + (int)Math.Max(0, -Math.Floor(dx)));
                right = checked(right + x + (int)Math.Max(0, Math.Ceiling(dx)));
                top = checked(top + y + (int)Math.Max(0, -Math.Floor(dy)));
                bottom = checked(bottom + y + (int)Math.Max(0, Math.Ceiling(dy)));
        }
    }

    // Null means no filter ran; an empty rectangle is a fully transparent group.
    // Otherwise the returned region contains every nontransparent output pixel.
    internal static Rectangle? Apply(Bitmap surface, SymbolFilters filters, float pixelScale = 1f,
        SymbolFilterGpuRasterizer? accelerator = null, Rectangle? sourceRegion = null,
        Action<Rectangle, byte[]>? consumeRaster = null, string? glowLayerId = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        var padding = GetPadding(filters, pixelScale); // Also validates scaled support/offset overflow.
        if (surface.PixelFormat != PixelFormat.Format32bppPArgb)
            throw new ArgumentException(
                "Symbol filters require a Format32bppPArgb bitmap.", nameof(surface));
        bool blur = filters.Blur.Enabled && (filters.Blur.BlurX > 0 || filters.Blur.BlurY > 0);
        blur |= filters.AdditionalBlurs?.HasEnabled == true;
        bool glow = filters.Glow.QuantizedBlur ? filters.Glow.Enabled :
            Visible(filters.Glow.Enabled, filters.Glow.Strength, filters.Glow.Opacity, filters.Glow.ColorArgb);
        bool shadow = filters.Shadow.QuantizedBlur ? filters.Shadow.Enabled :
            Visible(filters.Shadow.Enabled, filters.Shadow.Strength, filters.Shadow.Opacity, filters.Shadow.ColorArgb);
        if (!filters.ColorTransform.Enabled && !blur && !glow && !shadow && !filters.HasEdgeEffects && filters.FlashFilters?.HasEnabled != true) return null;

        // Read alpha without allocating a viewport-sized pixel array. Every
        // nonzero alpha (including 1/255) contributes to the exact content bounds.
        var content = FindAlphaBounds(surface, sourceRegion ?? new Rectangle(Point.Empty, surface.Size));
        if (content.IsEmpty) return Rectangle.Empty;
        // GetPadding covers every intermediate blur as well as the translated
        // shadow. Outside this region the input and all finite-support outputs
        // are transparent. Clipping only to the original bitmap preserves its
        // original zero-boundary behavior, including content touching an edge.
        var bounds = Rectangle.FromLTRB(
            (int)Math.Max(0L, (long)content.Left - padding.Left),
            (int)Math.Max(0L, (long)content.Top - padding.Top),
            (int)Math.Min(surface.Width, (long)content.Right + padding.Right),
            (int)Math.Min(surface.Height, (long)content.Bottom + padding.Bottom));
        int width = bounds.Width, height = bounds.Height;
        int components = checked(width * height * 4);
        int rowBytes = checked(width * 4);
        var bytes = ArrayPool<byte>.Shared.Rent(components);
        try
        {
        CopyPixels(surface, bounds, bytes, rowBytes, write: false);
        if (accelerator?.TryApply(bytes, width, height, filters, pixelScale, glowLayerId) == true)
        {
            Finish();
            return bounds;
        }
        // A failed readback may have copied some rows into bytes. CPU fallback
        // must start from the original, still untouched bitmap.
        if (accelerator?.LastFailure is not null) CopyPixels(surface, bounds, bytes, rowBytes, write: false);

        if (accelerator?.TryRestoreRaster(bytes, width, height, filters, pixelScale, cpu: true) == true)
        {
            Finish();
            return bounds;
        }
        var pendingRaster = accelerator?.BeginRaster(bytes, width, height, filters, pixelScale, cpu: true, glowLayerId);

        // A vertical-only filter never reads a neighbouring column. Wide
        // horizontal strokes often have byte-identical columns all the way
        // through the padded input. Verify every pixel before sharing work.
        if (width > 1 && padding.Left == 0 && padding.Right == 0
            && (padding.Top > 0 || padding.Bottom > 0)
            && TryPackIdenticalColumns(bytes, width, height))
        {
            width = 1;
        }

        bool standalone = !blur && !shadow && !filters.ColorTransform.Enabled && !filters.HasEdgeEffects;
        if (standalone && glow && !filters.Glow.Inner && !filters.Glow.Knockout && filters.FlashFilters?.HasEnabled != true)
            ApplyOuterGlow(bytes, width, height, filters.Glow.QuantizedEffect, pixelScale, filters.Glow.QuantizedBlur,
                1f / filters.Glow.EffectiveGamma, filters.UsesAdditiveGlow && !filters.Glow.QuantizedBlur);
        else if (standalone && !glow && filters.FlashFilters is { Count: 1 } chain
            && chain[0] is { Kind: SymbolFlashFilterKind.Glow, Enabled: true, Inner: false, Knockout: false, HideObject: false } single)
            ApplyOuterGlow(bytes, width, height, single, pixelScale, flash: true);
        else
            ApplyFilterChain(bytes, width, height, filters, pixelScale, blur, glow, shadow);

        // Allocation, parameter and computation failures leave the input intact.
        if (width != bounds.Width)
        {
            var packed = MemoryMarshal.Cast<byte, int>(bytes.AsSpan(0, rowBytes * height));
            for (int y = height - 1; y >= 0; y--)
                packed.Slice(y * bounds.Width, bounds.Width).Fill(packed[y]);
        }
        accelerator?.CommitRaster(pendingRaster, bytes);
        Finish();
        return bounds;
        }
        finally { ArrayPool<byte>.Shared.Return(bytes); }

        // A light reads the filtered alpha alongside the unchanged artwork.
        // Hand off the pooled pixels synchronously, including on a cache hit.
        void Finish()
        {
            if (consumeRaster is not null) consumeRaster(bounds, bytes);
            else CopyPixels(surface, bounds, bytes, rowBytes, write: true);
        }
    }

    private static void ApplyFilterChain(byte[] bytes, int width, int height, SymbolFilters filters,
        float pixelScale, bool blur, bool glow, bool shadow)
    {
        int count = width * height, components = count * 4;
        // Retain floating-point premultiplied channels throughout the pipeline:
        // quantizing an intermediate alpha mask would erase low-alpha tails
        // that a subsequent glow or shadow strength can make visible again.
        var pixels = ArrayPool<float>.Shared.Rent(components);
        var plane = ArrayPool<float>.Shared.Rent(count);
        var scratch = ArrayPool<float>.Shared.Rent(count);
        try
        {
        for (int p = 0; p < components; p += 4)
        {
            float alpha = bytes[p + 3] / 255f;
            pixels[p] = Math.Min(bytes[p] / 255f, alpha);
            pixels[p + 1] = Math.Min(bytes[p + 1] / 255f, alpha);
            pixels[p + 2] = Math.Min(bytes[p + 2] / 255f, alpha);
            pixels[p + 3] = alpha;
            if (filters.ColorTransform is { Enabled: true } transform && alpha > 0)
            {
                pixels[p] = Math.Clamp(pixels[p] / alpha * transform.BlueMultiplier + transform.BlueOffset, 0, 1) * alpha;
                pixels[p + 1] = Math.Clamp(pixels[p + 1] / alpha * transform.GreenMultiplier + transform.GreenOffset, 0, 1) * alpha;
                pixels[p + 2] = Math.Clamp(pixels[p + 2] / alpha * transform.RedMultiplier + transform.RedOffset, 0, 1) * alpha;
                float opacity = transform.AlphaMultiplier ?? 1;
                for (int channel = 0; channel < 4; channel++) pixels[p + channel] *= opacity;
            }
        }

        void ApplyBlur(SymbolBlurFilter item)
        {
            if (!item.Enabled) return;
            if (item.FlashCompatible) FlashBlur(plane, scratch, width, height, item, pixelScale);
            else Blur(ref plane, ref scratch, width, height, item.BlurX, item.BlurY, pixelScale, item.Quality);
        }
        var order = filters.Order ?? SymbolFilterOrder.Default;
        for (var orderIndex = 0; orderIndex < 6; orderIndex++)
        {
        var kind = order[orderIndex];
        if (kind == SymbolFilterKind.Blur && blur)
        {
            for (int channel = 0; channel < 4; channel++)
            {
                for (int i = 0; i < count; i++) plane[i] = pixels[i * 4 + channel];
                ApplyBlur(filters.Blur);
                if (filters.AdditionalBlurs is { } chain)
                    for (int i = 0; i < chain.Count; i++) ApplyBlur(chain[i]);
                for (int i = 0; i < count; i++) pixels[i * 4 + channel] = plane[i];
            }
        }
        if (kind == SymbolFilterKind.Glow && glow)
        {
            float inverseGamma = 1f / filters.Glow.EffectiveGamma;
            if (filters.Glow.QuantizedBlur) { ApplyQuantized(filters.Glow.QuantizedEffect, inverseGamma); continue; }
            ExtractAlpha(pixels, plane, count);
            var spread = filters.Glow.EffectiveSpread;
            Blur(ref plane, ref scratch, width, height,
                spread.X, spread.Y, pixelScale, filters.Glow.Quality, filters.UsesAdditiveGlow);
            CompositeBehind(pixels, plane, width, height, filters.Glow.ColorArgb,
                filters.Glow.Strength, filters.Glow.Opacity, 0, 0, inverseGamma, EncodeLightCoverage(filters));
        }

        if (kind == SymbolFilterKind.Shadow && shadow)
        {
            if (filters.Shadow.QuantizedBlur) { ApplyQuantized(filters.Shadow.QuantizedEffect); continue; }
            // Each effect reads the complete result of the preceding effects.
            ExtractAlpha(pixels, plane, count);
            Blur(ref plane, ref scratch, width, height,
                filters.Shadow.BlurX, filters.Shadow.BlurY, pixelScale, filters.Shadow.Quality);
            (double dx, double dy) = ShadowOffset(filters.Shadow, pixelScale);
            CompositeBehind(pixels, plane, width, height, filters.Shadow.ColorArgb,
                filters.Shadow.Strength, filters.Shadow.Opacity, dx, dy);
        }

        if (kind == SymbolFilterKind.Bevel) ApplyEdge(filters.Bevel, false, false);
        if (kind == SymbolFilterKind.GradientBevel) ApplyEdge(filters.GradientBevel, true, false);
        if (kind == SymbolFilterKind.GradientGlow) ApplyEdge(filters.GradientGlow, true, true);
        }
        if (filters.FlashFilters is { } flash)
            for (int i = 0; i < flash.Count; i++)
            {
                var item = flash[i];
                if (!item.Enabled) continue;
                if (item.Kind == SymbolFlashFilterKind.AdjustColor)
                {
                    var (blue, green, red) = FlashAdjustmentRows(item);
                    for (int p = 0; p < components; p += 4)
                    {
                        var bgra = new Vector4(pixels[p], pixels[p + 1], pixels[p + 2], pixels[p + 3]);
                        pixels[p] = Math.Clamp(Vector4.Dot(blue, bgra), 0, bgra.W);
                        pixels[p + 1] = Math.Clamp(Vector4.Dot(green, bgra), 0, bgra.W);
                        pixels[p + 2] = Math.Clamp(Vector4.Dot(red, bgra), 0, bgra.W);
                    }
                    continue;
                }
                if (item.Kind == SymbolFlashFilterKind.Blur)
                {
                    for (int channel = 0; channel < 4; channel++)
                    {
                        for (int p = 0; p < count; p++) plane[p] = pixels[p * 4 + channel];
                        ApplyBlur(item.Blur);
                        for (int p = 0; p < count; p++) pixels[p * 4 + channel] = plane[p];
                    }
                    continue;
                }
                ApplyQuantized(item);
            }

            void ApplyQuantized(SymbolFlashFilter item, float inverseGamma = 1)
            {
                ExtractAlpha(pixels, plane, count);
                ApplyBlur(item.Blur);
                double angle = item.Angle * Math.PI / 180;
                double dx = item.Kind == SymbolFlashFilterKind.Shadow ? Math.Cos(angle) * item.Distance * pixelScale : 0;
                double dy = item.Kind == SymbolFlashFilterKind.Shadow ? Math.Sin(angle) * item.Distance * pixelScale : 0;
                bool shifted = dx != 0 || dy != 0;
                uint color = (uint)item.ColorArgb;
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x, p = index * 4;
                    float originalAlpha = pixels[p + 3];
                    float mask = shifted ? Sample(plane, width, height, x - dx, y - dy) : plane[index];
                    mask = GlowMask(item.Inner ? 1 - mask : mask, inverseGamma);
                    float coverage = FlashCoverage(mask, item.Strength, item.Opacity, color);
                    float alpha = coverage * (item.Inner ? originalAlpha : item.HideObject ? 1 : 1 - originalAlpha);
                    float keep = item.Knockout || item.HideObject ? 0 : item.Inner ? 1 - coverage : 1;
                    pixels[p] = ToByte(pixels[p] * keep + (color & 255) / 255f * alpha) / 255f;
                    pixels[p + 1] = ToByte(pixels[p + 1] * keep + ((color >> 8) & 255) / 255f * alpha) / 255f;
                    pixels[p + 2] = ToByte(pixels[p + 2] * keep + ((color >> 16) & 255) / 255f * alpha) / 255f;
                    pixels[p + 3] = ToByte(originalAlpha * keep + alpha) / 255f;
                }
            }

        void ApplyEdge(SymbolEdgeFilter effect, bool gradient, bool glowEffect)
        {
            if (!effect.Enabled || effect.Strength == 0 || effect.Opacity == 0) return;
            ExtractAlpha(pixels, plane, count);
            Blur(ref plane, ref scratch, width, height, effect.BlurX, effect.BlurY, pixelScale, effect.Quality);
            double angle = effect.Angle * Math.PI / 180;
            double dx = Math.Cos(angle) * effect.Distance * pixelScale;
            double dy = Math.Sin(angle) * effect.Distance * pixelScale;
            var start = Color.FromArgb(effect.StartColorArgb);
            var end = Color.FromArgb(effect.EndColorArgb);
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x, p = i * 4;
                float signal = glowEffect ? plane[i] :
                    Sample(plane, width, height, x + dx, y + dy) - Sample(plane, width, height, x - dx, y - dy);
                float coverage = Math.Clamp(Math.Abs(signal) * effect.Strength, 0, 1);
                float t = glowEffect ? Math.Clamp(signal, 0, 1) : gradient ? (signal + 1) * 0.5f : signal >= 0 ? 1 : 0;
                var color = gradient && effect.GradientStops is { } stops ? stops.Sample(t)
                    : new System.Numerics.Vector4((start.B + (end.B - start.B) * t) / 255f,
                        (start.G + (end.G - start.G) * t) / 255f, (start.R + (end.R - start.R) * t) / 255f,
                        (start.A + (end.A - start.A) * t) / 255f);
                float alpha = coverage * effect.Opacity * color.W;
                // Glow is behind the silhouette; bevel shades its interior without changing alpha.
                alpha *= glowEffect ? 1 - pixels[p + 3] : pixels[p + 3];
                float keep = glowEffect ? 1 : 1 - alpha / Math.Max(pixels[p + 3], 1e-10f);
                pixels[p] = pixels[p] * keep + color.X * alpha;
                pixels[p + 1] = pixels[p + 1] * keep + color.Y * alpha;
                pixels[p + 2] = pixels[p + 2] * keep + color.Z * alpha;
                if (glowEffect) pixels[p + 3] += alpha;
            }
        }

        for (int p = 0; p < components; p += 4)
        {
            byte alpha = ToByte(pixels[p + 3]);
            bytes[p] = Math.Min(ToByte(pixels[p]), alpha);
            bytes[p + 1] = Math.Min(ToByte(pixels[p + 1]), alpha);
            bytes[p + 2] = Math.Min(ToByte(pixels[p + 2]), alpha);
            bytes[p + 3] = alpha;
        }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(pixels);
            ArrayPool<float>.Shared.Return(plane);
            ArrayPool<float>.Shared.Return(scratch);
        }
    }

    private static bool TryPackIdenticalColumns(byte[] bytes, int width, int height)
    {
        var pixels = MemoryMarshal.Cast<byte, int>(bytes.AsSpan(0, width * height * 4));
        for (int y = 0; y < height; y++)
        {
            var row = pixels.Slice(y * width, width);
            if (row.IndexOfAnyExcept(row[0]) >= 0) return false;
        }
        for (int y = 1; y < height; y++) pixels[y] = pixels[y * width];
        return true;
    }

    // Animate fl.motion.AdjustColor uses a nonlinear positive contrast scale.
    // The table stores the extra gain in hundredths at each integer setting.
    private static ReadOnlySpan<ushort> ContrastGainPercent =>
    [
          0,   1,   2,   4,   5,   6,   7,   8,  10,  11,
         12,  14,  15,  16,  17,  18,  20,  21,  22,  24,
         25,  27,  28,  30,  32,  34,  36,  38,  40,  42,
         44,  46,  48,  50,  53,  56,  59,  62,  65,  68,
         71,  74,  77,  80,  83,  86,  89,  92,  95,  98,
        100, 106, 112, 118, 124, 130, 136, 142, 148, 154,
        160, 166, 172, 178, 184, 190, 196, 200, 212, 225,
        237, 250, 262, 275, 287, 300, 320, 340, 360, 380,
        400, 430, 470, 490, 500, 550, 600, 650, 680, 700,
        730, 750, 780, 800, 840, 870, 900, 940, 960, 980, 1000
    ];

    // Compose brightness, contrast, saturation and hue before clamping. Both
    // backends use premultiplied BGRA: multiplying the offset by alpha avoids
    // division at translucent edges and keeps transparent pixels transparent.
    internal static (Vector4 Blue, Vector4 Green, Vector4 Red) FlashAdjustmentRows(SymbolFlashFilter item)
    {
        var contrast = item.Contrast > 0 ? ContrastGainPercent[(int)item.Contrast] : item.Contrast;
        var gain = 1 + contrast / 100f;
        var offset = (item.Brightness * gain + 63.5f * (1 - gain)) / 255f;
        var saturation = 1 + item.Saturation * (item.Saturation > 0 ? 3 : 1) / 100f;
        var (sin, cos) = MathF.SinCos(item.Hue * (MathF.PI / 180f));
        var neutral = (1 - saturation) * new Vector3(0.082f, 0.6094f, 0.3086f)
            + saturation * (1 - cos) * new Vector3(0.072f, 0.715f, 0.213f);
        Vector4 Row(Vector3 axis, Vector3 rotation) =>
            new(gain * (neutral + saturation * (cos * axis + sin * rotation)), offset);
        return (Row(Vector3.UnitX, new(0.072f, 0.715f, -0.787f)),
                Row(Vector3.UnitY, new(-0.283f, 0.140f, 0.143f)),
                Row(Vector3.UnitZ, new(0.928f, -0.715f, -0.213f)));
    }

    private static void Validate(SymbolFilters filters, float pixelScale)
    {
        if (!filters.IsValid) throw new ArgumentOutOfRangeException(nameof(filters));
        if (!float.IsFinite(pixelScale) || pixelScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelScale));
    }

    private static bool Visible(bool enabled, float strength, float opacity, int colorArgb)
        => enabled && strength > 0 && opacity > 0 && ((uint)colorArgb >> 24) != 0;

    private static int Support(float blur, float pixelScale, int? quality)
        => checked(SymbolFilterValidation.Passes(quality) * (int)Math.Ceiling((double)blur * pixelScale / BoxPasses));

    private static int BlurSupport(SymbolBlurFilter filter, float blur, float scale)
        => filter.FlashCompatible
            ? SymbolFilterValidation.Passes(filter.Quality) * (int)Math.Ceiling((FlashKernelWidth(blur, scale) - 1) / 2)
            : Support(blur, scale, filter.Quality);

    // Stage zoom scales the distance between kernel samples; instance transforms
    // have already been applied to the geometry and must not scale the filter again.
    internal static double FlashKernelWidth(float blur, float scale)
        => Math.Clamp((double)(blur - 1) * scale + 1, 1, 255);

    // At the final 8-bit boundary a linear 1/255 step is visible as a 13-level
    // jump over black. Encode the light mask for transport only when no later
    // filter needs the original alpha. Flash keeps its original byte rounding.
    internal static bool EncodeLightCoverage(SymbolFilters filters)
    {
        if (!filters.UsesAdditiveGlow || filters.Glow.QuantizedBlur || filters.FlashFilters?.HasEnabled == true) return false;
        var order = filters.Order ?? SymbolFilterOrder.Default;
        for (int i = 5; i >= 0; --i)
        {
            switch (order[i])
            {
                case SymbolFilterKind.Glow: return true;
                case SymbolFilterKind.Blur when filters.Blur.Enabled || filters.AdditionalBlurs?.HasEnabled == true:
                case SymbolFilterKind.Shadow when filters.Shadow.Enabled:
                case SymbolFilterKind.Bevel when filters.Bevel.Enabled:
                case SymbolFilterKind.GradientBevel when filters.GradientBevel.Enabled:
                case SymbolFilterKind.GradientGlow when filters.GradientGlow.Enabled: return false;
            }
        }
        return false;
    }

    // A standalone outer glow only reads the original PArgb pixel and a blurred
    // alpha plane. Write its final result directly, avoiding a float BGRA image.
    private static void ApplyOuterGlow(byte[] pixels, int width, int height, SymbolFlashFilter glow, float scale,
        bool flash, float inverseGamma = 1, bool light = false)
    {
        int count = width * height;
        if (flash)
        {
            var work = ArrayPool<byte>.Shared.Rent(count * 2);
            try
            {
                for (int i = 0; i < count; i++) work[i] = pixels[i * 4 + 3];
                var mask = FlashBlurBytes(work, width, height, FlashKernelWidth(glow.BlurX, scale),
                    FlashKernelWidth(glow.BlurY, scale), glow.Quality);
                Composite(default, mask);
            }
            finally { ArrayPool<byte>.Shared.Return(work); }
            return;
        }

        var plane = ArrayPool<float>.Shared.Rent(count);
        var scratch = ArrayPool<float>.Shared.Rent(count);
        try
        {
            for (int i = 0; i < count; i++) plane[i] = pixels[i * 4 + 3] / 255f;
            Blur(ref plane, ref scratch, width, height, glow.BlurX, glow.BlurY, scale, glow.Quality, light);
            Composite(plane, default);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(plane);
            ArrayPool<float>.Shared.Return(scratch);
        }

        void Composite(ReadOnlySpan<float> nativeMask, ReadOnlySpan<byte> flashMask)
        {
            uint color = (uint)glow.ColorArgb;
            float blue = (color & 255) / 255f, green = ((color >> 8) & 255) / 255f, red = ((color >> 16) & 255) / 255f;
            float opacity = glow.Opacity * ((color >> 24) / 255f);
            for (int i = 0; i < count; i++)
            {
                int p = i * 4;
                byte source = pixels[p + 3];
                if (source == 255) continue;
                float mask = GlowMask(flashMask.IsEmpty ? nativeMask[i] : flashMask[i] / 255f, inverseGamma);
                float coverage = flashMask.IsEmpty
                    ? NativeCoverage(mask, glow.Strength, opacity)
                    : FlashCoverage(mask, glow.Strength, glow.Opacity, color);
                if (light) coverage = SymbolGradientStops.Encode(coverage);
                if (source == 0)
                {
                    pixels[p] = ToByte(blue * coverage);
                    pixels[p + 1] = ToByte(green * coverage);
                    pixels[p + 2] = ToByte(red * coverage);
                    pixels[p + 3] = ToByte(coverage);
                    continue;
                }
                float alpha = source / 255f;
                float behind = coverage * (1 - alpha);
                byte result = ToByte(alpha + behind);
                // Clamp hidden RGB before adding the glow as in the full pipeline.
                pixels[p] = Math.Min(result, ToByte(Math.Min(source, pixels[p]) / 255f + blue * behind));
                pixels[p + 1] = Math.Min(result, ToByte(Math.Min(source, pixels[p + 1]) / 255f + green * behind));
                pixels[p + 2] = Math.Min(result, ToByte(Math.Min(source, pixels[p + 2]) / 255f + red * behind));
                pixels[p + 3] = result;
            }
        }
    }

    // Shape the blurred alpha before gain and occlusion. Identity must leave
    // legacy Flash rounding and the original source colors untouched.
    private static float GlowMask(float mask, float inverseGamma) =>
        inverseGamma == 1 || mask is 0 or 1 ? mask : MathF.Pow(Math.Clamp(mask, 0, 1), inverseGamma);

    private static float NativeCoverage(float mask, float strength, float effectOpacity) =>
        Math.Clamp(mask * strength, 0, 1) * effectOpacity;

    private static float FlashCoverage(float mask, float strength, float opacity, uint color) =>
        Math.Clamp(mask * strength * opacity * (color >> 24) / 255f, 0, 1);

    private static void FlashBlur(float[] plane, float[] scratch,
        int width, int height, SymbolBlurFilter filter, float scale)
    {
        double x = FlashKernelWidth(filter.BlurX, scale), y = FlashKernelWidth(filter.BlurY, scale);
        // A no-op axis never quantizes the previous effect's floating point result.
        if (x <= 1 && y <= 1) return;
        int count = width * height;
        var work = MemoryMarshal.AsBytes(scratch.AsSpan(0, count));
        for (int i = 0; i < count; i++) work[i] = ToByte(plane[i]);
        var mask = FlashBlurBytes(work, width, height, x, y, filter.Quality);
        for (int i = 0; i < count; i++) plane[i] = mask[i] / 255f;
    }

    // Every Flash axis already produces a byte. Keep those exact samples in two
    // compact planes until the next effect needs normalized floats again.
    private static ReadOnlySpan<byte> FlashBlurBytes(Span<byte> work, int width, int height,
        double x, double y, int? quality)
    {
        int count = width * height, source = 0;
        for (int pass = 0; pass < SymbolFilterValidation.Passes(quality); pass++)
        {
            if (x > 1)
            {
                FlashAxis(work.Slice(source, count), work.Slice(count - source, count), width, height, x, true);
                source = count - source;
            }
            if (y > 1)
            {
                FlashAxis(work.Slice(source, count), work.Slice(count - source, count), width, height, y, false);
                source = count - source;
            }
        }
        return work.Slice(source, count);
    }

    // Fixed byte samples keep sums exact and avoid accumulating roundoff across
    // quality passes. The fractional edge weight is an 8-bit fixed-point value;
    // the full (unrounded) width remains the normalization divisor.
    private static void FlashAxis(ReadOnlySpan<byte> input, Span<byte> output,
        int width, int height, double kernelWidth, bool horizontal)
    {
        double radius = (kernelWidth - 1) / 2;
        int whole = (int)Math.Ceiling(radius) - 1;
        int weight = (int)Math.Floor((radius - whole) * 255);
        double divisor = 255 * kernelWidth;
        if (width * height >= 4096 && FilterKernels.TryFlashBlur(input, output, width, height,
            horizontal, whole, weight, divisor, ParallelBatch.WorkerCount(width * height, 65536))) return;
        FlashAxisManaged(input, output, width, height, horizontal, whole, weight, divisor);
    }

    internal static void FlashAxisManaged(ReadOnlySpan<byte> input, Span<byte> output, int width, int height,
        bool horizontal, int whole, int weight, double divisor)
    {
        int length = horizontal ? width : height, lines = horizontal ? height : width;
        int step = horizontal ? 1 : width;
        for (int line = 0; line < lines; line++)
        {
            int start = horizontal ? line * width : line;
            int sum = 0;
            for (int i = 0; i <= Math.Min(whole, length - 1); i++) sum += input[start + i * step];
            for (int position = 0; position < length; position++)
            {
                int before = position - whole - 1, after = position + whole + 1;
                int first = before >= 0 ? input[start + before * step] : 0;
                int last = after < length ? input[start + after * step] : 0;
                // Width <= 255 bounds the numerator by 255³. The quotient is
                // nonnegative and <= 255, so truncation is the per-axis floor.
                int weighted = sum * 255 + weight * (first + last);
                output[start + position * step] = (byte)(weighted / divisor);
                if (position >= whole) sum -= input[start + (position - whole) * step];
                sum += last;
            }
        }
    }

    private static (double X, double Y) ShadowOffset(SymbolShadowFilter filter, float scale)
    {
        double angle = filter.Angle * (Math.PI / 180);
        double distance = (double)filter.Distance * scale;
        // Positive angles rotate clockwise in screen coordinates (positive Y down).
        return (Math.Cos(angle) * distance, Math.Sin(angle) * distance);
    }

    private static void ExtractAlpha(float[] pixels, float[] plane, int count)
    {
        for (int i = 0; i < count; i++) plane[i] = pixels[i * 4 + 3];
    }

    // A pair of narrower boxes gives a tent-like response instead of a flat
    // square around a point source. Splitting on an integer keeps exactly the
    // same finite support, including fractional radii and zero-width axes.
    internal static (double First, double Second) LightRadii(double radius)
    {
        var half = Math.Floor(Math.Ceiling(radius) / 2);
        return (radius - half, half);
    }

    private static void Blur(ref float[] plane, ref float[] scratch,
        int width, int height, float blurX, float blurY, float scale, int? quality, bool light = false)
    {
        double radiusX = (double)blurX * scale / BoxPasses;
        double radiusY = (double)blurY * scale / BoxPasses;
        var (x, x2) = light ? LightRadii(radiusX) : (radiusX, 0d);
        var (y, y2) = light ? LightRadii(radiusY) : (radiusY, 0d);
        for (int pass = 0; pass < SymbolFilterValidation.Passes(quality); pass++)
        {
            Axis(ref plane, ref scratch, width, height, x, true);
            Axis(ref plane, ref scratch, width, height, x2, true);
            Axis(ref plane, ref scratch, width, height, y, false);
            Axis(ref plane, ref scratch, width, height, y2, false);
        }

        static void Axis(ref float[] input, ref float[] output, int width, int height, double radius, bool horizontal)
        {
            if (radius <= 0) return;
            BoxBlur(input, output, width, height, radius, horizontal);
            (input, output) = (output, input);
        }
    }

    // The full normalization divisor is retained at image edges: samples outside
    // the surface are transparent, never clamped to the nearest opaque pixel.
    // Sliding sums bound the work by O(width * height), even for huge radii.
    private static void BoxBlur(float[] input, float[] output, int width, int height,
        double radius, bool horizontal)
    {
        int whole = checked((int)Math.Floor(radius));
        double fraction = radius - whole;
        double inverse = 1 / (2 * radius + 1);
        if (width * height >= 4096 && FilterKernels.TryBlur(input, output, width, height,
            horizontal, whole, fraction, inverse, ParallelBatch.WorkerCount(width * height, 65536))) return;
        BoxBlurManaged(input, output, width, height, horizontal, whole, fraction, inverse);
    }

    internal static void BoxBlurManaged(float[] input, float[] output, int width, int height,
        bool horizontal, int whole, double fraction, double inverse)
    {
        int length = horizontal ? width : height;
        int lines = horizontal ? height : width;
        int step = horizontal ? 1 : width;
        for (int line = 0; line < lines; line++)
        {
            int start = horizontal ? line * width : line;
            double sum = 0;
            int initialEnd = Math.Min(whole, length - 1);
            for (int i = 0; i <= initialEnd; i++) sum += input[start + i * step];
            for (int position = 0; position < length; position++)
            {
                double value = sum;
                long before = (long)position - whole - 1;
                long after = (long)position + whole + 1;
                if (fraction > 0)
                {
                    if (before >= 0) value += fraction * input[start + (int)before * step];
                    if (after < length) value += fraction * input[start + (int)after * step];
                }
                output[start + position * step] = (float)Math.Clamp(value * inverse, 0, 1);
                long leaving = (long)position - whole;
                if (leaving >= 0) sum -= input[start + (int)leaving * step];
                if (after < length) sum += input[start + (int)after * step];
            }
        }
    }

    private static void CompositeBehind(float[] pixels, float[] mask, int width, int height,
        int colorArgb, float strength, float opacity, double offsetX, double offsetY, float inverseGamma = 1,
        bool encodeLight = false)
    {
        uint argb = (uint)colorArgb;
        float colorBlue = (argb & 255) / 255f;
        float colorGreen = ((argb >> 8) & 255) / 255f;
        float colorRed = ((argb >> 16) & 255) / 255f;
        float effectOpacity = opacity * ((argb >> 24) / 255f);
        bool shifted = offsetX != 0 || offsetY != 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                int p = index * 4;
                float alpha = shifted
                    ? Sample(mask, width, height, x - offsetX, y - offsetY)
                    : mask[index];
                // Strength changes the mask coverage; opacity remains a separate
                // multiplier even when strength has saturated that coverage.
                float coverage = NativeCoverage(GlowMask(alpha, inverseGamma), strength, effectOpacity);
                float behind = (encodeLight ? SymbolGradientStops.Encode(coverage) : coverage) * (1 - pixels[p + 3]);
                pixels[p] += colorBlue * behind;
                pixels[p + 1] += colorGreen * behind;
                pixels[p + 2] += colorRed * behind;
                pixels[p + 3] += behind;
            }
        }
    }

    private static float Sample(float[] mask, int width, int height, double x, double y)
    {
        if (x <= -1 || x >= width || y <= -1 || y >= height) return 0;
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        float tx = (float)(x - x0), ty = (float)(y - y0);
        float a = At(mask, width, height, x0, y0);
        float b = At(mask, width, height, x0 + 1, y0);
        float c = At(mask, width, height, x0, y0 + 1);
        float d = At(mask, width, height, x0 + 1, y0 + 1);
        return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty;
    }

    private static float At(float[] mask, int width, int height, int x, int y)
        => (uint)x < (uint)width && (uint)y < (uint)height ? mask[y * width + x] : 0;

    private static byte ToByte(float value)
        => (byte)Math.Clamp((int)(value * 255 + 0.5f), 0, 255);

    internal static Rectangle FindAlphaBounds(Bitmap surface, Rectangle bounds)
    {
        int[]? buffer = null;
        int left = bounds.Width, top = bounds.Height, right = 0, bottom = 0;
        BitmapData data = surface.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            buffer = ArrayPool<int>.Shared.Rent(bounds.Width);
            var row = buffer.AsSpan(0, bounds.Width);
            for (int y = 0; y < bounds.Height; y++)
            {
                Marshal.Copy(RowAddress(data, y), buffer, 0, row.Length);
                // Skip transparent black spans in bulk. Still test alpha at
                // both ends in case an invisible pixel carries residual RGB.
                int first = row.IndexOfAnyExcept(0);
                if (first < 0) continue;
                while (first < row.Length && (row[first] >>> 24) == 0) first++;
                if (first == bounds.Width) continue;
                int last = row.LastIndexOfAnyExcept(0);
                while (last > first && (row[last] >>> 24) == 0) last--;
                left = Math.Min(left, first);
                right = Math.Max(right, last + 1);
                top = Math.Min(top, y);
                bottom = y + 1;
            }
        }
        finally
        {
            if (buffer is not null) ArrayPool<int>.Shared.Return(buffer);
            surface.UnlockBits(data);
        }
        return right > left ? Rectangle.FromLTRB(bounds.X + left, bounds.Y + top,
            bounds.X + right, bounds.Y + bottom) : Rectangle.Empty;
    }

    private static void CopyPixels(Bitmap surface, Rectangle bounds, byte[] bytes, int rowBytes, bool write)
    {
        BitmapData data = surface.LockBits(bounds,
            write ? ImageLockMode.WriteOnly : ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < bounds.Height; y++)
            {
                IntPtr row = RowAddress(data, y);
                if (write) Marshal.Copy(bytes, y * rowBytes, row, rowBytes);
                else Marshal.Copy(row, bytes, y * rowBytes, rowBytes);
            }
        }
        finally
        {
            surface.UnlockBits(data);
        }
    }

    private static IntPtr RowAddress(BitmapData data, int y)
        => new(checked(data.Scan0.ToInt64() + (long)y * data.Stride));
}
