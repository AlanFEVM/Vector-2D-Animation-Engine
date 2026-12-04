namespace VectorAnimationEngine;

internal sealed partial class SceneDefinition
{
    private void AssignTabGroupToLayerBlock(string targetId, string groupId)
    {
        var layer = _layers.FirstOrDefault(item => item.Id == targetId);
        if (layer is null) return;
        var root = ParentLayers(layer).LastOrDefault() ?? LayerBlockRoot(layer);
        foreach (var item in LayerBlock(root))
        {
            var track = _timeline.FindTrackByTargetId(item.Id);
            if (track is not null) _timeline.SetTrackTabGroup(track.Id, groupId);
        }
    }

    private void ApplyTabGroupLayerOrder()
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var blocks = new List<(int Ordinal, SceneLayerDefinition[] Layers)>();
        foreach (var layer in _layers)
        {
            if (visited.Contains(layer.Id)) continue;
            var root = ParentLayers(layer).LastOrDefault() ?? LayerBlockRoot(layer);
            var block = LayerBlock(root).ToArray();
            visited.UnionWith(block.Select(item => item.Id));
            var groupId = _timeline.FindTrackByTargetId(root.Id)?.TabGroupId ?? AnimationTimeline.DefaultTabGroupId;
            foreach (var item in block)
            {
                var track = _timeline.FindTrackByTargetId(item.Id);
                if (track is not null) _timeline.SetTrackTabGroup(track.Id, groupId);
            }
            blocks.Add((_timeline.TabGroupOrdinal(groupId), block));
        }
        var ordered = blocks.OrderByDescending(block => block.Ordinal).SelectMany(block => block.Layers).ToArray();
        if (_layers.SequenceEqual(ordered)) return;
        _layers.Clear();
        _layers.AddRange(ordered);
        _instanceIndex.Invalidate();
        SynchronizeTimelineTracks();
    }
}
