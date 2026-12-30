using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    // Screen-space paths live only through EndDraw. Fill and stroke share one
    // upload, while StageControl retains the fitted world curves until release.
    private readonly Dictionary<int, ID2D1PathGeometry> _distortPreviewPaths = [];
    internal long DistortPreviewDraws { get; private set; }

    private bool PrepareDrawingDistortPreview(StageControl stage)
    {
        var scene = stage.Scene;
        if (stage.DrawingDistortPreview is not { Count: > 0 } overrides
            || stage.UsesReferenceProjection || stage.RendersReferenceProjection
            || stage.ShotWorkspacePreviewActive || stage.RenderingCanvasOutput || stage.PlaybackActive
            || stage.BlockChunkGrid is not null || stage.SymbolEditingReference is not null
            || stage.OnionSkinScene is not null || stage.UnderlayScene is not null || stage.DragPreviewScene is not null
            || stage.SceneCompositionResult is not null || stage.SceneCompositionMaskClips.Count != 0
            || stage.SelectionDragPreviewActive || stage.SelectionMoveFeedbackActive
            || scene.HasObjectDistortions || scene.HasDisplayLayerEffects || scene.RequiresIsolatedLayerCompositing)
            return false;

        foreach (var (index, warps) in overrides)
        {
            if ((uint)index >= scene.ObjectCount || scene.HasGradient(index) || scene.IsPathOpen(index)
                || scene.GetHiddenBoundaryStrokeParts(index) is not null
                || scene.GetEffectiveLayerOutlineColor(scene.ObjectLayer[index]) != System.Drawing.Color.Empty
                || !stage.TryGetDistortedVectorGeometryForRendering(scene, index, warps, out var geometry))
                return false;

            var path = _factory!.CreatePathGeometry();
            _distortPreviewPaths.Add(index, path);
            using var sink = path.Open();
            sink.SetFillMode(FillMode.Alternate);
            if (geometry.HasClosedContours) AppendBezierFigures(sink, stage, geometry.ClosedContours);
            else
            {
                sink.BeginFigure(WorldToVector(stage, geometry.OpenStrokeSegments[0].Start), FigureBegin.Hollow);
                foreach (var curve in geometry.OpenStrokeSegments)
                {
                    var c1 = WorldToVector(stage, curve.Control1);
                    var c2 = WorldToVector(stage, curve.Control2);
                    var end = WorldToVector(stage, curve.End);
                    sink.AddBezier(new BezierSegment(in c1, in c2, in end));
                }
                sink.EndFigure(FigureEnd.Open);
            }
            sink.Close();
        }
        return true;
    }

    private void DrawDistortPreviewPath(StageControl stage, int index, SceneRenderPass pass, ID2D1PathGeometry path)
    {
        var scene = stage.Scene;
        DistortPreviewDraws++;
        if (pass == SceneRenderPass.Fill)
        {
            FillAntialiasedGeometry(path, BrushFor(scene.Argb[index]));
            return;
        }
        var start = scene.GetLineEndpointStyle(index, true);
        var end = scene.GetLineEndpointStyle(index, false);
        var style = scene.GetSvgStrokeStyle(index) is not null ? SvgStrokeStyle(scene, index)
            : scene.ShapeKind[index] == ShapeKind.Line
                ? LineStrokeStyle(LineCapForEndpoint(start), LineCapForEndpoint(end),
                    start == LineEndpointStyle.Sharp || end == LineEndpointStyle.Sharp)
                : RoundStrokeStyle();
        var width = Math.Max(scene.GetSvgStrokeStyle(index) is null ? .1f : .01f,
            stage.WorldLengthToScreen(scene.Stroke[index]));
        _target!.DrawGeometry(path, BrushFor(scene.StrokeArgb[index]), width, style);
    }
}
