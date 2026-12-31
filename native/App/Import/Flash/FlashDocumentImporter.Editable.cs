using System.Drawing;
using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    private sealed partial class ImportBuilder
    {
        private readonly List<DrawingObjectInstanceDefinition> _pendingInstances = [];
        private readonly HashSet<(string Layer, int Frame)> _populatedKeys = [];
        private readonly HashSet<string> _populatedLayers = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Target, string Layer), EditableLayerStack> _editableSplitHosts = [];

        private sealed class EditableLayerStack
        {
            public readonly Dictionary<(int Rank, SymbolFilters Filters), string> Layers = [];
            public int Frame = -1;
            public int Rank;
            public int Layer;
            public bool HasDrawing;
            public bool Isolated;
        }

        private static bool NeedsEditableSublayers(XElement frame)
        {
            // Flash stores the backmost item first, including inside groups.
            // A native layer paints its local artwork, then its instances.
            // Instance effects live on the placement, not on the host layer.
            var seenSymbol = false;
            foreach (var node in Child(frame, "elements")?.Descendants() ?? [])
            {
                if (node.Name.LocalName == "DOMSymbolInstance") seenSymbol = true;
                if (node.Name.LocalName is not ("DOMShape" or "DOMStaticText" or "DOMBitmapInstance")) continue;
                if (seenSymbol || node.Annotation<FrameShapeAppearance>() is not null
                    || Child(node, "filters") is not null || Child(node, "color") is not null)
                    return true;
            }
            return false;
        }

        private int ResolveEditableLayer(DrawingObjectDefinition target, int host, int start, int end, bool tween,
            bool isSymbol, SymbolFilters layerFilters)
        {
            var scene = target.Scene;
            var hostId = scene.LayerIds[host];
            if (!_editableSplitHosts.TryGetValue((target.Id, hostId), out var stack)) return host;

            // AddElement visits placements front to back. Keep consecutive
            // symbols and the artwork behind them together on one exposure.
            // A layer-wide effect must not affect its neighbours or other Cels.
            if (stack.Frame == start && !stack.Isolated && !layerFilters.HasEnabled
                && !(isSymbol && stack.HasDrawing))
            {
                stack.HasDrawing |= !isSymbol;
                return stack.Layer;
            }
            stack.Rank = stack.Frame == start ? stack.Rank + 1 : 0;
            stack.Frame = start;
            stack.HasDrawing = !isSymbol;
            stack.Isolated = layerFilters.HasEnabled;
            var key = (stack.Rank, layerFilters);
            if (!stack.Layers.TryGetValue(key, out var layerId))
            {
                // Masked content must remain a drawing sibling of its mask,
                // including after snapshot normalization. Reuse its first row.
                var created = stack.Layers.Count == 0 && scene.TryGetMaskLayerIndex(host, out _)
                    ? host : scene.AddLayer(scene.LayerNames[host] + " / " + (stack.Layers.Count + 1));
                layerId = scene.LayerIds[created];
                scene.LayerColorArgb[created] = scene.LayerColorArgb[host];
                stack.Layers.Add(key, layerId);
            }
            stack.Layer = Array.IndexOf(scene.LayerIds, layerId);
            var track = scene.Timeline.FindTrackByTargetId(layerId)!;
            scene.Timeline.InsertBlankKeyframe(track.Id, start);
            if (end < target.FrameCount) scene.Timeline.InsertBlankKeyframe(track.Id, end);
            if (tween)
                for (var frame = start + 1; frame < end; frame++) scene.Timeline.InsertKeyframe(track.Id, frame);
            scene.EditFrame = start;
            return stack.Layer;
        }

        private void FinishEditableLayers(DrawingObjectDefinition target)
        {
            using var trace = NavigationTrace.Measure();
            var scene = target.Scene;
            var slots = _editableSplitHosts.Where(pair => pair.Key.Target == target.Id)
                .SelectMany(pair => pair.Value.Layers.OrderBy(slot => slot.Key.Rank)
                    .Where(slot => slot.Value != pair.Key.Layer)
                    .Select(slot => (Host: pair.Key.Layer, Child: slot.Value))).ToArray();
            if (slots.Length == 0) return;
            var children = slots.ToLookup(slot => slot.Host, slot => slot.Child);
            var childIds = slots.Select(slot => slot.Child).ToHashSet(StringComparer.Ordinal);
            var desired = scene.LayerIds.Where(id => !childIds.Contains(id))
                .SelectMany(id => children[id].Prepend(id)).ToArray();
            // These are newly appended drawing rows. Existing folders and
            // mask consumers keep their relative order throughout the move.
            scene.ArrangeImportedLayers(desired);
            var positions = new Dictionary<string, int>(scene.LayerCount, StringComparer.Ordinal);
            for (int i = 0; i < scene.LayerCount; i++) positions.Add(scene.LayerIds[i], i);
            foreach (var (hostId, childId) in slots)
            {
                var host = positions[hostId];
                var child = positions[childId];
                // Link only after the final painter order has been established.
                if (scene.TryGetMaskLayerIndex(host, out var mask))
                {
                    scene.SetSharedLayerMask(child, mask);
                    scene.LayerVisible[child] = scene.LayerVisible[host];
                    scene.LayerLocked[child] = scene.LayerLocked[host];
                    scene.LayerOutline[child] = scene.LayerOutline[host];
                    continue;
                }
                scene.LayerKinds[host] = DrawingLayerKind.Folder;
                scene.LayerParentIds[child] = hostId;
            }
        }

        private void AppendEditableLeaf(DrawingObjectDefinition target, int layer,
            DrawingObjectDefinition leaf, InstanceFrameState state, string location)
        {
            var containsSvg = leaf.Scene.ShapeKind.Take(leaf.Scene.ObjectCount).Any(kind => kind == ShapeKind.ImportedSvg);
            if (containsSvg && !animationOnly)
                throw Failure(location, "This paint cannot yet be converted to native editable drawing elements. No SVG helper symbol was created.");
            commands.SetLayerEffects(target.Scene, layer, state.Filters);
            target.Scene.LayerOpacity[layer] = state.Alpha;
            // Generated paths arrive in paint order on one frame. With an identity
            // placement their coordinates and paint are already in the target space.
            var direct = leaf.Anchor == PointF.Empty && state.TintArgb == Color.White.ToArgb()
                && state.Distortion is null && state.BlendMode == LayerBlendMode.Normal
                && DrawingObjectInstanceDefinition.CreatePlanarTransform(state).IsIdentity
                && leaf.Scene.ShapeKind.Take(leaf.Scene.ObjectCount).All(kind => kind == ShapeKind.Path);
            var transformed = direct ? leaf.Scene : ComposeLeaf();

            VectorScene ComposeLeaf()
            {
                var holder = DrawingObjectDefinition.CreateForImport("Symbol");
                holder.Scene.CreateEmpty(frameCount: 1);
                var instance = new DrawingObjectInstanceDefinition
                {
                    DrawingObjectId = leaf.Id,
                    SceneLayerId = holder.Scene.LayerIds[0]
                };
                instance.SetStateAtFrame(0, state with { HoldFrame = 0, Filters = default, Alpha = 1, Visible = true });
                commands.SetPlacements(holder, [instance]);
                holder.SynchronizeTimelineTracks();
                holder.Timeline.InsertKeyframe(holder.Timeline.FindTrackByTargetId(instance.SceneLayerId)!.Id, 0);
                var result = VectorScene.CreateForImport();
                try
                {
                    // A generated bitmap-paint SVG must retain its clipping path and
                    // sampling attributes. Break Apart would discard the pattern.
                    if (containsSvg)
                        SceneCompositionBuilder.BuildDrawingObjectChildren(result, holder, [leaf], 0, fps);
                    else
                        SceneCompositionBuilder.BuildDrawingObjectInstanceForBreakApart(result, holder, instance, [leaf], 0, fps);
                }
                catch (InvalidDataException exception)
                {
                    throw Failure(location, "Native editable placement conversion failed: " + exception.Message);
                }
                return result;
            }
            // Converted artwork stays one imported component: every object of this symbol
            // shares one component id, so the Stage selects and highlights the whole imported
            // element with a single rectangular box instead of a contour per converted path.
            // Text and bitmap leaves keep their existing whole-object presentation.
            var component = ResolveComponentId(target);
            var batch = transformed.ObjectCount > 1;
            if (batch) target.Scene.BeginDeferredAppend(transformed.ObjectCount, [layer]);
            try
            {
                foreach (var index in Enumerable.Range(0, transformed.ObjectCount)
                    .OrderByDescending(index => transformed.ObjectLayer[index])
                    .ThenBy(index => transformed.ObjectOrder[index]).ThenBy(index => transformed.ObjectSubOrder[index]))
                {
                    var added = target.Scene.AppendClipboardObject(transformed, index, layer, PointF.Empty);
                    if (direct)
                    {
                        // Match the identity translation in composition, including signed zero.
                        target.Scene.X[added] += 0f;
                        target.Scene.Y[added] += 0f;
                    }
                    // Source elements arrive front-to-back. Each native leaf's own
                    // painter order stays intact inside this stack position.
                    target.Scene.ObjectHidden[added] = !state.Visible;
                    if (target.Scene.ShapeKind[added] is ShapeKind.Path or ShapeKind.Freeform)
                        target.Scene.ObjectImportedComponent[added] = component;
                    target.Scene.ObjectOrder[added] = -_elements;
                    target.Scene.ObjectSubOrder[added] = index;
                }
            }
            finally
            {
                if (batch) target.Scene.EndDeferredAppend();
            }
        }

        // Every object converted into one imported symbol shares a component id, so the Stage
        // presents the symbol as one component instead of separate converted paths.
        private readonly Dictionary<string, int> _componentIds = new(StringComparer.Ordinal);

        private int ResolveComponentId(DrawingObjectDefinition target)
        {
            if (_componentIds.TryGetValue(target.Id, out var existing)) return existing;
            var component = ++_importedComponents;
            _componentIds[target.Id] = component;
            return component;
        }
    }

    private static void RestoreEditableNativeScene(IProjectImportCommands commands, string sceneName,
        DrawingObjectDefinition staging, decimal fps, SceneCanvasSettings? canvas, List<FlashImportDiagnostic> diagnostics)
    {
        var source = staging.Scene;
        var members = Enumerable.Range(0, source.LayerCount)
            .Where(layer => source.GetLayerKind(layer) != DrawingLayerKind.Folder).ToArray();
        var mapping = new Dictionary<int, int>();
        var sourceLayers = new List<int>();
        var maskKeys = new Dictionary<string, TimelineKeyframe[]>(StringComparer.Ordinal);
        var masks = new Dictionary<string, SceneLayerSnapshotItem>(StringComparer.Ordinal);
        var claimedMasks = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<SceneLayerSnapshotItem>();
        foreach (var layer in members)
        {
            var row = new SceneLayerSnapshotItem(source.LayerIds[layer], source.LayerNames[layer], source.IsLayerEffectivelyVisible(layer),
                source.GetEffectiveLayerOutlineColor(layer).IsEmpty ? source.LayerColorArgb[layer]
                    : source.GetEffectiveLayerOutlineColor(layer).ToArgb(), source.IsLayerEffectivelyOutlined(layer))
            {
                Kind = source.GetLayerKind(layer) == DrawingLayerKind.Mask ? SceneLayerKind.Mask : SceneLayerKind.Content,
                MaskLayerId = source.TryGetMaskLayerIndex(layer, out var mask) ? source.LayerIds[mask] : "",
                MaskScene = source.GetLayerKind(layer) == DrawingLayerKind.Mask ? CopyMask(layer) : null
            };
            if (row.Kind == SceneLayerKind.Mask) masks.Add(row.Id, row);
            // A scene mask owns one content layer. Each additional consumer
            // gets the same surface and exposures directly above its own row.
            if (row.MaskLayerId.Length > 0 && !claimedMasks.Add(row.MaskLayerId))
            {
                var clone = masks[row.MaskLayerId] with { Id = Guid.NewGuid().ToString("N") };
                rows.Add(clone);
                sourceLayers.Add(mask);
                row = row with { MaskLayerId = clone.Id };
            }
            mapping.Add(layer, rows.Count);
            rows.Add(row);
            sourceLayers.Add(layer);
        }
        var drawing = new VectorScene(); drawing.CreateEmpty(Math.Max(1, rows.Count), staging.FrameCount);
        if (rows.Count == 0)
            rows.Add(new(drawing.LayerIds[0], "Layer", true, drawing.LayerColorArgb[0]));
        var tracks = new List<AnimationTimelineTrackSnapshot>();
        var timeline = staging.Timeline;
        for (var index = 0; index < sourceLayers.Count; index++)
        {
            var layer = sourceLayers[index];
            var row = rows[index];
            drawing.LayerIds[index] = row.Id;
            drawing.LayerLocked[index] = source.IsLayerEffectivelyLocked(layer);
            drawing.LayerNames[index] = row.Name;
            drawing.LayerOpacity[index] = source.LayerOpacity[layer];
            commands.SetLayerEffects(drawing, index, source.GetLayerSymbolFilters(layer));
            var track = timeline.FindTrackByTargetId(source.LayerIds[layer])!;
            tracks.Add(row.Kind != SceneLayerKind.Mask ? track.CreateSnapshot() : new AnimationTimelineTrackSnapshot
            {
                Id = row.Id == track.TargetId ? track.Id : Guid.NewGuid().ToString("N"),
                TargetId = row.Id, TabGroupId = track.TabGroupId, Duration = track.Duration,
                Keyframes = maskKeys[track.TargetId].ToArray()
            });
        }
        var ids = rows.Where(row => row.Kind == SceneLayerKind.Content).Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        var importedTimeline = new AnimationTimelineSnapshot { Tracks = tracks.ToArray() };
        drawing.Timeline.RestoreSnapshot(importedTimeline);
        // Clipboard append resolves ownership through the destination exposure.
        // Restore the source keys before appending objects into those Cels.
        foreach (var index in Enumerable.Range(0, source.ObjectCount).OrderBy(index => source.ObjectOrder[index]))
        {
            // Mask geometry is already in the row's MaskScene. Direct drawing
            // objects may only belong to content rows in a persisted scene.
            if (!mapping.TryGetValue(source.ObjectLayer[index], out var layer)
                || rows[layer].Kind == SceneLayerKind.Mask) continue;
            drawing.EditFrame = source.ObjectKeyframeFrame[index];
            drawing.AppendClipboardObject(source, index, layer, PointF.Empty);
        }
        drawing.CompleteDeferredBuild();
        var placements = staging.Instances.Where(item => ids.Contains(item.SceneLayerId)).ToArray();
        using (NavigationTrace.Measure("AddScene"))
            commands.AddScene(sceneName, new() { Layers = rows.ToArray(), DrawingScene = drawing.CreateImportHandoff(),
                ActiveLayerId = rows[0].Id }, placements, importedTimeline, canvas);
        VectorSceneSnapshot CopyMask(int layer)
        {
            var mask = new VectorScene(); mask.CreateEmpty(frameCount: staging.FrameCount);
            var layerId = source.LayerIds[layer];
            var track = mask.Timeline.FindTrackByTargetId(mask.LayerIds[0])!;
            var originalTrack = source.Timeline.FindTrackByTargetId(layerId)!;
            var placements = staging.InstancesInLayer(layerId);
            var keys = new List<TimelineKeyframe>();
            for (var frame = 0; frame < staging.FrameCount; frame++)
            {
                var exposure = originalTrack.EvaluateExposure(frame);
                var sourceKey = frame == 0 || exposure.IsKeyframe;
                if (!sourceKey && (placements.Count == 0 || !exposure.HasContent)) continue;
                mask.EditFrame = frame;
                mask.Timeline.InsertBlankKeyframe(track.Id, frame);
                var before = mask.ObjectCount;
                if (exposure.HasContent)
                    foreach (var index in source.GetCelObjectIndices(layer, exposure.SourceKeyframeFrame))
                        if (!source.ObjectHidden[index]) mask.AppendClipboardObject(source, index, 0, PointF.Empty);
                foreach (var placement in placements)
                {
                    if (!exposure.HasContent || !placement.EvaluateState(frame).Visible) continue;
                    var geometry = new VectorScene();
                    SceneCompositionBuilder.BuildDrawingObjectInstanceForBreakApart(geometry, staging, placement,
                        commands.Symbols, frame, fps);
                    foreach (var index in Enumerable.Range(0, geometry.ObjectCount))
                        mask.AppendClipboardObject(geometry, index, 0, PointF.Empty);
                }
                if (mask.ObjectCount > MaximumStateKeys)
                    throw Failure(sceneName, "Native scene mask geometry exceeds the import budget.");
                // A held Flash placement can animate from blank to filled and
                // back. The outer exposure must reopen when its artwork returns.
                var kind = mask.ObjectCount > before ? TimelineKeyframeKind.Populated : TimelineKeyframeKind.Blank;
                if (sourceKey || keys[^1].Kind != kind) keys.Add(new(frame, kind));
            }
            maskKeys.Add(layerId, keys.ToArray());
            mask.CompleteDeferredBuild();
            return mask.CreateSnapshot();
        }
        if (Enumerable.Range(0, source.LayerCount).Any(layer => source.GetLayerKind(layer) == DrawingLayerKind.Folder))
            diagnostics.Add(new("scene-layers-materialized", sceneName,
                "Scene folder contents are exposed as native scene layers, with effective visibility, lock, outline and masks retained. No additional library symbols were created."));
    }
}
