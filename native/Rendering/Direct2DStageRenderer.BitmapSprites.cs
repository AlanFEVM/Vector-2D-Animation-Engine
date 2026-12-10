using System.Numerics;
using System.Runtime.InteropServices;
using Vortice;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private const int BitmapSpriteSlotSize = 64;
    private const int BitmapSpriteColumns = 32;
    private const int MaximumBitmapSprites = BitmapSpriteColumns * BitmapSpriteColumns;
    private const uint RectangleStride = 4 * sizeof(float);
    private const uint ColorStride = 4 * sizeof(float);
    private const uint TransformStride = 6 * sizeof(float);
    private readonly Dictionary<BitmapImageRasterKey, RawRect> _bitmapSpriteSources = [];
    private readonly BitmapImageRaster?[] _bitmapSpriteRasters = new BitmapImageRaster?[MaximumBitmapSprites];
    private readonly RawRectF[] _bitmapSpriteDestinations = new RawRectF[MaximumBitmapSprites];
    private readonly RawRect[] _bitmapSpriteRectangles = new RawRect[MaximumBitmapSprites];
    private readonly Matrix3x2[] _bitmapSpriteTransforms = new Matrix3x2[MaximumBitmapSprites];
    private readonly Color4[] _bitmapSpriteColors = new Color4[MaximumBitmapSprites];
    private ID2D1Bitmap? _bitmapSpriteAtlas;
    private ID2D1DeviceContext3? _bitmapSpriteContext;
    private bool _bitmapSpriteUnavailable;
    internal bool DisableBitmapSpritesForRegression { get; set; }
    internal int BitmapSpriteDraws { get; private set; }

    private bool TryDrawAffineBitmapSprites(StageControl stage, VectorScene scene, Matrix3x2 savedTransform)
    {
        if (_gpuDevice is null || _bitmapSpriteUnavailable || DisableBitmapSpritesForRegression
            || !stage.Capture || !savedTransform.IsIdentity
            || _affineBitmapLayer.Count is < 128 or > MaximumBitmapSprites) return false;

        // Prepare in painter order. Retain the sampled textures while the
        // pointer changes their destination transforms, including after a skew.
        var count = 0;
        var needsAtlas = false;
        try
        {
            foreach (var (index, frame, warps, _, data) in _affineBitmapLayer)
            {
                if (_coveredBitmaps.Contains(index)) continue;
                if (data is null || warps is not null || data.UsesAlignedTileEdges
                    || (uint)scene.Argb[index] >> 24 != 255
                    || stage.BitmapImageSampling(data.ImageAssetId) != BitmapSampling.Linear) return false;
                if (frame.AxisX == default || frame.AxisY == default) continue;
                if (!stage.TryDecodeBitmapImage(data, out var raster)) return false;
                raster = SampleAffineBitmap(stage, data, BitmapImageRasterizer.ApplyObjectClip(raster, data), frame, out _);
                var width = raster.PixelWidth;
                var height = raster.PixelHeight;
                if (width > BitmapSpriteSlotSize || height > BitmapSpriteSlotSize) return false;
                _bitmapSpriteRasters[count] = raster;
                _bitmapSpriteDestinations[count] = new RawRectF(0, 0, width, height);
                _bitmapSpriteTransforms[count] = new Matrix3x2(frame.AxisX.X / width, frame.AxisX.Y / width,
                    frame.AxisY.X / height, frame.AxisY.Y / height, frame.Origin.X, frame.Origin.Y);
                _bitmapSpriteColors[count] = new Color4(1, 1, 1, 1);
                needsAtlas |= !_bitmapSpriteSources.ContainsKey(raster.Key);
                count++;
            }
            if (count < 128) return false;
            _bitmapSpriteContext ??= _target!.QueryInterfaceOrNull<ID2D1DeviceContext3>();
            if (_bitmapSpriteContext is not { } context)
            {
                _bitmapSpriteUnavailable = true;
                return false;
            }
            if (needsAtlas) BuildBitmapSpriteAtlas(count);
            for (var index = 0; index < count; index++)
                _bitmapSpriteRectangles[index] = _bitmapSpriteSources[_bitmapSpriteRasters[index]!.Key];

            using var sprites = context.CreateSpriteBatch();
            sprites.AddSprites((uint)count, _bitmapSpriteDestinations, _bitmapSpriteRectangles,
                _bitmapSpriteColors, _bitmapSpriteTransforms, RectangleStride, RectangleStride, ColorStride, TransformStride);
            var antialias = context.AntialiasMode;
            context.AntialiasMode = AntialiasMode.Aliased;
            try
            {
                context.DrawSpriteBatch(sprites, 0, (uint)count, _bitmapSpriteAtlas!,
                    BitmapInterpolationMode.Linear, SpriteOptions.ClampToSourceRectangle);
                BitmapDrawCalls++;
                BitmapSpriteDraws++;
            }
            finally { context.AntialiasMode = antialias; }
            return true;
        }
        catch (SharpGen.Runtime.SharpGenException exception)
        {
            ClearBitmapSprites();
            _bitmapSpriteUnavailable = true;
            AppLog.Warn($"Direct2D bitmap batching unavailable: {exception.Message}");
            return false;
        }
        finally { Array.Clear(_bitmapSpriteRasters, 0, count); }
    }

    private void BuildBitmapSpriteAtlas(int count)
    {
        var sources = new Dictionary<BitmapImageRasterKey, RawRect>();
        var width = BitmapSpriteSlotSize * BitmapSpriteColumns;
        var height = BitmapSpriteSlotSize * ((count + BitmapSpriteColumns - 1) / BitmapSpriteColumns);
        var pixels = new byte[width * height * 4];
        for (var index = 0; index < count; index++)
        {
            var raster = _bitmapSpriteRasters[index]!;
            if (sources.ContainsKey(raster.Key)) continue;
            var slot = sources.Count;
            var left = slot % BitmapSpriteColumns * BitmapSpriteSlotSize;
            var top = slot / BitmapSpriteColumns * BitmapSpriteSlotSize;
            sources.Add(raster.Key, new RawRect(left, top, left + raster.PixelWidth, top + raster.PixelHeight));
            for (var row = 0; row < raster.PixelHeight; row++)
                raster.Pixels.AsSpan(row * raster.Stride, raster.Stride)
                    .CopyTo(pixels.AsSpan(((top + row) * width + left) * 4, raster.Stride));
        }

        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var properties = new BitmapProperties(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                Vortice.DCommon.AlphaMode.Premultiplied), 96, 96);
            var atlas = _target!.CreateBitmap(new SizeI(width, height), pin.AddrOfPinnedObject(), (uint)(width * 4), properties);
            _bitmapSpriteAtlas?.Dispose();
            _bitmapSpriteAtlas = atlas;
            _bitmapSpriteSources.Clear();
            foreach (var pair in sources) _bitmapSpriteSources.Add(pair.Key, pair.Value);
        }
        finally { pin.Free(); }
    }

    private void ClearBitmapSprites()
    {
        _bitmapSpriteContext?.Dispose();
        _bitmapSpriteContext = null;
        _bitmapSpriteAtlas?.Dispose();
        _bitmapSpriteAtlas = null;
        _bitmapSpriteSources.Clear();
        _bitmapSpriteUnavailable = false;
    }
}
