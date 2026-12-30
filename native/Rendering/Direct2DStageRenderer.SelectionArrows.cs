using System.Numerics;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private ID2D1PathGeometry? _objectArrowMaskGeometry;
    private PointF[][]? _objectArrowMaskContours;

    private void ClearObjectArrowMaskGeometry()
    {
        _objectArrowMaskGeometry?.Dispose();
        _objectArrowMaskGeometry = null;
        _objectArrowMaskContours = null;
    }

    private void DrawObjectArrowStipple(StageControl stage)
    {
        stage.PrepareSelectedOutlineOccluders();
        var mask = stage.GetObjectArrowStippleMask();
        if (mask.Contours.Length == 0) return;
        using var stipple = _target!.CreateBitmapBrush(BitmapObjectBitmap(StageControl.ObjectSelectionPattern));
        stipple.ExtendModeX = ExtendMode.Wrap;
        stipple.ExtendModeY = ExtendMode.Wrap;
        stipple.InterpolationMode = BitmapInterpolationMode.NearestNeighbor;
        var transform = _target.Transform;
        var offset = _recordingSelectionCommands ? PointF.Empty : stage.SelectionDragPreviewOffset;
        try
        {
            _target.Transform = transform * Matrix3x2.CreateTranslation(
                stage.WorldLengthToScreen(1) * offset.X, stage.WorldLengthToScreen(1) * offset.Y);
            stipple.Transform = Matrix3x2.CreateTranslation(WorldToVector(stage, mask.PatternOrigin));
            if (_objectArrowMaskGeometry is null || !ReferenceEquals(_objectArrowMaskContours, mask.Contours))
            {
                ClearObjectArrowMaskGeometry();
                var path = _factory!.CreatePathGeometry();
                try
                {
                    using var sink = path.Open();
                    sink.SetFillMode(FillMode.Alternate);
                    foreach (var contour in mask.Contours)
                    {
                        if (contour.Length < 3) continue;
                        sink.BeginFigure(ToVector(contour[0]), FigureBegin.Filled);
                        foreach (var point in contour.Skip(1)) sink.AddLine(ToVector(point));
                        sink.EndFigure(FigureEnd.Closed);
                    }
                    sink.Close();
                    _objectArrowMaskGeometry = path;
                    _objectArrowMaskContours = mask.Contours;
                }
                catch { path.Dispose(); throw; }
            }
            var worldTransform = WorldToScreenTransform(stage);
            if (Matrix3x2.Invert(worldTransform, out var inverseWorldTransform))
            {
                stipple.Transform *= inverseWorldTransform;
                _target.Transform = worldTransform * _target.Transform;
                _target.FillGeometry(_objectArrowMaskGeometry, stipple);
            }
        }
        finally { _target.Transform = transform; }
    }

    private void DrawObjectArrowSelection(StageControl stage)
    {
        if (stage.SelectionFeedbackSuppressed) return;
        if (stage.SelectedObjects.Count == 0)
        {
            if (stage.DrawingObjectSelectionVisible) DrawObjectArrowAdornments(stage);
            return;
        }
        if (stage.UsesOnlyBlockChunkBoxes)
        {
            var chunkOutline = BrushFor(Theme.Accent.ToArgb());
            var chunkWidth = stage.SelectionArrows.OutlineWidth * stage.DeviceDpi / 96f;
            foreach (var bounds in stage.BlockChunkSelectionBoxes())
            {
                var (topLeft, topRight, bottomRight, bottomLeft) = stage.BlockChunkScreenCorners(bounds);
                _target!.DrawLine(ToVector(topLeft), ToVector(topRight), chunkOutline, chunkWidth);
                _target.DrawLine(ToVector(topRight), ToVector(bottomRight), chunkOutline, chunkWidth);
                _target.DrawLine(ToVector(bottomRight), ToVector(bottomLeft), chunkOutline, chunkWidth);
                _target.DrawLine(ToVector(bottomLeft), ToVector(topLeft), chunkOutline, chunkWidth);
            }
            if (!_recordingSelectionCommands) DrawObjectArrowAdornments(stage);
            return;
        }
        var outline = BrushFor(Theme.Accent.ToArgb());
        var width = stage.SelectionArrows.OutlineWidth * stage.DeviceDpi / 96f;
        DrawObjectArrowStipple(stage);
        foreach (var objectIndex in stage.SelectedObjects)
        {
            if ((uint)objectIndex >= stage.Scene.ObjectCount || !stage.Scene.IsObjectActive(objectIndex, stage.Frame)) continue;
            if (!stage.ObjectArrowUsesBounds(objectIndex)) continue;
            foreach (var contour in stage.GetObjectArrowSelectionContours(objectIndex))
            {
                if (contour.Length > 1)
                {
                    using var path = BuildSelectionPolylinePath(contour.Select(point => WorldToVector(stage, point)).ToArray());
                    _target!.DrawGeometry(path, outline, width);
                }
                else if (contour.Length == 1)
                    _target!.FillEllipse(new Ellipse(WorldToVector(stage, contour[0]), 2, 2), outline);
            }
        }
        if (!_recordingSelectionCommands) DrawObjectArrowAdornments(stage);
    }

    private void DrawObjectArrowAdornments(StageControl stage)
    {
        if (!stage.DrawingObjectSelectionVisible && !stage.SelectionArrows.ShowCornerMarks
            && !stage.SelectionArrows.ShowSelectionLabel) return;
        if (!stage.TryGetObjectArrowSelectionBounds(out var bounds)) return;
        var topLeft = WorldToVector(stage, bounds.Location);
        var bottomRight = WorldToVector(stage, new PointF(bounds.Right, bounds.Bottom));
        var screen = RectangleF.FromLTRB(Math.Min(topLeft.X, bottomRight.X), Math.Min(topLeft.Y, bottomRight.Y),
            Math.Max(topLeft.X, bottomRight.X), Math.Max(topLeft.Y, bottomRight.Y));
        var outline = BrushFor(Theme.Accent.ToArgb());
        var width = stage.SelectionArrows.OutlineWidth * stage.DeviceDpi / 96f;
        if (stage.DrawingObjectSelectionVisible)
        {
            if (stage.DrawingObjectSelectionContours.Length > 0)
                DrawComponentSelectionContours(stage, stage.DrawingObjectSelectionContours, outline, width);
            else
                foreach (var frame in stage.InstanceSelectionFrames)
                {
                    var box = stage.WorldToScreenBounds(frame);
                    _target!.DrawRectangle(Rect(box.X, box.Y, box.Width, box.Height), outline, width);
                }
        }
        DrawBoxDecorations(stage, screen, outline, width);
    }

    private void DrawBoxDecorations(StageControl stage, RectangleF screen, ID2D1SolidColorBrush outline, float width)
    {
        if (stage.SelectionArrows.ShowCornerMarks)
        {
            foreach (var mark in StageControl.ObjectArrowCornerMarks(screen, stage.DeviceDpi / 96f))
            {
                _target!.DrawLine(new Vector2(mark.Start.X, mark.Start.Y), new Vector2(mark.Corner.X, mark.Corner.Y), outline, width);
                _target.DrawLine(new Vector2(mark.Corner.X, mark.Corner.Y), new Vector2(mark.End.X, mark.End.Y), outline, width);
            }
        }
        if (!stage.SelectionArrows.ShowSelectionLabel) return;
        var font = (stage.Font.FontFamily.Name, stage.Font.SizeInPoints * stage.DeviceDpi / 72f);
        if (_shotLabelFormat is null || _shotLabelFont != font)
        {
            _shotLabelFormat?.Dispose();
            _shotLabelFormat = null;
            _shotLabelFactory ??= Vortice.DirectWrite.DWrite.DWriteCreateFactory<Vortice.DirectWrite.IDWriteFactory>();
            _shotLabelFormat = _shotLabelFactory.CreateTextFormat(font.Item1, font.Item2);
            _shotLabelFormat.WordWrapping = Vortice.DirectWrite.WordWrapping.NoWrap;
            _shotLabelFont = font;
        }
        var text = stage.ObjectArrowSelectionLabel;
        using var layout = _shotLabelFactory!.CreateTextLayout(text, _shotLabelFormat,
            Math.Max(1, stage.Width - 20), font.Item2 * 2);
        var labelWidth = Math.Min(layout.Metrics.Width + 10, Math.Max(1, stage.Width - 4));
        var labelHeight = layout.Metrics.Height + 4;
        var left = Math.Clamp(screen.Left, 2, Math.Max(2, stage.Width - labelWidth - 2));
        var top = Math.Max(2, screen.Top - labelHeight - 9);
        _target!.FillRectangle(Rect(left, top, labelWidth, labelHeight), BrushFor(Theme.Panel.ToArgb()));
        _target.DrawText(text, _shotLabelFormat, Rect(left + 5, top + 2, Math.Max(1, labelWidth - 10), labelHeight - 4),
            outline, DrawTextOptions.Clip);
    }
}
