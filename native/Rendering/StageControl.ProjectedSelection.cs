namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    // The 2D front camera can render a composition through the spatial pass.
    // Keep the selection in screen coordinates, including during a retained drag.
    internal bool UsesProjectedSelectionBox => UsesSpatialFrontProjection;

    // A placed symbol has a frame even when its source artwork is made of raw paths.
    // The vector outline preference applies to editing those paths inside the symbol.
    internal bool DrawProjectedSelectionBoxes => UsesProjectedSelectionBox
        && (SelectionArrows.ShowVectorSelectionBoxes || TransformMode || DistortMode
            || _reference3DSelectedObjects.All(i => (uint)i < Scene.ObjectCount
                && (Scene.ShapeKind[i] == ShapeKind.Bitmap || SelectionInstanceId(SceneCompositionResult, i).Length > 0)));

    internal List<RectangleF> ProjectedSelectionBoxes()
    {
        var boxes = new List<RectangleF>();
        if (DistortMode || TransformMode && _reference3DSelectedObjects.Length < 2) return boxes;
        var groups = new Dictionary<(string, int), int>();
        foreach (var index in _reference3DSelectedObjects)
        {
            if ((uint)index >= Scene.ObjectCount || IsObjectHiddenForRendering(Scene, index)) continue;
            var edges = GetReference3DProjectedSolid(index).SelectionEdges;
            var radius = GetReference3DStrokeWidth(index, Scene.Stroke[index]) * .5f;
            if (!TryGetReference3DProjectedBounds(edges, radius, out var item)) continue;
            item.Offset(InstanceMovePreviewOffset);
            AddObjectBox(boxes, groups, Scene, SceneCompositionResult, index, item);
        }
        if (TransformMode && boxes.Count == 1) boxes.Clear();
        return boxes;
    }

    internal IEnumerable<int> ProjectedObjectsTouchingMarquee(RectangleF bounds)
    {
        PointF[] corners = [new(bounds.Left, bounds.Top), new(bounds.Right, bounds.Top),
            new(bounds.Right, bounds.Bottom), new(bounds.Left, bounds.Bottom)];
        var plan = CompositionMasksFor(Scene);
        using var masks = plan is null ? null : new SceneCompositionMaskRegions(
            Scene, plan, Frame, CreateProjectedCompositionMaskObjectPaths);
        foreach (var item in GetReference3DDrawingItems())
        {
            var index = item.ObjectIndex;
            if ((uint)index >= Scene.ObjectCount || IsObjectHiddenForRendering(Scene, index)) continue;
            var layer = Scene.ObjectLayer[index];
            if (Scene.IsLayerEffectivelyLocked(layer)
                || plan is not null && IsCompositionMaskArtworkHidden(Scene, plan, layer)) continue;
            var stroke = item.Kind == Reference3DRenderKind.FrontStroke;
            var radius = stroke ? GetReference3DStrokeWidth(index, Scene.Stroke[index]) * .5f : 0;
            if (!TryGetReference3DProjectedBounds(item.Contours, radius, out var extent)
                || !extent.IntersectsWith(bounds)) continue;
            var contours = stroke
                ? item.OcclusionContours ?? GetReference3DProjectedStrokeOcclusionContours(index, item.Contours)
                : item.Contours;
            if (contours.Length == 0) continue;

            var clips = GetSceneCompositionMaskClips(index);
            var maskLayer = -1;
            var localMask = plan is null && Scene.GetLayerKind(layer) != DrawingLayerKind.Mask
                && Scene.TryGetMaskLayerIndex(layer, out maskLayer);
            if (!localMask && clips.Count == 0 && item.FragmentClip is not { Length: > 0 }
                && plan?.ClipsByLayer.ContainsKey(layer) != true)
            {
                if (bounds.Contains(extent)
                    || VectorScene.ContoursIntersectPolygon(contours.Select(c => c.Points).ToArray(), corners))
                    yield return index;
                continue;
            }

            // The object and every mask must overlap in the same part of the marquee.
            using var path = CreateReference3DPath(contours, fillOnly: true);
            using var visible = new Region(path);
            visible.Intersect(bounds);
            if (item.FragmentClip is { Length: > 0 } fragment)
            {
                using var fragmentPath = CreateReference3DPath(fragment, fillOnly: true);
                visible.Intersect(fragmentPath);
            }
            using var layerClip = masks?.CreateLayerClip(layer);
            if (layerClip is not null) visible.Intersect(layerClip);
            if (localMask)
            {
                if (!Scene.IsLayerEffectivelyVisible(maskLayer)) continue;
                using var mask = CreateReference3DMaskPath(GetReference3DLayerObjects(maskLayer));
                visible.Intersect(mask);
            }
            foreach (var clip in clips)
            {
                using var mask = CreateReference3DPath(GetReference3DProjectedMaskContours(clip), fillOnly: true);
                visible.Intersect(mask);
            }
            if (visible.IsVisible(bounds)) yield return index;
        }
    }
}
