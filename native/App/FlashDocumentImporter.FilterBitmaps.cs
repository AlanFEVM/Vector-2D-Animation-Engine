using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    private sealed record FilterBitmap(PointF Center, BitmapObjectData Data);

    private static bool NeedsFilterBitmap(SymbolFilters filters) =>
        filters.Blur.Enabled || filters.AdditionalBlurs?.HasEnabled == true
        || filters.Glow.Enabled || filters.Shadow.Enabled || filters.HasEdgeEffects
        || filters.FlashFilters?.Items.Any(item => item.Enabled && item.Kind != SymbolFlashFilterKind.AdjustColor) == true;

    private static bool HasFlashGlow(SymbolFilters filters) =>
        filters.Glow.QuantizedBlur || filters.Glow.Enabled || filters.FlashFilters?.HasGlow == true;

    private static void BakeFlashSymbolFilters(VectorProject project, decimal fps,
        List<FlashImportDiagnostic> diagnostics, IProgress<FlashParseProgress>? progress, CancellationToken cancellation,
        bool keepGlowLive)
    {
        var sources = project.DrawingObjects.ToArray();
        var owners = sources.Cast<ICompositionDefinition>().Concat(project.Scenes).ToArray();
        var definitions = sources.ToDictionary(item => item.Id, StringComparer.Ordinal);
        // Baking a parent would also freeze every child glow. Follow the
        // definition graph once, including effects on direct artwork layers.
        var liveSources = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool ContainsGlow(DrawingObjectInstanceDefinition item)
        {
            cancellation.ThrowIfCancellationRequested();
            if (HasFlashGlow(item.Filters) || item.StateKeyframes.Any(key => HasFlashGlow(key.State.Filters))) return true;
            if (liveSources.TryGetValue(item.DrawingObjectId, out var live)) return live;
            var source = definitions[item.DrawingObjectId];
            live = source.Instances.Any(ContainsGlow)
                || source.Scene.HasSymbolFilters && Enumerable.Range(0, source.Scene.LayerCount)
                    .Any(layer => HasFlashGlow(source.Scene.GetLayerSymbolFilters(layer)));
            return liveSources[item.DrawingObjectId] = live;
        }
        // A bitmap's rectangular boundary is not the vector clip used by a mask.
        // Protect the whole referenced subtree, including shared mask definitions.
        var maskItems = new HashSet<DrawingObjectInstanceDefinition>();
        var maskSources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sources)
            for (var layer = 0; layer < source.Scene.LayerCount; layer++)
                if (source.Scene.GetLayerKind(layer) == DrawingLayerKind.Mask)
                    foreach (var item in source.InstancesInLayer(source.Scene.LayerIds[layer])) ProtectMask(item);

        void ProtectMask(DrawingObjectInstanceDefinition item)
        {
            maskItems.Add(item);
            if (maskSources.Add(item.DrawingObjectId))
                foreach (var child in definitions[item.DrawingObjectId].Instances) ProtectMask(child);
        }

        var filtered = owners.SelectMany(owner => owner.Instances)
            .Where(item => NeedsFilterBitmap(item.Filters)
                || item.StateKeyframes.Any(key => NeedsFilterBitmap(key.State.Filters))).ToArray();
        var pending = filtered.Where(item => !maskItems.Contains(item) && !(keepGlowLive && ContainsGlow(item))).ToArray();
        if (filtered.Any(maskItems.Contains))
            diagnostics.Add(new("flash-vector-filter-mask", project.Name, AnimationMessage(
                "Kept filtered mask artwork as vectors to preserve clipping.",
                "用于遮罩的滤镜图稿保留矢量，以维持裁切轮廓。")));
        if (pending.Length == 0) return;
        var images = new Dictionary<(string Source, InstanceFrameState State), FilterBitmap>();
        var symbols = new Dictionary<string, DrawingObjectDefinition>(StringComparer.Ordinal);
        var replacements = new Dictionary<DrawingObjectInstanceDefinition, DrawingObjectInstanceDefinition>();
        long pixels = 0;
        foreach (var original in pending)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Report(new("Rasterizing Flash symbol filters", replacements.Count, pending.Length, original.Name));
            var source = definitions[original.DrawingObjectId];
            var frames = new List<FilterBitmap>();
            var indices = new Dictionary<string, int>(StringComparer.Ordinal);
            var states = new List<InstanceStateKeyframe>();
            MapState(0, original.EvaluateState(0));
            foreach (var key in original.StateKeyframes) MapState(key.Frame, key.State);

            // Animated placements keep their authored keys. Repeated poses and loops
            // point back to the same bitmap Cel, including across different owners.
            var sequence = string.Join("/", frames.Select(frame => frame.Data.ImageAssetId));
            if (!symbols.TryGetValue(sequence, out var baked))
            {
                baked = project.AddDrawingObject(FilterBitmapName(source.Name, symbols.Count + 1));
                baked.AssetFolderId = source.AssetFolderId;
                baked.Scene.CreateEmpty(frameCount: frames.Count);
                for (var frame = 0; frame < frames.Count; frame++)
                {
                    baked.Scene.EditFrame = frame;
                    baked.Scene.InsertTimelineBlankKeyframe(0, frame);
                    baked.Scene.AddBitmapObject(0, frames[frame].Center, frames[frame].Data);
                }
                baked.Scene.EditFrame = 0;
                symbols.Add(sequence, baked);
            }
            var replacement = new DrawingObjectInstanceDefinition
            {
                Id = original.Id, DrawingObjectId = baked.Id, SceneLayerId = original.SceneLayerId,
                Name = original.Name, EditorLocked = original.EditorLocked, EditorHidden = original.EditorHidden,
                OpticalMaterialOverride = original.OpticalMaterialOverride
            };
            replacement.RestoreStateKeyframes(states);
            replacements.Add(original, replacement);

            void MapState(int frame, InstanceFrameState state)
            {
                cancellation.ThrowIfCancellationRequested();
                // Flash has already sampled the child playhead into HoldFrame.
                // Render the linear transform before the pixel-space filters. Keep
                // translation, group opacity and backdrop blending on the placement.
                var pose = state with
                {
                    X = 0, Y = 0, Visible = true, Alpha = 1, BlendMode = LayerBlendMode.Normal,
                    PlaybackMode = DrawingObjectPlaybackMode.HoldFrame,
                    HoldFrame = DrawingObjectInstanceDefinition.ResolvePlaybackFrame(frame, fps, source.FrameCount, state)
                };
                var key = (source.Id, pose);
                if (!images.TryGetValue(key, out var image))
                {
                    image = RenderFilterBitmap(project, sources, source, pose, fps, images.Count + 1, ref pixels, cancellation);
                    images.Add(key, image);
                }
                if (!indices.TryGetValue(image.Data.ImageAssetId, out var index))
                {
                    index = frames.Count;
                    indices.Add(image.Data.ImageAssetId, index);
                    frames.Add(image);
                }
                states.Add(new(frame, state with
                {
                    ScaleX = 1, ScaleY = 1, RotationZ = 0, SkewX = 0, SkewY = 0,
                    RotationPivot = default, ScalePivot = default, Distortion = null,
                    TintArgb = -1, Filters = default, PlaybackMode = DrawingObjectPlaybackMode.HoldFrame, HoldFrame = index
                }));
            }
        }

        // Read every nested source before redirecting any instance. Otherwise
        // library order would decide whether a parent resamples a child PNG.
        foreach (var owner in owners)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!owner.Instances.Any(replacements.ContainsKey)) continue;
            var placements = owner.Instances.Select(item => replacements.GetValueOrDefault(item, item)).ToArray();
            var timeline = owner.Timeline.CreateSnapshot();
            if (owner is SceneDefinition scene) scene.RestoreInstanceSnapshot(placements);
            else ((DrawingObjectDefinition)owner).RestoreInstanceSnapshot(placements);
            owner.Timeline.RestoreSnapshot(timeline);
        }
        progress?.Report(new("Rasterizing Flash symbol filters", pending.Length, pending.Length));
        diagnostics.Add(new("flash-filter-bitmaps", project.Name, AnimationMessage(
            $"Permanently rasterized filters on {pending.Length} symbol placements into {images.Count} transparent PNGs. The original library symbols remain available.",
            $"已将 {pending.Length} 个元件实例的滤镜永久栅格化为 {images.Count} 张透明 PNG。原始库元件仍可使用。")));
    }

    private static string FilterBitmapName(string source, int number)
    {
        var suffix = $" [FX {number}]";
        var length = Math.Min(source.Length, VectorProject.MaxImageAssetNameLength - suffix.Length);
        if (length > 0 && char.IsHighSurrogate(source[length - 1])) length--;
        return source[..length] + suffix;
    }

    private static FilterBitmap RenderFilterBitmap(VectorProject project, DrawingObjectDefinition[] sources,
        DrawingObjectDefinition source, InstanceFrameState pose, decimal fps, int number,
        ref long pixels, CancellationToken cancellation)
    {
        var holder = new DrawingObjectDefinition();
        holder.Scene.CreateEmpty(frameCount: 1);
        var item = new DrawingObjectInstanceDefinition { DrawingObjectId = source.Id, SceneLayerId = holder.Scene.LayerIds[0] };
        item.SetStateAtFrame(0, pose);
        holder.RestoreInstanceSnapshot([item]);
        holder.Timeline.InsertKeyframe(holder.Timeline.FindTrackByTargetId(item.SceneLayerId)!.Id, 0);
        var surface = new VectorScene();
        var composition = SceneCompositionBuilder.BuildDrawingObjectChildren(surface, holder, sources, 0, fps);
        var bounds = surface.ObjectCount == 0 ? RectangleF.Empty : surface.GetObjectWorldBounds(0);
        for (var i = 1; i < surface.ObjectCount; i++)
            bounds = RectangleF.Union(bounds, surface.GetObjectWorldBounds(i));
        var padding = LayerFilterBounds.GetPadding(surface, 1);
        // Align to source pixel boundaries and leave an antialias fringe beyond the kernel.
        var left = MathF.Floor(VectorUnits.ToPixels(bounds.Left)) - padding.Left - 2;
        var top = MathF.Floor(VectorUnits.ToPixels(bounds.Top)) - padding.Top - 2;
        var width = checked((int)(MathF.Ceiling(VectorUnits.ToPixels(bounds.Right)) + padding.Right + 2 - left));
        var height = checked((int)(MathF.Ceiling(VectorUnits.ToPixels(bounds.Bottom)) + padding.Bottom + 2 - top));
        if (!BitmapImageFormats.TryValidateDecodedBudget(width, height, out var error))
            throw new InvalidDataException(source.Name + ": " + error);
        pixels += (long)width * height;
        if (pixels > 128L * 1024 * 1024 || project.ImageAssets.Count >= VectorProject.MaxImageAssetCount)
            throw new InvalidDataException(source.Name + AnimationMessage(
                ": Filtered bitmaps exceed the import image budget.", " 的滤镜位图超出了导入图片预算。"));
        var center = new PointF(VectorUnits.FromPixels(left + width / 2f), VectorUnits.FromPixels(top + height / 2f));
        using var stage = new StageControl(surface, initializeRulers: false)
        {
            BitmapImageResolver = id => project.FindImageAsset(id) is { } asset
                ? BitmapImageRasterizer.Decode(new FileInfo(asset.SourcePath), asset.ImportSettings, asset)
                : throw new InvalidDataException(source.Name + ": " + id),
            BitmapImageSamplingProvider = id => project.FindImageAsset(id)?.ImportSettings.FilterMode == ImageFilterMode.Point
                ? BitmapSampling.Point : BitmapSampling.Linear
        };
        stage.SetSceneCompositionResult(composition, requestPaint: false);
        using var bitmap = stage.CaptureTransparentArtwork(center, new Size(width, height), 1);
        cancellation.ThrowIfCancellationRequested();
        var file = Path.Combine(Path.GetTempPath(), $"v2d-flash-fx-{Guid.NewGuid():N}.png");
        try
        {
            bitmap.Save(file, ImageFormat.Png);
            var settings = BitmapImageImportSettings.Default with
            {
                Compression = ImageCompression.LosslessPng, FilterMode = ImageFilterMode.Bilinear, Mipmaps = false
            };
            if (!project.TryAddImageAssetFromSource(FilterBitmapName(source.Name, number), file,
                    BitmapImageRasterizer.ComputeSha256(file), width, height, bitmap.HorizontalResolution, settings, out var image)
                || image is null || !project.TryMoveLibraryAssetToFolder(image.Id, source.AssetFolderId))
                throw new InvalidDataException(source.Name + AnimationMessage(
                    ": Could not store the filtered PNG.", " 的滤镜 PNG 无法写入图库。"));
            return new(center, new BitmapObjectData
            {
                ImageAssetId = image.Id, PlacedSize = new SizeF(VectorUnits.FromPixels(width), VectorUnits.FromPixels(height))
            });
        }
        finally { DeleteTemporaryImages([file]); }
    }
}
