namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private void PrepareObjectMaterialBinding(bool bind)
    {
        if (bind) _drawingToolPaint ??= _materialEditor.CapturePaintState();
        else RestoreDrawingToolPaint();
    }

    private void RestoreDrawingToolPaint()
    {
        if (_drawingToolPaint is not { } paint) return;
        _drawingToolPaint = null;
        _materialEditor.SetTextObjectMode(false);
        _materialEditor.RestorePaintState(paint);
    }

    private void UpdateObjectAppearancePanel(int[] selection, bool bound)
    {
        if (IsTextEditActive())
        {
            RefreshTextDraftAppearance();
            _objectAppearancePanel.Enabled = true;
            _objectAppearancePanel.Show();
            return;
        }
        _objectAppearancePanel.Visible = bound;
        if (!bound) return;
        var objectIndex = selection.Contains(_selectedObject) ? _selectedObject : selection[0];
        _objectAppearancePanel.Enabled = CanEditInspectorObjectTransform(selection);
        var elementSelection = _selectedElements.Count > 0;
        var multipleSelection = selection.Length > 1 || _selectedElements.Count > 1;
        var fillAvailable = selection.Any(index => IsFillShape(_scene.ShapeKind[index])
                || _scene.ShapeKind[index] == ShapeKind.BrushStroke)
            && (!elementSelection || _selectedElements.Any(hit => hit.Key.Kind == DrawingElementKind.Fill));
        var strokeAvailable = selection.Any(index => _scene.ShapeKind[index] is not (ShapeKind.BrushStroke or ShapeKind.Text))
            && (!elementSelection || _selectedElements.Any(hit =>
                hit.Key.Kind is DrawingElementKind.Stroke or DrawingElementKind.BoundaryStroke));
        var lineAppearance = selection.All(index => _scene.ShapeKind[index] == ShapeKind.Line) && strokeAvailable;
        var shapeAppearance = (fillAvailable && (elementSelection || selection.Any(_scene.HasFill))
                || lineAppearance || !fillAvailable && strokeAvailable)
            && selection.All(index =>
            _scene.ShapeKind[index] != ShapeKind.Text && (IsFillShape(_scene.ShapeKind[index])
                || _scene.ShapeKind[index] is ShapeKind.Freeform or ShapeKind.Line));
        if (shapeAppearance)
        {
            var fills = elementSelection
                ? _selectedElements.Where(hit => hit.Key.Kind == DrawingElementKind.Fill).Select(hit => hit.Key.ObjectIndex).Distinct().ToArray()
                : selection.Where(index => IsFillShape(_scene.ShapeKind[index])).ToArray();
            var strokes = elementSelection
                ? _selectedElements.Where(hit => hit.Key.Kind is DrawingElementKind.Stroke or DrawingElementKind.BoundaryStroke)
                    .Select(hit => hit.Key.ObjectIndex).Distinct().ToArray()
                : lineAppearance
                    ? selection
                    : selection.Where(index => _scene.Stroke[index] > 0).ToArray();
            var fillIndex = fills.Contains(objectIndex) ? objectIndex : fills.FirstOrDefault(objectIndex);
            var strokeIndex = strokes.Contains(objectIndex) ? objectIndex : strokes.FirstOrDefault(-1);
            BindObjectMaterial(objectIndex, fillIndex, strokeIndex);
            var alphaSource = _materialEditor.EditingStroke && strokeIndex >= 0 ? strokeIndex : fillIndex;
            var alphaTargets = _materialEditor.EditingStroke && strokeIndex >= 0 ? strokes : fills;
            _objectAppearancePanel.SetMaterial(_materialEditor, fillAvailable: fills.Length > 0, strokeAvailable: strokeIndex >= 0,
                mixed: fills.Length > 0 && fills.Any(index => index != fillIndex && !_scene.SameFillAppearance(index, fillIndex)),
                strokeWidthMixed: strokes.Any(index => Math.Abs(_scene.Stroke[index] - _scene.Stroke[strokeIndex]) > 0.001f),
                opacityMixed: alphaTargets.Any(index => InspectorMaterialAlpha(index) != InspectorMaterialAlpha(alphaSource)),
                shapeAppearance: true,
                strokeColorMixed: strokes.Any(index => _scene.StrokeArgb[index] != _scene.StrokeArgb[strokeIndex]),
                lineAppearance: lineAppearance,
                multipleSelection: multipleSelection);
            return;
        }
        BindObjectMaterial(objectIndex);
        var mixed = selection.Any(index => _scene.Argb[index] != _scene.Argb[objectIndex]
            || _scene.StrokeArgb[index] != _scene.StrokeArgb[objectIndex]
            || Math.Abs(_scene.Stroke[index] - _scene.Stroke[objectIndex]) > 0.001f
            || _scene.GetGradientKind(index) != _scene.GetGradientKind(objectIndex));
        _objectAppearancePanel.SetMaterial(_materialEditor, fillAvailable, strokeAvailable, mixed,
            selection.Any(index => Math.Abs(_scene.Stroke[index] - _scene.Stroke[objectIndex]) > 0.001f),
            selection.Any(index => InspectorMaterialAlpha(index) != InspectorMaterialAlpha(objectIndex)),
            textAppearance: selection.All(index => _scene.ShapeKind[index] == ShapeKind.Text),
            multipleSelection: multipleSelection);
    }

    private void RefreshTextDraftAppearance()
    {
        if (_textEditData is not { } data) return;
        var (start, length) = TextEditorSelection(data);
        var color = _textEditColor;
        if (length > 0 && data.ColorRanges is { } ranges)
        {
            foreach (var range in ranges)
            {
                if (range.Start > start) break;
                if (range.End <= start) continue;
                color = Color.FromArgb(color.A, Color.FromArgb(range.Rgb));
                break;
            }
        }
        _materialEditor.SetMaterial(color, _materialEditor.Stroke, _materialEditor.StrokeWidth, color.A / 255f);
        _objectAppearancePanel.SetMaterial(_materialEditor, fillAvailable: true, strokeAvailable: false,
            mixed: false, textAppearance: true);
    }

    private byte InspectorMaterialAlpha(int index)
    {
        var stops = CanEditGradientForMaterialTarget(_scene.ShapeKind[index], _materialEditor.EditingStroke)
            && _scene.HasGradient(index) ? _scene.GetGradientStops(index) : [];
        return stops.Length > 0 ? Color.FromArgb(stops[0].Argb).A
            : Color.FromArgb(_materialEditor.EditingStroke ? _scene.StrokeArgb[index] : _scene.Argb[index]).A;
    }

    private void BindObjectMaterial(int objectIndex, int fillSource = -1, int strokeSource = -1)
    {
        var fillIndex = fillSource >= 0 ? fillSource : objectIndex;
        var strokeIndex = strokeSource >= 0 ? strokeSource : objectIndex;
        var fill = Color.FromArgb(_scene.Argb[fillIndex]);
        var stroke = Color.FromArgb(_scene.StrokeArgb[strokeIndex]);
        var strokePoints = VectorUnits.UnitsToStrokePoints(_scene.Stroke[strokeIndex]);
        var shape = _scene.ShapeKind[objectIndex];
        var selectedKind = _selectedElement.IsValid && _selectedElement.Key.ObjectIndex == objectIndex
            ? _selectedElement.Key.Kind
            : DrawingElementKind.None;
        ApplyMaterialTargetPreference(selectedKind);
        if (fillSource >= 0 && strokeSource < 0 && _inspectorCategory != InspectorCategory.Color)
            _materialEditor.SetGradientPreviewTarget(false);
        var strokeMaterialTarget = _materialEditor.EditingStroke;
        var targetIndex = strokeMaterialTarget ? strokeIndex : fillIndex;
        var gradientAppliesToTarget = CanEditGradientForMaterialTarget(_scene.ShapeKind[targetIndex], strokeMaterialTarget);

        var gradientStops = gradientAppliesToTarget && _scene.HasGradient(targetIndex)
            ? _scene.GetGradientStops(targetIndex)
            : [];
        var materialOpacity = gradientStops.Length > 0
            ? Color.FromArgb(gradientStops[0].Argb).A / 255f
            : (strokeMaterialTarget ? stroke : fill).A / 255f;
        if (fillSource < 0 && shape is (ShapeKind.Freeform or ShapeKind.Line))
        {
            _materialEditor.SetMaterial(_materialEditor.Fill, stroke, strokePoints, materialOpacity);
        }
        else if (shape == ShapeKind.BrushStroke)
        {
            _materialEditor.SetMaterial(fill, _materialEditor.Stroke, strokePoints, materialOpacity);
        }
        else
        {
            _materialEditor.SetMaterial(fill, stroke, strokePoints, materialOpacity);
        }

        foreach (var strokeTarget in new[] { false, true })
        {
            var index = strokeTarget ? strokeIndex : fillIndex;
            var hasGradient = CanEditGradientForMaterialTarget(_scene.ShapeKind[index], strokeTarget) && _scene.HasGradient(index);
            var targetColor = strokeTarget ? stroke : fill;
            _materialEditor.SetObjectGradient(strokeTarget,
                hasGradient ? _scene.GetGradientKind(index) : GradientKind.Solid,
                hasGradient ? _scene.GetGradientStops(index)
                    : [new GradientStop(0, targetColor), new GradientStop(1, targetColor)]);
        }
    }
}
