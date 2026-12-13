using System.Numerics;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private readonly record struct ShotLayerState(CompositeBitmap? Terrain, int Parent, DrawingLayerKind Kind,
        LayerBlendMode Blend, bool Visible, bool HasColor);

    private static ShotLayerState[]? DescribeShotLayers(BlockTileKey key, int start, int end, int[]? runs)
    {
        var stage = key.Stage;
        var scene = key.Scene;
        if (!key.AllowOverlay || !(stage.RenderingPlanarShot || stage.UsesSpatialFrontProjection) || key.MaskClips is not null
            || end > scene.LayerCount || runs is not null && runs.Length != scene.LayerCount
            || stage.SceneCompositionResult is not { CompositeBitmaps.Count: > 0 } composition
            || !ReferenceEquals(composition.CompositeScene, scene) || !ReferenceEquals(stage.SceneCompositionResultScene, scene)
            || composition.CompositeRevisions != (key.Geometry, key.ActiveContent, key.Summary)
            || composition.ObjectPoses.Count != scene.ObjectCount || !CanDrawTerrainReferenceBlends(stage)
            || !stage.TryProjectScenePosition(Vector3.Zero, out _, out _)) return null;

        var state = new ShotLayerState[scene.LayerCount];
        for (var layer = 0; layer < scene.LayerCount; layer++)
        {
            CompositeBitmap? terrain = null;
            if (layer >= start && layer < end && runs?[layer] is not -1 && scene.ShouldRenderLayerContent(layer)
                && !composition.CompositeBitmaps.TryGetValue(layer, out terrain)) return null;
            state[layer] = new(terrain, scene.GetLayerParentIndex(layer), scene.GetLayerKind(layer),
                scene.LayerBlendModes[layer], scene.LayerVisible[layer], scene.GetLayerSymbolFilters(layer).HasEnabled);
        }
        // The compact composition assigns one pose to each whole range. Do not
        // reuse a painter order across depth changes or a blank exposure.
        foreach (var (layer, first, count) in composition.LayerObjectRanges)
        {
            var pose = composition.ObjectPoses[first];
            if (pose.ExtrusionVector != Vector3.Zero || pose.FlatToScene.M13 != 0
                || pose.FlatToScene.M23 != 0 || pose.FlatToScene.M43 != 0) return null;
            if (state[layer].Terrain is not { } bitmap) continue;
            if (pose != SceneCompositionObjectPose.Identity || bitmap.Count != count || !scene.IsObjectActive(first, stage.Frame))
                return null;
        }
        return state;
    }

    private static bool CanDrawTerrainShotBlends(StageControl stage, SceneShotSettings settings) =>
        stage.UsesPlanarShotCapture(settings) && CanDrawTerrainReferenceBlends(stage);

    private static bool CanDrawTerrainReferenceBlends(StageControl stage)
    {
        var scene = stage.Scene;
        if (stage.BlockChunkGrid is null || !stage.RendersReferenceProjection || !stage.CanRetainReferenceNavigation
            || stage.UnderlayScene is not null || stage.OnionSkinScene is not null || stage.DragPreviewScene is not null
            || stage.InstanceMovePreviewObjects is not null || stage.HasSceneCompositionMaskClips(scene)
            || stage.CompositionMasksFor(scene) is not null || scene.HasLayerOutline) return false;

        for (var layer = 0; layer < scene.LayerCount; layer++)
        {
            var filters = scene.GetLayerSymbolFilters(layer);
            if (scene.LayerOpacity[layer] != 1f || scene.GetLayerKind(layer) == DrawingLayerKind.Mask
                || scene.TryGetMaskLayerIndex(layer, out _)
                || !filters.IsValid || (filters with { ColorTransform = default }).HasEnabled
                || scene.LayerBlendModes[layer] is not (LayerBlendMode.Normal or LayerBlendMode.Isolate
                    or LayerBlendMode.Multiply or LayerBlendMode.Exclusion)) return false;
        }
        return true;
    }

    private static bool IsCoplanarShot(VectorScene scene, SceneCompositionResult composition, ReadOnlySpan<int> active)
    {
        foreach (var index in active)
        {
            if (!scene.ShouldRenderLayerContent(scene.ObjectLayer[index])) continue;
            if (!composition.TryGetPose(index, out var pose) || pose.ExtrusionVector != Vector3.Zero
                || pose.FlatToScene.M13 != 0 || pose.FlatToScene.M23 != 0 || pose.FlatToScene.M43 != 0) return false;
        }
        return true;
    }

    private static int[] BuildShotTerrainRuns(VectorScene scene, HashSet<int> artworkLayers, int start, int end)
    {
        var runs = new int[scene.LayerCount];
        Array.Fill(runs, -1);
        for (var layer = start; layer < end; layer++)
        {
            if (artworkLayers.Contains(layer) || !scene.ShouldRenderLayerContent(layer)
                || scene.GetLayerKind(layer) == DrawingLayerKind.Folder
                || scene.LayerBlendModes[layer] != LayerBlendMode.Normal)
                continue;
            runs[layer] = layer > start && runs[layer - 1] >= 0
                && !scene.GetLayerSymbolFilters(layer).HasEnabled && !scene.GetLayerSymbolFilters(layer - 1).HasEnabled
                && scene.LayerParentIds[layer] == scene.LayerParentIds[layer - 1] ? runs[layer - 1] : layer;
        }
        return runs;
    }

    private RenderStats DrawTerrainReferenceBlends(StageControl stage, IReadOnlyDictionary<string, Matrix4x4>? transforms,
        bool shotPreview, BlockTileCache? preparedTiles = null)
    {
        var context = (ID2D1DeviceContext)_target!;
        using var mainTarget = context.Target;
        var previousTransform = context.Transform;
        var scene = stage.Scene;
        var children = LayerBlendCompositor.BuildLayerTree(scene);
        var tiles = preparedTiles ?? PrepareBlockTiles(stage, shotPreview, layered: transforms is not null, isolateShotOverlays: true);
        var origin = PointF.Empty;
        var scale = 0f;
        var sawTerrain = false;
        var sawArtworkAfterTerrain = false;
        if (tiles is not null && (!TryGetBlockTileView(stage, tiles, out origin, out scale)
            || transforms is not null && transforms.Values.Any(transform => scale * transform.M11 * tiles.CellSize < 1f)
            || tiles.ShotTerrainRuns is null && !CanDrawTerrainInOrder(scene.LayerCount, isolated: false))) tiles = null;

        var stats = default(RenderStats);
        ID2D1CommandList? image = null;
        var endOriginal = context.EndDraw();
        try
        {
            endOriginal.CheckError();
            using var parallax = stage.BeginShotParallax(transforms,
                tiles is null ? null : (tiles.OverlayLayerEnd, tiles.TerrainLayerEnd), tiles?.ShotTerrainRuns);
            image = DrawGroup(scene.LayerCount);
        }
        finally
        {
            try
            {
                context.Target = mainTarget;
                context.Transform = previousTransform;
                context.BeginDraw();
            }
            catch { image?.Dispose(); throw; }
        }

        using (image)
        {
            stage.RecordEditableScenePass();
            if (image is not null) context.DrawImage(image);
        }
        return stats;

        bool IsTerrainLayer(int layer) => tiles is not null
            && layer >= tiles.OverlayLayerEnd && layer < tiles.TerrainLayerEnd && tiles.ShotTerrainRuns?[layer] is not -1;

        bool CanDrawTerrainInOrder(int folder, bool isolated)
        {
            foreach (var layer in children[folder].Reverse())
            {
                if (!scene.LayerVisible[layer]) continue;
                var blends = isolated || IsolatesLayer(layer);
                if (scene.GetLayerKind(layer) == DrawingLayerKind.Folder)
                {
                    if (!CanDrawTerrainInOrder(layer, blends)) return false;
                }
                else if (scene.ShouldRenderLayerContent(layer))
                {
                    var isTerrain = IsTerrainLayer(layer);
                    if (isTerrain)
                    {
                        if (blends || sawArtworkAfterTerrain) return false;
                        sawTerrain = true;
                    }
                    else if (sawTerrain) sawArtworkAfterTerrain = true;
                }
            }
            return true;
        }

        ID2D1CommandList? DrawGroup(int folder)
        {
            ID2D1CommandList? result = null;
            var layers = new List<int>();
            int? lastTerrainRun = null;
            try
            {
                DrawChildren(folder);
                Flush();
                var completed = result;
                result = null;
                return completed;
            }
            finally { result?.Dispose(); }

            void DrawChildren(int parent)
            {
                foreach (var layer in children[parent].Reverse())
                {
                    if (!scene.LayerVisible[layer]) continue;
                    var isolated = IsolatesLayer(layer);
                    if (scene.GetLayerKind(layer) == DrawingLayerKind.Folder)
                    {
                        if (!isolated) { DrawChildren(layer); continue; }
                        Flush();
                        using var group = DrawGroup(layer);
                        if (group is not null) CompositeLayer(group, layer);
                    }
                    else if (scene.ShouldRenderLayerContent(layer))
                    {
                        if (IsTerrainLayer(layer))
                        {
                            var run = tiles!.ShotTerrainRuns?[layer] ?? 0;
                            if (lastTerrainRun != run)
                            {
                                Flush();
                                using var terrain = Record(() => DrawTiles(run));
                                if (isolated) CompositeLayer(terrain, layer);
                                else Composite(terrain, blendMode: null);
                                lastTerrainRun = run;
                            }
                            continue;
                        }
                        if (!isolated) { layers.Add(layer); continue; }
                        Flush();
                        using var leaf = Record(() => stats = RenderStats.Combine(stats,
                            TryDrawReferenceBitmapLayers(stage, [layer], out var bitmaps)
                                ? bitmaps : DrawReference3DCurrentScene(stage, [layer])));
                        CompositeLayer(leaf, layer);
                    }
                }
            }

            void DrawTiles(int run) => stats = RenderStats.Combine(stats, shotPreview
                ? DrawShotBlockTiles(stage, tiles!, origin, scale, transforms, run)
                : DrawBlockTiles(stage, tiles!, origin, scale, terrainRun: run));

            void Flush()
            {
                if (layers.Count == 0) return;
                using var foreground = Record(() => stats = RenderStats.Combine(stats,
                    TryDrawReferenceBitmapLayers(stage, layers, out var bitmaps)
                        ? bitmaps : DrawReference3DCurrentScene(stage, layers)));
                Composite(foreground, blendMode: null);
                layers.Clear();
            }

            void CompositeLayer(ID2D1Image foreground, int layer)
            {
                var color = scene.GetLayerSymbolFilters(layer).ColorTransform;
                var blendMode = PlanarBlendMode(scene.LayerBlendModes[layer]);
                if (!color.Enabled)
                {
                    Composite(foreground, blendMode);
                    return;
                }
                using var effect = CreatePlanarColorMatrix(context, foreground, color, 1f);
                using var output = effect.Output;
                Composite(output, blendMode);
            }

            void Composite(ID2D1Image foreground, BlendMode? blendMode)
            {
                var backdrop = result;
                result = Record(() =>
                {
                    if (backdrop is null || blendMode is null)
                    {
                        if (backdrop is not null) context.DrawImage(backdrop);
                        context.DrawImage(foreground);
                        return;
                    }
                    using var blend = new Vortice.Direct2D1.Effects.Blend(context) { Mode = blendMode.Value };
                    blend.SetInput(0, backdrop, true);
                    blend.SetInput(1, foreground, true);
                    using var output = blend.Output;
                    context.DrawImage(output);
                });
                backdrop?.Dispose();
            }
        }

        bool IsolatesLayer(int layer) => scene.LayerBlendModes[layer] != LayerBlendMode.Normal
            || scene.GetLayerSymbolFilters(layer).ColorTransform.Enabled;

        ID2D1CommandList Record(Action draw)
        {
            var commands = context.CreateCommandList();
            try
            {
                context.Target = commands;
                context.Transform = Matrix3x2.Identity;
                context.BeginDraw();
                try { draw(); }
                finally { context.EndDraw().CheckError(); }
                commands.Close().CheckError();
                return commands;
            }
            catch { commands.Dispose(); throw; }
        }
    }

    private RenderStats DrawReferenceArtwork(StageControl stage, IReadOnlyList<int> layers)
    {
        if (layers.Count == 0) return default;
        return !stage.HasSceneCompositionMaskClips(stage.Scene) && TryDrawReferenceBitmapLayers(stage, layers, out var bitmaps)
            ? bitmaps : DrawReference3DCurrentScene(stage, layers);
    }

    private bool TryDrawReferenceBitmapLayers(StageControl stage, IReadOnlyList<int> layers, out RenderStats stats)
    {
        stats = default;
        if (stage.PlanarCanvasRotation != 0 || stage.SceneCompositionResult is not { } composition) return false;
        var scene = stage.Scene;
        var allowOrdinaryBitmaps = stage.UsesSpatialFrontProjection && stage.CanRetainReferenceNavigation;
        var objects = new List<(int Index, float Depth, BitmapObjectData Data, BitmapSampling Sampling, bool Affine)>();
        foreach (var layer in layers)
        {
            if (!scene.ShouldRenderLayerContent(layer)) continue;
            foreach (var index in stage.GetReference3DLayerObjects(layer))
            {
                if (scene.ShapeKind[index] != ShapeKind.Bitmap
                    || !scene.TryGetBitmapObjectData(index, out var data)
                    || data.VisibleContours is not null || data.IsBrokenApart) return false;
                var affine = stage.TryGetObjectDistortionsForRendering(scene, index, out _);
                if (affine ? !allowOrdinaryBitmaps : scene.Angle[index] != 0) return false;
                var sampling = stage.BitmapImageSampling(data.ImageAssetId);
                if (data.UsesAlignedTileEdges ? sampling != BitmapSampling.Point : !allowOrdinaryBitmaps) return false;
                var z = 0f;
                if (composition.TryGetPose(index, out var pose))
                {
                    // Shot parallax changes XY scale and position while leaving the quad
                    // axis-aligned and its depth ordering intact.
                    var matrix = pose.FlatToScene;
                    z = matrix.M43;
                    if (pose.ExtrusionVector != Vector3.Zero || !(matrix.M11 > 0 && matrix.M22 > 0)
                        || !stage.RenderingPlanarShot && (matrix.M11 != 1 || matrix.M22 != 1 || matrix.M41 != 0 || matrix.M42 != 0)
                        || matrix != Matrix4x4.CreateScale(matrix.M11, matrix.M22, 1f)
                            * Matrix4x4.CreateTranslation(matrix.M41, matrix.M42, z)) return false;
                }
                objects.Add((index, z, data, sampling, affine));
            }
        }
        if (layers.Count > 1) objects.Sort((left, right) =>
        {
            var result = right.Depth.CompareTo(left.Depth);
            if (result != 0) return result;
            result = scene.ObjectLayer[right.Index].CompareTo(scene.ObjectLayer[left.Index]);
            return result != 0 ? result : SceneRenderOrderBuffer.CompareObjects(scene, left.Index, right.Index);
        });

        // Submit in reference painter order. Affine shots use the original source
        // corners, while axis-aligned quads need only the two opposite corners.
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
                if (affine)
                {
                    DrawReference3DBitmap(stage, index);
                    drawn++;
                    atoms += scene.AtomCount[index];
                    continue;
                }
                var halfWidth = scene.Width[index] * .5f;
                var halfHeight = scene.Height[index] * .5f;
                if (!stage.TryProjectScenePoint(index, new(scene.X[index] - halfWidth, scene.Y[index] - halfHeight), out var from, out _)
                    || !stage.TryProjectScenePoint(index, new(scene.X[index] + halfWidth, scene.Y[index] + halfHeight), out var to, out _)
                    || to.X <= 0 || to.Y <= 0 || from.X >= stage.Width || from.Y >= stage.Height) continue;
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
                }
                var frame = new TransformOverlayFrame(from, new(to.X - from.X, 0), new(0, to.Y - from.Y));
                if (data.UsesAlignedTileEdges) stage.TrySnapBlockBitmapFrame(data, frame, sampling, out frame);
                if (frame.AxisX.X <= 0 || frame.AxisY.Y <= 0) continue;
                target.DrawBitmap(bitmap, Rect(frame.Origin.X, frame.Origin.Y, frame.AxisX.X, frame.AxisY.Y),
                    ((uint)scene.Argb[index] >> 24) / 255f,
                    sampling == BitmapSampling.Point ? BitmapInterpolationMode.NearestNeighbor : BitmapInterpolationMode.Linear,
                    Rect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height));
                drawn++;
                atoms += scene.AtomCount[index];
            }
        }
        finally { target.AntialiasMode = antialias; }
        stats = new RenderStats(objects.Count, drawn, atoms, 0, objects.Count, false);
        return true;
    }
}
