using System.Buffers;
using System.Drawing.Drawing2D;
using Vector2D.ExtensionContracts;

namespace VectorAnimationEngine;

// A binding owns decoded pixels. Preview and export each borrow their own GDI handles.
internal sealed class SurfaceEffect
{
    private const int Capacity = 4096;
    private readonly ISurfaceEffectV1? _legacy;
    private readonly ISurfaceEffectV2? _module;
    private readonly BitmapImageRaster?[] _textures = [];

    internal SurfaceEffect(ISurfaceEffectV1 legacy) => _legacy = legacy;

    internal SurfaceEffect(ISurfaceEffectV2 module, Func<string, BitmapImageRaster?> resolve)
    {
        _module = module;
        if (module.Textures.Count > 32) throw new InvalidDataException("Too many surface textures.");
        _textures = module.Textures.Select(resolve).ToArray();
    }

    public bool Blocks(string id, bool opaque) => _module?.Blocks(id, opaque) ?? _legacy!.Blocks(id, opaque);

    internal bool UsesTextures => _module is not null;

    internal bool CanResolveTextures(Func<string, BitmapImageRaster?> resolve) =>
        _module is not null && _module.Textures.All(name => resolve(name) is not null);

    internal void Draw(Graphics graphics, EffectFrame frame, ReadOnlySpan<float> heights)
    {
        if (_legacy is not null)
        {
            DrawLegacy(graphics, frame, heights, _legacy);
            return;
        }
        DrawTextures(graphics, frame, heights, null, 1);
    }

