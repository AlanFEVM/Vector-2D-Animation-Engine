using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using ArrowCursorFeedback = VectorAnimationEngine.StageControl.SelectionArrowCursorFeedback;

namespace VectorAnimationEngine;

internal sealed partial class MainForm : Form
{
    private int _playbackDiagnosticTickCount;
    private bool _playheadScrubPaintQueued;

    private void ActivateTool(ToolMode tool)
    {
        if (!CanActivateTool(tool)) return;
        var toolChanged = tool != _tool;
        if (toolChanged && !CommitTextEdit()) return;
        var transitionStarted = (_inspectorCategory != DefaultInspectorCategory(tool)
            || toolChanged && _inspectorCategory == InspectorCategory.Tools)
            && BeginInspectorTransition();
        try
        {
            ActivateToolContents(tool, toolChanged);
            if (transitionStarted) CompleteInspectorTransition();
        }
        catch
        {
            if (transitionStarted) _inspectorTransition?.Cancel();
            throw;
        }
    }

    private void ActivateToolContents(ToolMode tool, bool toolChanged)
    {
        if (toolChanged)
        {
            FinishPointerInteractionForContextChange();
            _retainedTransformFrame = default;
            SessionBreadcrumbs.Record("Tool", $"Activated {tool}");
        }
        CancelTemporaryCanvasPan();
        CancelTemporaryEyedropper();
        CancelGradientPointer(restore: true);
        HideBrushColorPalette();
        // A tool switch ends any in-flight anchor drag or box selection: their pointer-up and
        // hover state must not survive into a tool that does not understand anchors.
        AbortMotionTrackPointerSession();
        RestoreDrawingToolPaint();
        _inspectorToolContextActive = true;
        _tool = tool;
        if (tool is ToolMode.Transform or ToolMode.Distort) SelectCurrentBlockSceneLayerContents(preserveGroupedSelection: true);
        if (tool is ToolMode.Brush or ToolMode.PressureBrush) ClearSelection();
        RefreshStageLayerContentHighlight();
        RefreshSelectionArrowPresentation();
        if (IsBasicDrawingOnlyTool(tool) || IsLassoTool(tool)) EnsureSceneDrawingSurface();
        _stage.ClearDrawingPreview();
        if (tool != ToolMode.SnapPoint) ClearSnapPointPresentation();
        if (tool != ToolMode.SimplePen) CancelPenCurve();
        if (tool != ToolMode.Pen) CancelTraditionalPenPath();
        CancelFreehandStroke();
        if (!IsShapeTool(tool)) HideShapeToolFlyout();
        if (!IsLineTool(tool)) HideLineToolFlyout();
        if (!IsBrushTool(tool)) HideBrushToolFlyout();
        if (!_selectionToolGroup.Contains(tool)) HideToolPairFlyout(_selectionToolGroup);
        if (_lassoToolGroup?.Contains(tool) != true) HideToolPairFlyout(_lassoToolGroup);
        if (_transformToolGroup?.Contains(tool) != true) HideToolPairFlyout(_transformToolGroup);
        if (!_paintToolGroup.Contains(tool)) HideToolPairFlyout(_paintToolGroup);
        if (_selectionToolGroup.Contains(tool)) _selectionToolGroup.ActiveTool = tool;
        else if (_lassoToolGroup?.Contains(tool) == true) _lassoToolGroup.ActiveTool = tool;
        else if (_transformToolGroup?.Contains(tool) == true) _transformToolGroup.ActiveTool = tool;
        else if (_paintToolGroup.Contains(tool)) _paintToolGroup.ActiveTool = tool;
        else if (IsShapeTool(tool)) _activeShapeTool = tool;
        else if (IsLineTool(tool)) _activeLineTool = tool;
        else if (IsBrushTool(tool)) _activeBrushTool = tool;
        if (_selectedObject < 0 && UsesStrokeGradient(tool)) _materialEditor.SetGradientPreviewTarget(strokeTarget: true);
        ApplyToolStrokeWidth(tool);
        if (IsBrushTool(tool) || tool == ToolMode.Eraser) SyncBrushTipSettings();
        if (ToolShapeKind(tool) is { } shape)
        {
            _drawSettings.ShapeKind = shape;
            _drawSettings.NotifyChanged();
        }

        if (IsTextEditActive()) _textEditor.Focus();
        else _stage.Focus();
        RefreshInteractionCursorAtPointer();
        QueueDeferredPresentationRefresh(
            DeferredPresentationRefresh.All,
            refreshLineEndpointStyles: false);
        RefreshToolButtons();
        UpdateEraserOptionsPresentation();
        UpdatePencilSettingsPanelPresentation();
        UpdateShapeSettingsPanelPresentation();
        _brushTipPanel.Visible = IsBrushTool(_tool) || _tool == ToolMode.Eraser;
        _mixingBrushSettingsPanel.Visible = _tool == ToolMode.MixingBrush;
        UpdateSnapPointOverlay();
        RevealToolInspectorForActivation();
    }

