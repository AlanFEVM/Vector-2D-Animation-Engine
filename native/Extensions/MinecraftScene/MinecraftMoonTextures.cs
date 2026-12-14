using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

// Resolve plugin resources when the canvas is bound. Renderers share the resulting pixels.
internal sealed class MinecraftMoonTextures
{
    private static readonly string[] PhaseNames =
    [
        "full_moon", "waning_gibbous", "third_quarter", "waning_crescent",
        "new_moon", "waxing_crescent", "first_quarter", "waxing_gibbous"
    ];
    private readonly string? _environment;
    private (string Path, int Phase, long Length, DateTime Modified, DateTime Created) _source;
    private BitmapImageRaster? _raster;

    internal MinecraftMoonTextures(string textureDirectory)
    {
        if (textureDirectory.Length > 0) _environment = Path.Combine(textureDirectory, "environment");
    }

    internal BitmapImageRaster? Resolve(int phase)
    {
        if (_environment is null) return null;
        return Load(Path.Combine(_environment, "celestial", "moon", PhaseNames[phase] + ".png"), phase, atlas: false)
            ?? Load(Path.Combine(_environment, "moon_phases.png"), phase, atlas: true);
    }

    private BitmapImageRaster? Load(string path, int phase, bool atlas)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            var source = (path, phase, file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc);
            if (source == _source) return _raster;
            using var tile = ReadTile(path, phase, atlas, out var hash);
            var raster = new BitmapImageRaster(new BitmapImageRasterKey($"moon:{hash}:{phase}", tile.Width, tile.Height));
            using (var lease = raster.AcquireBitmap())
            using (var graphics = Graphics.FromImage(lease.Bitmap))
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.DrawImageUnscaled(tile, 0, 0);
            }
            // Black-backed packs store the glow as light on black. Keep the premultiplied
            // channels and derive coverage from their peak. RGBA packs keep their own alpha.
            var pixels = raster.Pixels;
            if (pixels.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 0, 0, 255 }))
            {
                for (var i = 0; i < pixels.Length; i += 4)
                    pixels[i + 3] = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
            }
            _source = source;
            return _raster = raster;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or ExternalException or OutOfMemoryException)
        {
            AppLog.Error("Could not load Minecraft moon texture", error);
            return null;
        }
    }

    private static Bitmap ReadTile(string path, int phase, bool atlas, out string hash)
    {
        Bitmap? tile = null;
        try
        {
            var texture = MinecraftSectionImport.ReadBlockTexture(path, image =>
            {
                var size = atlas ? image.Width / 4 : image.Width;
                if (atlas ? image.Width != size * 4 || image.Height != size * 2 : image.Height != size)
                    throw new InvalidDataException("Invalid moon phase dimensions.");
                var region = new Rectangle(atlas ? phase % 4 * size : 0, atlas ? phase / 4 * size : 0, size, size);
                tile = ((Bitmap)image).Clone(region, PixelFormat.Format32bppPArgb);
            });
            hash = texture.Hash;
            return tile!;
        }
        catch
        {
            tile?.Dispose();
            throw;
        }
    }
}
