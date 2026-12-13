namespace VectorAnimationEngine;

internal sealed partial class VectorScene
{
    internal int[] ExpandMotionTransformObjects(IEnumerable<int> selectedObjects, int frame)
    {
        var selected = selectedObjects.Where(index => (uint)index < ObjectCount).Distinct().ToArray();
        if (!Timeline.HasMotionParents) return selected;
        var descendants = Timeline.MotionDescendantTargets(selected.Select(index => LayerIds[ObjectLayer[index]]));
        if (descendants.Count == 0) return selected;
        var result = selected.ToHashSet();
        for (var layer = 0; layer < LayerCount; layer++)
        {
            if (!descendants.Contains(LayerIds[layer])) continue;
            var exposure = Timeline.EvaluateTargetExposure(LayerIds[layer], frame);
            if (exposure.HasContent) result.UnionWith(GetCelObjectIndices(layer, exposure.SourceKeyframeFrame));
        }
        return result.Order().ToArray();
    }
}
