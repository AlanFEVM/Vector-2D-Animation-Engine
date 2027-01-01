using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private List<ClipboardObject> BakeClipboardTerrain(VectorProject source, List<string> addedImages)
    {
        var result = new List<ClipboardObject>();
        var textures = new Dictionary<string, BitmapImageRaster>(StringComparer.Ordinal);
        var first = 0;
        while (first < _clipboardObjects.Count)
        {
            var item = _clipboardObjects[first];
            if (item.TerrainSceneId is null)
            {
                result.Add(item);
                first++;
                continue;
            }

            // Keep clipboard painter order. Start a new image at intervening artwork or
            // before the next complete face would exceed the image import budget.
            var end = first;
            var bounds = RectangleF.Empty;
            var pixels = Size.Empty;
            double densityX = 0, densityY = 0;
            while (end < _clipboardObjects.Count && _clipboardObjects[end].TerrainSceneId is not null)
            {
                var tile = _clipboardObjects[end];
                if (tile.Angle != 0 || tile.Geometry!.ObjectHidden[tile.GeometryIndex]
                    || tile.Geometry.TryGetObjectDistortionsView(tile.GeometryIndex, out _))
                    throw new InvalidDataException(UiLocalization.T(
                        "This terrain contains transformed or hidden tiles. Choose Keep chunks to preserve them."));
                var id = tile.BitmapData!.ImageAssetId;
                if (!textures.TryGetValue(id, out var raster))
                {
                    var asset = source.FindImageAsset(id) ?? throw new InvalidDataException(
                        UiLocalization.T("A copied object references a missing image library resource."));
                    raster = BitmapImageRasterizer.Decode(asset.SourcePath, asset.ImportSettings);
                    textures.Add(id, raster);
                }
                var face = TileBounds(tile);
                var next = end == first ? face : RectangleF.Union(bounds, face);
                var scaleX = Math.Max(densityX, raster.PixelWidth / (double)face.Width);
                var scaleY = Math.Max(densityY, raster.PixelHeight / (double)face.Height);
                var width = Math.Ceiling(next.Width * scaleX);
                var height = Math.Ceiling(next.Height * scaleY);
                if (end > first && (width > BitmapImageFormats.MaximumPixelDimension
                    || height > BitmapImageFormats.MaximumPixelDimension)) break;
                pixels = new Size(checked((int)width), checked((int)height));
                if (!BitmapImageFormats.TryValidateDecodedBudget(pixels.Width, pixels.Height, out var error))
                    throw new InvalidDataException(error);
                bounds = next;
                densityX = scaleX;
                densityY = scaleY;
                end++;
            }

            using var image = new Bitmap(pixels.Width, pixels.Height, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(image))
            {
                graphics.Clear(Color.Transparent);
                // Map the shared edges themselves, including on thin ground cover.
                int X(float x) => (int)Math.Round((x - bounds.Left) * (double)pixels.Width / bounds.Width);
                int Y(float y) => (int)Math.Round((y - bounds.Top) * (double)pixels.Height / bounds.Height);
                for (var i = first; i < end; i++)
                {
                    var tile = _clipboardObjects[i];
                    var data = tile.BitmapData!;
                    var texture = textures[data.ImageAssetId];
                    var key = BitmapImageRasterizer.ObjectAppearanceKey(texture.Key, data);
                    var raster = BitmapImageRasterizer.ApplyObjectAppearance(texture, key);
                    raster = BitmapImageRasterizer.ApplyObjectClip(raster, data);
                    using var lease = raster.AcquireBitmap();
                    var face = TileBounds(tile);
                    var left = X(face.Left);
                    var top = Y(face.Top);
                    var frame = new TransformOverlayFrame(new(left, top), new(X(face.Right) - left, 0), new(0, Y(face.Bottom) - top));
                    StageControl.DrawSnappedBlockBitmap(graphics, raster, lease.Bitmap, frame, tile.FillColor.A / 255f);
                }
            }
            var assetId = StorePixelArtwork(image, addedImages, UiLocalization.T("Baked terrain"));
            var center = new PointF(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            result.Add(item with
            {
                Center = center, Size = bounds.Size, Geometry = null, BlockChunk = null, TerrainSceneId = null,
                BitmapData = new BitmapObjectData { ImageAssetId = assetId, PlacedSize = bounds.Size }
            });
            first = end;
        }
        return result;

        static RectangleF TileBounds(ClipboardObject tile) => new(tile.Center.X - tile.Size.Width / 2,
            tile.Center.Y - tile.Size.Height / 2, tile.Size.Width, tile.Size.Height);
    }

    private string StorePixelArtwork(Bitmap image, List<string> addedImages, string name)
    {
        var path = Path.Combine(ProjectTemporaryResources.Ensure(_project.Id), Guid.NewGuid().ToString("N") + ".png");
        try
        {
            image.Save(path, ImageFormat.Png);
            var hash = BitmapImageRasterizer.ComputeSha256(path);
            var settings = BitmapImageImportSettings.Default with
            {
                FilterMode = ImageFilterMode.Point, Mipmaps = false, GenerateMipmapsForAlpha = false
            };
            var asset = _project.FindEquivalentImageAsset(hash, image.Width, image.Height, 100, settings);
            if (asset is not null) return asset.Id;
            if (!_project.TryAddImageAssetFromSource(name, path, hash,
                image.Width, image.Height, 100, settings, out asset) || asset is null)
                throw new InvalidDataException(UiLocalization.T("The image metadata is invalid or the library is full."));
            asset.OriginalSourcePath = "";
            addedImages.Add(asset.Id);
            return asset.Id;
        }
        finally { DeleteClipboardStagingFile(path); }
    }
}
