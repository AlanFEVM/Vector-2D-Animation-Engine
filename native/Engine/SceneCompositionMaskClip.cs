namespace VectorAnimationEngine;

internal sealed record SceneCompositionMaskClip(
    VectorScene TargetScene,
    VectorScene MaskScene,
    int Frame,
    IReadOnlySet<int> TargetObjectIndices)
{
    internal static IReadOnlyList<SceneCompositionMaskClip> Create(
        SceneDefinition? sceneDefinition, int frame, VectorScene composedScene,
        SceneCompositionResult composition, VectorScene? editable = null)
    {
        if (sceneDefinition is null) return [];

        var clips = new List<SceneCompositionMaskClip>();
        foreach (var contentLayer in sceneDefinition.Layers)
        {
            if (contentLayer.Kind != SceneLayerKind.Content
                || string.IsNullOrWhiteSpace(contentLayer.MaskLayerId)
                || sceneDefinition.FindLayer(contentLayer.MaskLayerId) is not { Kind: SceneLayerKind.Mask } maskLayer
                || sceneDefinition.FindMaskScene(contentLayer.MaskLayerId) is not { } maskScene)
            {
                continue;
            }

            var exposure = sceneDefinition.Timeline.EvaluateTargetExposure(maskLayer.Id, frame);
            var maskFrame = sceneDefinition.IsLayerVisible(maskLayer) && exposure.HasContent ? frame : -1;

            var instanceIds = sceneDefinition.InstancesInLayer(contentLayer.Id)
                .Select(instance => instance.Id)
                .ToHashSet(StringComparer.Ordinal);
            var objectIndices = new HashSet<int>();
            for (var objectIndex = 0; objectIndex < composedScene.ObjectCount; objectIndex++)
            {
                if (!composition.TryGetOwner(objectIndex, out var owner)) continue;
                var rootInstanceId = string.IsNullOrWhiteSpace(owner.RootInstanceId)
                    ? owner.InstanceId
                    : owner.RootInstanceId;
                if (instanceIds.Contains(rootInstanceId)
                    || string.IsNullOrEmpty(owner.InstanceId) && owner.DrawingObjectId == sceneDefinition.Id
                        && owner.SceneLayerId == contentLayer.Id)
                    objectIndices.Add(objectIndex);
            }
            if (objectIndices.Count > 0)
            {
                clips.Add(new SceneCompositionMaskClip(
                    composedScene,
                    maskScene,
                    maskFrame,
                    objectIndices));
            }
            if (editable is not null)
            {
                var sourceLayer = Array.IndexOf(editable.LayerIds, contentLayer.Id);
                var directObjects = Enumerable.Range(0, editable.ObjectCount)
                    .Where(index => editable.ObjectLayer[index] == sourceLayer).ToHashSet();
                if (directObjects.Count > 0)
                    clips.Add(new SceneCompositionMaskClip(editable, maskScene, maskFrame, directObjects));
            }
        }
        return clips;
    }
}
