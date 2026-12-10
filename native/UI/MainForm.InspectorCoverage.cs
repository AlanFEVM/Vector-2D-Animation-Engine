namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private readonly ObjectGeometryPanel _objectGeometryPanel = new();
    private readonly ObjectAppearancePanel _objectAppearancePanel = new();
    private MaterialEditorPanel.PaintState? _drawingToolPaint;

    private void BindInspectorCoverageEvents()
    {
        _objectAppearancePanel.ColorRequested += (strokeTarget, anchor) =>
        {
            _materialTargetChosenByUser = true;
            _materialEditor.OpenSelectionPalette(anchor, strokeTarget, allowGradients: !IsTextEditActive()
                && !TryGetSelectedTextObject(out _, out _));
            UpdateInspector();
        };
        _objectAppearancePanel.StrokeWidthChanged += _materialEditor.SetSelectionStrokeWidth;
        _objectAppearancePanel.OpacityChanged += _materialEditor.SetSelectionOpacity;
        _objectAppearancePanel.InteractionStarted += (_, _) => BeginMaterialContinuousEdit();
        _objectAppearancePanel.InteractionCompleted += (_, _) => CompleteMaterialContinuousEdit();
        _objectAppearancePanel.InteractionCanceled += (_, _) => CancelMaterialContinuousEdit();
        _objectAppearancePanel.MoreRequested += (_, _) =>
            RevealInspectorCategory(InspectorCategory.Color, "explicit object appearance navigation");
        _materialEditor.PaintPreviewChanged += (_, _) => UpdateDrawingToolPaintPreview();
        _textToolSettingsPanel.FillRequested += anchor => OpenToolPaintPalette(strokeTarget: false, anchor);
        _toolContextPanel.PaintColorRequested += OpenToolPaintPalette;
        _toolContextPanel.OptionChanged += (kind, value) =>
        {
            if (!CanActivateTool(_tool)) return;
            var enabled = value != 0;
            switch (kind)
            {
                case ToolOptionKind.KeepRatio: _drawSettings.KeepAspectRatio = enabled; break;
                case ToolOptionKind.EraseStroke: _drawSettings.EraseLines = enabled; break;
                case ToolOptionKind.EraseFill: _drawSettings.EraseFills = enabled; break;
                case ToolOptionKind.Snap: _drawSettings.SnapEnabled = enabled; break;
                case ToolOptionKind.Grid: _drawSettings.SnapToGrid = enabled; break;
                case ToolOptionKind.Objects: _drawSettings.SnapToObjects = enabled; break;
                case ToolOptionKind.Angle: _drawSettings.AngleSnapEnabled = enabled; break;
                case ToolOptionKind.AngleStep: _drawSettings.AngleSnapDegrees = (float)value; break;
            }
            _drawSettings.NotifyChanged();
        };
        _toolContextPanel.RelatedPageRequested += (_, _) =>
        {
            var fill = ToolContextPanel.ShowsFillSwatch(_tool);
            var stroke = ToolContextPanel.ShowsStrokeSwatch(_tool);
            if (fill || stroke) _inspectorToolContextActive = true;
            RevealInspectorCategory(ToolContextPanel.UsesObjectPage(_tool) ? InspectorCategory.None : InspectorCategory.Color,
                "explicit tool panel navigation");
            if (_inspectorCategory == InspectorCategory.Color && _drawingToolPaint is null && fill != stroke)
                _materialEditor.SetGradientPreviewTarget(strokeTarget: stroke);
        };
        _toolContextPanel.ZoomRequested += ZoomActiveView;
        _toolContextPanel.SelectionArrowRequested += ActivateTool;
        _objectGeometryPanel.AppearanceRequested += (_, _) =>
            RevealInspectorCategory(InspectorCategory.Color, "explicit geometry panel navigation");
        _objectGeometryPanel.ValueCommitted += ApplyInspectorObjectTransform;
        _objectGeometryPanel.ValuePreviewed += ApplyInspectorObjectTransform;
        _objectGeometryPanel.InteractionStarted += (_, _) => BeginInspectorGeometryEdit();
        _objectGeometryPanel.InteractionCompleted += (_, _) => CompleteInspectorGeometryEdit();
        _objectGeometryPanel.InteractionCanceled += (_, _) => CancelInspectorGeometryEdit();
    }

    private void OpenToolPaintPalette(bool strokeTarget, Control anchor)
    {
        var hasSwatch = strokeTarget ? ToolContextPanel.ShowsStrokeSwatch(_tool) : ToolContextPanel.ShowsFillSwatch(_tool);
        if (_inspectorCategory != InspectorCategory.Tools || !hasSwatch || !CanActivateTool(_tool)
            || _drawingToolPaint is not null) return;
        _materialEditor.OpenSelectionPalette(anchor, strokeTarget,
            allowGradients: ToolContextPanel.SupportsSwatchGradients(_tool, strokeTarget));
    }

    private void UpdateObjectGeometryPanel(int[] selection)
    {
        var instances = SelectedSceneInstances();
        var hasGeometry = TryGetInspectorObjectGeometry(selection, out var geometry, out var rotation);
        var show = (IsDrawingInspectorContext() && selection.Length > 0 || instances.Count > 0)
            && hasGeometry;
        if (!show) { _objectGeometryPanel.Hide(); return; }
        var source = instances.Count > 0 ? string.Join(" / ", instances.Select(instance => instance.Name))
            : _stage.GetBlockChunkSelectionLabel() ?? (selection.Length == 1 && _scene.TryGetImportedSvgName(selection[0], out var svgName)
            ? svgName
            : string.Join(" / ", selection.Select(index => _scene.ShapeKind[index]).Distinct()
                .Select(kind => UiLocalization.T(kind.ToString()))));
        var token = $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_scene)}:{_frame}:"
            + (instances.Count > 0 ? string.Join(",", instances.Select(instance => instance.Id)) : string.Join(",", selection));
        _objectGeometryPanel.SetGeometry(geometry, source, appearanceAvailable: false,
            rotationDegrees: rotation, editable: CanEditInspectorObjectTransform(selection),
            group: instances.Count > 0 ? instances.Count > 1 : selection.Length > 1, bindingToken: token,
            relativeRotation: instances.Count == 0 && selection.Length == 1 && InspectorUsesBakedGeometry(selection[0]),
            heightEditable: instances.Count > 0 || selection.Length != 1 || _scene.ShapeKind[selection[0]] != ShapeKind.Line,
            mixedSelection: instances.Count > 0 && selection.Length > 0,
            lightweightInputs: instances.Count == 0 && selection.Length == 1
                && _scene.TryGetBitmapObjectData(selection[0], out _),
            textGeometry: instances.Count == 0 && selection.Length > 0
                && selection.All(index => _scene.ShapeKind[index] == ShapeKind.Text),
            bitmapGeometry: instances.Count == 0 && IsBitmapInspectorSelection(selection));
        _objectGeometryPanel.Show();
    }

    private bool IsBitmapInspectorSelection(IReadOnlyCollection<int> selection) => selection.Count > 0
        && selection.All(index => (uint)index < _scene.ObjectCount
            && _scene.ShapeKind[index] == ShapeKind.Bitmap && !_stage.IsBlockChunkSelectionMember(index));
}
