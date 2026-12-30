namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private VectorScene? _editableSymbolScene;

    internal bool ShowSymbolPartStipple => UsesObjectSelectionOverlay
        && ReferenceEquals(Scene, _editableSymbolScene)
        && SelectedObjects.Any(index => (uint)index < Scene.ObjectCount
            && Scene.ShapeKind[index] is ShapeKind.Path or ShapeKind.Freeform);

    // Keep the persisted import id for clipboard and scene use. Only local native
    // artwork is editable by part. Nested placements still group by owner below.
    internal int SelectionComponent(int index) => SelectionComponent(Scene, index);

    private int SelectionComponent(VectorScene scene, int index)
    {
        var component = scene.GetImportedComponent(index);
        if (component > 0 && ReferenceEquals(scene, _editableSymbolScene)
            && scene.ShapeKind[index] is ShapeKind.Path or ShapeKind.Freeform)
            return 0;
        return component;
    }

    // The composition flattens nested symbols. Selection belongs to the editable root.
    private static string SelectionInstanceId(SceneCompositionResult? composition, int index)
    {
        if (composition is null || !composition.TryGetOwner(index, out var owner)) return "";
        return string.IsNullOrEmpty(owner.RootInstanceId) ? owner.InstanceId : owner.RootInstanceId;
    }

    private int AddObjectBox(List<RectangleF> boxes, Dictionary<(string, int), int> groups,
        VectorScene scene, SceneCompositionResult? composition, int index, RectangleF bounds)
    {
        if (!float.IsFinite(bounds.Left) || !float.IsFinite(bounds.Top)
            || !float.IsFinite(bounds.Right) || !float.IsFinite(bounds.Bottom)) return -1;
        var id = SelectionInstanceId(composition, index);
        var component = string.IsNullOrEmpty(id) ? SelectionComponent(scene, index) : 0;
        if (!string.IsNullOrEmpty(id) || component > 0)
        {
            var key = (id, component);
            if (groups.TryGetValue(key, out var slot))
            {
                boxes[slot] = RectangleF.Union(boxes[slot], bounds);
                return slot;
            }
            groups.Add(key, boxes.Count);
        }
        boxes.Add(bounds);
        return boxes.Count - 1;
    }

    internal RectangleF[] InstanceBoxes(VectorScene scene, SceneCompositionResult? composition,
        IReadOnlyList<int> objects)
    {
        var boxes = new List<RectangleF>();
        var groups = new Dictionary<(string, int), int>();
        foreach (var index in objects)
            if ((uint)index < scene.ObjectCount && scene.ShouldRenderLayerContent(scene.ObjectLayer[index]))
                AddObjectBox(boxes, groups, scene, composition, index, scene.GetObjectWorldBounds(index));
        return boxes.ToArray();
    }

    private void AppendOuterBox(List<RectangleF> boxes)
    {
        if (boxes.Count < 2) return;
        var outer = boxes[0];
        for (var i = 1; i < boxes.Count; i++) outer = RectangleF.Union(outer, boxes[i]);
        var margin = 4f * DeviceDpi / 96f;
        outer.Inflate(margin, margin);
        boxes.Add(outer);
    }

    internal bool HitTestMultiSelectionBox(Point screen)
    {
        if (SelectionFeedbackSuppressed || TransformMode || DistortMode || BlockChunkDragActive) return false;
        List<RectangleF> boxes;
        if (UsesProjectedSelectionBox) boxes = ProjectedSelectionBoxes();
        else if (!TryGetVectorSelectionBoxes(out boxes)) return false;

        // AppendOuterBox adds the last rectangle only for two or more visible groups.
        if (boxes.Count < 3) return false;
        var outer = boxes[^1];
        return screen.X >= outer.Left && screen.X <= outer.Right
            && screen.Y >= outer.Top && screen.Y <= outer.Bottom;
    }

    private bool HasVectorSelection => DrawingObjectSelectionVisible
        || SelectedObjects.Any(i => (uint)i < Scene.ObjectCount && Scene.ShapeKind[i] != ShapeKind.Bitmap);

    internal IEnumerable<int> SelectedPenHandleObjects() =>
        SelectedElements.Where(hit => hit.Key.Kind == DrawingElementKind.Stroke
                && (uint)hit.Key.ObjectIndex < Scene.ObjectCount
                && Scene.ShapeKind[hit.Key.ObjectIndex] == ShapeKind.Line
                && Scene.IsObjectActive(hit.Key.ObjectIndex, Frame))
            .Select(hit => hit.Key.ObjectIndex).Distinct();

    private bool HasPlanarVectorSelection => !SelectionFeedbackSuppressed && !RendersReferenceProjection
        && !BlockChunkDragActive && !UsesOnlyBlockChunkBoxes && HasVectorSelection;

    // Tool handles have their own geometry. Avoid rebuilding selection contours
    // during a transform or distortion when the optional rectangles are hidden.
    internal bool TryGetVectorSelectionOverlay(out IReadOnlyList<RectangleF> boxes)
    {
        boxes = [];
        if (!SelectionArrows.ShowVectorSelectionBoxes)
            return (TransformMode || DistortMode) && HasPlanarVectorSelection;
        if (!TryGetVectorSelectionBoxes(out var visible)) return false;
        boxes = visible;
        return true;
    }

    internal bool TryGetVectorSelectionBoxes(out List<RectangleF> boxes)
    {
        boxes = [];
        if (!HasPlanarVectorSelection) return false;

        var composition = ReferenceEquals(SceneCompositionResultScene, Scene) ? SceneCompositionResult : null;
        // A marquee can select whole shapes without element hits. Let the object arrow
        // stipple raw artwork in either case, without creating an invisible drag box.
        if (!SelectionArrows.ShowVectorSelectionBoxes && UsesObjectSelectionOverlay
            && !TransformMode && !DistortMode && !DrawingObjectSelectionVisible
            && !SelectedObjects.Any(index => (uint)index < Scene.ObjectCount
                && (ObjectArrowUsesBounds(index) || !string.IsNullOrEmpty(SelectionInstanceId(composition, index)))))
            return false;

        var groups = new Dictionary<(string, int), int>();
        foreach (var index in SelectedObjects)
        {
            if ((uint)index >= Scene.ObjectCount || !Scene.IsObjectActive(index, Frame)
                || !Scene.ShouldRenderLayerContent(Scene.ObjectLayer[index])) continue;
            var bounds = GetImportedSelectionMemberBounds(index);
            bounds.Offset(SelectionDragPreviewOffset);
            AddObjectBox(boxes, groups, Scene, composition, index, bounds);
        }
        if (DrawingObjectSelectionVisible)
        {
            if (DrawingObjectSelectionBoxes.Length == 0) boxes.Add(DrawingObjectSelectionBounds);
            else boxes.AddRange(DrawingObjectSelectionBoxes);
        }
        for (var i = 0; i < boxes.Count; i++)
        {
            var screen = WorldToScreenBounds(boxes[i]);
            if (screen.Width < 1) screen.Inflate(1, 0);
            if (screen.Height < 1) screen.Inflate(0, 1);
            boxes[i] = screen;
        }
        AppendOuterBox(boxes);
        return true;
    }
}
