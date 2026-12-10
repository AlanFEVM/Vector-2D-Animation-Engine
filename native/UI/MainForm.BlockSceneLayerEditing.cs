using System.Runtime.CompilerServices;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private readonly ConditionalWeakTable<SceneDefinition, object> _blockSceneLayerEditing = new();
    private bool _checkedBlockChunkDrag;

    private bool PreviewBlockChunkMove(float dx, float dy)
    {
        if (!_checkedBlockChunkDrag)
        {
            _checkedBlockChunkDrag = true;
            if (!_duplicateDragArmed && !_undoCapturedForPointerEdit && _selectedSceneInstanceIds.Count == 0
                && _stage.TryBeginBlockChunkDrag()
                && _scene.Timeline.MotionDescendantTargets(
                    _selectedObjects.Select(index => _scene.LayerIds[_scene.ObjectLayer[index]])).Count > 0)
                _stage.ClearBlockChunkDrag(invalidate: false);
        }
        if (!_stage.BlockChunkDragActive) return false;
        _stage.SetBlockChunkDragOffset(VectorUnits.Quantize(new PointF(dx, dy)));
        return true;
    }

    private void CompleteBlockChunkMove(bool cancel = false)
    {
        var offset = _stage.BlockChunkDragOffset;
        _stage.ClearBlockChunkDrag();
        _checkedBlockChunkDrag = false;
        if (cancel || offset.IsEmpty) return;

        CapturePointerUndoSnapshot(allowSharedGeometry: true);
        _scene.TranslateObjectsForPreview(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_selectedObjects),
            offset.X, offset.Y);
        if (IsMovingBlockSceneLayer() && _drawingTransformStartFocus is { } focus)
            _transformFocus = new PointF(focus.X + offset.X, focus.Y + offset.Y);
        InvalidatePointerTopologyQueries();
        _geometryDirty = true;
    }

    private bool IsBlockSceneLayerEditing() => IsSceneCompositionContext()
        && ActiveScene() is { BlockGrid: not null } scene && _blockSceneLayerEditing.TryGetValue(scene, out _);

    private SceneBlockGrid? BlockSceneSelectionGrid() => IsSceneDrawingContext() && IsBlockSceneLayerEditing()
        ? ActiveScene()?.BlockGrid : null;

    private void ExpandBlockSceneChunks(List<int> objects, HashSet<int> seen)
    {
        if (objects.Count == 0 || BlockSceneSelectionGrid() is not { } grid) return;
        var chunks = new HashSet<(int Layer, SceneBlockChunk Chunk)>();
        foreach (var index in objects)
            if (SceneBlockChunk.TryFromArtwork(grid, _scene, index, out var chunk))
                chunks.Add((_scene.ObjectLayer[index], chunk));
        if (chunks.Count == 0) return;

        foreach (var index in _scene.GetActiveObjectIndices(_frame))
            if (!seen.Contains(index) && SceneBlockChunk.TryFromArtwork(grid, _scene, index, out var chunk)
                && chunks.Contains((_scene.ObjectLayer[index], chunk)) && seen.Add(index)) objects.Add(index);
    }

    private bool IsMovingBlockSceneLayer() => IsBlockSceneLayerEditing() && IsSceneDrawingContext()
        && _activeTransformHandle == TransformHandleKind.Move && _selectedObjects.Count > 0;

    private void ChangeBlockSceneEditingMode(bool editLayers)
    {
        if (ActiveScene() is not { BlockGrid: not null } scene || !IsSceneCompositionContext()
            || _playing || IsShotDirectorContext() || !IsScene2DFrontView()
            || IsBlockSceneLayerEditing() == editLayers) return;

        FinishPointerInteractionForContextChange();
        if (editLayers)
        {
            CloseNativeExtensionChunk(restoreTimeline: true);
            if (_timeline.Context is SceneBlockChunkTimeline)
            {
                UpdateDocumentInfoPanel();
                return;
            }
            _blockSceneLayerEditing.GetOrCreateValue(scene);
        }
        else
        {
            if (!CanEnterBlockBuilding(scene))
            {
                UpdateDocumentInfoPanel();
                return;
            }
            _blockSceneLayerEditing.Remove(scene);
        }

        _stage.SetBlockChunkOutline(null);
        _dismissedLayerContentHighlight = null;
        ClearSelection();
        if (_tool is ToolMode.Transform or ToolMode.Distort) SelectCurrentBlockSceneLayerContents();
        RefreshStageLayerContentHighlight();
        UpdateInspector();
    }

    private bool CanEnterBlockBuilding(SceneDefinition scene)
    {
        if (scene.BlockGrid is not { } grid || grid.TrySynchronizeArtworkOffsets(scene.DrawingScene, _project)) return true;
        _blockSceneLayerEditing.GetOrCreateValue(scene);
        if (ReferenceEquals(ActiveScene(), scene))
        {
            _stage.SetBlockChunkOutline(null);
            _dismissedLayerContentHighlight = null;
            RefreshStageLayerContentHighlight();
            UpdateDocumentInfoPanel();
        }
        ModernMessageDialog.Show(this, UiLocalization.T(
            "Undo changes that altered the shape or spacing of the block grid before resuming block building."),
            UiLocalization.T("Block building"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }

    private bool TrySelectBlockSceneLayerChunk(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || IsAltPressed() || IsControlPressed()
            || !IsSceneDrawingContext() || !IsScene2DFrontView()) return false;
        var includeNativeChunks = IsBlockSceneLayerEditing();
        if (!includeNativeChunks && !_stage.HasClickableTerrainHighlight) return false;
        var picking = IsSelectionArrow(_tool) || _tool switch
        {
            ToolMode.Transform => _stage.HitTestTransformHandle(e.Location) == TransformHandleKind.None,
            ToolMode.Distort => _stage.HitTestDistortHandle(e.Location) == TransformHandleKind.None
                && !_stage.TryHitTestDistortVisualHandle(e.Location, out _),
            _ => false
        };
        if (!picking) return false;

        var world = _stage.ScreenToWorld(e.Location);
        var hit = _scene.HitTestElement(world, _frame, SelectionToleranceWorld());
        var objects = _stage.HitTestLayerHighlightChunk(world, hit.IsValid ? hit.Key.ObjectIndex : -1,
            includeNativeChunks);
        if (objects.Count == 0) return false;

        if (IsShiftPressed())
        {
            var selection = _selectedObjects.ToHashSet();
            if (objects.Where(index => _scene.IsObjectSelectable(index, _frame)).All(selection.Contains))
                selection.ExceptWith(objects);
            else selection.UnionWith(objects);
            SetSelection(selection, syncTimelineLayer: false);
        }
        else if (IsSelectionArrow(_tool))
        {
            var selectable = objects.Where(index => _scene.IsObjectSelectable(index, _frame)).ToArray();
            if (selectable.Length == 0) return false;
            var alreadySelected = selectable.All(_selectedObjects.Contains);
            if (!alreadySelected) SetSelection(selectable, syncTimelineLayer: false);
            _selectionArrowGeometryFeedback = false;
            BeginObjectArrowSelectionMove(e, selectable[^1], syncTimelineLayer: false);
        }
        else SetSelection(objects, syncTimelineLayer: false);
        UpdateInspector();
        return true;
    }

    private void SelectCurrentBlockSceneLayerContents(bool preserveGroupedSelection = false)
    {
        if (!IsBlockSceneLayerEditing() || !IsScene2DFrontView() || IsShotDirectorContext()
            || _timeline.Context is not SceneDefinition scene) return;
        var target = _timeline.BoundTimeline.FindTrack(_timeline.ActiveTrackId ?? "")?.TargetId;
        var layer = target is null ? -1 : Array.IndexOf(scene.DrawingScene.LayerIds, target);
        if (layer < 0 || scene.DrawingScene.GetLayerKind(layer) != DrawingLayerKind.Drawing
            || !scene.DrawingScene.IsLayerEffectivelyVisible(layer)
            || scene.DrawingScene.IsLayerEffectivelyLocked(layer))
        {
            ClearSelection();
            return;
        }

        EnsureSceneDrawingSurface();
        if (preserveGroupedSelection && _selectedObjects.Count > 0 && _selectedSceneInstanceIds.Count == 0
            && scene.BlockGrid is { } grid && _selectedObjects.All(index => _scene.IsObjectSelectable(index, _frame)
                && _scene.ObjectLayer[index] == layer
                && (_scene.GetImportedComponent(index) > 0 || SceneBlockChunk.TryFromArtwork(grid, _scene, index, out _))))
        {
            UpdateTransformOverlay();
            return;
        }

        var objects = new List<int>();
        foreach (var index in _scene.GetActiveObjectIndices(_frame))
            if (_scene.ObjectLayer[index] == layer && _scene.IsObjectSelectable(index, _frame)) objects.Add(index);
        SetSelection(objects, syncTimelineLayer: false);
        var instances = FindVisibleCompositionInstances(ActiveInstanceCompositionResult(), scene.InstancesInLayer(target!));
        if (instances.Count > 0)
            SetSceneInstanceSelectionCore(instances, primary: null, preserveDrawingSelection: true, syncTimelineLayer: false);
    }
}
