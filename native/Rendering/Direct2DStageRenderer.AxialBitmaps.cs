using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private readonly record struct ReferenceBitmap(int Index, float Depth, BitmapObjectData Data, BitmapSampling Sampling, bool Affine);

    private RenderStats DrawReferenceBitmapFaces(StageControl stage, List<ReferenceBitmap> objects, bool directFrontProjection)
    {
        // Submit in reference painter order. Affine shots use the original source
        // corners, while axis-aligned quads need only the two opposite corners.
        var scene = stage.Scene;
        var projection = stage.CaptureFrontProjection();
        var target = _target!;
        var antialias = target.AntialiasMode;
        var drawn = 0;
        long atoms = 0;
        target.AntialiasMode = AntialiasMode.Aliased;
        try
        {
            foreach (var (index, _, data, sampling, affine) in objects)
            {
                if (stage.IsObjectHiddenForRendering(scene, index)) continue;
                // Preserve the normal bitmap sampler and edge coverage for PNGs.
                if (affine || !data.UsesAlignedTileEdges)
                {
                    target.AntialiasMode = antialias;
                    DrawReference3DBitmap(stage, index);
                    target.AntialiasMode = AntialiasMode.Aliased;
                    drawn++;
                    atoms += scene.AtomCount[index];
                    continue;
                }
                var halfWidth = scene.Width[index] * .5f;
                var halfHeight = scene.Height[index] * .5f;
                var min = new PointF(scene.X[index] - halfWidth, scene.Y[index] - halfHeight);
                var max = new PointF(scene.X[index] + halfWidth, scene.Y[index] + halfHeight);
                PointF from, to;
                if (directFrontProjection)
                {
                    from = projection.Project(min.X, min.Y);
                    to = projection.Project(max.X, max.Y);
                }
                else if (!stage.TryProjectScenePoint(index, min, out from, out _)
                    || !stage.TryProjectScenePoint(index, max, out to, out _)) continue;
                if (to.X <= 0 || to.Y <= 0 || from.X >= stage.Width || from.Y >= stage.Height) continue;
                ID2D1Bitmap bitmap;
                if (stage.TryGetBitmapImageKey(data, out var key)
                    && _bitmapObjectCache.TryGetValue((key, 0), out var cached))
                {
                    cached.LastUse = ++_bitmapObjectCacheSequence;
                    bitmap = cached.Bitmap;
                }
                else
                {
                    if (!stage.TryDecodeBitmapImage(data, out var raster)) continue;
                    bitmap = BitmapObjectBitmap(raster);
                    key = raster.Key;
                }
                var frame = new TransformOverlayFrame(from, new(to.X - from.X, 0), new(0, to.Y - from.Y));
                stage.TrySnapBlockBitmapFrame(data, frame, sampling, out frame);
                if (frame.AxisX.X <= 0 || frame.AxisY.Y <= 0) continue;
                target.DrawBitmap(bitmap, Rect(frame.Origin.X, frame.Origin.Y, frame.AxisX.X, frame.AxisY.Y),
                    ((uint)scene.Argb[index] >> 24) / 255f,
                    sampling == BitmapSampling.Point ? BitmapInterpolationMode.NearestNeighbor : BitmapInterpolationMode.Linear,
                    Rect(0, 0, key.PixelWidth, key.PixelHeight));
                drawn++;
                atoms += scene.AtomCount[index];
            }
        }
        finally { target.AntialiasMode = antialias; }
        return new RenderStats(objects.Count, drawn, atoms, 0, objects.Count, false);
    }
}