    private void ImportBrushTip()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = $"{UiLocalization.T("Brush tip images")}|*.png;*.bmp;*.jpg;*.jpeg;*.gif|{UiLocalization.T("All files")}|*.*",
            CheckFileExists = true,
            Multiselect = false,
            Title = UiLocalization.T("Import 128x128 Brush Tip")
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (!BrushShape.TryLoad(dialog.FileName, out var brushShape, out var error) || brushShape is null)
        {
            ModernMessageDialog.Show(this, UiLocalization.T(error), UiLocalization.T("Brush Tip"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _brushShape = brushShape;
        _brushTipPanel.SetBrushShape(_brushShape);
        RefreshInteractionCursorAtPointer();
    }

    private bool IsTextEditActive()
    {
        return _textEditData is not null;
    }

    private void TryEditExistingTextAt(Point location)
    {
        var world = _stage.ScreenToWorld(location);
        var hit = _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
        TryBeginExistingTextEdit(hit);
    }

    private bool TryBeginExistingTextEdit(DrawingElementHit hit)
    {
        if (!hit.IsValid || !CanActivateTool(ToolMode.Text)) return false;
        var objectIndex = hit.Key.ObjectIndex;
        if (!_scene.IsObjectSelectable(objectIndex, _frame)
            || !_scene.TryGetTextObjectData(objectIndex, out var data)) return false;

        if (_tool != ToolMode.Text)
        {
            var key = new DrawingStackKey(_scene.ObjectOrder[objectIndex], _scene.ObjectSubOrder[objectIndex]);
            _pendingClickSelection = DrawingElementHit.None;
            _marqueeSelecting = false;
            _marqueeStart = null;
            _stage.ClearMarquee();
            FinishPointerInteraction();
            ActivateTool(ToolMode.Text);

            // Pointer cleanup can restore a marquee snapshot and change object indices.
            objectIndex = FindActiveObjectByStackKey(key);
            if (_tool != ToolMode.Text || !_scene.IsObjectSelectable(objectIndex, _frame)
                || !_scene.TryGetTextObjectData(objectIndex, out data)) return true;
        }

        BeginExistingTextEdit(objectIndex, data, focusStageEditor: true);
        return true;
    }

    private void BeginExistingTextEdit(int objectIndex, TextObjectData data, bool focusStageEditor,
        string? panelContent = null)
    {
        var draft = panelContent is null ? data : TextGeometry.NormalizeForAuthoring(data.ReplaceContent(panelContent));
        _textEditScene = _scene;
        _textEditData = draft;
        _textEditObject = objectIndex;
        _textEditLayer = _scene.ObjectLayer[objectIndex];
        _textEditStackKey = new DrawingStackKey(_scene.ObjectOrder[objectIndex], _scene.ObjectSubOrder[objectIndex]);
        _textEditCenter = new PointF(_scene.X[objectIndex], _scene.Y[objectIndex]);
        _textEditTopLeft = null;
        _textEditScaleX = Math.Max(float.Epsilon, _scene.Width[objectIndex] / data.LayoutSize.Width);
        _textEditScaleY = Math.Max(float.Epsilon, _scene.Height[objectIndex] / data.LayoutSize.Height);
        _textDraftMinimumHeight = data.MinimumLayoutHeight;
        _textEditTopLeft = OffsetTextEditorWorld(_textEditCenter,
            -_scene.Width[objectIndex] * 0.5f, -_scene.Height[objectIndex] * 0.5f);
        _textEditColor = Color.FromArgb(_scene.Argb[objectIndex]);
        if (focusStageEditor) SetSelection(objectIndex);
        _textSettingsPanel.SetSettings(data.FontFamilyName, data.FontSizePoints, data.FontStyle, data.Alignment);
        SetTextEditorContent(draft.Content);
        _stage.SetEditingTextObject(objectIndex);
        ShowTextEditor(focusStageEditor);
    }

    private void BeginNewTextEdit(PointF topLeft, SizeF size)
    {
        var data = TextGeometry.NormalizeForAuthoring(new TextObjectData(
            _textToolSettingsPanel.Content,
            _textToolSettingsPanel.FontFamilyName,
            _textToolSettingsPanel.FontSizePoints,
            _textToolSettingsPanel.FontStyle,
            _textToolSettingsPanel.Alignment,
            size));

        _textEditScene = _scene;
        _textEditData = data;
        _textEditObject = -1;
        _textEditLayer = _scene.ActiveLayer;
        _textEditStackKey = null;
        _textEditTopLeft = topLeft;
        _textDraftAwaitingInput = data.Content.Length == 0;
        _textDraftMinimumHeight = size.Height;
        _textEditScaleX = 1f;
        _textEditScaleY = 1f;
        _textEditCenter = new PointF(
            topLeft.X + data.LayoutSize.Width * 0.5f,
            topLeft.Y + data.LayoutSize.Height * 0.5f);
        _textEditColor = ActiveColor();
        ClearSelection();
        SetTextEditorContent(data.Content);
        ShowTextEditor();
    }

    private void ShowTextEditor(bool focusStageEditor = true)
    {
        _textDraftFrame.BringToFront();
        RequestObjectInspectorForSelection();
        UpdateInspector();
        UpdateTextEditorPresentation();
        _textEditor.Visible = true;
        _textDraftFrame.Visible = true;
        ShowTextDraftHandles(_textDraftFrame.Bounds);
        _textEditor.Select(_textEditor.TextLength, 0);
        if (focusStageEditor) _textEditor.Focus();
        UpdateTextEditorBounds();
    }

    private void ApplyTextPanelContent()
    {
        var content = _textSettingsPanel.Content;
        if (!IsTextEditActive())
        {
            if (!TryGetSelectedTextObject(out var objectIndex, out var data) || !CanEditTextContent(objectIndex)) return;
            if (data.Content != content)
                BeginExistingTextEdit(objectIndex, data, focusStageEditor: false, panelContent: content);
            return;
        }
        if (_textEditData?.Content == content) return;

        SetTextEditorContent(content);
        _textEditor.Select(_textEditor.TextLength, 0);
        UpdateTextDraftFromEditor();
    }

    private bool CanEditTextContent(int objectIndex) => IsEditableDrawingContext() && !_playing
        && _scene.IsObjectSelectable(objectIndex, _frame)
        && !_scene.IsLayerEffectivelyLocked(_scene.ObjectLayer[objectIndex]);

    private bool HandleTextEditKey(Keys keyData)
    {
        if (!IsTextEditActive()) return false;
        if (keyData == (Keys.Control | Keys.Enter))
        {
            if (CommitTextEdit()) _stage.Focus();
            return true;
        }
        if (keyData != Keys.Escape) return false;
        CancelTextEdit();
        _stage.Focus();
        return true;
    }

    private void SetTextEditorContent(string content)
    {
        _updatingTextEditor = true;
        try
        {
            _textEditor.Text = content;
            _textEditor.ResetTextFormatting();
        }
        finally
        {
            _updatingTextEditor = false;
        }
    }

    private void UpdateTextDraftFromEditor(bool typographyChanged = false)
    {
        if (_updatingTextEditor || _textEditData is not { } current) return;
        var content = _textEditor.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (!typographyChanged && content == current.Content) return;

        try
        {
            var updated = TextGeometry.NormalizeForAuthoring(current.ReplaceContent(content));
            if (_textEditTopLeft.HasValue && _textDraftResize is null)
            {
                if (_textDraftAwaitingInput && content.Length > 0)
                {
                    _textDraftAwaitingInput = false;
                    _textDraftMinimumHeight = 0;
                }
            }
            _textEditData = updated;
            _textSettingsPanel.SetContent(updated.Content, readOnly: false);
            UpdateTextEditorPresentation();
            RefreshTextDraftSelection();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            AppLog.Error("Unable to update the text edit preview", exception);
            SetTextEditorContent(current.Content);
            _textSettingsPanel.SetContent(current.Content, readOnly: false);
            UpdateTextEditorPresentation();
            _textEditor.SelectionStart = _textEditor.TextLength;
        }
    }

    private void ApplyTextSettingsChange(TextHorizontalAlignment? alignment = null)
    {
        if (!IsDrawingInspectorContext()) return;
        if (IsTextEditActive())
        {
            var currentDraft = _textEditData!;
            try
            {
                if (alignment is { } paragraphAlignment)
                {
                    var (start, length) = TextEditorSelection(currentDraft);
                    currentDraft = currentDraft.AlignSelection(start, length, paragraphAlignment);
                }
                var updatedDraft = TextGeometry.NormalizeForAuthoring(currentDraft with
                {
                    FontFamilyName = _textSettingsPanel.FontFamilyName,
                    FontSizePoints = _textSettingsPanel.FontSizePoints,
                    FontStyle = _textSettingsPanel.FontStyle
                });
                _textEditData = updatedDraft;
                UpdateTextDraftFromEditor(typographyChanged: true);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                AppLog.Error("Unable to apply text draft settings", exception);
                UpdateInspector();
            }
            return;
        }
        if (TryGetSelectedTextObject(out var objectIndex, out var current) == false)
        {
            return;
        }

        TextObjectData updated;
        try
        {
            updated = TextGeometry.NormalizeForAuthoring(current with
            {
                FontFamilyName = _textSettingsPanel.FontFamilyName,
                FontSizePoints = _textSettingsPanel.FontSizePoints,
                FontStyle = _textSettingsPanel.FontStyle,
                Alignment = alignment ?? current.Alignment,
                ParagraphAlignments = alignment.HasValue ? null : current.ParagraphAlignments
            });
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            AppLog.Error("Unable to apply text settings", exception);
            UpdateInspector();
            return;
        }
        if (updated == current) return;

        var key = new DrawingStackKey(_scene.ObjectOrder[objectIndex], _scene.ObjectSubOrder[objectIndex]);
        var snapshot = CreateCanvasMutationSnapshot([objectIndex]);
        var materializedObject = FindActiveObjectByStackKey(key);
        if (materializedObject < 0 || !_scene.UpdateTextObjectData(materializedObject, updated))
        {
            RestoreCanvasMutationSnapshot(snapshot);
            return;
        }

        PushUndoSnapshot(snapshot);
        SetSelection(materializedObject);
        _hierarchyPanel.RefreshScene();
        if (IsSceneMaskEditing()) RebuildDrawingObjectUnderlay();
        UpdateInspector();
        _stage.Invalidate();
    }

    private bool TryGetSelectedTextObject(out int objectIndex, out TextObjectData data)
    {
        objectIndex = -1;
        data = null!;
        var targets = SelectedActiveDrawingObjectIndices();
        if (targets.Length != 1 || _scene.ShapeKind[targets[0]] != ShapeKind.Text) return false;
        objectIndex = targets[0];
        return _scene.TryGetTextObjectData(objectIndex, out data);
    }

    private bool ApplyMaterialToTextDraft(MaterialChangedEventArgs material)
    {
        if (!IsTextEditActive()) return false;
        if (material.ApplyAll || material.FillChanged || material.OpacityChanged)
        {
            var data = _textEditData!;
            var (start, length) = TextEditorSelection(data);
            var color = _textEditColor;
            if (material.ApplyAll || material.FillChanged)
            {
                if (length > 0)
                {
                    _textEditData = data.ColorSelection(start, length, material.Fill.ToArgb() & 0xFFFFFF);
                }
                else
                {
                    color = Color.FromArgb(color.A, material.Fill);
                    _textEditData = data with { ColorRanges = null };
                }
            }
            if (material.ApplyAll || material.OpacityChanged)
            {
                color = Color.FromArgb((int)Math.Clamp(MathF.Round(material.Opacity * 255), 0, 255), color);
            }
            _textEditColor = color;
            UpdateTextEditorPresentation();
            RefreshTextDraftAppearance();
        }
        return true;
    }

    private (int Start, int Length) TextEditorSelection(TextObjectData data)
    {
        var start = Math.Min(_textEditor.SelectionStart, data.Content.Length);
        return (start, Math.Min(_textEditor.SelectionLength, data.Content.Length - start));
    }

    private void RefreshTextDraftSelection()
    {
        if (_updatingTextEditor || _textEditData is not { } data) return;
        var (start, _) = TextEditorSelection(data);
        _textSettingsPanel.SetSettings(data.FontFamilyName, data.FontSizePoints, data.FontStyle,
            data.AlignmentAt(data.ParagraphStartAt(start)));
        RefreshTextDraftAppearance();
    }

    private bool CommitTextEdit()
    {
        CancelTextDraftDrag();
        if (!IsTextEditActive()) return true;
        if (!ReferenceEquals(_textEditScene, _scene) || _textEditData is null)
        {
            CancelTextEdit();
            return true;
        }

        EndTextDraftResize();
        UpdateTextDraftFromEditor();
        var data = _textEditData;
        if (data is null) return false;
        var layout = new SizeF(data.LayoutSize.Width, TextDraftHeight(data));
        var center = _textEditTopLeft is { } topLeft
            ? OffsetTextEditorWorld(topLeft, layout.Width * _textEditScaleX * 0.5f, layout.Height * _textEditScaleY * 0.5f)
            : _textEditCenter;
        data = data with { LayoutSize = layout, MinimumLayoutHeight = _textDraftMinimumHeight };
        var hasDrawableText = !string.IsNullOrWhiteSpace(data.Content);

        if (_textEditObject < 0 && !hasDrawableText)
        {
            EndTextEditSession();
            UpdateInspector();
            _stage.Invalidate();
            return true;
        }

        if (_textEditObject >= 0
            && hasDrawableText
            && _scene.TryGetTextObjectData(_textEditObject, out var current)
            && current == data
            && _scene.X[_textEditObject] == VectorUnits.Quantize(center.X)
            && _scene.Y[_textEditObject] == VectorUnits.Quantize(center.Y)
            && _scene.Argb[_textEditObject] == _textEditColor.ToArgb())
        {
            EndTextEditSession();
            UpdateInspector();
            _stage.Invalidate();
            return true;
        }

        var snapshot = _textEditObject >= 0
            ? CreateCanvasMutationSnapshot([_textEditObject])
            : CreateCanvasMutationSnapshot(affectedLayers: [_textEditLayer]);
        try
        {
            int selectedObject;
            if (_textEditObject >= 0)
            {
                selectedObject = _textEditStackKey is { } key ? FindActiveObjectByStackKey(key) : -1;
                if (selectedObject < 0 || _scene.ShapeKind[selectedObject] != ShapeKind.Text)
                {
                    throw new InvalidOperationException("The edited text object is no longer available.");
                }

                if (!hasDrawableText)
                {
                    if (_scene.RemoveObjects([selectedObject]) != 1)
                    {
                        throw new InvalidOperationException("The cleared text object could not be removed.");
                    }
                    selectedObject = -1;
                }
                else
                {
                    _scene.Argb[selectedObject] = _textEditColor.ToArgb();
                    if (!_scene.UpdateTextObjectData(selectedObject, data, center))
                    {
                        throw new InvalidOperationException("The text object could not be updated.");
                    }
                }
            }
            else
            {
                selectedObject = _scene.AppendTextObject(
                    _textEditLayer,
                    center,
                    layout,
                    angle: 0,
                    data: data,
                    colorArgb: _textEditColor.ToArgb());
            }

            EndTextEditSession();
            PushUndoSnapshot(snapshot);
            if (selectedObject >= 0) SetSelection(selectedObject);
            else ClearSelection();
            _hierarchyPanel.RefreshScene();
            if (IsSceneMaskEditing()) RebuildDrawingObjectUnderlay();
            UpdateInspector();
            _stage.Invalidate();
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            RestoreCanvasMutationSnapshot(snapshot);
            AppLog.Error("Unable to commit the text edit", exception);
            if (_textEditObject >= 0
                && (uint)_textEditObject < _scene.ObjectCount
                && _scene.ShapeKind[_textEditObject] == ShapeKind.Text)
            {
                _stage.SetEditingTextObject(_textEditObject);
            }
            _textEditor.Visible = true;
            UpdateTextEditorPresentation();
            _textEditor.Focus();
            return false;
        }
    }

    private void CancelTextEdit()
    {
        if (!IsTextEditActive()) return;
        EndTextEditSession();
        UpdateInspector();
        _stage.Invalidate();
    }

    private void EndTextEditSession()
    {
        _stage.ClearEditingTextObject();
        _textEditor.Visible = false;
        ClearTextDraftResize();
        _textEditScene = null;
        _textEditData = null;
        _textEditObject = -1;
        _textEditLayer = -1;
        _textEditStackKey = null;
        _textEditTopLeft = null;
        _textEditScaleX = 1f;
        _textEditScaleY = 1f;
    }

    private void UpdateTextEditorPresentation()
    {
        _textEditor.BeginVisualUpdate();
        try { UpdateTextEditorPresentationCore(); }
        finally { _textEditor.EndVisualUpdate(); }
    }

    private void UpdateTextEditorPresentationCore()
    {
        if (!IsTextEditActive()
            || _textEditData is not { } data
            || !ReferenceEquals(_textEditScene, _scene))
        {
            return;
        }

        var dpiScale = 96f / Math.Max(1, _stage.DeviceDpi);
        var fontSize = Math.Clamp(data.FontSizePoints * _textEditScaleY * _stage.Zoom * dpiScale, 1f, 512f);
        var style = data.FontStyle switch
        {
            TextFontStyle.Bold => FontStyle.Bold,
            TextFontStyle.Italic => FontStyle.Italic,
            TextFontStyle.BoldItalic => FontStyle.Bold | FontStyle.Italic,
            _ => FontStyle.Regular
        };
        if (_textEditorOwnedFont is not null
            && string.Equals(_textEditorOwnedFont.FontFamily.Name, data.FontFamilyName, StringComparison.OrdinalIgnoreCase)
            && _textEditorOwnedFont.Style == style
            && Math.Abs(_textEditorOwnedFont.SizeInPoints - fontSize) < 0.05f)
        {
            _textEditor.ApplyTextFormatting(data, _textEditColor);
            _textEditor.AlignTextToLayout();
            UpdateTextEditorBounds();
            return;
        }

        var nextFont = CreateTextEditorFont(data.FontFamilyName, fontSize, style);
        var previousFont = _textEditorOwnedFont;
        _textEditorOwnedFont = nextFont;
        _textEditor.ApplyTextFormatting(data, _textEditColor, nextFont);
        previousFont?.Dispose();
        _textEditor.AlignTextToLayout();
        UpdateTextEditorBounds();
    }

    private static Font CreateTextEditorFont(string familyName, float sizePoints, FontStyle style)
    {
        try
        {
            return new Font(familyName, sizePoints, style, GraphicsUnit.Point);
        }
        catch (ArgumentException)
        {
            try
            {
                return new Font(TextGeometry.FallbackFontFamilyName, sizePoints, style, GraphicsUnit.Point);
            }
            catch (ArgumentException)
            {
                return new Font(FontFamily.GenericSansSerif, sizePoints, FontStyle.Regular, GraphicsUnit.Point);
            }
        }
    }

    private void RestoreDefaultBrushTip()
    {
        _brushShape = BrushShape.CreateSoftRound();
        _brushTipPanel.SetBrushShape(_brushShape);
        RefreshInteractionCursorAtPointer();
    }

    private void SelectTraditionalBrushTip()
    {
        _brushShape = BrushShape.CreateTraditionalBrush();
        _brushTipPanel.SetBrushShape(_brushShape);
        RefreshInteractionCursorAtPointer();
    }

    private void UpdateTraditionalBrushSettings()
    {
        if (!_brushShape.IsTraditionalBrush) return;
        _brushShape = BrushShape.CreateTraditionalBrush(
            _brushTipPanel.TraditionalTipKind,
            _brushTipPanel.TraditionalWidthPercent,
            _brushTipPanel.TraditionalDirectionDegrees);
        _brushTipPanel.SetBrushShape(_brushShape);
        RefreshInteractionCursorAtPointer();
    }

    private void UpdateBrushTipPanelHeight()
    {
        var height = _brushTipPanel.PreferredHeight;
        if (_brushTipPanel.Height == height) return;
        _brushTipPanel.Height = height;
    }

    private void UpdateDrawSettingsPanelHeight()
    {
        var height = _drawSettingsPanel.PreferredHeight;
        if (_drawSettingsPanel.Height == height) return;
        _drawSettingsPanel.Height = height;
    }

    private void UpdateDefaultBrushHardness()
    {
        if (!_brushShape.IsDefaultSoftRound) return;
        _brushShape = BrushShape.CreateSoftRound(_brushTipPanel.Hardness);
        _brushTipPanel.SetBrushShape(_brushShape);
        RefreshInteractionCursorAtPointer();
    }

    private void UpdateBrushStrokeSettings()
    {
        _drawSettings.BrushFrequency = _brushTipPanel.Frequency;
        _drawSettings.BrushContinuous = _brushTipPanel.Continuous;
        _drawSettings.PressureBrushSmoothing = _brushTipPanel.PressureSmoothing;
        _drawSettings.NotifyChanged();
    }

    private void UpdateMixingBrushSettings()
    {
        _drawSettings.MixingBrushSettings = _mixingBrushSettingsPanel.Settings;
        _drawSettings.NotifyChanged();
    }

    private void UpdateBrushTipSize()
    {
        if (!IsBrushTool(_tool) && _tool != ToolMode.Eraser) return;
        var sizePoints = _brushTipPanel.SizePoints;
        if (_tool == ToolMode.PressureBrush) _pressureBrushSizePoints = sizePoints;
        else if (IsBrushTool(_tool)) _brushStrokeWidthPoints = sizePoints;
        else _eraserStrokeWidthPoints = sizePoints;
        _materialEditor.SetMaterial(_materialEditor.Fill, _materialEditor.Stroke, sizePoints, _materialEditor.Opacity);
        RefreshInteractionCursorAtPointer();
    }

    private float ActiveBrushTipSizePoints() => _tool == ToolMode.Eraser
        ? _eraserStrokeWidthPoints
        : _tool == ToolMode.PressureBrush ? _pressureBrushSizePoints : _brushStrokeWidthPoints;

    private void SyncBrushTipSettings()
    {
        _brushTipPanel.SetBrushPresets(_tool, _applicationSettings.BrushPresets);
        _brushTipPanel.SetPressureMode(_tool == ToolMode.PressureBrush, _drawSettings.PressureBrushOptions);
        _brushTipPanel.SetBrushStrokeSettings(
            _drawSettings.BrushFrequency,
            _drawSettings.BrushContinuous,
            ActiveBrushTipSizePoints(),
            _drawSettings.PressureBrushSmoothing);
    }

    private void SaveBrushPreset()
    {
        if (!_brushTipPanel.TryCommitSize()) return;
        if (!DrawingObjectNameDialog.TryAsk(this, "Save current brush as preset", "Brush preset name", "",
                out var name, "Save")) return;
        if (_applicationSettings.BrushPresets.Any(preset => preset.Settings?.Tool == _tool
                && string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            ModernMessageDialog.Show(this, UiLocalization.T("A brush preset with that name already exists."),
                UiLocalization.T("Brush presets"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var tip = _tool == ToolMode.PressureBrush ? null : new BrushTipPreset(
            _brushShape.Name, _brushShape.IsDefaultSoftRound, _brushShape.TraditionalTipKind,
            _brushShape.TraditionalWidthPercent, _brushShape.TraditionalDirectionDegrees,
            _brushShape.Hardness, _brushShape.CopyImportedMask());
        var settings = new BrushPresetSettings(_tool, tip, _drawSettings.BrushFrequency, _drawSettings.BrushContinuous,
            _drawSettings.PressureBrushSmoothing,
            _tool == ToolMode.PressureBrush ? _drawSettings.PressureBrushOptions : null,
            _tool == ToolMode.MixingBrush ? _drawSettings.MixingBrushSettings : null);
        var preset = new BrushPreset(name, decimal.Round((decimal)_brushTipPanel.SizePoints, 1), settings);
        PersistBrushPresets([.. _applicationSettings.BrushPresets, preset]);
    }

    private void ApplyBrushPreset(BrushPreset preset)
    {
        var settings = preset.Settings;
        if (settings is not null && settings.Tool != _tool) return;
        if (settings?.Tip is { } tip)
        {
            var shape = tip.Mask is { } mask ? BrushShape.RestoreImportedMask(tip.Name, mask)
                : tip.SoftRound ? BrushShape.CreateSoftRound(tip.Hardness)
                : BrushShape.CreateTraditionalBrush(tip.Kind, Math.Clamp(tip.WidthPercent, 25, 400), tip.DirectionDegrees);
            if (shape is null)
            {
                ModernMessageDialog.Show(this, UiLocalization.T("The saved brush tip could not be loaded."),
                    UiLocalization.T("Brush presets"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _brushShape = shape;
            _brushTipPanel.SetBrushShape(shape);
            _drawSettings.BrushFrequency = settings.Frequency;
            _drawSettings.BrushContinuous = settings.Continuous;
            _drawSettings.PressureBrushSmoothing = settings.Smoothing;
        }
        if (settings?.Pressure is { } pressure)
        {
            _drawSettings.PressureBrushOptions = pressure.Clamped();
            _brushTipPanel.SetPressureMode(true, _drawSettings.PressureBrushOptions);
        }
        if (settings?.Mixing is { } mixing)
        {
            _drawSettings.MixingBrushSettings = mixing;
            _mixingBrushSettingsPanel.SetSettings(_drawSettings.MixingBrushSettings);
        }
        _brushTipPanel.SetBrushStrokeSettings(_drawSettings.BrushFrequency, _drawSettings.BrushContinuous,
            (float)preset.SizePoints, _drawSettings.PressureBrushSmoothing);
        UpdateBrushTipSize();
        _drawSettings.NotifyChanged();
        _brushTipPanel.SetAppliedPreset(preset);
    }

    private void PersistBrushPresets(BrushPreset[] presets)
    {
        var settings = _applicationSettings with { BrushPresets = presets };
        if (!ApplicationSettingsStore.TrySave(settings))
        {
            ModernMessageDialog.Show(this,
                UiLocalization.T("The settings could not be saved. See the latest log file for details."),
                UiLocalization.T("Settings"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _applicationSettings = settings;
        _brushTipPanel.SetBrushPresets(_tool, presets);
    }

    private void ApplyToolStrokeWidth(ToolMode tool)
    {
        float? width = tool switch
        {
            ToolMode.PressureBrush => _pressureBrushSizePoints,
            ToolMode.Pencil => _pencilStrokeWidthPoints,
            ToolMode.Eraser => _eraserStrokeWidthPoints,
            _ when IsStandardStrokeTool(tool) => _standardStrokeWidthPoints,
            _ when IsBrushTool(tool) => _brushStrokeWidthPoints,
            _ => null
        };
        if (width is null || Math.Abs(_materialEditor.StrokeWidth - width.Value) < 0.001f) return;

        _materialEditor.SetMaterial(_materialEditor.Fill, _materialEditor.Stroke, width.Value, _materialEditor.Opacity);
    }

    private void ApplyToolCursor()
    {
        if (CanvasNavigationFeedbackSuspended && !_spacePanHeld) return;
        if (ApplyTemporaryCanvasPanCursor())
        {
            ClearShotFramingFeedback();
            _stage.SetSceneLightGizmoHover(SceneLightGizmoHandleHit.None);
            return;
        }
        var screen = _stage.PointToClient(Cursor.Position);
        if (_stage.ClientRectangle.Contains(screen) && UpdateShotFramingGizmoCursor(screen)) return;
        if (IsShotDirectorContext())
        {
            _stage.SetSceneLightGizmoHover(SceneLightGizmoHandleHit.None);
            _stage.SetSpatialTransformHover(SpatialTransformHandleHit.None);
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = _tool == ToolMode.Hand
                ? EngineCursor(ArrowCursorFeedback.Move)
                : SelectionToolCursor();
            return;
        }
        if (_stage.ClientRectangle.Contains(screen) && UpdateSceneLightGizmoCursor(screen)) return;
        if (_stage.ClientRectangle.Contains(screen) && UpdateSpatialTransformCursor(screen)) return;
        if (IsLassoTool(_tool))
        {
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
            return;
        }
        if (IsSceneReferenceView() && !IsProjectedScene2DTransformView())
        {
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = _tool == ToolMode.Hand
                ? EngineCursor(ArrowCursorFeedback.Move)
                : SelectionToolCursor();
            return;
        }
        if (_altEyedropperHeld && IsAltEyedropperTool(_tool))
        {
            // The temporary eyedropper is only a stage pointer mode; it never changes the tool
            // highlight or the workspace tool list, so the cursor has to say so explicitly.
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
            return;
        }
        if (_tool == ToolMode.Text)
        {
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Caret);
            return;
        }
        if (_tool == ToolMode.Line)
        {
            UpdateLineCursor(screen);
            return;
        }
        if (IsBrushTool(_tool) || _tool == ToolMode.Eraser)
        {
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
            return;
        }

        if (_tool == ToolMode.Fill)
        {
            if (EffectiveStageTool() == ToolMode.Eyedropper)
            {
                _stage.ClearFillToolCursor();
                ClearFillHoverPreview();
                _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
                return;
            }
            _stage.ClearBrushTipCursor();
            if (_stage.ClientRectangle.Contains(screen))
            {
                _stage.SetFillToolCursor(screen, ActiveColor());
                UpdateFillHoverPreview(screen);
            }
            else
            {
                _stage.ClearFillToolCursor();
                ClearFillHoverPreview();
                _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
            }
            return;
        }

        if (_tool is ToolMode.InkBottle or ToolMode.Eyedropper or ToolMode.Gradient or ToolMode.SnapPoint
            or ToolMode.BlockPaint or ToolMode.BlockErase)
        {
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
            return;
        }

        _stage.ClearBrushTipCursor();
        _stage.ClearFillToolCursor();
        ClearFillHoverPreview();
        if (IsSelectionArrow(_tool))
        {
            ApplySelectionArrowCursor(ArrowCursorFeedback.None);
            return;
        }
        _stage.Cursor = IsDrawingTool(_tool)
            ? EngineCursor(ArrowCursorFeedback.Crosshair)
            : _tool == ToolMode.Hand ? EngineCursor(ArrowCursorFeedback.Move) : SelectionToolCursor();
    }

    private Cursor EngineCursor(ArrowCursorFeedback feedback) =>
        _stage.SelectionArrowCursorFor(false, feedback);

    private Cursor SelectionToolCursor() => _stage.SelectionArrowCursorFor(
        _tool == ToolMode.Select, StageControl.SelectionArrowCursorFeedback.None);

    private void UpdateLineCursor(Point screen)
    {
        _stage.ClearFillToolCursor();
        ClearFillHoverPreview();
        _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
        if (!_stage.ClientRectangle.Contains(screen))
        {
            _stage.ClearBrushTipCursor();
            return;
        }
        if (_startWorld is not null) return;
        var point = _stage.ScreenToWorld(screen);
        var snapped = TryGetLineToolEndpoint(point, out var endpoint);
        _stage.SetLineCursor(snapped ? endpoint : point, ActiveStrokeUnits(), snapped);
    }

    private void UpdateInteractionCursor(Point screen)
    {
        RefreshSelectionArrowFeedback();
        if (_transientViewNavigationActive && _lastMouse is null) return;
        if (ApplyTemporaryCanvasPanCursor())
        {
            ClearShotFramingFeedback();
            _stage.SetSceneLightGizmoHover(SceneLightGizmoHandleHit.None);
            _stage.SetSpatialTransformHover(SpatialTransformHandleHit.None);
            return;
        }
        if (_viewPanning || _viewZooming || _viewOrbiting || _viewReferencePanning || _viewReferenceZooming)
        {
            ClearShotFramingFeedback();
            _stage.SetSceneLightGizmoHover(SceneLightGizmoHandleHit.None);
            _stage.SetSpatialTransformHover(SpatialTransformHandleHit.None);
            if (!_viewZooming) _stage.ClearBrushTipCursor();
            return;
        }

        if (_tool is ToolMode.ObjectSelect or ToolMode.Select or ToolMode.Transform
            && _motionTrackEnabled && _stage.MotionTrackVisible
            && (_motionTrackDragSession is not null
                || _lastMouse is null
                    && (_tool != ToolMode.Transform || _stage.HitTestTransformHandle(screen) == TransformHandleKind.None)
                    && _stage.HitTestMotionTrackAnchor(screen) >= 0))
        {
            var frame = _stage.HitTestMotionTrackAnchor(screen);
            var moving = _motionTrackDragSession is not null || _motionTrackSelectedFrames.Contains(frame);
            if (IsSelectionArrow(_tool)) ApplySelectionArrowCursor(moving ? ArrowCursorFeedback.Move : ArrowCursorFeedback.None);
            else _stage.Cursor = moving
                ? EngineCursor(ArrowCursorFeedback.Move)
                : EngineCursor(ArrowCursorFeedback.None);
            return;
        }

        if (IsSelectionArrow(_tool))
        {
            if (_marqueeSelecting)
            {
                ApplySelectionArrowCursor(ArrowCursorFeedback.None);
                return;
            }
            if (_movingMultiSelection || _lastMouse is null && CanMoveMultiSelectionAt(screen))
            {
                _stage.ClearHoveredLineElement();
                ClearFillHoverPreview();
                ApplySelectionArrowCursor(ArrowCursorFeedback.Move);
                return;
            }
            if (_fillEdgeDetachPending.HasValue || _fillEdgeDetachMoving.HasValue)
            {
                ApplySelectionArrowCursor(ArrowCursorFeedback.Move);
                return;
            }
            if (_cornerDragSession is not null || _lineBranchDragSession is not null)
            {
                ApplySelectionArrowCursor(ArrowCursorFeedback.Node);
                return;
            }
            if (_arcDragSession is not null || _fillEdgePreSelect.HasValue
                || _fillEdgeNoUiArc.HasValue)
            {
                ApplySelectionArrowCursor(ArrowCursorFeedback.Bend);
                return;
            }
            if (_fillEdgeBezierEditSession is { } edgeSession)
            {
                if (edgeSession.Handle == EditHandleKind.None) ApplySelectionArrowCursor(ArrowCursorFeedback.Bend);
                else ApplySelectionArrowHandleCursor(edgeSession.Handle);
                return;
            }
            if (_fillEdgeBezierArmedSession is { } armedSession)
            {
                if (armedSession.Handle == EditHandleKind.None) ApplySelectionArrowCursor(ArrowCursorFeedback.Bend);
                else ApplySelectionArrowHandleCursor(armedSession.Handle);
                return;
            }
            if (_activeHandle != EditHandleKind.None)
            {
                ApplySelectionArrowHandleCursor(_activeHandle);
                return;
            }
            if (_stage.Capture && _selectedObject >= 0 && _startWorld is not null && _selectedStart is not null
                && !_marqueeSelecting && !_forceMarqueeOnPointerDown
                && !_pendingClickSelection.IsValid)
            {
                ApplySelectionArrowCursor(ArrowCursorFeedback.Move);
                return;
            }
        }

        if (UpdateShotFramingGizmoCursor(screen)) return;
        if (IsShotDirectorContext())
        {
            _stage.SetSceneLightGizmoHover(SceneLightGizmoHandleHit.None);
            _stage.SetSpatialTransformHover(SpatialTransformHandleHit.None);
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = _tool == ToolMode.Hand
                ? EngineCursor(ArrowCursorFeedback.Move)
                : SelectionToolCursor();
            return;
        }
        if (UpdateSceneLightGizmoCursor(screen)) return;
        if (UpdateSpatialTransformCursor(screen)) return;
        if (IsLassoTool(_tool))
        {
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
            return;
        }
        if (IsSceneReferenceView()
            && !(_tool is ToolMode.Transform or ToolMode.Distort && IsProjectedScene2DTransformView()))
        {
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = _tool == ToolMode.Hand
                ? EngineCursor(ArrowCursorFeedback.Move)
                : SelectionToolCursor();
            return;
        }

        if (_tool == ToolMode.Text)
        {
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Caret);
            return;
        }

        if (_tool == ToolMode.SnapPoint)
        {
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            UpdateSnapPointHover(screen);
            return;
        }

        if (_tool == ToolMode.Line)
        {
            UpdateLineCursor(screen);
            return;
        }
        if (IsBrushTool(_tool) || _tool == ToolMode.Eraser)
        {
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            if (_tool == ToolMode.Eraser && _drawSettings.PointEraser) _stage.ClearBrushTipCursor();
            else _stage.SetBrushTipCursor(screen, ActiveBrushShape(), ActiveStrokeUnits(), _tool == ToolMode.Eraser);
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
            return;
        }

        _stage.ClearBrushTipCursor();

        if (_tool == ToolMode.Fill)
        {
            if (EffectiveStageTool() == ToolMode.Eyedropper)
            {
                _stage.ClearFillToolCursor();
                ClearFillHoverPreview();
                _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
                return;
            }
            _stage.SetFillToolCursor(screen, ActiveColor());
            UpdateFillHoverPreview(screen);
            return;
        }

        if (_tool == ToolMode.InkBottle)
        {
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
            return;
        }

        if (_tool == ToolMode.Eyedropper)
        {
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = EngineCursor(ArrowCursorFeedback.Crosshair);
            return;
        }

        if (_tool == ToolMode.Gradient)
        {
            _stage.ClearFillToolCursor();
            ClearFillHoverPreview();
            _stage.Cursor = _stage.HitTestGradientOverlay(screen).Kind == GradientHandleKind.None
                ? EngineCursor(ArrowCursorFeedback.Crosshair)
                : EngineCursor(ArrowCursorFeedback.Move);
            return;
        }

        _stage.ClearFillToolCursor();

        // A whole-bitmap drag has already claimed the pointer. Testing the
        // artwork again here can rebuild the hit index invalidated by the move.
        if (UsesObjectSelection && _activeHandle == EditHandleKind.None
            && _stage.SelectionMoveFeedbackActive && _selectedMoveStarts.Count == 1
            && (uint)_selectedObject < _scene.ObjectCount && _scene.ShapeKind[_selectedObject] == ShapeKind.Bitmap)
        {
            ClearFillHoverPreview();
            ApplySelectionArrowCursor(ArrowCursorFeedback.Move);
            return;
        }

        if (_stage.ObjectArrowEndpoint is not null && UsesSelectionGeometryEditing && _lastMouse is null)
        {
            ClearFillHoverPreview();
            ApplySelectionArrowCursor(ArrowCursorFeedback.Node);
            return;
        }

        if (TryGetObjectArrowMoveTarget(screen, out _))
        {
            ClearFillHoverPreview();
            ApplySelectionArrowCursor(ArrowCursorFeedback.Move);
            return;
        }

        if (UsesSelectionGeometryEditing)
        {
            if (_activeHandle is EditHandleKind.LineStart or EditHandleKind.LineEnd
                || _stage.HitTestHoveredLineHandle(screen) is EditHandleKind.LineStart or EditHandleKind.LineEnd)
            {
                ClearFillHoverPreview();
                ApplySelectionArrowCursor(ArrowCursorFeedback.Node);
                return;
            }

            var fillEdgeHit = _stage.HitTestFillEdgeBezierOverlay(screen);
            var lineHit = fillEdgeHit.IsValid && fillEdgeHit.Handle == EditHandleKind.None
                ? _scene.HitTestElement(_stage.ScreenToWorld(screen), _frame, SelectionToleranceWorld())
                : DrawingElementHit.None;
            if (FillEdgeOverlayOwnsPointer(fillEdgeHit, IsSelectableLineHit(lineHit)))
            {
                ClearFillHoverPreview();
                var targetObject = _stage.FillEdgeBezierOverlayTargetObject;
                var bodyCanMove = fillEdgeHit.Handle == EditHandleKind.None
                    && (uint)targetObject < _scene.ObjectCount
                    && _scene.HasStroke(targetObject)
                    && TryGetFillEdgeBezierOverlayPiece(fillEdgeHit.PartIndex, out var piece)
                    && !_scene.IsBoundarySegmentDetached(targetObject, piece.SourcePartIndex);
                if (fillEdgeHit.Handle != EditHandleKind.None) ApplySelectionArrowHandleCursor(fillEdgeHit.Handle);
                else ApplySelectionArrowCursor(IsControlPressed() ? ArrowCursorFeedback.Insert
                    : bodyCanMove ? ArrowCursorFeedback.Move : ArrowCursorFeedback.Bend);
                return;
            }
        }

        if (!IsScene3DView() && IsSelectionArrow(_tool) && EnumerateEditableInstances().Any())
        {
            var world = _stage.ScreenToWorld(screen);
            var localHit = !IsEditableDrawingContext()
                ? DrawingElementHit.None
                : _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
            var localObjectHasPriority = localHit.IsValid
                && _scene.IsObjectSelectable(localHit.Key.ObjectIndex, _frame);
            if (!localObjectHasPriority)
            {
                var moving = _sceneInstanceMoveActive
                    || TryResolveSceneInstanceAt(world, out _);
                ApplySelectionArrowCursor(moving ? ArrowCursorFeedback.Move : ArrowCursorFeedback.None);
                return;
            }
        }

        if (_tool == ToolMode.Distort)
        {
            if (_distortVisualHandleActive
                || _stage.TryHitTestDistortVisualHandle(screen, out _))
            {
                _stage.Cursor = _stage.SelectionArrowCursorFor(false, ArrowCursorFeedback.Move);
                return;
            }

            var handle = _activeTransformHandle != TransformHandleKind.None
                ? _activeTransformHandle
                : _stage.HitTestDistortHandle(screen);
            _stage.Cursor = CursorForTransformHandle(handle);
            return;
        }

        if (_tool == ToolMode.Transform)
        {
            var handle = _movingMultiSelection ? TransformHandleKind.Move
                : _activeTransformHandle != TransformHandleKind.None ? _activeTransformHandle
                : _marqueeSelecting ? TransformHandleKind.None
                : SelectionTransformHandle(screen);
            var adding = handle == TransformHandleKind.None && IsShiftPressed()
                && !IsControlPressed() && !IsAltPressed() && !IsBlockSceneLayerEditing()
                && !(_motionTrackEnabled && _stage.MotionTrackVisible);
            _stage.Cursor = adding
                ? _stage.SelectionArrowCursorFor(false, ArrowCursorFeedback.Insert)
                : CursorForTransformHandle(handle);
            return;
        }

        if (UsesSelectionGeometryEditing)
        {
            var handle = _activeHandle != EditHandleKind.None
                ? _activeHandle
                : _stage.HitTestHoveredLineHandle(screen);
            if (handle == EditHandleKind.None && _selectedObject >= 0)
            {
                handle = _stage.HitTestHandle(screen, _selectedObject);
            }

            var world = _stage.ScreenToWorld(screen);
            var hit = handle == EditHandleKind.None
                ? _scene.HitTestElement(world, _frame, SelectionToleranceWorld())
                : DrawingElementHit.None;
            var selectedBody = hit.IsValid
                && _scene.IsObjectSelectable(hit.Key.ObjectIndex, _frame)
                && (_selectedElements.Any(selected => selected.Key == hit.Key)
                    || _selectedElements.Count == 0 && _selectedObjects.Contains(hit.Key.ObjectIndex));
            if (handle != EditHandleKind.None) ApplySelectionArrowHandleCursor(handle);
            else if (IsControlPressed() && CanInsertSelectionArrowCorner(hit, world))
                ApplySelectionArrowCursor(ArrowCursorFeedback.Insert);
            else ApplySelectionArrowCursor(selectedBody ? ArrowCursorFeedback.Move
                : !IsShiftPressed() && !IsControlPressed()
                    && (IsArrowArcDragHit(hit)
                        || IsEditableDrawingContext() && !IsScene3DView()
                            && TryResolveUnselectedFillEdgeCandidate(screen, out _, out _))
                    ? ArrowCursorFeedback.Bend : ArrowCursorFeedback.None);
            return;
        }

        ApplyToolCursor();
    }

    private void RefreshInteractionCursorAtPointer()
    {
        var screen = _stage.PointToClient(Cursor.Position);
        if (_stage.ClientRectangle.Contains(screen)) UpdateInteractionCursor(screen);
        else
        {
            _stage.SetSceneLightGizmoHover(SceneLightGizmoHandleHit.None);
            _stage.SetSpatialTransformHover(SpatialTransformHandleHit.None);
            ApplyToolCursor();
        }
    }

    private void UpdateFillHoverPreview(Point screen)
    {
        if (_tool != ToolMode.Fill || CanvasNavigationFeedbackSuspended
            || !IsEditableDrawingContext() || IsScene3DView())
        {
            ClearFillHoverPreview();
            return;
        }

        var world = _stage.ScreenToWorld(screen);
        var color = ActiveColor();
        if (ReferenceEquals(_fillHoverPreviewScene, _scene)
            && _fillHoverPreviewRevision == _scene.GeometryRevision
            && _fillHoverPreviewFrame == _frame
            && _fillHoverPreviewContours.Length > 0
            && PointInFillPreview(world, _fillHoverPreviewContours))
        {
            _stage.SetFillPreview(_fillHoverPreviewContours, color);
            return;
        }

        PointF[][] contours;
        var fillHit = _scene.HitTestFillElement(world, _frame, SelectionToleranceWorld());
        var hit = fillHit.IsValid ? fillHit : _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
        if (hit.IsValid && hit.Key.Kind == DrawingElementKind.Fill)
        {
            contours = _scene.GetFillPartContours(hit, _frame);
        }
        else if (!_scene.TryGetClosedStrokeFillRegion(world, _frame, out contours))
        {
            ClearFillHoverPreview();
            return;
        }

        if (contours.Length == 0)
        {
            ClearFillHoverPreview();
            return;
        }

        _fillHoverPreviewContours = contours;
        _fillHoverPreviewScene = _scene;
        _fillHoverPreviewRevision = _scene.GeometryRevision;
        _fillHoverPreviewFrame = _frame;
        _stage.SetFillPreview(contours, color);
    }

    private void ClearFillHoverPreview()
    {
        _fillHoverPreviewContours = [];
        _fillHoverPreviewScene = null;
        _fillHoverPreviewRevision = -1;
        _fillHoverPreviewFrame = -1;
        _stage.ClearFillPreview();
    }

    private static bool PointInFillPreview(PointF point, IReadOnlyList<PointF[]> contours)
    {
        var inside = false;
        foreach (var contour in contours)
        {
            if (contour.Length < 3) continue;
            if (PointOnFillPreviewBoundary(point, contour)) return true;
            if (PointInFillPreviewContour(point, contour)) inside = !inside;
        }

        return inside;
    }

    private static bool PointInFillPreviewContour(PointF point, IReadOnlyList<PointF> contour)
    {
        var inside = false;
        for (int index = 0, previous = contour.Count - 1; index < contour.Count; previous = index++)
        {
            var currentPoint = contour[index];
            var previousPoint = contour[previous];
            if ((currentPoint.Y > point.Y) == (previousPoint.Y > point.Y)) continue;
            var denominator = previousPoint.Y - currentPoint.Y;
            if (Math.Abs(denominator) < 0.0001f) continue;
            var crossingX = (previousPoint.X - currentPoint.X) * (point.Y - currentPoint.Y) / denominator + currentPoint.X;
            if (point.X < crossingX) inside = !inside;
        }

        return inside;
    }

    private static bool PointOnFillPreviewBoundary(PointF point, IReadOnlyList<PointF> contour)
    {
        for (var index = 0; index < contour.Count; index++)
        {
            var start = contour[index];
            var end = contour[(index + 1) % contour.Count];
            var dx = end.X - start.X;
            var dy = end.Y - start.Y;
            var lengthSquared = dx * dx + dy * dy;
            if (lengthSquared <= 0.0001f) continue;
            var parameter = Math.Clamp(((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared, 0f, 1f);
            var closest = new PointF(start.X + dx * parameter, start.Y + dy * parameter);
            var distanceX = point.X - closest.X;
            var distanceY = point.Y - closest.Y;
            if (distanceX * distanceX + distanceY * distanceY <= 0.75f * 0.75f) return true;
        }

        return false;
    }

    private Cursor CursorForTransformHandle(TransformHandleKind handle)
    {
        var feedback = handle switch
        {
            TransformHandleKind.TopLeft or TransformHandleKind.BottomRight => ArrowCursorFeedback.ScaleDiagonalDown,
            TransformHandleKind.TopRight or TransformHandleKind.BottomLeft => ArrowCursorFeedback.ScaleDiagonalUp,
            TransformHandleKind.Top or TransformHandleKind.Bottom => ArrowCursorFeedback.ScaleVertical,
            TransformHandleKind.Left or TransformHandleKind.Right => ArrowCursorFeedback.ScaleHorizontal,
            TransformHandleKind.Move => ArrowCursorFeedback.Move,
            TransformHandleKind.Focus => ArrowCursorFeedback.TransformPivot,
            _ when IsRotationHandle(handle) => ArrowCursorFeedback.TransformRotate,
            _ when IsSkewHandle(handle) => ArrowCursorFeedback.TransformSkew,
            _ => ArrowCursorFeedback.None
        };
        return _stage.SelectionArrowCursorFor(false, feedback, _stage.TransformCursorDegrees(handle));
    }

    private Cursor CursorForEditHandle(EditHandleKind handle)
    {
        var feedback = handle switch
        {
            EditHandleKind.BoundsTopLeft or EditHandleKind.BoundsBottomRight => ArrowCursorFeedback.ScaleDiagonalDown,
            EditHandleKind.BoundsTopRight or EditHandleKind.BoundsBottomLeft => ArrowCursorFeedback.ScaleDiagonalUp,
            EditHandleKind.TextAreaLeft or EditHandleKind.TextAreaRight => ArrowCursorFeedback.ScaleHorizontal,
            EditHandleKind.LineStart or EditHandleKind.LineEnd => ArrowCursorFeedback.Node,
            EditHandleKind.BezierControl or EditHandleKind.BezierControl2 => ArrowCursorFeedback.Bend,
            _ => ArrowCursorFeedback.None
        };
        return EngineCursor(feedback);
    }

    private void ApplyShapeSettings(ShapeSettingsState state)
    {
        if (state.Shape == ShapeKind.Polygon) _drawSettings.PolygonSides = state.VertexCount;
        else if (state.Shape == ShapeKind.Star) _drawSettings.StarPoints = state.VertexCount;
        _drawSettings.NotifyChanged();
    }

    private void HookEvents()
    {
        HookSceneOpticsEvents();
        _workspaceTabs.SelectedViewChanged += (_, e) =>
        {
            ShowWorkspace(e.SelectedView);
            if (e.SelectedView == WorkspaceView.SceneEditor) ScheduleCanvasSetupPrompt();
        };
        Shown += (_, _) => ScheduleCanvasSetupPrompt();
        _workspaceTabs.ShotPageRequested += (_, _) =>
        {
            _timeline.SetActiveTabGroup(AnimationTimeline.ShotTabGroupId);
            // Opening the shot page is an explicit camera-work action.
            RevealInspectorCategory(InspectorCategory.Camera, "shot page");
        };
        _workspaceTabs.WorldGridOpacityChanged += (_, _) => _stage.WorldGridOpacity = _workspaceTabs.WorldGridOpacity / 100f;
        _workspaceTabs.RulerMenuRequested += (sender, _) => { if (sender is Control anchor) _stage.ShowRulerMenu(anchor); };
        _workspaceTabs.SetRulerButtonVisible(!_stage.RulersVisible);
        _stage.RulerVisibilityChanged += (_, _) =>
        {
            _workspaceTabs.SetRulerButtonVisible(!_stage.RulersVisible);
            if (_workspaceNavigationMerged) _stageMetrics.PerformLayout();
        };
        _stage.RulerGuidesChanged += (_, _) => SetProjectDirty(true);
        _workspaceTabs.WorldGridTypeChanged += (_, _) => _stage.WorldGridType = _workspaceTabs.WorldGridType;
        _brushTipPanel.PressureOptionsChanged += (_, _) =>
        {
            _drawSettings.PressureBrushOptions = _brushTipPanel.PressureOptions.Clamped();
            _drawSettings.NotifyChanged();
            RefreshInteractionCursorAtPointer();
        };
        _brushTipPanel.ImportRequested += (_, _) => ImportBrushTip();
        _brushTipPanel.SoftRoundRequested += (_, _) => RestoreDefaultBrushTip();
        _brushTipPanel.TraditionalBrushRequested += (_, _) => SelectTraditionalBrushTip();
        _brushTipPanel.FrequencyChanged += (_, _) => UpdateBrushStrokeSettings();
        _brushTipPanel.ContinuousChanged += (_, _) => UpdateBrushStrokeSettings();
        _brushTipPanel.HardnessChanged += (_, _) => UpdateDefaultBrushHardness();
        _brushTipPanel.TraditionalSettingsChanged += (_, _) => UpdateTraditionalBrushSettings();
        _brushTipPanel.PreferredHeightChanged += (_, _) => UpdateBrushTipPanelHeight();
        _drawSettingsPanel.PreferredHeightChanged += (_, _) => UpdateDrawSettingsPanelHeight();
        _brushTipPanel.PressureSmoothingChanged += (_, _) => UpdateBrushStrokeSettings();
        _brushTipPanel.BrushSizeChanged += (_, _) => UpdateBrushTipSize();
        _brushTipPanel.SetBrushPresets(_tool, _applicationSettings.BrushPresets);
        _brushTipPanel.SavePresetRequested += (_, _) => SaveBrushPreset();
        _brushTipPanel.ApplyPresetRequested += (_, preset) => ApplyBrushPreset(preset);
        _brushTipPanel.DeletePresetRequested += (_, preset) => PersistBrushPresets(
            _applicationSettings.BrushPresets.Where(item => !ReferenceEquals(item, preset)).ToArray());
        _mixingBrushSettingsPanel.SettingsChanged += (_, _) => UpdateMixingBrushSettings();
        _textSettingsPanel.SettingsChanged += (_, _) => ApplyTextSettingsChange();
        _textSettingsPanel.AlignmentSelected += alignment => ApplyTextSettingsChange(alignment);
        _textSettingsPanel.ContentChanged += (_, _) => ApplyTextPanelContent();
        HookTextDraftResize();
        _textEditor.TextChanged += (_, _) => UpdateTextDraftFromEditor();
        _textEditor.SelectionChanged += (_, _) => RefreshTextDraftSelection();
        _textEditor.KeyDown += (_, e) =>
        {
            if (HandleTextEditKey(e.KeyData))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        _timeline.FrameSelectionChanged += (_, _) => SynchronizeSelectionFromTimelineFrames();
        _timeline.CurrentFrameChanged += (_, _) =>
        {
            UpdateTimelineFrameStatus();
            if (_syncingFrame) return;
            StopPlayback();
            _stage.SetShotMonitorScrubbing(_timeline.IsScrubbingPlayhead && _shotPreviewOverlay.GpuPreviewActive);
            var applied = SetFrame(_timeline.CurrentFrame,
                refreshScenePanels: !_timeline.IsScrubbingPlayhead);
            if (applied && _timeline.IsScrubbingPlayhead) QueuePlayheadScrubPaint();
        };
        _timeline.PlayheadScrubCompleted += (_, _) =>
        {
            if (IsDisposed || Disposing) return;
            _stage.SetShotMonitorScrubbing(false);
            if (!IsSceneBuildingContext()) return;
            if (IsSceneDrawingContext()) _stage.HeldBlockScrubFrame = null;
            _hierarchyPanel.BindScene(_scene);
        };
        _timeline.ActiveLayerChanged += (_, _) =>
        {
            if (_timeline.Context is SceneBlockChunkTimeline)
            {
                RefreshNativeExtensionChunkOutline();
                RefreshNativeExtensionInspector();
                RefreshStageLayerContentHighlight();
                return;
            }
            if (!CommitTextEdit()) return;
            var cameraSelected = IsSceneBuildingContext()
                && SynchronizeSceneShotSelectionFromTimeline();
            RefreshIntegratedShotPresentation();
            if (IsSceneBuildingContext()
                && !cameraSelected
                && !SynchronizeSceneLightSelectionFromTimeline())
            {
                ClearSceneOpticsLightSelection();
                HandleSceneLayerEditingContextChanged(preserveTimelineBinding: true);
            }
            MarkProjectDirty();
            if (_tool is ToolMode.Transform or ToolMode.Distort) SelectCurrentBlockSceneLayerContents();
            if (_lastDrawingToolsBlocked != DrawingToolsBlocked()) RefreshToolButtons();
            RefreshLayerBlendModePanel();
            UpdateInspectorForTimelineLayerChange();
            RefreshStageLayerContentHighlight();
            _stage.Invalidate();
        };
        _timeline.LayerVisibilityChanged += (_, _) =>
        {
            MarkProjectDirty();
            if (IsSceneBuildingContext()) RebuildSceneComposition();
            else RebuildDrawingObjectUnderlay();
            ClearInactiveSelection();
            UpdateInspector();
            _stage.Invalidate();
        };
        _timeline.AddLayerRequested += (_, _) => AddTimelineLayer();
        _timeline.TabGroupEditStarting += (_, _) => BeginTimelineTabGroupEdit();
        _timeline.ActiveTabGroupChanged += (_, _) => HandleShotTabGroupChanged();
        _timeline.TabGroupEditCompleted += (_, _) => CompleteTimelineTabGroupEdit();
        _timeline.AddFolderLayerRequested += (_, _) => AddTimelineFolderLayer();
        _timeline.AddMaskLayerRequested += (_, _) => AddTimelineMaskLayer();
        _timeline.MoveLayerOutOfMaskRequested += (_, _) => MoveTimelineLayerOutOfMask();
        _timeline.FrameWidthCommitted += (_, _) => PersistTimelineFrameWidth();
        _timeline.FrameHeightCommitted += (_, _) => PersistTimelineFrameHeight();
        _timeline.PlaybackRequested += (_, _) => TogglePlayback();
        _workspaceTabs.PostModeChanged += enabled =>
        {
            if (enabled && (_timeline.Context is not SceneDefinition || IsSymbolEditing))
            {
                _workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
                ShowDubbingEditorContextHint();
                return;
            }
            SetPostWorkspace(enabled);
        };
        _timeline.PostCamera = () =>
        {
            var scene = ActiveScene();
            if (scene?.FindShot(_activeShotId) is { } active && IsSceneShotAllowed(active)) return active;
            return scene?.Shots.FirstOrDefault(IsSceneShotAllowed);
        };
        _timeline.AudioRequested += HandleAudioRequest;
        _timeline.AudioClipEdited += MoveTimelineAudioClip;
        _timeline.AudioFilesDropped += ImportDroppedAudio;
        _timeline.LoopPlaybackRequested += (_, _) => _playbackSettings.LoopPlayback = !_playbackSettings.LoopPlayback;
        _timeline.LoopRangeRequested += (_, range) => _playbackSettings.SetFrameRange(range.Start, range.End);
        _timeline.LoopPlayback = _playbackSettings.LoopPlayback;
        _timeline.AutoKeyframeChanged += (_, _) => PersistTimelineAutoKeyframe();
        _timeline.SelectedTweenChanged += (_, _) =>
        {
            if (TryResolveSelectedTimelineTween(out var target))
            {
                var category = target.SceneDefinition?.FindShot(target.Track.TargetId) is not null
                    ? InspectorCategory.Camera : InspectorCategory.None;
                if (category == InspectorCategory.None) _inspectorToolContextActive = false;
                RevealInspectorCategory(category, "timeline tween selected");
            }
            UpdateInspector();
            RefreshTweenCurveInspector();
        };
        _timeline.CommandRequested += (_, e) => HandleTimelineCommand(e.Command, e.Cells);
        _timeline.FrameTransformRequested += (_, e) => TransformTimelineFrames(e);
        _timeline.LayerMoveRequested += (_, e) => MoveTimelineLayer(
            e.TrackId,
            e.TargetTrackId,
            e.Placement,
            e.MoveOutOfMask);
        InitializeTimelineParenting();
        _timeline.RemoveLayersRequested += (_, _) => RemoveTimelineLayers();
        _timeline.LayerRenameRequested += (_, _) => RenameTimelineLayer();
        _timeline.LayerColorRequested += (_, _) => ChooseTimelineLayerColor();
        _timeline.LayerLockRequested += (_, _) => ToggleTimelineLayerLock();
        _timeline.SoloUnlockRequested += (_, _) => SoloUnlockSelectedTimelineLayers();
        _timeline.LayerOutlineRequested += (_, _) => ToggleTimelineLayerOutline();
        _timeline.AllLayerVisibilityRequested += (_, _) => ToggleAllTimelineLayerVisibility();
        _timeline.AllLayerLocksRequested += (_, _) => ToggleAllTimelineLayerLocks();
        _timeline.AllLayerOutlinesRequested += (_, _) => ToggleAllTimelineLayerOutlines();
        _timeline.OnionSkinToggleRequested += (_, _) => ToggleTimelineOnionSkin();
        _timeline.MotionTrackToggleRequested += (_, _) => ToggleTimelineMotionTrack();
        _timeline.MotionTrackRangeChanged += (_, e) => SetMotionTrackRange(e.FirstFrame, e.LastFrame);
        _timeline.OnionSkinRangeChanged += (_, e) => SetTimelineOnionSkinRange(e.PreviousFrames, e.NextFrames);
        _timeline.OnionSkinRangeInteractionStarted += (_, _) => BeginTimelineOnionSkinRangeEdit();
        _timeline.OnionSkinRangeInteractionCompleted += (_, _) => CompleteTimelineOnionSkinRangeEdit();
        _timeline.OnionSkinRangeInteractionCanceled += (_, _) => CancelTimelineOnionSkinRangeEdit();
        _tweenCurveEditorPanel.InteractionStarted += (_, _) => BeginTweenCurveEdit();
        _tweenCurveEditorPanel.CurveCommitted += (_, e) => ApplyTweenCurve(e.Anchors);
        _tweenCurveEditorPanel.InteractionCompleted += (_, _) => CompleteTweenCurveEdit();
        _tweenCurveEditorPanel.InteractionCanceled += (_, _) => CancelTweenCurveEdit();
        _layerBlendModePanel.BlendModeChanged += (_, e) => ApplySelectedLayerBlendMode(e.BlendMode);
        _sceneEditorPanel.AddSceneRequested += (_, _) => AddScene();
        _sceneEditorPanel.AddSceneInstanceRequested += (_, _) => AddSceneInstanceFromActiveDrawingObject();
        _sceneEditorPanel.SceneSelectionChanged += (_, e) => SelectScene(e.Index);
        _sceneEditorPanel.SceneRenameRequested += (_, e) => RenameSceneFromPanel(e.Index);
        _sceneEditorPanel.SceneDeleteRequested += (_, e) => DeleteSceneFromPanel(e.Index);
        _sceneEditorPanel.SceneInstanceSelected += (_, e) => SelectInstanceFromScenePanel(e.InstanceId);
        _sceneEditorPanel.DrawingObjectOpenRequested += (_, e) => OpenDrawingObjectEditor(e.DrawingObjectId);
        _libraryVaultPanel.DrawingObjectOpenRequested += (_, e) => OpenDrawingObjectEditor(e.DrawingObjectId);
        _libraryVaultPanel.BlockChunkOpenRequested += OpenVaultBlockChunk;
        _libraryVaultPanel.DrawingObjectRenameRequested += (_, e) => RenameDrawingObject(e.DrawingObjectId);
        _libraryVaultPanel.DrawingObjectDuplicateRequested += (_, e) => DuplicateDrawingObject(e.DrawingObjectId);
        _libraryVaultPanel.DrawingObjectDeleteRequested += (_, e) => DeleteDrawingObject(e.DrawingObjectId);
        _libraryVaultPanel.DrawingObjectSvgExportRequested += (_, e) => ExportDrawingObjectSvg(e.DrawingObjectId);
        _libraryVaultPanel.DrawingObjectSymbolExportRequested += (_, e) => ExportDrawingObjectSymbolPackage(e.DrawingObjectId);
        _libraryVaultPanel.DrawingObjectSymbolImportRequested += (_, e) => ImportDrawingObjectSymbolPackages(e.FileNames);
        _libraryVaultPanel.DrawingObjectAssetTagsRequested += (_, e) => EditDrawingObjectAssetTags(e.DrawingObjectId);
        _libraryVaultPanel.DrawingObjectAssetTagAssignmentRequested += (_, e) =>
            SetDrawingObjectAssetTagAssignment(e.DrawingObjectId, e.TagId, e.Assigned);
        _libraryVaultPanel.ExternalSvgAssetAddRequested += (_, _) => AddExternalSvgAssetLink();
        _libraryVaultPanel.ExternalSvgAssetFilesDropped += (_, e) => AddExternalSvgAssetLinksFromFiles(e.FileNames);
        _libraryVaultPanel.ExternalSvgAssetUseRequested += (_, e) => UseExternalSvgAssetLink(e.AssetId);
        _libraryVaultPanel.ExternalSvgAssetRelocateRequested += (_, e) => RelocateExternalSvgAssetLink(e.AssetId);
        _libraryVaultPanel.ExternalSvgAssetDeleteRequested += (_, e) => DeleteExternalSvgAssetLink(e.AssetId);
        _libraryVaultPanel.ExternalSvgAssetUpdateRequested += (_, e) => UpdateSvgAssetFromSource(e.AssetId);
        _libraryVaultPanel.ExternalSvgAssetDuplicateRequested += (_, e) => DuplicateSharedAsset(e.AssetId, svg: true);
        _libraryVaultPanel.SetExternalSvgAssetAvailabilityProvider(asset =>
            ResolveExternalSvgAssetPath(asset) is not null);
        _libraryVaultPanel.ImageAssetAddRequested += (_, _) => ImportImageAsset();
        _libraryVaultPanel.ImageAssetFilesDropped += (_, e) => ImportImageAssetsFromFiles(e.FileNames);
        _libraryVaultPanel.ImageAssetPlaceRequested += (_, e) => PlaceImageAsset(e.AssetId);
        _libraryVaultPanel.ImageAssetImportSettingsRequested += (_, e) => EditImageAssetImportSettings(e.AssetId);
        _libraryVaultPanel.ImageAssetRelinkRequested += (_, e) => RelinkImageAsset(e.AssetId);
        _libraryVaultPanel.ImageAssetDeleteRequested += (_, e) => DeleteImageAsset(e.AssetId);
        _libraryVaultPanel.ImageAssetUpdateRequested += (_, e) => UpdateImageAssetFromSource(e.AssetId);
        _libraryVaultPanel.ImageAssetDuplicateRequested += (_, e) => DuplicateSharedAsset(e.AssetId, svg: false);
        _libraryVaultPanel.AssetFolderDeleteRequested += (_, e) => DeleteAssetFolderFromPanel(e.FolderId);
        _libraryVaultPanel.ImageAssetRenameRequested += (_, e) => RenameLibraryAssetFromPanel(e.AssetId, svg: false);
        _libraryVaultPanel.ExternalSvgAssetRenameRequested += (_, e) => RenameLibraryAssetFromPanel(e.AssetId, svg: true);
        _libraryVaultPanel.LibraryAssetMoveRequested += (_, e) => MoveLibraryAssetFromPanel(e.AssetId, e.TargetFolderId);
        _libraryVaultPanel.AssetBatchActionRequested += (_, e) => HandleVaultBatchAction(e);
        _libraryVaultPanel.SetImageAssetAvailabilityProvider(asset => ResolveImageAssetPath(asset) is not null);
        _libraryVaultPanel.SetImageAssetThumbnailPathProvider(ResolveImageAssetPath);
        _libraryVaultPanel.SetImageAssetPreviewProvider(asset =>
        {
            var path = ResolveImageAssetPath(asset);
            if (path is null) return null;
            try
            {
                return BitmapImageRasterizer.Decode(path, asset.ImportSettings);
            }
            catch (Exception exception) when (exception is InvalidDataException or OutOfMemoryException)
            {
                return null;
            }
        });
        _libraryVaultPanel.AssetFolderCreateRequested += (_, e) => CreateProjectAssetFolder(e.ParentFolderId);
        _libraryVaultPanel.AssetFolderRenameRequested += (_, e) => RenameProjectAssetFolder(e.FolderId);
        _libraryVaultPanel.AssetFolderDuplicateRequested += (_, e) => DuplicateProjectAssetFolder(e.FolderId);
        _libraryVaultPanel.AssetFolderMoveRequested += (_, e) => MoveProjectAssetFolder(e.AssetId, e.TargetFolderId);
        _libraryVaultPanel.DrawingObjectMoveRequested += (_, e) => MoveDrawingObjectToAssetFolder(e.AssetId, e.TargetFolderId);
        _sceneEditorPanel.SceneSettingsChanged += (_, e) => UpdateSceneSettings(e);
        _sceneDimensionButton.Click += (_, _) => ToggleSceneDimension();
        _sceneDimensionButton.MouseEnter += (_, _) => _toolTip.ShowFor(_sceneDimensionButton, "Switch scene view");
        _sceneDimensionButton.MouseLeave += (_, _) => _toolTip.HideTip();
        _sceneProjectionButton.Click += (_, _) => ToggleActiveSceneProjection();
        _sceneProjectionButton.MouseEnter += (_, _) =>
            _toolTip.ShowFor(_sceneProjectionButton, SceneProjectionButtonToolTip());
        _sceneProjectionButton.MouseLeave += (_, _) => _toolTip.HideTip();
        _topPlaybackFps.ValueChanged += (_, _) =>
        {
            if (!_updatingTopPlaybackFps) _playbackSettings.Fps = _topPlaybackFps.Value;
        };
        _playbackSettings.FpsChanged += (_, _) =>
        {
            _playbackAccumulator = 0;
            _shotPlaybackSecondsIntoFrame = 0;
            SyncTopPlaybackFps();
            _timeline.PlaybackFps = _playbackSettings.Fps;
            UpdateCanvasWorkspace();
            RefreshNativeEnvironmentInspector();
            RebuildEditableInstanceComposition();
            UpdateStatusBar();
            PersistProjectPlaybackFps();
        };
        _playbackSettings.LoopPlaybackChanged += (_, _) =>
        {
            var looping = _playbackSettings.LoopPlayback;
            if (looping && !_syncingProjectPlaybackSettings && !_loopPlaybackEnabledForProject)
            {
                _loopPlaybackEnabledForProject = true;
                var lastFrame = Math.Max(0, _timeline.Context.FrameCount - 1);
                if (_playbackSettings.StartFrame == 0 && _playbackSettings.EndFrame == lastFrame)
                {
                    const int loopFrameCount = 4;
                    var start = Math.Clamp(_frame, 0, Math.Max(0, lastFrame - (loopFrameCount - 1)));
                    var end = Math.Min(lastFrame, start + loopFrameCount - 1);
                    _playbackSettings.SetFrameRange(start, end);
                }
            }
            _timeline.LoopPlayback = looping;
            PersistProjectLoopPlayback();
        };
        _playbackSettings.FrameRangeChanged += (_, _) =>
        {
            var timelineLastFrame = Math.Max(0, _timeline.Context.FrameCount - 1);
            var clampedEnd = Math.Clamp(_playbackSettings.EndFrame, 0, timelineLastFrame);
            var clampedStart = Math.Clamp(_playbackSettings.StartFrame, 0, clampedEnd);
            if (clampedStart != _playbackSettings.StartFrame || clampedEnd != _playbackSettings.EndFrame)
            {
                _playbackSettings.SetFrameRange(clampedStart, clampedEnd);
                return;
            }

            SyncTimelineFrameRange();
            PersistProjectPlaybackRange();
        };
        _materialEditor.ContinuousEditStarted += (_, _) => BeginMaterialContinuousEdit();
        // A hand-picked fill/stroke target wins over the inspector's suggestion until the
        // selection itself changes.
        _materialEditor.EditingTargetChanged += (_, _) => _materialTargetChosenByUser = true;
        _materialEditor.ContinuousEditCompleted += (_, _) => CompleteMaterialContinuousEdit();
        _materialEditor.ContinuousEditCanceled += (_, _) => CancelMaterialContinuousEdit();
        _materialEditor.LineEndpointStyleChanged += (_, e) =>
        {
            if (_drawingToolPaint is not null) ApplyLineEndpointStyle(e.EndpointStyle, e.StartEndpoint);
        };
        _materialEditor.GradientChanged += (_, e) =>
        {
            // Any manual gradient edit (including disabling it) supersedes an eyedropper sample.
            _eyedropperSamplesGradient = false;
            if (_drawingToolPaint is not null || IsTextEditActive()) ApplyGradientToSelection(e);
        };
        _drawingObjectInstancePanel.PlaybackSettingsChanged += (_, e) =>
            ApplyDrawingObjectPlaybackSettings(e);
        _drawingObjectInstancePanel.PlaybackInteractionStarted += (_, _) => BeginInstanceAppearanceEdit();
        _drawingObjectInstancePanel.AnchorInteractionStarted += (_, _) => BeginAnchorEdit();
        _drawingObjectInstancePanel.AnchorInteractionCompleted += (_, _) => CompleteAnchorEdit();
        _drawingObjectInstancePanel.AnchorInteractionCanceled += (_, _) => CancelAnchorEdit();
        _drawingObjectInstancePanel.PlaybackInteractionCompleted += (_, _) => CompleteInstanceAppearanceEdit();
        _drawingObjectInstancePanel.PlaybackInteractionCanceled += (_, _) => CancelInstanceAppearanceEdit();
        _drawingObjectInstancePanel.AnchorChanged += (_, e) =>
            ApplySelectedDrawingObjectAnchor(e.Anchor);
        _drawingObjectInstancePanel.AppearanceInteractionStarted += (_, _) =>
            BeginInstanceAppearanceEdit();
        _drawingObjectInstancePanel.AppearanceChanged += (_, e) =>
            ApplySelectedDrawingObjectAppearance(e);
        _drawingObjectInstancePanel.AppearanceInteractionCompleted += (_, _) =>
            CompleteInstanceAppearanceEdit();
        _drawingObjectInstancePanel.AppearanceInteractionCanceled += (_, _) =>
            CancelInstanceAppearanceEdit();
        _drawingObjectInstancePanel.FiltersPanel.InteractionStarted += (_, _) => BeginInstanceAppearanceEdit();
        _drawingObjectInstancePanel.FiltersPanel.FiltersChanged += (_, e) => ApplySelectedDrawingObjectFilters(e);
        _drawingObjectInstancePanel.ColorEffectChanged += (_, e) => ApplySelectedDrawingObjectFilters(e);
        _drawingObjectInstancePanel.BlendModeChanged += (_, e) => ApplySelectedDrawingObjectBlendMode(e.BlendMode);
        _drawingObjectInstancePanel.FiltersPanel.InteractionCompleted += (_, _) => CompleteInstanceAppearanceEdit();
        _drawingObjectInstancePanel.FiltersPanel.InteractionCanceled += (_, _) => CancelInstanceAppearanceEdit();
        _drawingObjectInstancePanel.RestoreOriginalSizeRequested += (_, _) =>
            RestoreSelectedDrawingObjectOriginalSize();
        _materialEditor.MaterialChanged += (_, e) =>
        {
            if (!IsEditableDrawingContext() && !IsTextEditActive()) return;
            if (e.FillChanged || e.ApplyAll) _eyedropperSamplesGradient = false;
            if (ApplyMaterialToTextDraft(e)) return;
            if (_drawingToolPaint is null)
            {
                if (e.StrokeWidthChanged)
                {
                    if (_tool == ToolMode.Pencil) _pencilStrokeWidthPoints = e.StrokeWidth;
                    else if (_tool == ToolMode.PressureBrush) _pressureBrushSizePoints = e.StrokeWidth;
                    else if (IsBrushTool(_tool)) _brushStrokeWidthPoints = e.StrokeWidth;
                    else if (_tool == ToolMode.Eraser) _eraserStrokeWidthPoints = e.StrokeWidth;
                    else if (IsStandardStrokeTool(_tool)) _standardStrokeWidthPoints = e.StrokeWidth;
                }
                if (IsBrushTool(_tool) || _tool == ToolMode.Eraser) SyncBrushTipSettings();
                return;
            }

            if (_selectedElements.Count > 0)
            {
                ApplyMaterialToSelectedElements(e, VectorUnits.StrokePointsToUnits(e.StrokeWidth));
                return;
            }

            if (_selectedObjects.Count > 1)
            {
                ApplyMaterialToSelectedObjects(e, VectorUnits.StrokePointsToUnits(e.StrokeWidth));
                return;
            }

            if (_selectedObject >= 0 && _selectedObject < _scene.ObjectCount)
            {
                var strokeUnits = VectorUnits.StrokePointsToUnits(e.StrokeWidth);
                var selectedKind = _selectedElement.IsValid && _selectedElement.Key.ObjectIndex == _selectedObject
                    ? _selectedElement.Key.Kind
                    : DrawingElementKind.None;
                if (!MaterialChangeAffectsSelection(_selectedObject, selectedKind, e, strokeUnits)) return;
                var snapshot = CreateMaterialUndoSnapshot();
                var editedObject = _selectedObject;
                var hierarchyChanged = false;
                if (selectedKind != DrawingElementKind.None)
                {
                    var selectedElement = _selectedElement;
                    var materialized = IsWidthOnlyChange(e)
                        ? _scene.MaterializeStrokeWidthTargets([selectedElement.Key], _frame)
                        : _scene.MaterializeSelectedParts([selectedElement.Key], _frame);
                    if (!materialized.Success || materialized.Parts.Length != 1)
                    {
                        RestoreCanvasMutationSnapshot(snapshot);
                        return;
                    }

                    var materializedHit = materialized.Changed
                        ? new DrawingElementHit(materialized.Parts[0].Result, -1, 0, 1)
                        : selectedElement;
                    SetSelection(materializedHit);
                    editedObject = materializedHit.Key.ObjectIndex;
                    hierarchyChanged = materialized.Changed;
                }

                var geometryChanged = false;
                var shape = _scene.ShapeKind[editedObject];
                if (selectedKind == DrawingElementKind.Fill)
                {
                    _scene.Argb[editedObject] = TargetFillArgb(editedObject, e);
                    _scene.DisableLinearGradient(editedObject);
                    if (_scene.Stroke[editedObject] != 0)
                    {
                        _scene.Stroke[editedObject] = 0;
                        geometryChanged = true;
                    }

                    hierarchyChanged |= MergeSelectedFillsAfterMaterialChange();
                }
                else if (selectedKind is DrawingElementKind.Stroke or DrawingElementKind.BoundaryStroke)
                {
                    if (e.ApplyAll || e.StrokeChanged || e.OpacityChanged)
                    {
                        var color = TargetStrokeColor(editedObject, e);
                        _scene.Argb[editedObject] = Color.FromArgb(0, color).ToArgb();
                        _scene.StrokeArgb[editedObject] = color.ToArgb();
                    }

                    if (e.ApplyAll || e.StrokeWidthChanged)
                    {
                        var targetStrokeUnits = TargetStrokeUnits(editedObject, e, strokeUnits);
                        if (Math.Abs(_scene.Stroke[editedObject] - targetStrokeUnits) > 0.001f)
                        {
                            if (IsFreehandShape(shape))
                            {
                                _scene.UpdateFreehandStrokeWidth(editedObject, targetStrokeUnits, rebuildGeometryIndex: false);
                            }
                            else
                            {
                                _scene.Stroke[editedObject] = targetStrokeUnits;
                                if (shape == ShapeKind.Line)
                                    _scene.Height[editedObject] = Math.Max(VectorUnits.FromPixels(3), targetStrokeUnits + VectorUnits.FromPixels(2));
                            }

                            geometryChanged = true;
                        }
                    }
                }
                else
                {
                    ApplyMaterialToWholeObject(editedObject, e, strokeUnits, out geometryChanged);
                    if ((e.ApplyAll || e.FillChanged || e.OpacityChanged) && IsFillShape(shape))
                    {
                        hierarchyChanged |= MergeSelectedFillsAfterMaterialChange();
                    }
                }

                if (geometryChanged) _scene.RebuildGeometryIndex();
                if (!IsWidthOnlyChange(e)) hierarchyChanged |= MergeCompatibleLinesAfterMaterialChange();
                PushMaterialUndoSnapshot(snapshot);
                RefreshHierarchyAfterMaterialChange(hierarchyChanged);
                RefreshInspectorAfterMaterialChange();
                _stage.Invalidate();
            }
        };
        _hierarchyPanel.ObjectNameResolver = index =>
        {
            if (_scene.TryGetBitmapObjectData(index, out var bitmap))
                return _project.FindImageAsset(bitmap.ImageAssetId)?.Name ?? "";
            if (_scene.TryGetImportedSvgAssetId(index, out var svgId))
                return _project.FindExternalSvgAsset(svgId)?.Name ?? "";
            return "";
        };
        _hierarchyPanel.HierarchySelectionChanged += (_, e) =>
        {
            if (_spatialTransformKeyboardActive) CancelSpatialTransformKeyboard();
            if (!CommitTextEdit()) return;
            if (e.Kind == HierarchyNodeKind.Layer && e.Index >= 0 && e.Index < _scene.LayerCount)
            {
                _scene.ActiveLayer = e.Index;
                RefreshLayers();
                _timeline.SelectModelActiveTrack();
                UpdateInspector();
            }
            else if (e.Kind == HierarchyNodeKind.Object && e.Index >= 0 && e.Index < _scene.ObjectCount)
            {
                SetSelection(e.Index);
                RequestObjectInspectorForSelection();
                UpdateInspector();
                _stage.Invalidate();
            }
        };
        _hierarchyPanel.HierarchyFocusRequested += (_, e) => HandleHierarchyFocusRequested(e);
        _drawSettings.Changed += (_, _) =>
        {
            SyncBrushTipSettings();
            SyncEraserOptions();
            UpdateShapeSettingsPanelPresentation();
            UpdateToolInspectorSummary();
            if (_drawSettings.ShapeKind == _lastSettingsShape) return;
            _lastSettingsShape = _drawSettings.ShapeKind;
            if (ToolModeForShape(_drawSettings.ShapeKind) is { } tool)
            {
                if (CanActivateTool(tool)) _tool = tool;
                if (IsShapeTool(tool))
                {
                    _activeShapeTool = tool;
                    HideLineToolFlyout();
                }
                else if (IsLineTool(tool))
                {
                    _activeLineTool = tool;
                    HideShapeToolFlyout();
                }
                else HideToolFlyouts();
                UpdatePencilSettingsPanelPresentation();
                UpdateShapeSettingsPanelPresentation();
                RefreshToolButtons();
                UpdateToolInspectorSummary();
            }
        };

        _stage.MouseWheel += StageMouseWheel;
        _viewNavigationIdleTimer.Tick += (_, _) => TickViewNavigationIdle();
        _stage.FrameRendered += StageFrameRendered;
        _stage.ViewChanged += (_, _) =>
        {
            if (!IsTextEditActive()) return;
            _textEditor.BeginVisualUpdate();
            try
            {
                UpdateTextEditorPresentation();
            }
            finally { _textEditor.EndVisualUpdate(); }
        };
        _stage.PenPointerInput += StagePenPointerInput;
        HookReferenceCameraKeyboardNavigation();
        _stage.MouseDown += StageMouseDown;
        _stage.MouseDoubleClick += StageMouseDoubleClick;
        _stage.MouseMove += StageMouseMove;
        _stage.MouseLeave += (_, _) =>
        {
            _pendingHoverScreen = null;
            if (!_stage.Capture) ResetSmartSnapping();
            _stage.SetMotionTrackHover(-1);
            ClearMotionTrackHoverHint();
            ClearShotFramingFeedback();
            _stage.SetSceneLightGizmoHover(SceneLightGizmoHandleHit.None);
            _stage.SetSpatialTransformHover(SpatialTransformHandleHit.None);
            _stage.ClearHoveredLineElement();
            if (!_stage.Capture) _stage.ClearPenAnchorGuides();
            _stage.ClearBrushTipCursor();
            _stage.ClearFillToolCursor();
            HandleNativeExtensionStagePointerLeave();
            ClearFillHoverPreview();
            if (!_stage.Capture) ApplyToolCursor();
        };
        _stage.MouseUp += StageMouseUp;
        _stage.MouseCaptureChanged += StageMouseCaptureChanged;
        _stage.DragEnter += StageDragEnter;
        _stage.DragOver += StageDragOver;
        _stage.DragLeave += StageDragLeave;
        _stage.DragDrop += StageDragDrop;
        Deactivate += (_, _) =>
        {
            EndCanvasRotation(cancel: true);
            CancelStageNumericTransform();
            EndTransientViewNavigation(restoreFeedback: false);
            CancelReferenceCameraRightLook();
            CancelReferenceCameraKeyboardNavigation();
            CommitTextEdit();
            HideBrushColorPalette();
            if (_spatialTransformKeyboardActive) CancelSpatialTransformKeyboard();
            else FinishLostPointerCapture();
            CancelTemporaryCanvasPan();
            CancelTemporaryEyedropper();
            ClearShotFramingFeedback();
        };
    }

    private void Generate()
    {
        if (IsSceneCompositionContext())
        {
            AppLog.Info("Stress generation is disabled for non-drawable scene compositions.");
            return;
        }

        AppLog.Info("Generating stress scene");
        Cursor = Cursors.WaitCursor;
        try
        {
            _scene.Generate(1000, 100000, 100000000);
            MarkProjectDirty();
            ResetEditHistory();
            _playbackSettings.SetFrameRange(0, _scene.FrameCount - 1);
            SyncTimelineFrameRange();
            SetFrame(0);
            ClearSelection();
            RefreshLayers();
            _hierarchyPanel.BindScene(_scene);
            _sceneEditorPanel.BindProject(_scenes, _activeSceneIndex, _drawingObjects);
            _stage.ResetDefaultView();
            UpdateInspector();
            UpdateStatusBar();
            AppLog.Info($"Stress scene generated. Layers: {_scene.LayerCount}, Objects: {_scene.ObjectCount}, Atoms: {_scene.VirtualAtomCount}");
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to generate stress scene", ex);
            throw;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void CreateNewProject()
    {
        AppLog.Info("Creating new empty project");
        _projectPackagePath = "";
        _sceneViewDimensions.Clear();
        var project = VectorProject.CreateEmpty();
        project.Name = UiLocalization.T("Untitled Project");
        AssignProjectDocument(project, "", dirty: false);
        _libraryVaultPanel.BindProject(_project, () => _frame);
        _sceneEditStage.CreateEmpty();
        _drawingObjectUnderlayStage.CreateEmpty();
        _sceneCompositionResult = SceneCompositionResult.Empty;
        _drawingObjectUnderlayResult = SceneCompositionResult.Empty;
        _activeSceneIndex = 0;
        _activeDrawingObjectIndex = 0;
        _frame = 0;
        _scene = _drawingObjects[0].Scene;
        ResetEditHistory();
        BuildDrawingObjectTabs();
        ShowWorkspace(_workspaceTabs.SelectedView);
        _stage.ResetDefaultView();
        SetProjectDirty(false);
        AppLog.Info("New empty project created with one empty symbol");
    }

    private void CreateNewProjectFromCommand()
    {
        if (!CommitTextEdit()) return;
        AddProjectTab();
        CreateNewProject();
    }

    private void OpenProjectFromDialog()
    {
        if (!CommitTextEdit()) return;

        var projects = $"*{ProjectPackageStore.PackageExtension};*{ProjectVaultStore.ProjectExtension}";
        const string flash = "*.fla;*.xfl;DOMDocument.xml;manifest.json";
        using var dialog = new OpenFileDialog
        {
            Title = UiLocalization.T("Open"),
            Filter = $"{UiLocalization.T("Supported files")}|{projects};{flash}|" +
                $"{UiLocalization.T("Vector 2D Project")} ({projects})|{projects}|" +
                $"Flash / Animate ({flash})|{flash}|{UiLocalization.T("All files")} (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        var initialDirectory = !string.IsNullOrWhiteSpace(_projectPackagePath)
            ? Path.GetDirectoryName(_projectPackagePath)
            : !string.IsNullOrWhiteSpace(_projectManifestPath)
                ? Path.GetDirectoryName(_projectManifestPath)
                : "";
        if (!string.IsNullOrWhiteSpace(initialDirectory)) dialog.InitialDirectory = initialDirectory;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var name = Path.GetFileName(dialog.FileName);
        if (name.EndsWith(".fla", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".xfl", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("DOMDocument.xml", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
        {
            // Flash imports run in the background with progress and cancellation in the status bar.
            DismissHelloPage();
            _ = ImportFlashProjectAsync(dialog.FileName, animationOnly: false);
            return;
        }
        OpenProjectFile(dialog.FileName);
    }

    /// <summary>
    /// 应用启动或单实例激活时打开命令行/管道传入的工程路径。
    /// </summary>
    internal void OpenStartupProject(string path, bool replaceInitialTab = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!CommitTextEdit()) return;
        OpenProjectFile(path, replaceInitialTab);
    }

    private bool _openingProjectFile;

    private void OpenProjectFile(string fileName, bool replaceInitialTab = false)
    {
        if (_openingProjectFile) return;

        _openingProjectFile = true;
        Cursor = Cursors.WaitCursor;
        try
        {
            var fullPath = Path.GetFullPath(fileName);
            var openIndex = FindOpenProjectTab(fullPath, includeActive: true);
            if (openIndex >= 0)
            {
                SelectProjectTab(openIndex);
                return;
            }
            SessionBreadcrumbs.Record("Project", $"Opening {fullPath}");
            VectorProject? project = null;
            string manifestPath = fullPath;
            string packagePath = "";
            Exception? loadError = null;
            using (var progress = new FlashImportProgressDialog(openingProject: true))
            {
                progress.Shown += async (_, _) =>
                {
                    try
                    {
                        if (ProjectPackageStore.IsPackagePath(fullPath))
                        {
                            var loaded = await Task.Run(() => ProjectPackageStore.OpenPackage(fullPath, progress));
                            project = loaded.Project;
                            manifestPath = loaded.ManifestPath;
                            packagePath = fullPath;
                        }
                        else project = await Task.Run(() => ProjectVaultStore.Load(fullPath, progress));
                    }
                    catch (Exception exception) { loadError = exception; }
                    finally { progress.Complete(); }
                };
                progress.ShowDialog(this);
                if (progress.CancellationRequested) return;
            }
            if (loadError is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(loadError).Throw();
            if (project is null) throw new InvalidDataException("The project loader returned no document.");

            if ((replaceInitialTab || _helloPage is not null) && !_restoredSession && _projectTabs.Count == 1
                && !_projectDirty && string.IsNullOrEmpty(ActiveProjectCaption.Path)) FinishProjectTabInteraction();
            else AddProjectTab();
            LoadProjectDocument(project, manifestPath);
            _projectPackagePath = packagePath;
            UpdateProjectTitle();
            RememberProject(fullPath);
            DismissHelloPage();
            AppLog.Info($"Opened project: {fullPath}");
        }
        catch (Exception ex)
        {
            AppLog.Error($"Unable to open project: {fileName}", ex);
            ShowProjectFileError("The project could not be opened.", ex);
        }
        finally
        {
            _openingProjectFile = false;
            Cursor = Cursors.Default;
        }
    }

    private bool SaveProject()
    {
        if (!CommitTextEdit()) return false;
        if (!string.IsNullOrWhiteSpace(_projectPackagePath))
        {
            return SaveProjectPackageTo(_projectPackagePath);
        }

        return string.IsNullOrWhiteSpace(_projectManifestPath)
            ? SaveProjectAs()
            : SaveProjectTo(_projectManifestPath);
    }

    private bool SaveProjectAs()
    {
        if (!CommitTextEdit()) return false;
        using var dialog = new SaveFileDialog
        {
            Title = UiLocalization.T("Save Project As"),
            Filter = $"{UiLocalization.T("Vector 2D Project Package")} (*{ProjectPackageStore.PackageExtension})|*{ProjectPackageStore.PackageExtension}|{UiLocalization.T("Vector 2D Project Folder")} (*{ProjectVaultStore.ProjectExtension})|*{ProjectVaultStore.ProjectExtension}",
            DefaultExt = ProjectPackageStore.PackageExtension.TrimStart('.'),
            AddExtension = false,
            OverwritePrompt = true,
            FilterIndex = 1,
            FileName = ProjectVaultStore.SafeProjectFileName(_project.Name) + ProjectPackageStore.PackageExtension,
            InitialDirectory = !string.IsNullOrWhiteSpace(_projectPackagePath)
                ? Path.GetDirectoryName(_projectPackagePath) ?? ""
                : !string.IsNullOrWhiteSpace(_projectManifestPath)
                    ? Path.GetDirectoryName(_projectManifestPath) ?? ""
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;

        var usePackage = dialog.FilterIndex == 1;
        var requiredExtension = usePackage
            ? ProjectPackageStore.PackageExtension
            : ProjectVaultStore.ProjectExtension;
        var targetPath = dialog.FileName;
        if (!string.Equals(Path.GetExtension(targetPath), requiredExtension, StringComparison.OrdinalIgnoreCase))
        {
            targetPath = Path.ChangeExtension(targetPath, requiredExtension.TrimStart('.'));
            // 对话框只按用户实际输入的文件名做了覆盖确认，补扩展名后需再确认一次。
            if (File.Exists(targetPath)
                && ModernMessageDialog.Show(
                    this,
                    UiLocalization.T("A file with this name already exists. Replace it?"),
                    UiLocalization.T("Save Project As"),
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Warning) != DialogResult.OK)
            {
                return false;
            }
        }

        return usePackage
            ? SaveProjectPackageTo(targetPath)
            : SaveFolderProjectAs(targetPath);
    }

    // 「另存为开发模式」：保持旧的另存为行为，保存为传统文件夹工程
    // （.v2dProject + .Vault + .TimeLine），便于直接查看和编辑工程目录内的文件。
    private bool SaveProjectAsDevelopmentFolder()
    {
        if (!CommitTextEdit()) return false;
        using var dialog = new SaveFileDialog
        {
            Title = UiLocalization.T("Save Project As Development Folder"),
            Filter = $"{UiLocalization.T("Vector 2D Project Folder")} (*{ProjectVaultStore.ProjectExtension})|*{ProjectVaultStore.ProjectExtension}",
            DefaultExt = ProjectVaultStore.ProjectExtension.TrimStart('.'),
            AddExtension = true,
            OverwritePrompt = true,
            // 单文件容器模式下工作区清单固定叫 Project.v2dProject，此时默认用工程名。
            FileName = string.IsNullOrWhiteSpace(_projectPackagePath) && !string.IsNullOrWhiteSpace(_projectManifestPath)
                ? Path.GetFileName(_projectManifestPath)
                : ProjectVaultStore.SafeProjectFileName(_project.Name) + ProjectVaultStore.ProjectExtension,
            InitialDirectory = !string.IsNullOrWhiteSpace(_projectPackagePath)
                ? Path.GetDirectoryName(_projectPackagePath) ?? ""
                : !string.IsNullOrWhiteSpace(_projectManifestPath)
                    ? Path.GetDirectoryName(_projectManifestPath) ?? ""
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
        return SaveFolderProjectAs(dialog.FileName);
    }

    private bool SaveFolderProjectAs(string manifestPath)
    {
        if (!SaveProjectTo(manifestPath)) return false;
        _projectPackagePath = "";
        UpdateProjectTitle();
        return true;
    }

    private bool SaveProjectTo(string manifestPath)
    {
        Cursor = Cursors.WaitCursor;
        try
        {
            EnsureProjectDestinationAvailable(manifestPath);
            SessionBreadcrumbs.Record("Project", $"Saving {manifestPath}");
            FinishPointerInteractionForFrameChange();
            RefreshPendingSceneLightTweenMaterializations();
            _projectManifestPath = ProjectVaultStore.Save(_project, manifestPath);
            SetProjectDirty(false);
            CaptureActiveSceneOpticsSaveCheckpoint();
            AppLog.Info($"Saved project asset library: {_projectManifestPath}");
            RememberProject(_projectManifestPath);
            UpdateStatusBar();
            UpdateProjectTitle();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error($"Unable to save project: {manifestPath}", ex);
            ShowProjectFileError("The project could not be saved.", ex);
            return false;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private bool SaveProjectPackageTo(string packagePath)
    {
        Cursor = Cursors.WaitCursor;
        try
        {
            SessionBreadcrumbs.Record("Project", $"Saving package {packagePath}");
            FinishPointerInteractionForFrameChange();
            RefreshPendingSceneLightTweenMaterializations();
            var fullPackagePath = Path.GetFullPath(packagePath);
            EnsureProjectDestinationAvailable(fullPackagePath);
            _projectManifestPath = ProjectPackageStore.SavePackage(_project, fullPackagePath);
            _projectPackagePath = fullPackagePath;
            SetProjectDirty(false);
            CaptureActiveSceneOpticsSaveCheckpoint();
            AppLog.Info($"Saved packaged project: {fullPackagePath}");
            RememberProject(fullPackagePath);
            UpdateStatusBar();
            UpdateProjectTitle();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error($"Unable to save project package: {packagePath}", ex);
            ShowProjectFileError("The project could not be saved.", ex);
            return false;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void LoadProjectDocument(VectorProject project, string manifestPath)
    {
        // 默认按文件夹/未保存工程处理；单文件入口会在调用后设置 _projectPackagePath。
        _projectPackagePath = "";
        _sceneViewDimensions.Clear();
        project.TrySetLoopPlayback(false);
        AssignProjectDocument(project, manifestPath, dirty: false);
        _libraryVaultPanel.BindProject(_project, () => _frame);
        _sceneEditStage.CreateEmpty();
        _drawingObjectUnderlayStage.CreateEmpty();
        _sceneCompositionResult = SceneCompositionResult.Empty;
        _drawingObjectUnderlayResult = SceneCompositionResult.Empty;
        _activeSceneIndex = 0;
        _activeDrawingObjectIndex = 0;
        _frame = 0;
        _scene = _drawingObjects[0].Scene;
        ResetEditHistory();
        BuildDrawingObjectTabs();
        ShowWorkspace(_workspaceTabs.SelectedView);
        _stage.ResetDefaultView();
        ClearSelection();
        UpdateInspector();
        UpdateStatusBar();
        SetProjectDirty(false);
    }

    private bool _loopPlaybackEnabledForProject;

    private void AssignProjectDocument(VectorProject project, string manifestPath, bool dirty)
    {
        ArgumentNullException.ThrowIfNull(project);
        CloseNativeExtensionChunk(restoreTimeline: false);
        if (IsSymbolEditing)
        {
            ClearSymbolEditingSession();
            _workspaceTabs.SelectedView = WorkspaceView.BasicDrawing;
        }
        InvalidateSceneCompositionCache();
        _project.Changed -= ProjectChanged;
        _project = project;
        _loopPlaybackEnabledForProject = project.LoopPlayback;
        ProjectTemporaryResources.Ensure(project.Id);
        foreach (var asset in project.ImageAssets) ProjectTemporaryResources.Adopt(asset.SourcePath);
        foreach (var asset in project.ExternalSvgAssets) ProjectTemporaryResources.Adopt(asset.SourcePath);
        _project.Changed += ProjectChanged;
        _projectManifestPath = manifestPath;
        _projectDirty = dirty;
        UpdateProjectTitle();
    }

    private void ProjectChanged(object? sender, EventArgs e) => MarkProjectDirty();

    private void MarkProjectDirty() => MarkProjectDirtyCore(preserveCurrentComposition: false);

    private void MarkProjectDirtyCore(bool preserveCurrentComposition)
    {
        if (!_changingCanvasSettings) _canvasSettingsRedo.Clear();
        var environmentEdit = _changingCanvasSettings && _presentedCanvasSettings is { } previous
            && ActiveScene()?.Canvas is { } current
            && (previous.BackgroundKind == SceneBackgroundKind.MinecraftEnvironment
                || current.BackgroundKind == SceneBackgroundKind.MinecraftEnvironment)
            && previous.Width == current.Width && previous.Height == current.Height;
        UpdateCanvasWorkspace();
        if (_playing) StopPlaybackCompositionPreload();
        if (environmentEdit) ClearPreparedWorkspaceFrames();
        else if (preserveCurrentComposition) InvalidateCachedSceneFrames();
        else InvalidateSceneCompositionCache();
        SetProjectDirty(true);
    }

    private void SetProjectDirty(bool dirty)
    {
        if (_projectDirty == dirty) return;
        _projectDirty = dirty;
        UpdateProjectTitle();
        if (_documentInspectorPage.Visible) UpdateDocumentInfoPanel();
    }

    private void UpdateProjectTitle()
    {
        UiLocalization.SetDataText(this, () => $"{ActiveProjectCaption.Text} - Vector 2D Animation Engine");
        RefreshProjectTabs();
    }

    private bool TryContinueAfterUnsavedChanges()
    {
        if (!_projectDirty) return true;
        var result = ModernMessageDialog.Show(
            this,
            string.Format(UiLocalization.T("Save changes to ‘{0}’ before continuing?"), ActiveProjectCaption.DisplayName),
            UiLocalization.T("Unsaved Project"),
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);
        return result switch
        {
            DialogResult.Yes => SaveProject(),
            DialogResult.No => true,
            _ => false
        };
    }

    private void ShowProjectFileError(string message, Exception error)
    {
        ModernMessageDialog.Show(
            this,
            $"{UiLocalization.T(message)}\r\n\r\n{error.Message}",
            UiLocalization.T("Project"),
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }

    private void RestoreRestartState(EditorRestartState state)
    {
        AppLog.Info("Restoring editor restart session");
        _projectPackagePath = state.ProjectPackagePath;
        AssignProjectDocument(state.Project, state.ProjectManifestPath, state.ProjectDirty);
        _libraryVaultPanel.BindProject(_project, () => _frame);
        _sceneEditStage.CreateEmpty();
        _drawingObjectUnderlayStage.CreateEmpty();
        _sceneCompositionResult = SceneCompositionResult.Empty;
        _drawingObjectUnderlayResult = SceneCompositionResult.Empty;
        _activeSceneIndex = Math.Clamp(state.ActiveSceneIndex, 0, Math.Max(0, _scenes.Count - 1));
        _activeDrawingObjectIndex = Math.Clamp(state.ActiveDrawingObjectIndex, 0, Math.Max(0, _drawingObjects.Count - 1));
        _frame = Math.Max(0, state.Frame);
        _scene = _drawingObjects[_activeDrawingObjectIndex].Scene;
        ResetEditHistory();
        BuildDrawingObjectTabs();
        _workspaceTabs.WorldGridOpacity = (int)Math.Clamp(MathF.Round(state.StageView.WorldGridOpacity * 100), 0, 100);
        _workspaceTabs.WorldGridType = state.StageView.WorldGridType;
        if (_workspaceTabs.SelectedView == state.Workspace) ShowWorkspace(state.Workspace);
        else _workspaceTabs.SelectedView = state.Workspace;
        var selected = state.SelectedObjects
            .Where(index => index >= 0 && index < _scene.ObjectCount && _scene.IsObjectActive(index, _frame))
            .ToArray();
        if (selected.Length > 0) SetSelection(selected);
        else ClearSelection();
        RestoreMotionTrackRestartState(state.MotionTrack);
        SetProjectDirty(state.ProjectDirty);
    }

    private void RestoreRestartPresentation(EditorRestartState state)
    {
        if (state.WindowState == FormWindowState.Maximized)
        {
            ApplyMaximizedBounds();
            WindowState = FormWindowState.Maximized;
        }

        UpdateWindowChromeState();
        _stage.RestoreViewState(state.StageView);
        UpdateStatusBar();
        AppLog.Info("Editor restart completed with the current project restored");
    }

    private void RequestEditorRestart()
    {
        if (_restartRequested) return;
        if (!CommitTextEdit()) return;
        StopPlayback();
        FinishPointerInteractionForFrameChange();
        HideToolFlyouts();
        var state = CaptureEditorRestartState();

        if (IsModuleHotReloadEnabled())
        {
            var stateSaved = EditorRestartStore.TrySave(state);
            if (stateSaved && LauncherShutdownSignal.RequestEditorRestart())
            {
                _restartRequested = true;
                AppLog.Info("Editor process restart requested; preserving the current project for the new process");
                ProcessRestartRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            EditorRestartStore.DeletePending();
        }

        var handler = RestartRequested;
        if (handler is null) return;
        _restartRequested = true;
        AppLog.Info("Editor window restart requested; preserving the current project in memory");
        handler(this, new EditorRestartRequestedEventArgs(state));
    }

    private EditorRestartState CaptureEditorRestartState()
        => CaptureActiveProjectState() with
        {
            InactiveProjects = _projectTabs.OfType<ProjectTabSession>().Select(tab => tab.State).ToArray(),
            ActiveProjectIndex = _activeProjectTabIndex
        };

    private EditorRestartState CaptureActiveProjectState()
    {
        var restartWindowState = NormalizeRestartWindowState(WindowState);
        var restartWindowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        return new EditorRestartState
        {
            Project = _project,
            ProjectManifestPath = _projectManifestPath,
            ProjectPackagePath = _projectPackagePath,
            ProjectDirty = _projectDirty,
            ActiveSceneIndex = _activeSceneIndex,
            ActiveDrawingObjectIndex = _activeDrawingObjectIndex,
            Workspace = _workspaceTabs.SelectedView,
            Frame = _frame,
            SelectedObjects = _selectedObjects.ToArray(),
            MotionTrack = CaptureMotionTrackRestartState(),
            StageView = _stage.CaptureViewState(),
            WindowBounds = restartWindowBounds,
            WindowState = restartWindowState
        };
    }

    internal EditorRestartState CaptureEditorRestartStateForRecovery() => CaptureEditorRestartState();

    private static string RestartEditorToolTip() => IsModuleHotReloadEnabled()
        ? "Restart the editor process, apply pending code changes, and preserve the current project"
        : "Restart editor and preserve the current project";

    private void ResetEditHistory()
    {
        _scenePanelHistories.Clear();
        ResetUndoHistory();
    }

    private void ResetUndoHistory()
    {
        _scenePanelHistories.Clear();
        _documentRedo.Clear();
        _canvasSettingsUndo.Clear();
        _canvasSettingsRedo.Clear();
        ResetCanvasUndoHistory();
        _sceneTimelineUndoStack.Clear();
        _sharedAssetUndoStack.Clear();
        _symbolDeletionUndo.Clear();
        _panelCommandUndo.Clear();
    }

    private void ResetCanvasUndoHistory()
    {
        if (!_replayingDocumentHistory) _documentRedo.Clear();
        _undoStack.Clear();
        _undoCapturedForPointerEdit = false;
        _pointerUndoSnapshot = null;
        _pointerUndoSnapshotWithSharedGeometry = null;
        _marqueeMaterializationSession = null;
    }

    private void RefreshLayers()
    {
        _timeline.RefreshTimeline();
        RefreshShotDirector();
        RefreshStageLayerContentHighlight();
    }

    private void Tick()
    {
        var measuredElapsed = Math.Max(0.001, _clock.Elapsed.TotalSeconds);
        var elapsed = _playing
            ? Math.Min(measuredElapsed, MaxFrameSeconds)
            : Math.Min(measuredElapsed, 1.0);
        _clock.Restart();

        if (_playing)
        {
            var updateCount = _updateBatcher.Consume(elapsed);
            TracePlaybackDiagnostic(
                $"tick_begin elapsed={elapsed:0.0000} updates={updateCount} frame={_frame}");
            if (updateCount > 0)
            {
                _updatesThisSample += UpdateSimulation(updateCount, _updateBatcher.StepSeconds);
            }
            TracePlaybackDiagnostic($"tick_end frame={_frame}");
        }
        else
        {
            _updateBatcher.Reset();
            TickWorkspacePreRender();
        }

        var metricsElapsed = _metricsClock.Elapsed.TotalSeconds;
        if (metricsElapsed >= MetricsRefreshSeconds)
        {
            var rates = CalculatePerformanceRateSample(
                _rendersThisSample,
                _updatesThisSample,
                metricsElapsed,
                _playing);
            _hasRenderRateSample = rates.HasRenderRate;
            _hasUpdateRateSample = rates.HasUpdateRate;
            _renderFps = rates.RenderFps;
            _updatesPerSecond = rates.UpdatesPerSecond;
            _rendersThisSample = 0;
            _updatesThisSample = 0;
            _metricsClock.Restart();
            UpdatePerformanceMetrics();
        }
    }

    internal static PerformanceRateSample CalculatePerformanceRateSample(
        int completedRenders,
        int processedUpdates,
        double elapsedSeconds,
        bool playing)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0)
        {
            return default;
        }

        // A completed presentation is already a valid sample. Only an empty
        // window has no render rate to report.
        var hasRenderRate = completedRenders > 0;
        var hasUpdateRate = playing && processedUpdates > 0;
        return new PerformanceRateSample(
            hasRenderRate,
            hasRenderRate ? completedRenders / elapsedSeconds : 0,
            hasUpdateRate,
            hasUpdateRate ? processedUpdates / elapsedSeconds : 0);
    }

    private int UpdateSimulation(int updateCount, double fixedDeltaSeconds)
    {
        if (!_playing || updateCount <= 0) return 0;

        var frameStep = PlaybackFrameStepSeconds(_playbackSettings.Fps);
        var (start, end) = GetActivePlaybackRange();
        var processedUpdates = updateCount;
        _playbackAccumulator += updateCount * fixedDeltaSeconds;
        var framesToAdvance = (int)(_playbackAccumulator / frameStep);
        SyncDubbingPlayback(start, end);
        if (framesToAdvance <= 0)
        {
            _shotPlaybackSecondsIntoFrame = Math.Max(_shotPlaybackSecondsIntoFrame, _playbackAccumulator);
            UpdateShotPlaybackBetweenFrames();
            return processedUpdates;
        }

        var remainder = _playbackAccumulator - framesToAdvance * frameStep;
        var currentFrame = Math.Clamp(TransportFrame, start, end);
        // Workers can finish the second frame before the first. Do not turn
        // startup latency into skipped artwork on a silent, dense vector clip.
        var firstVectorPass = _playbackCompositionPreloader is { InFirstVectorPass: true }
            && !_stage.ShotWorkspacePreviewActive
            && _timeline.Context is SceneDefinition { Dubbing.Sources.Length: 0 }
            && PlaybackCompositionPreloader.IsDenseVectorScene(_sceneEditStage);
        if (firstVectorPass) framesToAdvance = 1;
        var nextFrame = currentFrame;
        var stopAtEnd = false;
        if (_playbackSettings.LoopPlayback)
        {
            var span = Math.Max(1, end - start + 1);
            if (IsSceneBuildingContext())
                framesToAdvance = SceneLoopAdvance(framesToAdvance, span);
            nextFrame = start + (int)(((long)currentFrame - start + framesToAdvance) % span);
        }
        else
        {
            nextFrame = (int)Math.Min(end, (long)currentFrame + framesToAdvance);
            stopAtEnd = nextFrame >= end && (_dubbingMix is null || (long)currentFrame + framesToAdvance > end);
        }

        if (nextFrame == TransportFrame)
        {
            _playbackAccumulator = remainder;
            if (stopAtEnd) StopPlayback();
            else
            {
                if (_playbackSettings.LoopPlayback) SyncDubbingPlayback(start, end, restart: true);
                _shotPlaybackSecondsIntoFrame = _playbackAccumulator;
                UpdateShotPlaybackBetweenFrames();
            }
            return processedUpdates;
        }

        TracePlaybackDiagnostic(
            $"set_frame_begin current={currentFrame} next={nextFrame} updates={updateCount}");
        var previousShotTime = _shotPlaybackSecondsIntoFrame;
        var previousExposure = _stage.HeldBlockPlaybackFrame;
        _shotPlaybackSecondsIntoFrame = remainder;
        var frameApplied = SetFrame(nextFrame, invalidate: false);
        TracePlaybackDiagnostic($"set_frame_end frame={_frame}");
        // Retain overdue steps until their composition is available. Retry on
        // the next UI tick, bounding catch-up after a long preparation stall.
        var pending = PlaybackFrameDistance(TransportFrame, nextFrame, start, end);
        _playbackAccumulator = RemainingPlaybackTime(remainder, frameStep, pending);
        if (firstVectorPass && !frameApplied) _playbackAccumulator = frameStep;
        if (frameApplied)
        {
            if (_playbackSettings.LoopPlayback && (long)currentFrame + framesToAdvance - pending > end)
                SyncDubbingPlayback(start, end, restart: true);
            // Posted playback and capture messages can delay WM_PAINT for
            // the timeline even when the shot monitor is closed.
            if (IsSceneBuildingContext() || _shotPreviewOverlay.Visible)
            {
                _timeline.PresentPlaybackFrame();
                _timelineFrameStatus.Control.Update();
                // A second posted tick can otherwise replace the just-bound
                // surface before Windows dispatches the pending stage paint.
                if (firstVectorPass && _stage.ReusableVectorPlaybackScene is not null
                    && !_stage.DeferStagePaintForShotPreview)
                    _stage.Update();
                if (_shotPreviewOverlay.Visible && !(stopAtEnd && TransportFrame == end)
                    && _stage.HeldBlockPlaybackFrame is { } exposure && exposure != previousExposure
                    && _stage.ShotPreviewDrivesPlayback && _shotPreviewOverlay.GpuPreviewActive)
                    _shotPreviewDisplayClock?.RequestCompositionTick();
                if (_shotPreviewOverlay.Visible
                    && _stage.ShotPreviewMode == ShotWorkspacePreviewMode.ObserveCamera
                    && !_stage.DeferStagePaintForShotPreview
                    // A held, tinted composition can repaint its unchanged artwork from cache.
                    // A normal paint keeps the camera monitor's capture out of the playback tick.
                    && !(_stage.HeldBlockPlaybackFrame is not null && _stage.Scene.HasSymbolFilters))
                {
                    _stage.Update();
                }
            }
            if (stopAtEnd && TransportFrame == end) StopPlayback();
        }
        else
        {
            // Until the next artwork frame is ready, keep the camera clock moving only forward.
            _shotPlaybackSecondsIntoFrame = previousShotTime;
        }

        return processedUpdates;
    }

    internal static int SceneLoopAdvance(int due, int span)
    {
        // An exact number of cycles would select the already displayed frame
        // every tick. In that case use the latest distinct frame already due.
        return span > 1 && due > 0 && due % span == 0 ? due - 1 : due;
    }

    internal static double RemainingPlaybackTime(double remainder, double frameStep, int pendingFrames)
    {
        return Math.Min(Math.Max(frameStep, MaxFrameSeconds), remainder + pendingFrames * frameStep);
    }

    private void UpdateShotPlaybackBetweenFrames()
    {
        if (IsShotDirectorContext() && ActiveScene() is { } scene)
            UpdateShotFrameDisplays(scene);
    }

    private readonly bool _tracePlayback = Environment.GetEnvironmentVariable("VECTOR_BENCH_PLAYBACK_TRACE") == "1";

    private void TracePlaybackDiagnostic(string message)
    {
        if (!_tracePlayback) return;
        var sequence = Interlocked.Increment(ref _playbackDiagnosticTickCount);
        if (sequence > 500) return;
        Console.WriteLine($"playback_trace seq={sequence} {message}");
        Console.Out.Flush();
    }

    internal static double PlaybackFrameStepSeconds(decimal playbackFps)
    {
        return 1.0 / (double)Math.Max(1m, playbackFps);
    }

    private void TogglePlayback() => TogglePlaybackCore(fromEnter: false);

    private void TogglePlaybackCore(bool fromEnter)
    {
        if (_playing)
        {
            StopPlayback();
            return;
        }

        if (!CommitTextEdit()) return;
        if (_spatialTransformKeyboardActive
            || _spatialTransformPointerSession is not null
            || _spatialTransformEditSession is not null)
        {
            FinishPointerInteractionForContextChange();
        }

        var (start, end) = GetActivePlaybackRange();
        // At the end of a short clip the idle worker prepares the start of the next run.
        // Adopt it before seeking, since an editor seek clears speculative frames.
        var restartPrepared = !fromEnter && TransportFrame == end && start < end
            && !_stage.ShotWorkspacePreviewActive && _idleVectorPlayback is { Failed: false, HasPreparedStart: true }
            && _idleVectorKey is { } key && key == IdleVectorPlaybackKey() && IdleSourcesMatch(key.Scene);
        if (!restartPrepared && (TransportFrame < start || TransportFrame >= end))
            SetFrame(start);
        // A drag that still holds the mouse would commit into the document after playback starts.
        _timeline.CancelDragForPlayback();
        StartPlaybackCompositionPreload();
        if (fromEnter) BeginEnterPlaybackView();
        else _stage.SetEnterPlaybackViewSettings(null);
        _playing = true;
        _shotPlaybackPreviewOverridden = false;
        BeginPlaybackTimerResolution();
        _stage.SetReference3DPlaybackActive(active: true);
        if (restartPrepared)
        {
            if (!SetFrame(start))
            {
                StopPlaybackCompositionPreload();
                SetFrame(start);
                StartPlaybackCompositionPreload();
            }
        }
        else if (!fromEnter && !_stage.ShotWorkspacePreviewActive
            && _playbackCompositionPreloader is { HasPreparedStart: true })
            TryApplyPlaybackComposition(_frame, out _);
        if (_stage.OnionSkinScene is not null) _stage.BindOnionSkinScene(null);
        _updateBatcher.Reset();
        _playbackAccumulator = 0;
        _shotPlaybackSecondsIntoFrame = 0;
        _timer.Interval = PlaybackTimerIntervalMs;
        UpdateShotFramingGizmo();
        // Establish the playback background immediately. The composition
        // preloader may need a snapshot restore before the next frame is
        // available, but the current frame is already renderable.
        _stage.Invalidate();
        _timeline.IsPlaying = true;
        UpdateCanvasWorkspace();
        UpdateSpatialTransformPanelState();
        ResetPerformanceRateSample();
        if (_stage.ShotPreviewDrivesPlayback) _shotPreviewDisplayClock?.Capture();
        _playbackWarmupPending = !_postWorkspace && !_stage.ShotPreviewDrivesPlayback;
        if (!_playbackWarmupPending) SyncDubbingPlayback(start, end);
        _clock.Restart();
        StartPlaybackScheduler();
    }

    private void StopPlayback()
    {
        StopDubbingPlayback();
        var hadPlaybackState = _playing
            || _stage.PlaybackActive
            || _stage.Reference3DPlaybackActive
            || _stage.Reference3DOpticalInteractionPreviewActive
            || _playbackSchedulerState is not null
            || _playbackCompositionPreloader is not null
            || _playbackCompositionSceneActive;
        if (!hadPlaybackState)
        {
            StopPlaybackScheduler();
            EndPlaybackTimerResolution();
            return;
        }
        var redrawStage = _stage.ShotPreviewDrivesPlayback;
        _playing = false;
        EndEnterPlaybackView();
        StopPlaybackScheduler();
        EndPlaybackTimerResolution();
        _stage.SetReference3DPlaybackActive(active: false);
        _stage.EndReference3DOpticalInteractionPreview();
        var restoreComposition = _playbackCompositionSceneActive;
        StopPlaybackCompositionPreload();
        _updateBatcher.Reset();
        _playbackAccumulator = 0;
        _playbackWarmupPending = false;
        _timer.Interval = IdleTimerIntervalMs;
        _clock.Restart();
        _timeline.IsPlaying = false;
        UpdateCanvasWorkspace();
        UpdateSpatialTransformPanelState();
        ResetPerformanceRateSample();
        if (restoreComposition && IsSceneBuildingContext())
        {
            // StopPlaybackCompositionPreload restored the editable host. Restore
            // only a validated editor underlay, never the worker's playback scene.
            if (CanCacheDrawingUnderlay(ActiveScene()))
                RebuildSceneCompositionPreservingWorkspaceFrameCache(refreshScenePanels: false);
            else
                RebuildSceneComposition(refreshScenePanels: false);
        }
        RebuildOnionSkinPreview();
        RefreshStageLayerContentHighlight();
        UpdateShotFramingGizmo();
        RefreshShotPreview(force: true);
        if (redrawStage) _stage.Invalidate();
    }

    private void ResetPerformanceRateSample()
    {
        _metricsClock.Restart();
        _rendersThisSample = 0;
        _updatesThisSample = 0;
        _renderFps = 0;
        _updatesPerSecond = 0;
        _hasRenderRateSample = false;
        _hasUpdateRateSample = false;
        UpdatePerformanceMetrics();
    }

    private void UpdatePerformanceMetrics()
    {
        if (DrawStatusDiagnosticsEnabled)
        {
            var stats = _stage.LastStats;
            SetToolStripText(_drawStatus, stats.TileLod
                ? stats.VisibleObjects > 0 || stats.DrawnObjects > 0
                    ? $"Draw {CompactFormat.Number(stats.DrawnObjects)} / {CompactFormat.Number(stats.VisibleObjects)} + Tiles {CompactFormat.Number(stats.TileDraws)}"
                    : $"Tiles {CompactFormat.Number(stats.TileDraws)}"
                : $"Draw {CompactFormat.Number(stats.DrawnObjects)} / {CompactFormat.Number(stats.VisibleObjects)}");
        }
        UpdateStatusBar();
    }

    private void UpdateStatusBar()
    {
        _renderFpsStatus.ForeColor = Theme.SecondaryText;
        _animationFpsStatus.ForeColor = Theme.SecondaryText;
        if (DrawStatusDiagnosticsEnabled) _drawStatus.ForeColor = Theme.SecondaryText;
        _zoomStatus.ForeColor = Theme.SecondaryText;
        _timelineFrameStatus.ForeColor = Theme.SecondaryText;
        SetToolStripText(
            _renderFpsStatus,
            _hasRenderRateSample ? $"Render FPS {_renderFps:0}" : "Render FPS --");
        SetToolStripText(
            _animationFpsStatus,
            $"UPS {(_hasUpdateRateSample ? $"{_updatesPerSecond:0}" : "--")}/{TargetUps:0}  Animation FPS {FormatPlaybackFps(_playbackSettings.Fps)}");
        SetToolStripText(_zoomStatus, $"Zoom {_stage.ActiveViewZoom * 100:0}%");
        UpdateTimelineFrameStatus();
    }

    private static string FormatPlaybackFps(decimal playbackFps)
    {
        return playbackFps.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture);
    }

    private void SyncTopPlaybackFps()
    {
        if (_topPlaybackFps.Value == _playbackSettings.Fps) return;
        _updatingTopPlaybackFps = true;
        try
        {
            _topPlaybackFps.Value = _playbackSettings.Fps;
        }
        finally
        {
            _updatingTopPlaybackFps = false;
        }
    }

    private static void SetLabelText(Label label, string text)
    {
        if (!string.Equals(label.Text, text, StringComparison.Ordinal)) label.Text = text;
    }

    private static void SetToolStripText(ToolStripItem item, string text)
    {
        if (!string.Equals(item.Text, text, StringComparison.Ordinal)) item.Text = text;
    }

    private void QueuePlayheadScrubPaint()
    {
        if (_playheadScrubPaintQueued || !IsHandleCreated || Disposing) return;
        // Expensive redraws stay out of MouseMove. A prepared drawing can
        // already be on screen by the time the ruler's paint is dispatched.
        _playheadScrubPaintQueued = true;
        BeginInvoke((Action)(() =>
        {
            try
            {
                if (IsDisposed || Disposing) return;
                _timeline.Update();
                if (!_stage.DeferStagePaintForShotPreview) _stage.PresentPendingInteractiveFrame();
            }
            finally { _playheadScrubPaintQueued = false; }
        }));
    }

    private bool SetFrame(
        int frame,
        bool invalidate = true,
        bool refreshScenePanels = true,
        bool reuseCachedSceneComposition = false)
        => SetFrameCore(frame, invalidate, refreshScenePanels, reuseCachedSceneComposition, null);

    private bool SetFrameCore(int frame, bool invalidate, bool refreshScenePanels,
        bool reuseCachedSceneComposition, SceneTranslation? translation)
    {
        using var navigationTrace = NavigationTrace.Measure(nameof(SetFrame));
        var timelineLastFrame = Math.Max(0, _timeline.Context.FrameCount - 1);
        var post = _postWorkspace ? _timeline.Context as SceneDefinition : null;
        var output = Math.Clamp(frame, 0, post == null ? timelineLastFrame : _timeline.EndFrame);
        var next = post == null ? output : post.SourceFrame(output) ?? 0;
        var frameChanged = next != _frame;
        // The worker may have finished between the last idle tick and input.
        // Publish while the old host binding is still intact, with all normal
        // camera and dependency checks, before deciding to rebuild this frame.
        if (frameChanged && !_playing && _drawingPreparation is { } preparation
            && preparation.Ready.TryPeek(out var ready) && ready.Frame == next)
            TickDrawingPreparation();
        if (frameChanged)
        {
            if (!_playing)
            {
                if (!CommitTextEdit()) return false;
                HideBrushColorPalette();
                CancelTraditionalPenPath();
                CancelPenCurve();
                CommitNativeExtensionPointerSession();
                FinishPointerInteractionForFrameChange();
                // Only user-initiated navigation is worth a breadcrumb; playback would flood the ring.
                SessionBreadcrumbs.Record("Frame", $"Moved {_frame} -> {next}");
            }
            ClearNativeExtensionSelection();
        }
        _syncingFrame = true;
        try
        {
            var playbackCompositionApplied = false;
            if (frameChanged
                && _playing
                && IsSceneCompositionContext()
                && _playbackCompositionPreloader is { HeldCompositionOnly: false })
            {
                playbackCompositionApplied = TryApplyPlaybackComposition(next, out var appliedFrame);
                if (!playbackCompositionApplied && _playbackCompositionPreloader is not null)
                {
                    // A background composition miss must never rebuild the
                    // entire scene on the UI thread. Keep presenting the
                    // last completed frame until this one is ready.
                    TracePlaybackDiagnostic(
                        $"set_frame_deferred frame={next} current={_frame}");
                    return false;
                }
                if (appliedFrame != next)
                {
                    TracePlaybackDiagnostic(
                        $"set_frame_partial requested={next} applied={appliedFrame}");
                    next = appliedFrame;
                    frameChanged = next != _frame;
                }
            }

            _frame = next;
            if (playbackCompositionApplied) _playbackCompositionPreloader?.NotifyCurrentFrame(next);
            _shotDirectorPanel.SetPlayhead(next);
            PushShotDirectorFraming();
            if (!_playing) UpdateShotFramingGizmo();
            if (_tracePlayback) TracePlaybackDiagnostic(
                $"set_frame_apply next={next} changed={frameChanged} scene_building={IsSceneBuildingContext()}");
            if (IsSceneBuildingContext())
            {
                if (IsSceneMaskEditing() || IsSceneDrawingContext()) _scene.EditFrame = next;
                if (_tracePlayback) TracePlaybackDiagnostic(
                    $"set_frame_composition applied={playbackCompositionApplied} frame={next}");
                if (playbackCompositionApplied)
                {
                    // The preloader already installed the immutable playback
                    // scene and composition. Rebuilding here would restore the
                    // editable scene and put the full composition cost back on
                    // the UI thread.
                }
                else if (TryReuseBlockPlaybackComposition(next)
                    || frameChanged && TryReuseHeldBlockCompositionForScrub(next)
                    || _playing && IsSceneDrawingContext() && _stage.CanPlayBlockSceneDirectly)
                {
                    // The Stage can use the current held composition or evaluate
                    // the local terrain Cels directly.
                }
                else if (frameChanged)
                {
                    RestoreEditableCompositionScene();
                    RebuildSceneCompositionPreservingWorkspaceFrameCache(
                        refreshScenePanels,
                        reuseCachedSceneComposition);
                    // Pin the new exposure before its first paint, including single-frame
                    // steps and seeks that don't start a ruler drag.
                    if (!_playing && (_timeline.IsScrubbingPlayhead || UsesComposedCameraScene()))
                        TryReuseHeldBlockCompositionForScrub(next);
                }
                else
                {
                    RebuildSceneCompositionCore(refreshScenePanels, reuseCachedSceneComposition,
                        preserveWorkspaceFrameCache: false, translation: translation);
                }
            }
            else
            {
                _scene.EditFrame = next;
                RebuildDrawingObjectUnderlay();
            }
            using (NavigationTrace.Measure("SyncPlayhead"))
                _timeline.CurrentFrame = post == null || playbackCompositionApplied ? next : output;
            if (_tracePlayback) TracePlaybackDiagnostic($"set_frame_timeline frame={next}");
            if (playbackCompositionApplied && _stage.Reference3DPlaybackActive
                && _playbackCompositionPreloader?.LayersUnderHost != true)
            {
                _stage.SetReference3DPlaybackFrame(next);
                _stage.QueueReference3DPlaybackRaster();
                // A worker may reject a frame (for example when an imported
                // vector item uses a feature outside the playback raster
                // subset) without publishing a result. Always enqueue one
                // coalesced paint so the Direct2D path can present the frame
                // and keep input/view controls responsive.
                if (_stage.ReusableVectorPlaybackScene is not null) _stage.InvalidatePreservingWorkspaceFrameCache();
                else _stage.Invalidate();
            }
            else
            {
                _stage.Frame = next;
            }
            if (_tracePlayback) TracePlaybackDiagnostic($"set_frame_stage frame={next}");
            if (_inspectorCategory == InspectorCategory.Environment) RefreshNativeEnvironmentInspector();
            RefreshShotPreview();
            if (_playing && frameChanged && _playbackCompositionPreloader is { HeldCompositionOnly: true } held)
                held.NotifyCurrentFrame(next);
            if (IsSceneCompositionContext() && !_playing)
            {
                RefreshSceneLightGizmo();
                if (_sceneLightingPanel.Visible && ActiveScene() is { } activeScene)
                {
                    _sceneLightingPanel.SetLights(
                        activeScene.Lights.Select(light => ToEditorState(activeScene, light, next)).ToArray(),
                        _selectedSceneLightId);
                }
            }

            if (frameChanged && (_selectedElements.Count > 0
                || !_playing && IsSceneBuildingContext() && !_motionTrackEnabled
                    && (_selectedObjects.Count > 0 || _selectedSceneInstanceIds.Count > 0
                        || _transformFocus is not null))) ClearSelection();
            if (!_playing)
            {
                ClearInactiveSelection();
                if (_timeline.HasFrameSelection && !_motionTrackEnabled) SynchronizeSelectionFromTimelineFrames();
                UpdateFillEdgeBezierOverlay();
            }
            else UpdateShotFramingGizmo();
        }
        finally
        {
            _syncingFrame = false;
        }

        if (invalidate)
        {
            if (frameChanged)
            {
                // Stage.Frame already requested a paint. On a held terrain exposure its
                // invalidation preserves the render plan for the unchanged scene artwork.
                if (_stage.HeldBlockScrubFrame is null && _stage.CachedDrawingFrame.Key is null)
                    _stage.InvalidatePreservingWorkspaceFrameCache();
            }
            else _stage.Invalidate();
        }
        if (!_playing && IsSceneCompositionContext()) ApplyPreparedWorkspaceBitmap();
        if (post != null) ShowPostFrame(post, _timeline.CurrentFrame);
        // A validated GPU image requires no composition or mesh build. Present
        // it before waiting for WM_PAINT on the timeline and other panels.
        if (invalidate && frameChanged && !_playing && post is null && _lastSceneCompositionReused
            && !_stage.DeferStagePaintForShotPreview && _stage.HasDrawingFrame)
            _stage.PresentPendingInteractiveFrame(force: true);
        return true;
    }

    internal static int ResolveDrawingObjectStackShortcutDirection(
        Keys keyData,
        bool canvasShortcutsEnabled,
        bool hierarchyTreeFocused,
        bool focusedEditor,
        bool materialEditActive)
    {
        if (materialEditActive
            || focusedEditor
            || (!canvasShortcutsEnabled && !hierarchyTreeFocused))
        {
            return 0;
        }

        return keyData switch
        {
            Keys.Control | Keys.Up => 1,
            Keys.Control | Keys.Down => -1,
            _ => 0
        };
    }

    private static bool ContainsFocusedTreeView(Control control)
    {
        if (!control.ContainsFocus) return false;
        if (control is TreeView) return true;
        foreach (Control child in control.Controls)
        {
            if (ContainsFocusedTreeView(child)) return true;
        }

        return false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_helloPage is not null)
            return _helloPage.HandleShortcut(keyData) || base.ProcessCmdKey(ref msg, keyData);
        if (_timeline?.HandleAudioKey(keyData) == true) return true;
        if (keyData == Keys.Escape && CancelTextDraftDrag()) return true;
        if (_textSettingsPanel.ContentFocused && HandleTextEditKey(keyData)) return true;
        if (keyData == Keys.Escape && _timeline?.EndHeightResize(canceled: true) == true) return true;
        if (keyData == Keys.Escape && _canvasRotationHeld) { EndCanvasRotation(cancel: true); return true; }
        if (_stageNumericMode != '\0' && _stage.ContainsFocus && !ContainsFocusedEditor(this)
            && HandleStageNumericTransformKey(keyData)) return true;

        if (HandleShotWorkspaceShortcut(keyData)) return true;
        if (HandleInspectorCategoryShortcut(keyData)) return true;
        if (HandleInspectorCategoryKey(keyData)) return true;
        var physicalKeyData = keyData;
        var profile = ShortcutProfiles.ResolveProfile(
            _applicationSettings.ActiveShortcutProfileId,
            _applicationSettings.CustomShortcutProfiles);
        // Object shortcuts take precedence only when the Stage owns a selection.
        // Elsewhere the existing workspace number shortcuts remain available.
        if (_stage.ContainsFocus && !ContainsFocusedEditor(this)
            && (_selectedObjects.Count > 0 || _selectedSceneInstanceIds.Count > 0))
        {
            if (keyData == (Keys.Control | Keys.D2) && ChangeStageObjectVisibility(locked: true)) return true;
            if (keyData == (Keys.Control | Keys.D3) && ChangeStageObjectVisibility()) return true;
        }
        if (_workspaceTabs.TrySelectWorkspaceShortcut(keyData)) return true;
        if (ContainsFocusedEditor(this)
            && (keyData is (Keys.Control | Keys.A) or (Keys.Control | Keys.X) or (Keys.Control | Keys.C)
                or (Keys.Control | Keys.V) or (Keys.Control | Keys.Z) or Keys.Delete
                || (keyData & (Keys.Control | Keys.Alt)) == Keys.None
                    && (keyData & Keys.KeyCode) is >= Keys.D0 and <= Keys.Z))
        {
            if (_spatialTransformKeyboardActive) CancelSpatialTransformKeyboard();
            return base.ProcessCmdKey(ref msg, physicalKeyData);
        }
        if (keyData is not ((Keys.Control | Keys.C) or (Keys.Control | Keys.V))
            && (!ShortcutProfiles.HasContextualFixedShortcutConflict(keyData) || !ContextOwnsShortcut(keyData)))
        {
            keyData = ShortcutProfiles.ResolveWorkbenchKey(profile, keyData);
        }
        if (keyData == Keys.F1)
        {
            ToggleInspectorPanel();
            return true;
        }
        if (keyData == Keys.F2)
        {
            ToggleTimelinePanel();
            return true;
        }
        var focusedEditor = ContainsFocusedEditor(this);
        if (!focusedEditor && _stage.ContainsFocus && IsNativeExtensionToolContext())
        {
            var extensionHandled = false;
            HandleNativeExtensionKey(keyData, ref extensionHandled);
            if (extensionHandled) return true;
        }
        if (!focusedEditor && keyData == Keys.Escape && CloseNativeExtensionChunk(restoreTimeline: true)) return true;
        var interactiveControlFocused = ContainsFocusedInteractiveControl(this);
        var commandButtonFocused = ContainsFocusedButton(this);
        if (_stageNumericMode != '\0')
        {
            if (focusedEditor || interactiveControlFocused) CancelStageNumericTransform();
            else if (HandleStageNumericTransformKey(physicalKeyData)) return true;
        }
        if (!focusedEditor && _materialEditSession is null
            && keyData == (Keys.Control | Keys.Y)
            && RedoLastEdit()) return true;
        if (keyData == Keys.Escape && ReferenceCameraRightLookSessionActive)
        {
            CancelReferenceCameraRightLook();
            return true;
        }
        if (ReferenceCameraRightLookSessionActive
            && (keyData == Keys.F
                || (keyData & Keys.KeyCode) is Keys.Home or Keys.NumPad1 or Keys.NumPad3 or Keys.NumPad5 or Keys.NumPad7))
        {
            CancelReferenceCameraRightLook();
        }
        if (HandleLassoCommandKey(keyData)) return true;
        if (keyData == Keys.Escape && _shotFramingPointerSession is not null)
        {
            CancelShotFramingPointer();
            return true;
        }
        if (keyData == Keys.Escape && _sceneLightGizmoPointerSession is not null)
        {
            CancelSceneLightGizmoPointer();
            return true;
        }
        if (_spatialTransformKeyboardActive)
        {
            if (focusedEditor || interactiveControlFocused)
            {
                CancelSpatialTransformKeyboard();
                return base.ProcessCmdKey(ref msg, physicalKeyData);
            }
            if (HandleSpatialTransformShortcut(keyData)) return true;
        }
        if (keyData == Keys.Escape
            && (_spatialTransformPointerSession is not null || _spatialTransformEditSession is not null))
        {
            if (_projectedSceneMoveStartRayOrigin is not null) CancelProjectedSceneMovePointer();
            else if (_spatialTransformPointerSession is not null) CancelSpatialTransformPointer();
            else
            {
                CancelSpatialTransformEdit();
                FinishPointerInteraction();
            }
            return true;
        }
        if (keyData == Keys.Escape && _snapPointEditSession is not null)
        {
            CancelSnapPointPointer(restore: true);
            FinishPointerInteraction();
            return true;
        }
        if (HasActiveCanvasPointerInteraction()
            && (BlocksModelCommandDuringPointerInteraction(keyData)
                || ToolShortcutMap.ResolveCommandId(profile, physicalKeyData)?.StartsWith("stage.", StringComparison.Ordinal) == true
                || keyData == Keys.Back
                || !IsScene3DView() && (keyData & Keys.Modifiers) is Keys.None or Keys.Shift
                    && (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down
                || IsScene3DView() && IsReferenceCameraKeyboardShortcut(keyData)))
        {
            return true;
        }
        if (keyData == (Keys.Control | Keys.N))
        {
            CreateNewProjectFromCommand();
            return true;
        }
        if (keyData == (Keys.Control | Keys.O))
        {
            OpenProjectFromDialog();
            return true;
        }
        if (keyData == (Keys.Control | Keys.S))
        {
            SaveProject();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Shift | Keys.S))
        {
            if (_stage.ContainsFocus && !focusedEditor && !IsScene3DView() && BeginStageNumericTransform('S')) return true;
            SaveProjectAs();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Z) && _libraryVaultPanel.ContainsFocus
            && !focusedEditor && _materialEditSession is null && UndoLastEdit()) return true;
        if (!focusedEditor && _materialEditSession is null)
        {
            if (keyData == (Keys.Control | Keys.C))
            {
                if (HasActiveCanvasPointerInteraction()) return true;
                if (_timeline.ContainsFocus)
                {
                    CopyTimelineFrames();
                    return true;
                }
                if (CopySelectedObjects()) return true;
            }
            if (keyData == (Keys.Control | Keys.V))
            {
                if (_playing || HasActiveCanvasPointerInteraction()) return true;
                if (TryPasteClipboardResource()) return true;
                if (_timeline.ContainsFocus && !HasForeignStageClipboard) PasteTimelineFrames();
                else PasteCopiedObjects();
                return true;
            }
        }
        if (!focusedEditor && !IsTextEditActive() && _materialEditSession is null
            && keyData is (Keys.Control | Keys.Enter) or (Keys.Control | Keys.Shift | Keys.Enter))
        {
            var useRange = keyData.HasFlag(Keys.Shift);
            ShowRenderPreview(useRange, playOnOpen: !useRange);
            return true;
        }
        var canvasShortcutsEnabled = _materialEditSession is null
            && !focusedEditor
            && !IsShotDirectorContext()
            && (!interactiveControlFocused || commandButtonFocused);
        var drawingObjectStackDirection = ResolveDrawingObjectStackShortcutDirection(
            keyData,
            canvasShortcutsEnabled,
            ContainsFocusedTreeView(_hierarchyPanel),
            focusedEditor,
            _materialEditSession is not null);
        var stageDeleteEnabled = _materialEditSession is null
            && (!interactiveControlFocused || commandButtonFocused)
            && !_timeline.ContainsFocus
            && !_shotDirectorPanel.ContainsFocus
            && !IsShotDirectorContext()
            && !ContainsFocusedTextEditor(this);
        if (_timeline.ContainsFocus && !ContainsFocusedTextEditor(this) && _materialEditSession is null)
        {
            if (keyData == (Keys.Control | Keys.A))
            {
                _timeline.SelectAllVisibleLayerTracks();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Z))
            {
                UndoLastEdit();
                return true;
            }
            if (keyData is Keys.Up or Keys.Down && JumpStageTimelineKeyframe(keyData == Keys.Down)) return true;
            if (HandleTimelineShortcut(keyData)) return true;
        }
        // Director mode disables geometry shortcuts, but still owns scene history.
        // Text/numeric editors retain local undo; active gestures remain guarded above.
        if (IsShotDirectorContext() && !focusedEditor && _materialEditSession is null
            && keyData == (Keys.Control | Keys.Z) && UndoLastEdit()) return true;
        if (keyData == (Keys.Shift | Keys.Space) && HoldCanvasRotation()) return true;
        if (keyData == Keys.Space && TryHoldTemporaryCanvasPan()) return true;
        if (keyData == Keys.Escape && (_spacePanHeld || _spacePanPointerActive))
        {
            CancelTemporaryCanvasPan();
            return true;
        }
        if (canvasShortcutsEnabled && IsTimelineEditShortcut(keyData) && HandleTimelineShortcut(keyData)) return true;
        if (canvasShortcutsEnabled)
        {
            if (keyData == Keys.F && IsScene3DView())
            {
                FocusSelectedSceneInstance();
                return true;
            }
            if (HandleSpatialTransformShortcut(keyData)) return true;
            if (IsSceneCompositionContext() && (keyData & Keys.KeyCode) == Keys.NumPad5)
            {
                ToggleActiveSceneProjection();
                return true;
            }
            if (IsScene3DView() && HandleBlender3DShortcut(keyData)) return true;
            if (keyData == Keys.Escape && _freehandDrawing)
            {
                CancelFreehandStroke();
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape && _gradientEditSnapshot is not null)
            {
                CancelGradientPointer(restore: true);
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape
                && (_fillEdgeBezierArmedSession is not null || _fillEdgeBezierEditSession is not null))
            {
                CancelFillEdgeBezierPointer(restore: true);
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape && _lineBranchDragSession is not null)
            {
                CancelLineBranchDrag(restore: true);
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape && _arcDragSession is not null)
            {
                CancelArcDrag(restore: true);
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape && _cornerDragSession is not null)
            {
                CancelCornerDrag(restore: true);
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape && _distortPreviewChanged)
            {
                CancelDistortPointerPreview();
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape && _stage.BlockChunkDragActive)
            {
                CompleteBlockChunkMove(cancel: true);
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape
                && _tool is ToolMode.ObjectSelect or ToolMode.Select or ToolMode.Transform or ToolMode.Distort
                && _undoCapturedForPointerEdit
                && (_pointerUndoSnapshot is not null
                    || IsSceneCompositionContext() && _sceneTimelineUndoStack.Count > 0))
            {
                _pointerUndoSnapshotWithSharedGeometry = null;
                _pointerUndoSnapshot = null;
                _undoCapturedForPointerEdit = false;
                _stage.ClearSelectionDragPreview();
                UndoLastEdit();
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape && _motionTrackDragSession is not null)
            {
                CancelMotionTrackDrag();
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape && _motionTrackMarqueeActive)
            {
                AbortMotionTrackPointerSession();
                FinishPointerInteraction();
                return true;
            }
            if (keyData == Keys.Escape && CancelTraditionalPenPath()) return true;
            if (keyData == Keys.Escape && CancelPenCurve()) return true;
            if (keyData == Keys.Escape && IsSymbolEditing) return ExitParentSymbolEditing();
            if (!(commandButtonFocused && physicalKeyData == Keys.Enter) && HandleTimelineShortcut(keyData)) return true;
            if (HandleConfiguredStageShortcut(profile, physicalKeyData)) return true;
            if (HandleAdditionalStageShortcut(keyData)) return true;
            if (TryActivateConfiguredToolShortcut(physicalKeyData)) return true;
            if (keyData == Keys.OemOpenBrackets && AdjustFreehandWidth(increase: false)) return true;
            if (keyData == Keys.Oem6 && AdjustFreehandWidth(increase: true)) return true;
            if (!commandButtonFocused && keyData == Keys.Tab && CycleActiveToolGroup(reverse: false)) return true;
            if (!commandButtonFocused && keyData == (Keys.Shift | Keys.Tab) && CycleActiveToolGroup(reverse: true)) return true;
            if (keyData == (Keys.Control | Keys.Z) && UndoLastEdit()) return true;
            if (keyData == (Keys.Control | Keys.A)
                && _motionTrackEnabled
                && _stage.MotionTrackVisible)
            {
                // While a motion track is on Stage, Select All targets every sampled anchor: that is
                // the selection the transform box and the frame drag operate on.
                SelectAllMotionTrackAnchors();
                return true;
            }

            if (keyData == (Keys.Control | Keys.A) && SelectAllObjectsInCurrentFrame()) return true;
            if (keyData == Keys.F8 && ConvertStageSelectionToSymbol()) return true;
            if (keyData == (Keys.Control | Keys.X) && CutSelectedObjects()) return true;
        }

        if (drawingObjectStackDirection != 0
            && MoveSelectedDrawingObjectsInStack(drawingObjectStackDirection)) return true;

        if (keyData is Keys.Delete or Keys.Back && stageDeleteEnabled && DeleteSelectedObject()) return true;
        return base.ProcessCmdKey(ref msg, physicalKeyData);
    }

}
