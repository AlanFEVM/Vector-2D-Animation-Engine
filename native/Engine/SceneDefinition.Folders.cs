namespace VectorAnimationEngine;

internal sealed partial class SceneDefinition
{
    internal bool HasLayerFolders => DrawingScene.LayerKinds.Contains(DrawingLayerKind.Folder);

    internal bool AddFolderLayer(string? layerId)
    {
        if (_layers.Count >= ushort.MaxValue) return false;
        var selected = layerId is null ? null : FindLayer(layerId);
        var root = selected is null ? null : LayerBlockRoot(selected);
        var block = root is null ? Array.Empty<SceneLayerDefinition>() : LayerBlock(root).ToArray();
        var insertionAnchor = root is { Kind: SceneLayerKind.Mask }
            ? GetMaskContentLayer(root.Id) ?? root
            : root;
        var index = insertionAnchor is null ? _layers.Count : _layers.IndexOf(insertionAnchor);
        var groupId = selected is null
            ? _timeline.ActiveTabGroupId
            : _timeline.FindTrackByTargetId(selected.Id)?.TabGroupId ?? AnimationTimeline.DefaultTabGroupId;
        if (groupId is AnimationTimeline.AllTabGroupId or AnimationTimeline.ShotTabGroupId)
            groupId = AnimationTimeline.DefaultTabGroupId;

        var folder = new SceneLayerDefinition
        {
            Name = $"Folder {_layers.Count + 1:0000}",
            Kind = SceneLayerKind.Folder,
            ParentLayerId = root?.ParentLayerId ?? "",
            ColorArgb = DefaultLayerColor(index).ToArgb()
        };

        using var batch = _timeline.BeginBatchUpdate();
        if (root is not null)
        {
            index -= block.Count(layer => _layers.IndexOf(layer) < index);
            ReparentLayerBlock(root, folder.Id);
            foreach (var layer in block) _layers.Remove(layer);
        }
        _layers.Insert(index, folder);
        _layers.InsertRange(index + 1, block);
        ActiveLayerId = selected?.Id ?? folder.Id;
        SynchronizeTimelineTracks();
        if (_timeline.FindTrackByTargetId(folder.Id) is { } track)
            _timeline.SetTrackTabGroup(track.Id, groupId);
        _timeline.RefreshTabGroupLayerOrder();
        return true;
    }

    internal bool MoveFolderLayerBlock(string sourceId, string targetId, bool after, bool inside, bool transferGroup = false)
    {
        var source = FindLayer(sourceId);
        var target = FindLayer(targetId);
        if (source is null || target is null || inside && target.Kind != SceneLayerKind.Folder) return false;
        var root = LayerBlockRoot(source);
        var targetRoot = LayerBlockRoot(target);
        var block = LayerBlock(root).ToArray();
        if (block.Contains(targetRoot)) return false;

        var parentId = inside ? targetRoot.Id : targetRoot.ParentLayerId;
        var sourceTrack = _timeline.FindTrackByTargetId(source.Id);
        var targetGroup = _timeline.FindTrackByTargetId(target.Id)?.TabGroupId;
        var changeGroup = (transferGroup || parentId.Length > 0) && sourceTrack is not null && targetGroup is not null
            && sourceTrack.TabGroupId != targetGroup;
        var targetBlock = LayerBlock(targetRoot).ToHashSet();
        var remaining = _layers.Except(block).ToList();
        var index = after || inside
            ? remaining.FindLastIndex(targetBlock.Contains) + 1
            : remaining.FindIndex(targetBlock.Contains);
        remaining.InsertRange(index, block);
        if (!changeGroup && root.ParentLayerId == parentId && _layers.SequenceEqual(remaining)) return false;

        ReparentLayerBlock(root, parentId);
        _layers.Clear();
        _layers.AddRange(remaining);
        using var batch = _timeline.BeginBatchUpdate();
        SynchronizeTimelineTracks();
        if (changeGroup) _timeline.SetTrackTabGroup(sourceTrack!.Id, targetGroup!);
        _timeline.RefreshTabGroupLayerOrder();
        return true;
    }

    private void ReparentLayerBlock(SceneLayerDefinition root, string parentId)
    {
        root.ParentLayerId = parentId;
        if (root.Kind == SceneLayerKind.Mask && GetMaskContentLayer(root.Id) is { } content)
            content.ParentLayerId = parentId;
    }

    private SceneLayerDefinition LayerBlockRoot(SceneLayerDefinition layer) =>
        FindLayer(layer.MaskLayerId) ?? layer;

    private IEnumerable<SceneLayerDefinition> ParentLayers(SceneLayerDefinition layer)
    {
        for (var depth = 0; depth < _layers.Count && layer.ParentLayerId.Length > 0
            && FindLayer(layer.ParentLayerId) is { } parent; depth++)
        {
            yield return parent;
            layer = parent;
        }
    }

    private IEnumerable<SceneLayerDefinition> LayerBlock(SceneLayerDefinition root)
    {
        if (root.Kind == SceneLayerKind.Folder)
            return _layers.Where(layer => layer == root || ParentLayers(layer).Contains(root));
        if (root.Kind == SceneLayerKind.Mask && GetMaskContentLayer(root.Id) is { } content)
            return new[] { root, content };
        return new[] { root };
    }
}
