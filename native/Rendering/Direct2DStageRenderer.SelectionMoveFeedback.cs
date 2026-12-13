using System.Numerics;
using Vortice.Direct2D1;
using DrawingPoint = System.Drawing.PointF;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private readonly int[] _singleBitmapOrigin = [0];

    private bool TryDrawBlockMoveLayer(StageControl stage, VectorScene scene, int layer, IReadOnlyList<int> objects, int start)
    {
        if (start != 0 || objects.Count == 0 || _target is not ID2D1DeviceContext
            || Environment.GetEnvironmentVariable("VECTOR_DISABLE_BITMAP_LAYER") == "1"
            || !stage.TryGetBlockMoveLayerCoverage(layer, out var contours)) return false;
        // Group-opacity is equivalent to per-object opacity only when the
        // destination pixels cannot overlap. Prove a regular point-sampled grid.
        var cell = scene.Width[objects[0]];
        if (cell <= 0 || stage.WorldLengthToScreen(cell) < 1) return false;
        var originX = scene.X[objects[0]];
        var originY = scene.Y[objects[0]];
        var cells = new HashSet<(double X, double Y)>();
        foreach (var index in objects)
        {
            if (scene.ShapeKind[index] != ShapeKind.Bitmap || scene.Angle[index] != 0
                || scene.Width[index] != cell || scene.Height[index] != cell
                || scene.TryGetObjectDistortionsView(index, out _)
                || !scene.TryGetBitmapObjectData(index, out var data) || data.BlockGridKey is null
                || data.VisibleContours is not null || data.IsBrokenApart
                || stage.BitmapImageSampling(data.ImageAssetId) != BitmapSampling.Point) return false;
            var x = ((double)scene.X[index] - originX) / cell;
            var y = ((double)scene.Y[index] - originY) / cell;
            if (!double.IsFinite(x) || !double.IsFinite(y) || x != Math.Round(x) || y != Math.Round(y)
                || !cells.Add((x, y))) return false;
        }
        if (contours.Length == 0) return TryDrawAffineBitmapLayer(stage, scene, objects, start, batchMoveFeedback: true);
        using var inside = SelectionMoveMask(stage, contours, outside: false);
        using var outside = SelectionMoveMask(stage, contours, outside: true);
        DrawSelectionMoveOpacity(1f, outside,
            () => TryDrawAffineBitmapLayer(stage, scene, objects, start, batchMoveFeedback: true));
        DrawSelectionMoveOpacity(StageControl.SelectionMoveOccluderOpacity, inside,
            () => TryDrawAffineBitmapLayer(stage, scene, objects, start, batchMoveFeedback: true));
        return true;
    }

    private void DrawSelectionMoveObject(StageControl stage, int objectIndex, SceneRenderPass pass)
    {
        var contours = stage.GetSelectionMoveOcclusionContours(objectIndex, pass);
        if (contours.Length == 0)
        {
            DrawObjectUnclipped(stage, objectIndex, pass);
            return;
        }
        // Restrict intermediate surfaces to the actual bitmap footprint,
        // including pixel snapping, minimum extent and antialiased edges.
        RectangleF? bitmapBounds = null;
        if (stage.Scene.ShapeKind[objectIndex] == ShapeKind.Bitmap
            && !stage.UsesReferenceProjection
            && !stage.TryGetObjectDistortionsForRendering(stage.Scene, objectIndex, out _))
        {
            var screen = stage.WorldToScreenBounds(stage.Scene.GetObjectWorldBounds(objectIndex));
            screen.Inflate(2, 2);
            bitmapBounds = screen;
        }
        if (bitmapBounds is { } footprint && contours.Length == 1 && contours[0].Length == 4
            && stage.PlanarCanvasRotation == 0)
        {
            var rectangle = contours[0];
            var left = rectangle.Min(point => point.X);
            var right = rectangle.Max(point => point.X);
            var top = rectangle.Min(point => point.Y);
            var bottom = rectangle.Max(point => point.Y);
            // A rectangular union that completely covers the bitmap needs no
            // geometric mask. Leave partial or antialiased edges on the exact path.
            if (rectangle.All(point => (point.X == left || point.X == right)
                && (point.Y == top || point.Y == bottom))
                && stage.WorldToScreenBounds(RectangleF.FromLTRB(left, top, right, bottom)).Contains(footprint))
            {
                DrawSelectionMoveOpacity(StageControl.SelectionMoveOccluderOpacity, null,
                    () => DrawObjectUnclipped(stage, objectIndex, pass), footprint);
                return;
            }
        }
        using var inside = SelectionMoveMask(stage, contours, outside: false);
        using var outside = SelectionMoveMask(stage, contours, outside: true);
        DrawSelectionMoveOpacity(1f, outside, () => DrawObjectUnclipped(stage, objectIndex, pass), bitmapBounds);
        DrawSelectionMoveOpacity(StageControl.SelectionMoveOccluderOpacity, inside,
            () => DrawObjectUnclipped(stage, objectIndex, pass), bitmapBounds);
    }

    private ID2D1PathGeometry SelectionMoveMask(StageControl stage, DrawingPoint[][] contours, bool outside)
    {
        var path = _factory!.CreatePathGeometry();
        using var sink = path.Open();
        sink.SetFillMode(FillMode.Alternate);
        if (outside)
        {
            sink.BeginFigure(Vector2.Zero, FigureBegin.Filled);
            sink.AddLine(new Vector2(_targetSize.Width, 0));
            sink.AddLine(new Vector2(_targetSize.Width, _targetSize.Height));
            sink.AddLine(new Vector2(0, _targetSize.Height));
            sink.EndFigure(FigureEnd.Closed);
        }
        foreach (var contour in contours)
        {
            if (contour.Length < 3) continue;
            sink.BeginFigure(WorldToVector(stage, contour[0]), FigureBegin.Filled);
            foreach (var point in contour.Skip(1)) sink.AddLine(WorldToVector(stage, point));
            sink.EndFigure(FigureEnd.Closed);
        }
        sink.Close();
        return path;
    }

    private void DrawSelectionMoveOrigins(StageControl stage)
    {
        if (!stage.SelectionMoveFeedbackActive) { ClearBitmapOrigins(); return; }
        var source = stage.Scene;
        // 移动中的实体必须完全遮挡原位置残影：用实体当前覆盖范围的“外部”作为几何遮罩。
        var moving = stage.SelectionMoveCurrentCoverage();
        using var occluder = moving.Length > 0 ? SelectionMoveMask(stage, moving, outside: true) : null;
        DrawSelectionMoveOpacity(StageControl.SelectionMoveOriginOpacity, occluder, () =>
        {
            try
            {
                var origins = stage.SelectionMoveOrigins.Values;
                if (stage.SelectionMoveOrigins.Count > 1)
                {
                    var first = origins.First();
                    if (!first.Scene.HasDisplayLayerEffects
                        && origins.All(origin => origin.SharedBitmapScene && ReferenceEquals(origin.Scene, first.Scene))
                        && stage.SelectionMoveOrigins.Keys.All(index => stage.SelectionMoveOriginClips(index).Length == 0)
                        && DrawSharedBitmapOrigins(first.Scene, origins.Select(origin => origin.ObjectIndex).ToArray())) return;
                }
                foreach (var entry in stage.SelectionMoveOrigins)
                {
                    DrawOriginClipped(stage.SelectionMoveOriginClips(entry.Key), 0, () =>
                    {
                        var origin = entry.Value.Scene;
                        _singleBitmapOrigin[0] = entry.Value.ObjectIndex;
                        // A simple bitmap origin needs no scene collection or
                        // binding. Keep the enclosing origin-opacity and clip
                        // layers; complex layers retain the complete scene path.
                        if (!origin.HasDisplayLayerEffects
                            && origin.ShouldRenderLayerContent(0)
                            && origin.IsObjectActive(entry.Value.ObjectIndex, stage.Frame)
                            && origin.LayerOpacity[0] == 1f
                            && !origin.GetLayerSymbolFilters(0).HasEnabled
                            && TryDrawAffineBitmapLayer(stage, origin, _singleBitmapOrigin, 0)) return;
                        stage.Scene = origin;
                        try
                        {
                            if (entry.Value.SharedBitmapScene)
                                DrawObjectUnclipped(stage, entry.Value.ObjectIndex, SceneRenderPass.Fill);
                            else DrawScene(stage, int.MaxValue, forceObjectRenderer: true);
                        }
                        finally { stage.Scene = source; }
                    });
                }
            }
            finally { stage.Scene = source; }
        });

        bool DrawSharedBitmapOrigins(VectorScene scene, int[] objects)
            => TryDrawCachedBitmapOrigins(stage, scene, objects)
                || TryDrawAffineBitmapLayer(stage, scene, objects, 0);

        void DrawOriginClipped(DrawingPoint[][][] clips, int clipIndex, Action draw)
        {
            if (clipIndex == clips.Length)
            {
                draw();
                return;
            }
            using var mask = SelectionMoveMask(stage, clips[clipIndex], outside: false);
            DrawSelectionMoveOpacity(1f, mask, () => DrawOriginClipped(clips, clipIndex + 1, draw));
        }
    }

    private void DrawSelectionMoveOpacity(float opacity, ID2D1Geometry? mask, Action draw, RectangleF? bounds = null)
    {
        var viewport = new RectangleF(0, 0, _targetSize.Width, _targetSize.Height);
        var content = bounds is { } rectangle ? RectangleF.Intersect(viewport, rectangle) : viewport;
        if (content.Width <= 0 || content.Height <= 0) return;
        var parameters = new LayerParameters
        {
            ContentBounds = Rect(content.X, content.Y, content.Width, content.Height),
            GeometricMask = mask,
            MaskAntialiasMode = AntialiasMode.PerPrimitive,
            MaskTransform = Matrix3x2.Identity,
            Opacity = opacity,
            LayerOptions = LayerOptions.None
        };
        _target!.PushLayer(parameters, null);
        try { draw(); }
        finally { _target.PopLayer(); }
    }
}
