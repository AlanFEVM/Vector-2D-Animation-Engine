using System.Numerics;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private static bool CanDrawTerrainShotBlends(StageControl stage)
    {
        var scene = stage.Scene;
        if (stage.BlockChunkGrid is null || !stage.UsesPlanarShotCapture(stage.ShotFramingGizmoSettings)
            || !stage.RendersReferenceProjection || !stage.CanRetainReferenceNavigation
            || stage.UnderlayScene is not null || stage.OnionSkinScene is not null || stage.DragPreviewScene is not null
            || stage.CompositionMasksFor(scene) is not null || scene.HasSymbolFilters || scene.HasLayerOutline) return false;

        for (var layer = 0; layer < scene.LayerCount; layer++)
        {
            if (scene.LayerOpacity[layer] != 1f || scene.GetLayerKind(layer) == DrawingLayerKind.Mask
                || scene.TryGetMaskLayerIndex(layer, out _)
                || scene.LayerBlendModes[layer] is not (LayerBlendMode.Normal or LayerBlendMode.Multiply)) return false;
        }
        return true;
    }

    private RenderStats DrawTerrainShotBlends(StageControl stage, IReadOnlyDictionary<string, Matrix4x4>? transforms,
        Matrix3x2? outputTransform)
    {
        var context = (ID2D1DeviceContext)_target!;
        using var mainTarget = context.Target;
        var previousTransform = context.Transform;
        var scene = stage.Scene;
        var children = LayerBlendCompositor.BuildLayerTree(scene);
        var tiles = PrepareBlockTiles(stage, shotPreview: true, layered: transforms is not null, isolateShotOverlays: true);
        var origin = PointF.Empty;
        var scale = 0f;
        var reachedOverlay = false;
        if (tiles is not null && (!TryGetBlockTileView(stage, tiles, out origin, out scale)
            || transforms is not null && transforms.Values.Any(transform => scale * transform.M11 * tiles.CellSize < 1f)
            || !CanDrawTerrainBelowBlends(scene.LayerCount, isolated: false))) tiles = null;

        var stats = default(RenderStats);
        ID2D1CommandList? image = null;
        var endOriginal = context.EndDraw();
        try
        {
            endOriginal.CheckError();
            using var parallax = stage.BeginShotParallax(transforms, tiles?.OverlayLayerEnd);
            image = DrawGroup(scene.LayerCount, drawTiles: tiles is not null);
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

        bool CanDrawTerrainBelowBlends(int folder, bool isolated)
        {
            foreach (var layer in children[folder].Reverse())
            {
                if (!scene.LayerVisible[layer]) continue;
                var blends = isolated || scene.LayerBlendModes[layer] == LayerBlendMode.Multiply;
                if (scene.GetLayerKind(layer) == DrawingLayerKind.Folder)
                {
                    if (!CanDrawTerrainBelowBlends(layer, blends)) return false;
                }
                else if (scene.ShouldRenderLayerContent(layer))
                {
                    if (layer < tiles!.OverlayLayerEnd) reachedOverlay = true;
                    else if (reachedOverlay || blends) return false;
                }
            }
            return true;
        }

        ID2D1CommandList? DrawGroup(int folder, bool drawTiles = false)
        {
            ID2D1CommandList? result = null;
            var layers = new List<int>();
            try
            {
                if (drawTiles) result = Record(() => stats = DrawShotBlockTiles(stage, tiles!, origin, scale,
                    transforms, outputTransform));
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
                    var multiply = scene.LayerBlendModes[layer] == LayerBlendMode.Multiply;
                    if (scene.GetLayerKind(layer) == DrawingLayerKind.Folder)
                    {
                        if (!multiply) { DrawChildren(layer); continue; }
                        Flush();
                        using var group = DrawGroup(layer);
                        if (group is not null) Composite(group, multiply: true);
                    }
                    else if ((tiles is null || layer < tiles.OverlayLayerEnd) && scene.ShouldRenderLayerContent(layer))
                    {
                        if (!multiply) { layers.Add(layer); continue; }
                        Flush();
                        using var leaf = Record(() => stats = RenderStats.Combine(stats, DrawReference3DCurrentScene(stage, [layer])));
                        Composite(leaf, multiply: true);
                    }
                }
            }

            void Flush()
            {
                if (layers.Count == 0) return;
                using var foreground = Record(() => stats = RenderStats.Combine(stats, DrawReference3DCurrentScene(stage, layers)));
                Composite(foreground, multiply: false);
                layers.Clear();
            }

            void Composite(ID2D1CommandList foreground, bool multiply)
            {
                var backdrop = result;
                result = Record(() =>
                {
                    if (backdrop is null || !multiply)
                    {
                        if (backdrop is not null) context.DrawImage(backdrop);
                        context.DrawImage(foreground);
                        return;
                    }
                    using var blend = new Vortice.Direct2D1.Effects.Blend(context) { Mode = BlendMode.Multiply };
                    blend.SetInput(0, backdrop, true);
                    blend.SetInput(1, foreground, true);
                    using var output = blend.Output;
                    context.DrawImage(output);
                });
                backdrop?.Dispose();
            }
        }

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
}