    internal void DrawTextures(Graphics graphics, EffectFrame frame, ReadOnlySpan<float> heights,
        SurfaceProjection? grid, float scale)
    {
        var brushes = new Dictionary<BitmapImageRaster, TextureBrush>();
        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            VisitTiles(frame, heights, grid, scale, (tile, raster, destination) =>
            {
                if (!brushes.TryGetValue(raster, out var brush))
                {
                    using var lease = raster.AcquireBitmap();
                    brushes[raster] = brush = new TextureBrush(lease.Bitmap, WrapMode.Tile);
                }
                brush.ResetTransform();
                brush.TranslateTransform(tile.X - tile.U * tile.RepeatWidth, tile.Y - tile.V * tile.RepeatHeight);
                brush.ScaleTransform(tile.RepeatWidth / raster.PixelWidth, tile.RepeatHeight / raster.PixelHeight);
                graphics.FillRectangle(brush, destination);
            });
        }
        finally
        {
            graphics.Restore(state);
            foreach (var brush in brushes.Values) brush.Dispose();
        }
    }

    // Both backends consume the same clipped rectangles, with UVs anchored to the original tile.
    internal void VisitTiles(EffectFrame frame, ReadOnlySpan<float> heights, SurfaceProjection? grid, float scale,
        Action<EffectTile, BitmapImageRaster, RectangleF> draw)
    {
        if (grid is { CellSize: 0 }) grid = null;
        var tiles = ArrayPool<EffectTile>.Shared.Rent(Capacity);
        try
        {
            int count;
            try
            {
                var output = tiles.AsSpan(0, Capacity);
                count = grid is null ? _module!.Sample(frame, heights, output)
                    : _module!.SampleGrid(frame, heights, grid.CellSize, grid.CellSize, grid.Contacts, output);
                if (count is < 0 or > Capacity) throw new InvalidDataException("Invalid effect batch size.");
            }
            catch (Exception error)
            {
                SceneEnvironmentPainter.SurfaceEffect = null;
                AppLog.Error("Surface effect stopped", error);
                return;
            }
            foreach (var tile in tiles.AsSpan(0, count))
            {
                if ((uint)tile.Texture >= _textures.Length || _textures[tile.Texture] is not { } raster
                    || !float.IsFinite(tile.X + tile.Y + tile.Width + tile.Height + tile.U + tile.V)
                    || !(tile.Width > 0 && tile.Height > 0 && tile.RepeatWidth is > 0 and <= 32768
                        && tile.RepeatHeight is > 0 and <= 32768)) continue;
                var rect = new RectangleF(tile.X, tile.Y, tile.Width, tile.Height);
                if (grid is null)
                {
                    FillVisible(draw, raster, frame, tile, heights);
                    continue;
                }
                var level = Direct2DStageRenderer.MinificationLevel(raster, tile.RepeatWidth * scale, tile.RepeatHeight * scale);
                if (level > 0) raster = BitmapImageRasterizer.TryGetMinifiedRaster(raster, level) ?? raster;
                var bands = grid.Bands;
                var start = 0;
                var end = bands.Length;
                while (start < end)
                {
                    var middle = (start + end) / 2;
                    if (bands[middle].Right <= rect.Left) start = middle + 1;
                    else end = middle;
                }
                for (var index = start; index < bands.Length && bands[index].Left < rect.Right; index++)
                {
                    var part = RectangleF.Intersect(rect, bands[index]);
                    if (part.Width > 0 && part.Height > 0) draw(tile, raster, part);
                }
            }
        }
        finally { ArrayPool<EffectTile>.Shared.Return(tiles); }
    }

    // Keep texture coordinates continuous across steps in the silhouette. A sprite
    // straddling a roof edge must also be clipped on the higher side.
    private static void FillVisible(Action<EffectTile, BitmapImageRaster, RectangleF> draw,
        BitmapImageRaster raster, EffectFrame frame, EffectTile tile,
        ReadOnlySpan<float> heights)
    {
        var left = Math.Max(0, tile.X);
        var right = Math.Min(frame.Width, tile.X + tile.Width);
        var top = Math.Max(0, tile.Y);
        var bottom = Math.Min(frame.Height, tile.Y + tile.Height);
        if (right <= left || bottom <= top) return;
        if (heights.IsEmpty)
        {
            draw(tile, raster, new(left, top, right - left, bottom - top));
            return;
        }
        var index = (int)(left / frame.Width * heights.Length);
        var end = Math.Min(heights.Length, (int)MathF.Ceiling(right / frame.Width * heights.Length));
        while (index < end)
        {
            var height = heights[index++];
            while (index < end && heights[index] == height) index++;
            var edge = Math.Min(right, index * frame.Width / heights.Length);
            var clipped = Math.Min(bottom, height * frame.Height);
            if (clipped > top && edge > left) draw(tile, raster, new(left, top, edge - left, clipped - top));
            left = edge;
        }
    }

    private static void DrawLegacy(Graphics g, EffectFrame frame, ReadOnlySpan<float> heights, ISurfaceEffectV1 effect)
    {
        var marks = ArrayPool<EffectMark>.Shared.Rent(Capacity);
        try
        {
            var count = effect.Sample(frame, heights, marks.AsSpan(0, Capacity));
            if (count is < 0 or > Capacity) throw new InvalidDataException("Invalid effect batch size.");
            using var brush = new SolidBrush(Color.White);
            using var pen = new Pen(Color.White);
            foreach (var mark in marks.AsSpan(0, count))
            {
                if (!float.IsFinite(mark.X + mark.Y + mark.EndX + mark.EndY) || !(mark.Size is > 0 and <= 128)) continue;
                var color = Color.FromArgb(mark.Argb);
                if (mark.X == mark.EndX && mark.Y == mark.EndY)
                {
                    if (brush.Color != color) brush.Color = color;
                    g.FillRectangle(brush, mark.X - mark.Size / 2, mark.Y - mark.Size / 2, mark.Size, mark.Size);
                }
                else
                {
                    if (pen.Color != color) pen.Color = color;
                    if (pen.Width != mark.Size) pen.Width = mark.Size;
                    g.DrawLine(pen, mark.X, mark.Y, mark.EndX, mark.EndY);
                }
            }
        }
        finally { ArrayPool<EffectMark>.Shared.Return(marks); }
    }
}
