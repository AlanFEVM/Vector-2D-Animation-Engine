using System.Security.Cryptography;

namespace VectorAnimationEngine;

// Keep the recipe and the editable artwork together. All render paths consume normal image
// placements, including when a project is opened without the Minecraft extension.
internal static class McParticleFrames
{
    internal static void Write(SceneDefinition scene, SceneLayerDefinition layer, McParticleEffect effect,
        Bitmap? source, float fps, Func<Bitmap, string> store)
    {
        var settings = effect.Settings;
        var drawing = scene.DrawingScene;
        var timeline = scene.Timeline;
        var track = timeline.FindTrackByTargetId(layer.Id) ?? throw new InvalidOperationException();
        var index = Array.IndexOf(drawing.LayerIds, layer.Id);
        var target = effect.InstanceId is null ? null : scene.Instances.FirstOrDefault(i => i.Id == effect.InstanceId);
        var artwork = Array.IndexOf(drawing.LayerIds, effect.ArtworkLayerId);
        if (effect.InstanceId is not null && target is null || effect.ArtworkLayerId is not null && artwork < 0)
            throw new InvalidDataException(UiLocalization.T("The bound instance is missing."));
        var start = checked(effect.StartFrame + settings.Delay);
        var end = checked(start + settings.Duration);
        var size = effect.CellSize;
        var current = -1;
        var visible = true;
        PointF position = default;
        PointF Position(int frame)
        {
            if (frame == current) return position;
            current = frame;
            var p = target?.EvaluatePosition(frame) ?? effect.Origin;
            visible = target is null || target.EvaluateState(frame).Visible
                && timeline.EvaluateTargetExposure(target.SceneLayerId, frame).HasContent;
            if (artwork >= 0)
            {
                var exposure = timeline.EvaluateTargetExposure(drawing.LayerIds[artwork], frame);
                var objects = drawing.GetCelObjectIndices(artwork, exposure.SourceKeyframeFrame);
                if (objects.Count > 1)
                    throw new InvalidOperationException(UiLocalization.T("Use an artwork layer with one object per frame."));
                visible = exposure.HasContent && objects.Count == 1 && !drawing.ObjectHidden[objects[0]];
                if (visible)
                {
                    var b = drawing.GetObjectWorldBounds(objects[0]);
                    p = new(b.Left + b.Width / 2, b.Top + b.Height / 2);
                }
            }
            return position = new(p.X + settings.OffsetX * size, p.Y + settings.OffsetY * size);
        }

        using var batch = timeline.BeginBatchUpdate();
        var previousFrame = drawing.EditFrame;
        try
        {
            if (layer.Particle is not null)
            {
                var old = track.Keyframes.SelectMany(k => drawing.GetCelObjectIndices(index, k.Frame)).ToArray();
                if (old.Length > 0) drawing.RemoveObjects(old);
                foreach (var key in track.Keyframes.ToArray().Reverse()) timeline.ClearKeyframe(track.Id, key.Frame);
            }
            if (track.Duration <= end) timeline.SetTrackDuration(track.Id, end + 1);
            var solids = new ParticleCollision(scene, effect.Depth);
            bool Hit(int age, float x, float y)
            {
                var center = Position(start + age);
                return solids.Contains(start + age, center.X + x * size, center.Y + y * size);
            }
            var textures = new Dictionary<Bitmap, string>();
            using var simulation = new McParticleSimulation(settings, source, fps, Hit);
            var emitted = false;
            for (var age = settings.Cracks ? -settings.Delay : 0; age < settings.Duration; age++)
            {
                var frame = start + age;
                var sprites = simulation.Frame(age);
                var center = Position(frame);
                if (sprites.Count == 0 || !visible)
                {
                    if (track.EvaluateExposure(frame).HasContent) timeline.InsertBlankKeyframe(track.Id, frame);
                    continue;
                }
                emitted |= age >= 0;
                drawing.EditFrame = frame;
                timeline.InsertKeyframe(track.Id, frame);
                using var append = drawing.BeginBulkObjectAppend(sprites.Count, [index]);
                foreach (var sprite in sprites)
                {
                    if (!textures.TryGetValue(sprite.Texture, out var assetId))
                        textures.Add(sprite.Texture, assetId = store(sprite.Texture));
                    var data = new BitmapObjectData
                    {
                        ImageAssetId = assetId,
                        PlacedSize = new(Math.Max(1, size * sprite.Width), Math.Max(1, size * sprite.Height))
                    };
                    var item = drawing.AddBitmapObject(index, new(center.X + sprite.X * size, center.Y + sprite.Y * size),
                        data, sprite.Angle);
                    var alpha = Math.Clamp((int)MathF.Round(255 * sprite.Alpha), 0, 255);
                    drawing.Argb[item] = (alpha << 24) | 0xffffff;
                }
            }
            if (!emitted) throw new InvalidOperationException(UiLocalization.T("No visible particles. Check duration, target and texture."));
            timeline.InsertBlankKeyframe(track.Id, end);
            layer.Particle = effect with { ContentStamp = Stamp(scene, layer) };
        }
        finally { drawing.EditFrame = previousFrame; }
    }

