namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private bool _bindingFlashProject;
    private (object Context, string? TrackId, int DrawingLayer)? _dismissedLayerContentHighlight;

    private (object Context, string? TrackId, int DrawingLayer) CurrentLayerContentHighlightTarget() =>
        (_timeline.Context, _timeline.ActiveTrackId,
            _timeline.Context is SceneDefinition ? -1 : _scene.ActiveLayer);

    private void DismissStageLayerContentHighlight()
    {
        _dismissedLayerContentHighlight = CurrentLayerContentHighlightTarget();
        _stage.ClearLayerContentHighlight();
    }

    /// <summary>
    /// Keeps the Stage highlight in sync with the active layer's local and composed content.
    /// </summary>
    private void RefreshStageLayerContentHighlight()
    {
        if (_stage is null || _stage.IsDisposed) return;
        if (_bindingFlashProject || _scene is null || !ReferenceEquals(_stage.Scene, _scene))
        {
            _stage.ClearLayerContentHighlight();
            return;
        }
        if (_dismissedLayerContentHighlight is { } dismissed)
        {
            var current = CurrentLayerContentHighlightTarget();
            if (ReferenceEquals(dismissed.Context, current.Context)
                && string.Equals(dismissed.TrackId, current.TrackId, StringComparison.Ordinal)
                && dismissed.DrawingLayer == current.DrawingLayer)
            {
                _stage.ClearLayerContentHighlight();
                return;
            }
            _dismissedLayerContentHighlight = null;
        }
        if (_playing || IsShotDirectorContext() || _tool is ToolMode.Brush or ToolMode.PressureBrush)
        {
            _stage.ClearLayerContentHighlight();
            return;
        }

        if (_timeline.Context is SceneBlockChunkTimeline chunkEditor)
        {
            var targetId = chunkEditor.Timeline.FindTrack(_timeline.ActiveTrackId ?? "")?.TargetId;
            if (targetId is not null && chunkEditor.TryGetDepth(targetId, out var depth)
                && chunkEditor.Grid.Layers.TryGetValue(depth, out var layerId)
                && chunkEditor.Scene.FindLayer(layerId) is { Visible: true } layer)
            {
                _stage.SetBlockLayerHighlight(chunkEditor.Grid, layerId, depth,
                    chunkEditor.Grid.SectionDepth > 0 ? chunkEditor.Chunk : null, Color.FromArgb(layer.ColorArgb));
            }
            else _stage.ClearLayerContentHighlight();
            return;
        }

        if (IsSceneBuildingContext())
        {
            RefreshSceneLayerContentHighlight();
            return;
        }

        if (_timeline.Context is DrawingObjectDefinition or VectorScene
            && (uint)_scene.ActiveLayer < _scene.LayerCount)
        {
            _stage.ClearBlockLayerHighlight();
            _stage.SetLayerContentHighlightLayer(
                _scene.ActiveLayer,
                _scene.GetLayerColor(_scene.ActiveLayer),
                GetLayerCompositionHighlightObjects(_scene, _scene.ActiveLayer,
                    _drawingObjectUnderlayStage, _drawingObjectUnderlayResult));
            return;
        }

        _stage.ClearLayerContentHighlight();
    }

    private void RefreshSceneLayerContentHighlight()
    {
        var sceneDefinition = ActiveScene();
        var selectedTrackId = _timeline.ActiveTrackId;
        var layer = sceneDefinition is null
            ? null
            : string.IsNullOrWhiteSpace(selectedTrackId)
                ? sceneDefinition.FindLayer(sceneDefinition.ActiveLayerId)
                : _timeline.BoundTimeline.FindTrack(selectedTrackId) is { } track
                    ? sceneDefinition.FindLayer(track.TargetId)
                    : null;
        if (sceneDefinition is null || layer is null)
        {
            _stage.ClearLayerContentHighlight();
            return;
        }

        if (layer.Kind == SceneLayerKind.Content
            && ReferenceEquals(_stage.Scene, sceneDefinition.ActiveMaskScene()))
        {
            _stage.ClearLayerContentHighlight();
            return;
        }
        if (layer.Kind == SceneLayerKind.Mask
            && !ReferenceEquals(_stage.Scene, sceneDefinition.ActiveMaskScene()))
        {
            _stage.ClearLayerContentHighlight();
            return;
        }

        var color = Color.FromArgb(layer.ColorArgb);
        if (IsSceneMaskEditing())
        {
            var maskLayer = _scene.ActiveLayer;
            if ((uint)maskLayer < _scene.LayerCount)
            {
                _stage.ClearBlockLayerHighlight();
                _stage.SetLayerContentHighlightLayer(maskLayer, color);
            }
            else
            {
                _stage.ClearLayerContentHighlight();
            }
            return;
        }

        var host = sceneDefinition.DrawingScene;
        var sourceLayer = Array.IndexOf(host.LayerIds, layer.Id);
        if (!sceneDefinition.IsLayerVisible(layer) || sourceLayer < 0)
        {
            _stage.ClearLayerContentHighlight();
            return;
        }

        var layerEditing = IsBlockSceneLayerEditing();
        var grid = sceneDefinition.BlockGrid;
        var highlightBlockCells = !layerEditing && grid is not null
            && grid.Layers.Values.Contains(layer.Id, StringComparer.Ordinal)
            && grid.TrySynchronizeArtworkOffsets(host, _project);
        if (highlightBlockCells)
            _stage.SetBlockLayerHighlight(grid!, layer.Id, null, null, color, preserveLayerOutline: true);
        else
            _stage.ClearBlockLayerHighlight();

        var highlighted = GetLayerCompositionHighlightObjects(host, sourceLayer, _sceneEditStage, _sceneCompositionResult);
        if (IsSceneDrawingContext())
        {
            _stage.SetLayerContentHighlightLayer(sourceLayer, color, highlighted,
                blockGrid: layerEditing ? grid : null);
            return;
        }

        if (highlightBlockCells)
        {
            highlighted.RemoveAll(index => _sceneCompositionResult.TryGetOwner(index, out var owner)
                && string.IsNullOrEmpty(owner.InstanceId) && _sceneEditStage.TryGetBitmapObjectData(index, out var bitmap)
                && bitmap.BlockGridKey.HasValue);
        }
        _stage.SetLayerContentHighlightObjects(highlighted, color);
    }

    private static List<int> GetLayerCompositionHighlightObjects(VectorScene host, int selectedLayer,
        VectorScene composed, SceneCompositionResult composition)
    {
        if (composition.HostLayerRanges.Count == 0 || composed.ObjectCount == 0) return [];
        var includedLayers = new bool[composed.LayerCount];
        foreach (var (layer, range) in composition.HostLayerRanges)
        {
            if (layer == selectedLayer || host.IsLayerDescendantOf(layer, selectedLayer))
                includedLayers.AsSpan(range.Start, range.Count).Fill(true);
        }

        var objects = new List<int>();
        for (var index = 0; index < composed.ObjectCount; index++)
            if (includedLayers[composed.ObjectLayer[index]]) objects.Add(index);
        return objects;
    }
}
