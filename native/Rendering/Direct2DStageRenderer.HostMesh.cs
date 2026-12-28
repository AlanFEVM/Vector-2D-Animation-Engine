using Vector2D.RenderCore;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private readonly record struct HostKey(VectorScene Scene, int Frame, long Geometry, long Content,
        long Summary, long Layers, long Presentation, float PrecisionZoom);
    private HostKey? _hostKey;
    private GpuTriangleStream? _hostStream;
    private readonly Dictionary<int, List<MeshRun>> _hostRuns = [];
    internal long HostMeshDraws { get; private set; }

    private void ClearHostMesh()
    {
        _hostKey = null;
        _hostStream?.Dispose();
        _hostStream = null;
        _hostRuns.Clear();
    }

    private void PrepareHostMesh(StageControl stage, float zoom)
    {
        var scene = stage.Scene;
        var key = new HostKey(scene, stage.Frame, scene.GeometryRevision, scene.ActiveContentRevision,
            scene.SummaryRevision, scene.LayerPresentationRevision, stage.PlanarContentRevision, zoom);
        if (_hostKey == key) return;
        if (stage.VectorTransformPreviewActive && _hostKey is { } previous
            && previous with { Presentation = key.Presentation } == key
            && !stage.RequiresObjectRendererForDragPreview(scene))
        {
            _hostKey = key;
            return;
        }
        ClearHostMesh();
        ClearMeshPanPartition(host: true);
        _hostKey = key;
        if (scene.ObjectCount is 0 or > 65000 || scene.LayerCount > 256
            || stage.SceneHasDistortionsForRendering(scene)) return;
        try
        {
            using var builder = new TriangleBuilder(_triangleCache);
            var order = new SceneRenderOrderBuffer();
            order.Collect(scene, new RectangleF(-1e12f, -1e12f, 2e12f, 2e12f), stage.Frame);
            var tree = LayerBlendCompositor.BuildLayerTree(scene);
            for (int i = 0; i < scene.LayerCount; ++i)
            {
                if (scene.GetLayerKind(i) != DrawingLayerKind.Drawing || scene.GetLayerParentIndex(i) >= 0
                    || !scene.GetEffectiveLayerOutlineColor(i).IsEmpty || scene.TryGetMaskLayerIndex(i, out _)
                    || !scene.ShouldRenderLayerContent(i)) continue;
                var objects = order.GetLayerObjects(i);
                if (objects.Count == 0 || objects.Any(o =>
                    scene.ShapeKind[o] is not (ShapeKind.Path or ShapeKind.Freeform)
                    || scene.GetHiddenBoundaryStrokeParts(o) is { Count: > 0 }
                    || stage.IsObjectHiddenForRendering(scene, o))) continue;
                var runs = CompileMeshRange(stage, scene, order, tree, null, (i, 1), builder,
                    .15f / (VectorUnits.PixelsPerUnit * zoom), host: true);
                if (runs.Count > 0) _hostRuns.Add(i, runs);
            }
            if (_hostRuns.Count == 0) return;
            _hostStream = new(_gpuDevice!.Device, _gpuDevice.ImmediateContext, _gpuDevice.Context,
                CompileMeshShader);
            builder.Upload(_hostStream);
        }
        catch (Exception ex)
        {
            ClearHostMesh();
            _hostKey = key;
            AppLog.Warn("Host mesh preparation declined: " + ex.Message);
        }
    }

    private bool TryDrawHostMesh(StageControl stage, VectorScene scene, int layer,
        IReadOnlyList<int> objects, int start)
    {
        using var navigationTrace = NavigationTrace.Measure();
        if (start != 0 || objects.Count == 0 || _hostStream is null || _hostKey?.Scene != scene
            || !_hostRuns.TryGetValue(layer, out var runs) || stage.RequiresObjectRendererForDragPreview(scene)
            || _target!.Transform != System.Numerics.Matrix3x2.Identity) return false;
        var camera = WorldToScreenTransform(stage);
        if (!TryDrawMeshPanSurface(stage, camera, runs, 0, runs.Count, _hostStream, ~layer))
            DrawMeshRuns(stage, camera, runs, 0, runs.Count, stage.ClientRectangle, _hostStream);
        HostMeshDraws++;
        return true;
    }
}