    // Reject destructive regeneration after the user edits Cels or moves individual sprites.
    internal static string Stamp(SceneDefinition scene, SceneLayerDefinition layer)
    {
        var d = scene.DrawingScene;
        var index = Array.IndexOf(d.LayerIds, layer.Id);
        var track = scene.Timeline.FindTrackByTargetId(layer.Id)!;
        using var hash = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        using var writer = new BinaryWriter(stream);
        writer.Write(track.Tweens.Count);
        foreach (var key in track.Keyframes)
        {
            writer.Write(key.Frame);
            writer.Write(key.HasContent);
            var items = d.GetCelObjectIndices(index, key.Frame);
            writer.Write(items.Count);
            foreach (var i in items)
            {
                if (!d.TryGetBitmapObjectData(i, out var image) || image.VisibleContours is not null
                    || d.TryGetObjectDistortionsView(i, out _)) return "";
                writer.Write(image.ImageAssetId);
                writer.Write(d.X[i]); writer.Write(d.Y[i]);
                writer.Write(d.Width[i]); writer.Write(d.Height[i]);
                writer.Write(d.Angle[i]); writer.Write(d.Argb[i]); writer.Write(d.ObjectHidden[i]);
            }
        }
        writer.Flush();
        stream.FlushFinalBlock();
        return Convert.ToHexString(hash.Hash!);
    }

    // Resolve only the touched columns. Populated block Cels store positions in encoded order.
    private sealed class ParticleCollision(SceneDefinition scene, int depth)
    {
        private readonly int[] _depths = scene.BlockGrid is not { } grid ? []
            : depth >= 0 ? [depth] : grid.Layers.Keys.ToArray();

        internal bool Contains(int frame, float x, float y)
        {
            foreach (var box in scene.ParticleColliders)
                if (box.Contains(x, y)) return true;
            if (scene.BlockGrid is not { } grid) return false;
            foreach (var z in _depths)
            {
                if (!grid.Layers.TryGetValue(z, out var id)) continue;
                var offset = grid.LayerOffset(z);
                var column = (int)MathF.Floor((x - offset.X) / grid.CellSize + grid.Columns * .5f);
                var row = (int)MathF.Floor((y - offset.Y) / grid.CellSize + grid.Rows * .5f);
                if (!grid.Contains(column, row)) continue;
                var cell = new SceneBlockGrid.Cell(column, row, z);
                if (grid.IsDepthHidden(cell) || !scene.IsLayerVisible(id)) continue;
                var track = scene.Timeline.FindTrackByTargetId(id);
                if (track is null) continue;
                var exposure = track.EvaluateExposure(frame);
                if (!exposure.HasContent) continue;
                if (track.KeyframeAt(exposure.SourceKeyframeFrame)?.BlockCel is { } cel)
                {
                    var i = Array.BinarySearch(cel.Positions, grid.Encode(cell));
                    if (i >= 0 && grid.Palette[cel.Materials[i]].Occludes) return true;
                }
                else if (exposure.SourceKeyframeFrame == 0 && grid.IsOpaque(cell)) return true;
            }
            return false;
        }
    }
}
