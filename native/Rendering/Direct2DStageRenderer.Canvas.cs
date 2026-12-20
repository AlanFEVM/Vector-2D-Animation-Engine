using Vortice.Direct2D1;
using System.Numerics;
using D2DRect = Vortice.Mathematics.Rect;
using GdiColor = System.Drawing.Color;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private void DrawCanvasBackground(StageControl stage)
    {
        if (_target is null || stage.CanvasPresentation is not { } canvas) return;
        var bounds = stage.CanvasUnrotatedScreenBounds();
        var rotated = stage.PlanarCanvasRotation != 0;
        var visible = rotated ? bounds : System.Drawing.RectangleF.Intersect(bounds, stage.ClientRectangle);
        if (visible.Width <= 0 || visible.Height <= 0) return;
        if (stage.CanvasEnvironment is not null)
        {
            DrawEnvironment(stage, bounds);
            return;
        }
        var old = _target.Transform;
        using var mask = _factory!.CreateRectangleGeometry(CanvasRect(bounds));
        using var layer = _target.CreateLayer();
        _target.PushLayer(new LayerParameters
        {
            ContentBounds = CanvasRect(stage.ClientRectangle), GeometricMask = mask,
            MaskAntialiasMode = AntialiasMode.PerPrimitive, MaskTransform = stage.CanvasScreenRotationTransform,
            Opacity = 1f, LayerOptions = LayerOptions.None
        }, layer);
        _target.Transform = stage.CanvasScreenRotationTransform;
        try
        {
            if (!stage.RenderingCanvasOutput && (canvas.Settings.BackgroundKind == SceneBackgroundKind.None
                || GdiColor.FromArgb(canvas.Settings.ColorArgb).A < 255))
            {
                using var checker = _target.CreateBitmapBrush(BitmapObjectBitmap(SceneCanvasCheckerboard.Raster));
                checker.ExtendModeX = ExtendMode.Wrap;
                checker.ExtendModeY = ExtendMode.Wrap;
                checker.InterpolationMode = BitmapInterpolationMode.NearestNeighbor;
                _target.FillRectangle(CanvasRect(visible), checker);
            }
            if (canvas.Settings.BackgroundKind != SceneBackgroundKind.None)
                _target.FillRectangle(CanvasRect(bounds), BrushFor(canvas.Settings.ColorArgb));
            if (canvas.Settings.BackgroundKind == SceneBackgroundKind.Image && canvas.Image is { } image)
            {
                var destination = SceneCanvasLayout.ResolveImageBounds(canvas.Settings, bounds, canvas.ImagePixelSize);
                var level = canvas.PointSampling ? 0 : MinificationLevel(image, destination.Width, destination.Height);
                var raster = level > 0 ? BitmapImageRasterizer.TryGetMinifiedRaster(image, level) ?? image : image;
                var bitmap = BitmapObjectBitmap(raster);
                _target.DrawBitmap(bitmap, CanvasRect(destination), canvas.Settings.ImageOpacity,
                    canvas.PointSampling ? BitmapInterpolationMode.NearestNeighbor : BitmapInterpolationMode.Linear,
                    new D2DRect(0, 0, raster.PixelWidth, raster.PixelHeight));
            }
        }
        finally
        {
            _target.Transform = old;
            _target.PopLayer();
        }
    }

    private void DrawCanvasFrame(StageControl stage)
    {
        if (_target is null || stage.CanvasPresentation is not { } canvas) return;
        DrawSurface(stage);
        var bounds = stage.CanvasScreenBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        if (stage.PlanarCanvasRotation != 0)
        {
            using var path = _factory!.CreatePathGeometry();
            using (var sink = path.Open())
            {
                sink.SetFillMode(FillMode.Alternate);
                var corners = stage.CanvasScreenCorners();
                sink.BeginFigure(new Vector2(corners[0].X, corners[0].Y), FigureBegin.Filled);
                foreach (var point in corners.Skip(1)) sink.AddLine(new Vector2(point.X, point.Y));
                sink.EndFigure(FigureEnd.Closed);
                sink.Close();
            }
            if (canvas.Settings.DimOutside)
            {
                using var outside = _factory.CreatePathGeometry();
                using (var sink = outside.Open())
                {
                    sink.SetFillMode(FillMode.Alternate);
                    sink.BeginFigure(Vector2.Zero, FigureBegin.Filled);
                    sink.AddLine(new Vector2(stage.Width, 0));
                    sink.AddLine(new Vector2(stage.Width, stage.Height));
                    sink.AddLine(new Vector2(0, stage.Height));
                    sink.EndFigure(FigureEnd.Closed);
                    var corners = stage.CanvasScreenCorners();
                    sink.BeginFigure(new Vector2(corners[0].X, corners[0].Y), FigureBegin.Filled);
                    foreach (var point in corners.Skip(1)) sink.AddLine(new Vector2(point.X, point.Y));
                    sink.EndFigure(FigureEnd.Closed);
                    sink.Close();
                }
                _target.FillGeometry(outside, BrushFor(GdiColor.FromArgb(105, 0, 0, 0).ToArgb()));
            }
            _target.DrawGeometry(path, BrushFor(GdiColor.FromArgb(165, Theme.Muted).ToArgb()), Math.Max(1f, stage.DeviceDpi / 96f));
            return;
        }
        if (canvas.Settings.DimOutside)
        {
            var shade = BrushFor(GdiColor.FromArgb(105, 0, 0, 0).ToArgb());
            var visible = System.Drawing.RectangleF.Intersect(bounds, stage.ClientRectangle);
            if (visible.Width <= 0 || visible.Height <= 0)
            {
                _target.FillRectangle(new D2DRect(0, 0, stage.Width, stage.Height), shade);
            }
            else
            {
                FillOutside(0, 0, stage.Width, visible.Top);
                FillOutside(0, visible.Bottom, stage.Width, stage.Height - visible.Bottom);
                FillOutside(0, visible.Top, visible.Left, visible.Height);
                FillOutside(visible.Right, visible.Top, stage.Width - visible.Right, visible.Height);
            }

            void FillOutside(float left, float top, float width, float height)
            {
                if (width > 0 && height > 0) _target.FillRectangle(new D2DRect(left, top, width, height), shade);
            }
        }
        _target.DrawRectangle(CanvasRect(bounds), BrushFor(GdiColor.FromArgb(165, Theme.Muted).ToArgb()),
            Math.Max(1f, stage.DeviceDpi / 96f));
    }

    private void DrawBlockLayerHighlight(StageControl stage)
    {
        if (_target is null) return;
        FillRuns(stage.GetBlockLayerHighlightRuns(), stage.BlockLayerHighlightColor.ToArgb());
        FillRuns(stage.GetBlockLayerOccludedRuns(), stage.BlockLayerOccludedColor.ToArgb());
        Span<PointF> selection = stackalloc PointF[4];
        if (stage.TryProjectBlockSelection(selection))
        {
            var width = Math.Max(1f, stage.DeviceDpi / 96f);
            for (var i = 0; i < 4; i++)
            {
                var start = new Vector2(selection[i].X, selection[i].Y);
                var end = selection[(i + 1) % 4];
                _target.DrawLine(start, new Vector2(end.X, end.Y), BrushFor(GdiColor.Black.ToArgb()), width * 3);
                _target.DrawLine(start, new Vector2(end.X, end.Y), BrushFor(GdiColor.White.ToArgb()), width);
            }
        }

        void FillRuns(IReadOnlyList<RectangleF> runs, int argb)
        {
            if (runs.Count == 0 || argb >>> 24 == 0) return;
            Span<PointF> corners = stackalloc PointF[4];
            using var path = _factory!.CreatePathGeometry();
            var figures = 0;
            using (var sink = path.Open())
            {
                sink.SetFillMode(FillMode.Winding);
                foreach (var run in runs)
                {
                    if (!stage.TryProjectBlockBounds(run, corners)) continue;
                    sink.BeginFigure(new(corners[0].X, corners[0].Y), FigureBegin.Filled);
                    for (var i = 1; i < corners.Length; i++) sink.AddLine(new(corners[i].X, corners[i].Y));
                    sink.EndFigure(FigureEnd.Closed);
                    figures++;
                }
                sink.Close();
            }
            if (figures == 0) return;
            _target.FillGeometry(path, BrushFor(argb));
        }
    }

    /// <summary>
    /// Square with a cross over every cell the drag has crossed. The stroke writes nothing until
    /// release, so this trail is what tells the user which cells the release will change.
    /// </summary>
    private void DrawBlockBrushPreview(StageControl stage)
    {
        Span<PointF> corners = stackalloc PointF[4];
        if (_blockBrushPreviewFailed) return;
        if (_target is null || !stage.TryGetBlockBrushPreview(out var cells, out var erase)) return;
        var started = Environment.TickCount64;
        try
        {
            var brush = BrushFor(GdiColor.FromArgb(205, erase ? Theme.Text : Theme.Accent).ToArgb());
            var width = Math.Max(1f, stage.DeviceDpi / 96f);
            // One geometry for squares and crosses, and its sink is closed before drawing: Direct2D
            // rejects a geometry whose sink was never closed, and that rejection aborts the whole stage
            // frame, which freezes the stage while the rest of the window keeps working.
            using var trail = _factory!.CreatePathGeometry();
            var figures = 0;
            using (var sink = trail.Open())
            {
                sink.SetFillMode(FillMode.Winding);
                foreach (var cell in cells)
                {
                    if (!stage.TryProjectBlockBounds(cell, corners)) continue;
                    sink.BeginFigure(new(corners[0].X, corners[0].Y), FigureBegin.Hollow);
                    for (var index = 1; index < corners.Length; index++)
                        sink.AddLine(new(corners[index].X, corners[index].Y));
                    sink.EndFigure(FigureEnd.Closed);
                    sink.BeginFigure(new(corners[0].X, corners[0].Y), FigureBegin.Hollow);
                    sink.AddLine(new(corners[2].X, corners[2].Y));
                    sink.EndFigure(FigureEnd.Open);
                    sink.BeginFigure(new(corners[1].X, corners[1].Y), FigureBegin.Hollow);
                    sink.AddLine(new(corners[3].X, corners[3].Y));
                    sink.EndFigure(FigureEnd.Open);
                    figures++;
                }
                sink.Close();
            }
            if (figures == 0) return;
            _target.DrawGeometry(trail, brush, width);
        }
        catch (Exception error)
        {
            // The trail is a convenience overlay, so it stands down instead of taking the stage frame
            // down with it.
            _blockBrushPreviewFailed = true;
            StageControl.BrushTrace(
                $"d2d preview failed: {error.GetType().Name}: {error.Message}");
            return;
        }
        var elapsed = Environment.TickCount64 - started;
        if (elapsed > 20) StageControl.BrushTrace($"d2d preview cells ms={elapsed}");
    }

    /// <summary>
    /// Square with a cross over the cell the block brush would hit. The cross marks the exact cell a
    /// press would paint or erase, so the tool shows its target before the stroke starts.
    /// </summary>
    private void DrawBlockBrushCursor(StageControl stage)
    {
        Span<PointF> corners = stackalloc PointF[4];
        if (_target is null || !stage.TryGetBlockBrushCursor(out var bounds, out var erase)
            || !stage.TryProjectBlockBounds(bounds, corners)) return;
        var tint = GdiColor.FromArgb(235, erase ? Theme.Text : Theme.Accent).ToArgb();
        var brush = BrushFor(tint);
        var width = Math.Max(1f, stage.DeviceDpi / 96f);
        for (var i = 0; i < corners.Length; i++)
        {
            var next = corners[(i + 1) % corners.Length];
            _target.DrawLine(new Vector2(corners[i].X, corners[i].Y), new Vector2(next.X, next.Y), brush, width);
        }
        _target.DrawLine(new Vector2(corners[0].X, corners[0].Y), new Vector2(corners[2].X, corners[2].Y), brush, width);
        _target.DrawLine(new Vector2(corners[1].X, corners[1].Y), new Vector2(corners[3].X, corners[3].Y), brush, width);
    }

    private void DrawBlockChunkEditingMask(StageControl stage)
    {
        Span<PointF> corners = stackalloc PointF[4];
        if (_target is null || !stage.TryGetBlockChunkEditingMask(corners)) return;
        using var path = _factory!.CreatePathGeometry();
        using (var sink = path.Open())
        {
            sink.SetFillMode(FillMode.Alternate);
            sink.BeginFigure(Vector2.Zero, FigureBegin.Filled);
            sink.AddLine(new Vector2(stage.Width, 0));
            sink.AddLine(new Vector2(stage.Width, stage.Height));
            sink.AddLine(new Vector2(0, stage.Height));
            sink.EndFigure(FigureEnd.Closed);
            sink.BeginFigure(new Vector2(corners[0].X, corners[0].Y), FigureBegin.Filled);
            for (var i = 1; i < corners.Length; i++) sink.AddLine(new Vector2(corners[i].X, corners[i].Y));
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }
        _target.FillGeometry(path, BrushFor(stage.BlockChunkEditingVeil.ToArgb()));
    }

    private static D2DRect CanvasRect(System.Drawing.RectangleF bounds) =>
        new(bounds.X, bounds.Y, bounds.Width, bounds.Height);
}
